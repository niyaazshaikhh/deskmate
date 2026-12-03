namespace DeskMate.Domain;

public enum CaptureSource
{
    Window,
    FullScreen
}

public enum AppearanceTheme
{
    System,
    Light,
    Dark
}

public enum CloseBehavior
{
    HideToTray,
    CloseApplication
}

/// <summary>Opacity percentage constrained to the supported 10–100 range.</summary>
public readonly record struct OpacityPercent
{
    public const int Minimum = 10;
    public const int Maximum = 100;

    public int Value { get; }

    public OpacityPercent(int value) => Value = Math.Clamp(value, Minimum, Maximum);

    public static implicit operator int(OpacityPercent value) => value.Value;
}

/// <summary>Scale percentage for the floating session overlay constrained to 75–150%.</summary>
public readonly record struct OverlaySizePercent
{
    public const int Minimum = 75;
    public const int Default = 100;
    public const int Maximum = 150;

    public int Value { get; }

    public OverlaySizePercent(int value) => Value = Math.Clamp(value, Minimum, Maximum);

    public static implicit operator int(OverlaySizePercent value) => value.Value;
}

/// <summary>Tile color scheme for the floating Active-session overlay.</summary>
public enum OverlayIconColor
{
    White,
    Black
}

/// <summary>Ctrl+Alt plus one non-modifier key; this value does not register a system hotkey.</summary>
public readonly record struct SessionShortcut
{
    public char Key { get; }

    public SessionShortcut(char key)
    {
        if (!char.IsLetterOrDigit(key))
        {
            throw new ArgumentException("The shortcut key must be one letter or digit.", nameof(key));
        }

        Key = char.ToUpperInvariant(key);
    }

    public override string ToString() => $"Ctrl + Alt + {Key}";
}

/// <summary>The single canonical set of UI preferences shared by all Phase 2 screens.</summary>
public sealed record AppSettings
{
    public string? SelectedModelId { get; init; }
    public ExtendedThinkingLevel? ExtendedThinkingLevel { get; init; }
    public CaptureSource CaptureSource { get; init; } = CaptureSource.Window;
    public bool FocusSharedWindowOnStart { get; init; } = true;
    public bool DefaultMicrophoneOn { get; init; }
    public AppearanceTheme Theme { get; init; } = AppearanceTheme.System;
    public CloseBehavior CloseBehavior { get; init; } = CloseBehavior.HideToTray;
    public SessionShortcut Shortcut { get; init; } = new('G');
    public OpacityPercent SessionIconOpacity { get; init; } = new(OpacityPercent.Maximum);
    public OverlaySizePercent SessionIconSize { get; init; } = new(OverlaySizePercent.Default);
    public OverlayIconColor SessionIconColor { get; init; } = OverlayIconColor.White;

    /// <summary>
    /// Opt-in developer preference allowing unsigned local <c>.dll</c> adapter packs under
    /// <c>%LocalAppData%\DeskMate\providers\</c>. Never bypasses remote registry signature checks.
    /// </summary>
    public bool AllowUnsignedLocalPacks { get; init; } = false;

    /// <summary>
    /// Optional non-secret per-model option overrides keyed by model ID then option key
    /// (for example <c>voiceName</c>). API keys and tokens are strictly forbidden here.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? ModelOptions { get; init; }

    public static AppSettings Defaults { get; } = new();

    public bool Equals(AppSettings? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return StringComparer.Ordinal.Equals(SelectedModelId, other.SelectedModelId) &&
               ExtendedThinkingLevel == other.ExtendedThinkingLevel &&
               CaptureSource == other.CaptureSource &&
               FocusSharedWindowOnStart == other.FocusSharedWindowOnStart &&
               DefaultMicrophoneOn == other.DefaultMicrophoneOn &&
               Theme == other.Theme &&
               CloseBehavior == other.CloseBehavior &&
               Shortcut == other.Shortcut &&
               SessionIconOpacity == other.SessionIconOpacity &&
               SessionIconSize == other.SessionIconSize &&
               SessionIconColor == other.SessionIconColor &&
               AllowUnsignedLocalPacks == other.AllowUnsignedLocalPacks &&
               AreModelOptionsEqual(ModelOptions, other.ModelOptions);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SelectedModelId, StringComparer.Ordinal);
        hash.Add(ExtendedThinkingLevel);
        hash.Add(CaptureSource);
        hash.Add(FocusSharedWindowOnStart);
        hash.Add(DefaultMicrophoneOn);
        hash.Add(Theme);
        hash.Add(CloseBehavior);
        hash.Add(Shortcut);
        hash.Add(SessionIconOpacity);
        hash.Add(SessionIconSize);
        hash.Add(SessionIconColor);
        hash.Add(AllowUnsignedLocalPacks);
        hash.Add(ModelOptions?.Count ?? 0);
        return hash.ToHashCode();
    }

    private static bool AreModelOptionsEqual(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? left,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? right)
    {
        var leftCount = left?.Count ?? 0;
        var rightCount = right?.Count ?? 0;
        if (leftCount != rightCount)
        {
            return false;
        }

        if (leftCount == 0)
        {
            return true;
        }

        foreach (var (modelId, leftOptions) in left!)
        {
            if (!right!.TryGetValue(modelId, out var rightOptions) || leftOptions.Count != rightOptions.Count)
            {
                return false;
            }

            foreach (var (key, value) in leftOptions)
            {
                if (!rightOptions.TryGetValue(key, out var otherValue) ||
                    !StringComparer.Ordinal.Equals(value, otherValue))
                {
                    return false;
                }
            }
        }

        return true;
    }
}
