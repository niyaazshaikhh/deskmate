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
    public AppearanceTheme Theme { get; init; } = AppearanceTheme.System;
    public CloseBehavior CloseBehavior { get; init; } = CloseBehavior.HideToTray;
    public SessionShortcut Shortcut { get; init; } = new('G');
    public OpacityPercent SessionIconOpacity { get; init; } = new(100);

    public static AppSettings Defaults { get; } = new();
}
