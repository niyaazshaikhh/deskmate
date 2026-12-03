using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeskMate.Domain;

namespace DeskMate.Application;

/// <summary>Pixel position and logical DIP size persisted for restoring the main DeskMate window.</summary>
public readonly record struct WindowPlacement(int X, int Y, double Width, double Height);

/// <summary>Versioned on-device user preference snapshot excluding secrets, API keys, and transcripts.</summary>
public sealed record PersistedUserState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public AppSettings Settings { get; init; } = AppSettings.Defaults;
    public OverlayPosition? SessionOverlayPosition { get; init; }
    public WindowPlacement? MainWindowPlacement { get; init; }
    public IReadOnlyList<string> AcknowledgedDisclosureModelIds { get; init; } = [];

    internal static IEnumerable<string> ResolveAcknowledgements(
        IEnumerable<string> storedIds,
        Func<string, ModelCatalogEntry?> findInstalledModel,
        Func<string, ModelCatalogEntry?>? findLegacyModel = null)
    {
        foreach (var raw in storedIds)
        {
            var id = raw.Trim();
            // A bare model ID cannot establish the provider that received the original acknowledgement.
            var qualified = id.Contains('/') ? id : findLegacyModel?.Invoke(id)?.QualifiedId;
            if (qualified is not null && findInstalledModel(qualified) is { ProviderId: not null } model)
            {
                yield return model.QualifiedId;
            }
        }
    }
}

/// <summary>Port for loading, saving, and flushing non-secret local user preferences.</summary>
public interface IUserPreferencesStore
{
    event Action? AutomaticWriteFailed;
    PersistedUserState? Load();
    void Save(PersistedUserState state);
    bool Flush();
}

/// <summary>No-op preference store used by unit tests and pure in-memory sessions.</summary>
public sealed class NullUserPreferencesStore : IUserPreferencesStore
{
    public static NullUserPreferencesStore Instance { get; } = new();

    private NullUserPreferencesStore()
    {
    }

    public PersistedUserState? Load() => null;

    public void Save(PersistedUserState state)
    {
    }

    public event Action? AutomaticWriteFailed { add { } remove { } }

    public bool Flush() => true;
}

/// <summary>
/// Thread-safe, atomic, debounced local JSON store at
/// <c>%LocalAppData%\DeskMate\settings.json</c> (or custom path for isolated tests).
/// Persists UI preferences, window placement, and model disclosure acknowledgements without credentials or transcripts.
/// </summary>
public sealed class JsonFileUserPreferencesStore : IUserPreferencesStore, IDisposable
{
    public static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(250);
    private const int MaxFileBytes = 256 * 1024;
    private const int MaxJsonDepth = 16;
    private static readonly TimeSpan PathLockTimeout = TimeSpan.FromMilliseconds(500);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private readonly string _filePath;
    private readonly string _directory;
    private readonly string _mutexName;
    private readonly TimeSpan _debounceDelay;
    private readonly Func<string, ModelCatalogEntry?> _modelLookup;
    private readonly Func<string, ModelCatalogEntry?>? _legacyModelLookup;
    private readonly object _stateLock = new();
    private readonly object _ioLock = new();
    private Timer? _debounceTimer;
    private PersistedUserState? _pendingState;
    private bool _disposed;
    private bool _finalFlushSucceeded = true;

    public string FilePath => _filePath;
    public event Action? AutomaticWriteFailed;

    public JsonFileUserPreferencesStore()
        : this(GetDefaultFilePath(), DefaultDebounceDelay, null)
    {
    }

    public JsonFileUserPreferencesStore(
        string filePath,
        TimeSpan? debounceDelay = null,
        Func<string, ModelCatalogEntry?>? modelLookup = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A settings file path is required.", nameof(filePath));
        }

        _filePath = Path.GetFullPath(filePath);
        _directory = Path.GetDirectoryName(_filePath) ??
            throw new ArgumentException("A settings file name is required.", nameof(filePath));
        var lockPath = OperatingSystem.IsWindows() ? _filePath.ToUpperInvariant() : _filePath;
        var scope = OperatingSystem.IsWindows() ? @"Global\" : string.Empty;
        _mutexName = scope + "DeskMatePreferences-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lockPath)));
        _debounceDelay = debounceDelay is { } delay && delay > TimeSpan.Zero
            ? delay
            : TimeSpan.Zero;
        _modelLookup = modelLookup ?? MockModelCatalog.FindModel;
        // Preserve known fixture identities in the in-memory test composition.
        _legacyModelLookup = modelLookup is null ? MockModelCatalog.FindAnyModel : null;
    }

    public static string GetDefaultFilePath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "DeskMate", "settings.json");
    }

    public static bool TryReadAllowUnsignedLocalPacks(string filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            var fullPath = Path.GetFullPath(filePath);
            var dir = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrWhiteSpace(dir) || !File.Exists(fullPath))
            {
                return false;
            }

            Storage.LocalStoragePaths.EnsureRegularDirectories(dir);
            Storage.LocalStoragePaths.EnsureRegularFileIfPresent(fullPath);
            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length is <= 0 or > MaxFileBytes)
            {
                return false;
            }

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = MaxJsonDepth });
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   ReadOptionalBool(doc.RootElement, "AllowUnsignedLocalPacks") == true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return false;
        }
    }

    public PersistedUserState? Load()
    {
        lock (_ioLock)
        {
            try
            {
                return WithPathLock(ReadSnapshot, fallback: null);
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return null;
            }
        }
    }

    private PersistedUserState? ReadSnapshot()
    {
        EnsureSafePaths();
        var file = new FileInfo(_filePath);
        if (!file.Exists)
        {
            return null;
        }

        try
        {
            if (file.Length is <= 0 or > MaxFileBytes)
            {
                throw new JsonException();
            }

            byte[] bytes;
            using (var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var length = stream.Length;
                if (length is <= 0 or > MaxFileBytes)
                {
                    throw new JsonException();
                }

                bytes = new byte[(int)length];
                stream.ReadExactly(bytes);
                if (stream.ReadByte() != -1)
                {
                    throw new JsonException();
                }
            }

            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = MaxJsonDepth });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException();
            }

            return SanitizeLoadedDocument(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            TryBackupCorruptFile();
            return null;
        }
    }

    public void Save(PersistedUserState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _pendingState = state;
            if (_debounceDelay > TimeSpan.Zero)
            {
                if (_debounceTimer is null)
                {
                    _debounceTimer = new Timer(OnDebounceTick, null, _debounceDelay, Timeout.InfiniteTimeSpan);
                }
                else
                {
                    _debounceTimer.Change(_debounceDelay, Timeout.InfiniteTimeSpan);
                }

                return;
            }
        }

        FlushAutomatically();
    }

    public bool Flush()
    {
        lock (_ioLock)
        {
            PersistedUserState? snapshot;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return _finalFlushSucceeded;
                }

                _debounceTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                snapshot = _pendingState;
                _pendingState = null;
            }

            if (snapshot is null || TryWriteSnapshotAtomically(snapshot))
            {
                return true;
            }

            lock (_stateLock)
            {
                _pendingState ??= snapshot;
            }

            return false;
        }
    }

    public void Dispose()
    {
        lock (_ioLock)
        {
            PersistedUserState? finalSnapshot;
            Timer? timerToDispose;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                timerToDispose = _debounceTimer;
                _debounceTimer = null;
                finalSnapshot = _pendingState;
                _pendingState = null;
            }

            timerToDispose?.Dispose();

            _finalFlushSucceeded = finalSnapshot is null || TryWriteSnapshotAtomically(finalSnapshot);
            if (!_finalFlushSucceeded)
            {
                Trace.TraceWarning("DeskMate could not persist local preferences during shutdown.");
            }
        }
    }

    private void OnDebounceTick(object? _) => FlushAutomatically();

    private void FlushAutomatically()
    {
        if (!Flush())
        {
            AutomaticWriteFailed?.Invoke();
        }
    }

    private bool TryWriteSnapshotAtomically(PersistedUserState snapshot)
    {
        try
        {
            return WithPathLock(() => WriteSnapshotAtomically(snapshot), fallback: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            WaitHandleCannotBeOpenedException or JsonException or ArgumentException)
        {
            // Keep the current snapshot pending so the next save or shutdown can retry.
            return false;
        }
    }

    private bool WriteSnapshotAtomically(PersistedUserState snapshot)
    {
        EnsureSafePaths();
        var payload = JsonSerializer.SerializeToUtf8Bytes(ToWireDto(snapshot), SerializerOptions);
        if (payload.Length > MaxFileBytes)
        {
            return false;
        }

        Directory.CreateDirectory(_directory);
        EnsureSafePaths();
        var tempPath = Path.Combine(_directory, $"{Path.GetFileNameWithoutExtension(_filePath)}.{Guid.NewGuid():N}.tmp");
        var ownsTempFile = false;
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTempFile = true;
                stream.Write(payload);
                stream.Flush(flushToDisk: true);
            }

            EnsureSafePaths();
            File.Move(tempPath, _filePath, overwrite: true);
            ownsTempFile = false;
            return true;
        }
        finally
        {
            if (ownsTempFile)
            {
                try
                {
                    EnsureSafeDirectories();
                    File.Delete(tempPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Trace.TraceWarning("DeskMate could not remove a local preferences temporary file.");
                }
            }
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            EnsureSafePaths();
            var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
            var corruptPath = Path.Combine(_directory, $"{Path.GetFileNameWithoutExtension(_filePath)}.{timestamp}.{Guid.NewGuid():N}.corrupt");
            File.Move(_filePath, corruptPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Loading still falls back to defaults if the damaged file cannot be moved.
        }
    }

    // A reader must quarantine the file it examined before another DeskMate process can replace it.
    private T WithPathLock<T>(Func<T> action, T fallback)
    {
        using var mutex = new Mutex(initiallyOwned: false, _mutexName);
        try
        {
            if (!mutex.WaitOne(PathLockTimeout))
            {
                return fallback;
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous process exited and this thread now owns the mutex.
        }

        try
        {
            return action();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private void EnsureSafePaths()
    {
        EnsureSafeDirectories();
        Storage.LocalStoragePaths.EnsureRegularFileIfPresent(_filePath);
    }

    private void EnsureSafeDirectories() => Storage.LocalStoragePaths.EnsureRegularDirectories(_directory);

    private PersistedSettingsWireDto ToWireDto(PersistedUserState state)
    {
        var settings = state.Settings;
        return new PersistedSettingsWireDto(
            SchemaVersion: state.SchemaVersion > 0 ? state.SchemaVersion : PersistedUserState.CurrentSchemaVersion,
            SelectedModelId: settings.SelectedModelId is { } id ? _modelLookup(id)?.QualifiedId : null,
            ExtendedThinkingLevel: settings.ExtendedThinkingLevel?.ToString(),
            CaptureSource: settings.CaptureSource.ToString(),
            Theme: settings.Theme.ToString(),
            CloseBehavior: settings.CloseBehavior.ToString(),
            ShortcutKey: settings.Shortcut.Key.ToString(),
            SessionIconOpacity: settings.SessionIconOpacity.Value,
            SessionIconSize: settings.SessionIconSize.Value,
            SessionIconColor: settings.SessionIconColor.ToString(),
            SessionOverlayPosition: state.SessionOverlayPosition is { } overlay
                ? new OverlayPositionWireDto(overlay.X, overlay.Y)
                : null,
            MainWindowPlacement: state.MainWindowPlacement is { } placement
                ? new WindowPlacementWireDto(placement.X, placement.Y, placement.Width, placement.Height)
                : null,
            ModelOptions: ModelOptionSecurity.SanitizeModelOptions(settings.ModelOptions, _modelLookup),
            FocusSharedWindowOnStart: settings.FocusSharedWindowOnStart,
            DefaultMicrophoneOn: settings.DefaultMicrophoneOn,
            AllowUnsignedLocalPacks: settings.AllowUnsignedLocalPacks,
            AcknowledgedDisclosureModelIds: PersistedUserState.ResolveAcknowledgements(
                    state.AcknowledgedDisclosureModelIds, _modelLookup, _legacyModelLookup)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray());
    }

    private PersistedUserState SanitizeLoadedDocument(JsonElement root)
    {
        var defaults = AppSettings.Defaults;

        string? selectedModelId = defaults.SelectedModelId;
        ExtendedThinkingLevel? thinkingLevel = defaults.ExtendedThinkingLevel;

        var rawModelId = ReadOptionalString(root, "SelectedModelId");
        var model = !string.IsNullOrWhiteSpace(rawModelId)
            ? _modelLookup(rawModelId)
            : null;
        if (model is not null)
        {
            selectedModelId = model.QualifiedId;
            if (model.SupportsExtendedThinking)
            {
                var parsedLevel = ReadOptionalEnum<ExtendedThinkingLevel>(root, "ExtendedThinkingLevel");
                thinkingLevel = parsedLevel is { } level && model.SupportedExtendedThinkingLevels.Contains(level)
                    ? level
                    : model.DefaultExtendedThinkingLevel;
            }
            else
            {
                thinkingLevel = null;
            }
        }

        var captureSource = ReadOptionalEnum<CaptureSource>(root, "CaptureSource") ?? defaults.CaptureSource;
        var focusSharedWindowOnStart = ReadOptionalBool(root, "FocusSharedWindowOnStart") ?? defaults.FocusSharedWindowOnStart;
        var allowUnsignedLocalPacks = ReadOptionalBool(root, "AllowUnsignedLocalPacks") ?? defaults.AllowUnsignedLocalPacks;
        var theme = ReadOptionalEnum<AppearanceTheme>(root, "Theme") ?? defaults.Theme;
        var closeBehavior = ReadOptionalEnum<CloseBehavior>(root, "CloseBehavior") ?? defaults.CloseBehavior;
        var shortcut = ReadShortcut(root, defaults.Shortcut);
        var opacity = ReadOptionalInt(root, "SessionIconOpacity") is { } rawOpacity
            ? new OpacityPercent(rawOpacity)
            : defaults.SessionIconOpacity;
        var size = ReadOptionalInt(root, "SessionIconSize") is { } rawSize
            ? new OverlaySizePercent(rawSize)
            : defaults.SessionIconSize;
        var color = ReadOptionalEnum<OverlayIconColor>(root, "SessionIconColor") ?? defaults.SessionIconColor;
        var modelOptions = ReadModelOptions(root);

        var settings = new AppSettings
        {
            SelectedModelId = selectedModelId,
            ExtendedThinkingLevel = thinkingLevel,
            CaptureSource = captureSource,
            FocusSharedWindowOnStart = focusSharedWindowOnStart,
            DefaultMicrophoneOn = ReadOptionalBool(root, nameof(AppSettings.DefaultMicrophoneOn)) ?? defaults.DefaultMicrophoneOn,
            Theme = theme,
            CloseBehavior = closeBehavior,
            Shortcut = shortcut,
            SessionIconOpacity = opacity,
            SessionIconSize = size,
            SessionIconColor = color,
            AllowUnsignedLocalPacks = allowUnsignedLocalPacks,
            ModelOptions = modelOptions
        };

        return new PersistedUserState
        {
            SchemaVersion = PersistedUserState.CurrentSchemaVersion,
            Settings = settings,
            SessionOverlayPosition = ReadOverlayPosition(root, "SessionOverlayPosition"),
            MainWindowPlacement = ReadWindowPlacement(root, "MainWindowPlacement"),
            AcknowledgedDisclosureModelIds = ReadAcknowledgedModelIds(root)
        };
    }

    private IReadOnlyList<string> ReadAcknowledgedModelIds(JsonElement root)
    {
        if (!root.TryGetProperty(nameof(PersistedUserState.AcknowledgedDisclosureModelIds), out var ids) ||
            ids.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var storedIds = ids.EnumerateArray()
            .Where(id => id.ValueKind == JsonValueKind.String)
            .Select(id => id.GetString()!);
        return PersistedUserState.ResolveAcknowledgements(storedIds, _modelLookup, _legacyModelLookup)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string? ReadOptionalString(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    private static bool? ReadOptionalBool(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.False)
            {
                return false;
            }
        }

        return null;
    }

    private static int? ReadOptionalInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        if (prop.TryGetInt32(out var intValue))
        {
            return intValue;
        }

        if (prop.TryGetDouble(out var doubleValue) && double.IsFinite(doubleValue))
        {
            return (int)Math.Round(Math.Clamp(doubleValue, int.MinValue, int.MaxValue));
        }

        return null;
    }

    private static TEnum? ReadOptionalEnum<TEnum>(JsonElement root, string name)
        where TEnum : struct, Enum
    {
        if (!root.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.String)
        {
            var raw = prop.GetString();
            if (!string.IsNullOrWhiteSpace(raw) &&
                Enum.TryParse<TEnum>(raw.Trim(), ignoreCase: true, out var parsed) &&
                Enum.IsDefined(parsed))
            {
                return parsed;
            }

            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var numeric))
        {
            var candidate = (TEnum)Enum.ToObject(typeof(TEnum), numeric);
            return Enum.IsDefined(candidate) ? candidate : null;
        }

        return null;
    }

    private static SessionShortcut ReadShortcut(JsonElement root, SessionShortcut fallback)
    {
        var raw = ReadOptionalString(root, "ShortcutKey");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 1 && char.IsLetterOrDigit(trimmed[0]))
        {
            return new SessionShortcut(trimmed[0]);
        }

        return fallback;
    }

    private static OverlayPosition? ReadOverlayPosition(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var x = ReadOptionalInt(prop, "X");
        var y = ReadOptionalInt(prop, "Y");
        return x is { } px && y is { } py
            ? new OverlayPosition(px, py)
            : null;
    }

    private static WindowPlacement? ReadWindowPlacement(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var x = ReadOptionalInt(prop, "X");
        var y = ReadOptionalInt(prop, "Y");
        if (x is null || y is null)
        {
            return null;
        }

        if (!prop.TryGetProperty("Width", out var widthProp) ||
            !prop.TryGetProperty("Height", out var heightProp) ||
            widthProp.ValueKind != JsonValueKind.Number ||
            heightProp.ValueKind != JsonValueKind.Number ||
            !widthProp.TryGetDouble(out var width) ||
            !heightProp.TryGetDouble(out var height) ||
            !double.IsFinite(width) ||
            !double.IsFinite(height) ||
            width <= 0 ||
            height <= 0)
        {
            return null;
        }

        return new WindowPlacement(x.Value, y.Value, width, height);
    }

    private IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? ReadModelOptions(JsonElement root)
    {
        JsonElement optionsProp;
        if (!root.TryGetProperty("ModelOptions", out optionsProp) &&
            !root.TryGetProperty("modelOptions", out optionsProp))
        {
            return null;
        }

        if (optionsProp.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return ModelOptionSecurity.SanitizeModelOptions(
            optionsProp.EnumerateObject()
                .Where(entry => entry.Value.ValueKind == JsonValueKind.Object)
                .Select(entry => (entry.Name, ReadOptions(entry.Value))),
            _modelLookup);
    }

    private static IEnumerable<(string Key, string? Value)> ReadOptions(JsonElement model) =>
        model.EnumerateObject().Select(option => (option.Name, option.Value.ValueKind switch
        {
            JsonValueKind.String => option.Value.GetString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number => option.Value.GetRawText(),
            _ => null
        }));

    private sealed record OverlayPositionWireDto(int X, int Y);

    private sealed record WindowPlacementWireDto(int X, int Y, double Width, double Height);

    private sealed record PersistedSettingsWireDto(
        int SchemaVersion,
        string? SelectedModelId,
        string? ExtendedThinkingLevel,
        string CaptureSource,
        string Theme,
        string CloseBehavior,
        string ShortcutKey,
        int SessionIconOpacity,
        int SessionIconSize,
        string SessionIconColor,
        OverlayPositionWireDto? SessionOverlayPosition,
        WindowPlacementWireDto? MainWindowPlacement,
        IReadOnlyList<string> AcknowledgedDisclosureModelIds,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? ModelOptions = null,
        bool FocusSharedWindowOnStart = true,
        bool DefaultMicrophoneOn = false,
        bool AllowUnsignedLocalPacks = false);
}
