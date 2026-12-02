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
}

/// <summary>Port for loading, saving, and flushing non-secret local user preferences.</summary>
public interface IUserPreferencesStore
{
    PersistedUserState? Load();
    void Save(PersistedUserState state);
    void Flush();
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

    public void Flush()
    {
    }
}

/// <summary>
/// Thread-safe, atomic, debounced local JSON store at
/// <c>%LocalAppData%\DeskMate\settings.json</c> (or custom path for isolated tests).
/// Persists UI preferences, window placement, and model disclosure acknowledgements without credentials or transcripts.
/// </summary>
public sealed class JsonFileUserPreferencesStore : IUserPreferencesStore, IDisposable
{
    public static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(250);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private readonly string _filePath;
    private readonly TimeSpan _debounceDelay;
    private readonly Func<string, ModelCatalogEntry?> _modelLookup;
    private readonly object _stateLock = new();
    private readonly object _ioLock = new();
    private Timer? _debounceTimer;
    private PersistedUserState? _pendingState;
    private bool _disposed;

    public string FilePath => _filePath;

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
        _debounceDelay = debounceDelay is { } delay && delay > TimeSpan.Zero
            ? delay
            : TimeSpan.Zero;
        _modelLookup = modelLookup ?? MockModelCatalog.FindModel;
    }

    public static string GetDefaultFilePath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "DeskMate", "settings.json");
    }

    public PersistedUserState? Load()
    {
        lock (_ioLock)
        {
            if (!File.Exists(_filePath))
            {
                return null;
            }

            try
            {
                byte[] bytes;
                using (var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bytes = new byte[stream.Length];
                    var offset = 0;
                    while (offset < bytes.Length)
                    {
                        var read = stream.Read(bytes, offset, bytes.Length - offset);
                        if (read == 0)
                        {
                            break;
                        }

                        offset += read;
                    }

                    if (offset != bytes.Length)
                    {
                        Array.Resize(ref bytes, offset);
                    }
                }

                if (bytes.Length == 0)
                {
                    TryBackupCorruptFile();
                    return null;
                }

                using var document = JsonDocument.Parse(bytes);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    TryBackupCorruptFile();
                    return null;
                }

                return SanitizeLoadedDocument(document.RootElement);
            }
            catch (JsonException)
            {
                TryBackupCorruptFile();
                return null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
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
            if (_debounceDelay == TimeSpan.Zero)
            {
                _debounceTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
            else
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

        Flush();
    }

    public void Flush()
    {
        lock (_ioLock)
        {
            PersistedUserState? snapshot;
            lock (_stateLock)
            {
                if (!_disposed)
                {
                    _debounceTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                }

                snapshot = _pendingState;
                _pendingState = null;
            }

            if (snapshot is not null && !TryWriteSnapshotAtomically(snapshot))
            {
                lock (_stateLock)
                {
                    _pendingState ??= snapshot;
                }
            }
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

            try
            {
                timerToDispose?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by concurrent shutdown.
            }

            timerToDispose?.Dispose();

            if (finalSnapshot is not null)
            {
                _ = TryWriteSnapshotAtomically(finalSnapshot);
            }
        }
    }

    private void OnDebounceTick(object? _)
    {
        try
        {
            Flush();
        }
        catch
        {
            // Keep an unexpected background write failure from terminating the UI process.
        }
    }

    private bool TryWriteSnapshotAtomically(PersistedUserState snapshot)
    {
        try
        {
            WriteSnapshotAtomically(snapshot);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Keep the current snapshot pending so the next save or shutdown can retry.
            return false;
        }
    }

    private void WriteSnapshotAtomically(PersistedUserState snapshot)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var dto = ToWireDto(snapshot);
        var payload = JsonSerializer.SerializeToUtf8Bytes(dto, SerializerOptions);
        var tempPath = _filePath + ".tmp";

        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(payload, 0, payload.Length);
            stream.Flush(flushToDisk: true);
        }

        File.Move(tempPath, _filePath, overwrite: true);
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var corruptPath = _filePath + ".corrupt";
            File.Move(_filePath, corruptPath, overwrite: true);
        }
        catch
        {
            try
            {
                File.Copy(_filePath, _filePath + ".corrupt", overwrite: true);
            }
            catch
            {
                // Swallow backup IO failures cleanly so startup falls back to defaults without crashing.
            }
        }
    }

    private static PersistedSettingsWireDto ToWireDto(PersistedUserState state)
    {
        var settings = state.Settings;
        return new PersistedSettingsWireDto(
            SchemaVersion: state.SchemaVersion > 0 ? state.SchemaVersion : PersistedUserState.CurrentSchemaVersion,
            SelectedModelId: settings.SelectedModelId,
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
            ModelOptions: ToWireModelOptions(settings.ModelOptions),
            FocusSharedWindowOnStart: settings.FocusSharedWindowOnStart,
            AcknowledgedDisclosureModelIds: state.AcknowledgedDisclosureModelIds);
    }

    private static Dictionary<string, Dictionary<string, string>>? ToWireModelOptions(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? modelOptions)
    {
        var sanitized = ModelOptionSecurity.SanitizeModelOptions(modelOptions);
        if (sanitized is null || sanitized.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<string, Dictionary<string, string>>(sanitized.Count, StringComparer.Ordinal);
        foreach (var (modelId, options) in sanitized)
        {
            result[modelId] = new Dictionary<string, string>(options, StringComparer.Ordinal);
        }

        return result;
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
            selectedModelId = model.Id;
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
            Theme = theme,
            CloseBehavior = closeBehavior,
            Shortcut = shortcut,
            SessionIconOpacity = opacity,
            SessionIconSize = size,
            SessionIconColor = color,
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

    private static IReadOnlyList<string> ReadAcknowledgedModelIds(JsonElement root)
    {
        if (!root.TryGetProperty(nameof(PersistedUserState.AcknowledgedDisclosureModelIds), out var ids) ||
            ids.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return ids.EnumerateArray()
            .Where(id => id.ValueKind == JsonValueKind.String)
            .Select(id => id.GetString()!.Trim())
            .Where(id => id.Length > 0 && !id.Any(char.IsControl))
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

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? ReadModelOptions(JsonElement root)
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

        var parsed = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var modelEntry in optionsProp.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(modelEntry.Name) || modelEntry.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var modelValues = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var optionEntry in modelEntry.Value.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(optionEntry.Name) ||
                    ModelOptionSecurity.IsForbiddenSecretKey(optionEntry.Name))
                {
                    continue;
                }

                string? value = optionEntry.Value.ValueKind switch
                {
                    JsonValueKind.String => optionEntry.Value.GetString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Number => optionEntry.Value.GetRawText(),
                    _ => null
                };

                if (value is not null)
                {
                    modelValues[optionEntry.Name.Trim()] = value;
                }
            }

            if (modelValues.Count > 0)
            {
                parsed[modelEntry.Name.Trim()] = modelValues;
            }
        }

        return ModelOptionSecurity.SanitizeModelOptions(parsed);
    }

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
        Dictionary<string, Dictionary<string, string>>? ModelOptions = null,
        bool FocusSharedWindowOnStart = true);
}
