using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DeskMate.App;
using DeskMate.Domain;
using MediaFontWeight = Avalonia.Media.FontWeight;

namespace DeskMate.App.Views.Installer;

public enum InstallerWizardResult
{
    Declined,
    Finished
}

/// <summary>A six-step, local-only installer preview. It never performs installation side effects.</summary>
public partial class InstallerWindow : Window
{
    private static readonly string[] StepNames = ["Welcome", "T&C", "Location", "API key", "Permissions", "Finish"];
    private readonly IReadOnlyList<ProviderCatalogEntry> _providers;
    private readonly List<Border> _stepIndicators = [];
    private int _stepIndex;
    private ComboBox? _providerSelector;
    private TextBox? _apiKeyInput;
    private Button? _browseButton;
    private readonly List<Button> _permissionRequestButtons = [];
    private ScrollViewer _termsDocumentScroll = null!;
    private TextBlock _browseFeedback = null!;
    private bool _termsAcceptedMock;
    private bool _ageConfirmedMock;
    private string? _apiOutcome;
    private string _apiKeyDraft = string.Empty;

    public InstallerWindow() : this(MockModelCatalog.Providers)
    {
    }

    public InstallerWindow(IReadOnlyList<ProviderCatalogEntry> providers)
    {
        _providers = providers;
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        Closed += OnWindowClosed;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        BuildStepIndicator();
        ShowStep(0);
    }

    public bool MockTermsAccepted => _termsAcceptedMock;
    public bool MockAgeConfirmed => _ageConfirmedMock;

    private void BuildStepIndicator()
    {
        for (var i = 0; i < StepNames.Length; i++)
        {
            var stepNumber = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Classes = { "installer-step-number" },
                Child = new TextBlock
                {
                    Text = (i + 1).ToString(CultureInfo.InvariantCulture),
                    FontSize = 11,
                    FontWeight = MediaFontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    Classes = { "installer-step-number-text" }
                }
            };
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    stepNumber,
                    new TextBlock
                    {
                        Text = StepNames[i],
                        FontSize = 11,
                        FontWeight = MediaFontWeight.Medium,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Classes = { "step-label-text" }
                    }
                }
            };
            var stepState = i == 0 ? "current" : "upcoming";
            if (content.Children.OfType<TextBlock>().LastOrDefault() is { } stepLabel)
            {
                Avalonia.Automation.AutomationProperties.SetName(stepLabel, $"Step {i + 1} of {StepNames.Length}: {StepNames[i]}, {stepState}");
            }
            var pill = new Border
            {
                Classes = { "installer-step" },
                Child = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(pill, i);
            StepIndicator.Children.Add(pill);
            _stepIndicators.Add(pill);
        }
    }

    private void ShowStep(int index)
    {
        DetachStepHandlers();
        _stepIndex = Math.Clamp(index, 0, StepNames.Length - 1);
        for (var i = 0; i < _stepIndicators.Count; i++)
        {
            _stepIndicators[i].Classes.Remove("current");
            _stepIndicators[i].Classes.Remove("done");
            _stepIndicators[i].Classes.Add(i == _stepIndex ? "current" : i < _stepIndex ? "done" : "future");
            var stepStatus = i == _stepIndex ? "current" : i < _stepIndex ? "completed" : "upcoming";
            if (_stepIndicators[i].Child is StackPanel stepContent && stepContent.Children.OfType<TextBlock>().LastOrDefault() is { } stepLabel)
            {
                Avalonia.Automation.AutomationProperties.SetName(stepLabel, $"Step {i + 1} of {StepNames.Length}: {StepNames[i]}, {stepStatus}");
            }
        }

        BackButton.IsVisible = _stepIndex >= 2;
        DeclineButton.IsVisible = _stepIndex == 1;
        PrimaryButton.Content = _stepIndex switch
        {
            1 => "I Accept",
            3 => "Skip & Continue",
            5 => "Finish",
            _ => "Continue"
        };
        Avalonia.Automation.AutomationProperties.SetName(PrimaryButton, _stepIndex switch
        {
            1 => "I Accept these draft Terms and confirm I am at least 18 (mock only)",
            3 => "Skip API key setup or simulate validation, then continue (mock only)",
            5 => "Finish setup preview and return to Home",
            _ => $"Continue to {StepNames[_stepIndex + 1]}"
        });
        Avalonia.Automation.AutomationProperties.SetName(BackButton, $"Back from {StepNames[_stepIndex]}");
        Avalonia.Automation.AutomationProperties.SetName(DeclineButton, "Decline the draft Terms and exit setup");
        StepContent.Content = _stepIndex switch
        {
            0 => BuildWelcomeStep(),
            1 => BuildTermsStep(),
            2 => BuildLocationStep(),
            3 => BuildApiKeyStep(),
            4 => BuildPermissionsStep(),
            _ => BuildFinishStep()
        };
        FocusCurrentStepControl();
    }

    private Control BuildWelcomeStep()
    {
        var content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 18,
            Children =
            {
                new TextBlock
                {
                    Text = "Set up your workspace",
                    FontSize = 29,
                    FontWeight = MediaFontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                },
                new TextBlock
                {
                    Text = "We’ll help you get DeskMate ready for your first session.",
                    FontSize = 15,
                    Foreground = Brush("SecondaryTextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                },
                BuildInfoCard("You stay in control", "Screen and microphone sharing stay off until you start a session and grant access.")
            }
        };
        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = content
        };
    }

    private Control BuildTermsStep()
    {
        var termsText = LoadDraftTerms();
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = "Terms & Conditions",
            FontSize = 21,
            FontWeight = MediaFontWeight.SemiBold
        });
        content.Children.Add(new TextBlock
        {
            Text = "Read the terms. “I Accept” confirms you are at least 18 and agree.",
            FontSize = 13,
            Foreground = Brush("SecondaryTextBrush"),
            TextWrapping = TextWrapping.Wrap
        });

        var document = new StackPanel { Spacing = 8, Margin = new Thickness(14, 12) };
        foreach (var block in ParseTermsMarkdown(termsText))
        {
            document.Children.Add(block);
        }

        _termsDocumentScroll = new ScrollViewer
        {
            Focusable = true,
            IsTabStop = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = document
        };
        Avalonia.Automation.AutomationProperties.SetName(_termsDocumentScroll, "Full draft Terms and Conditions document");
        KeyboardNavigation.SetTabNavigation(_termsDocumentScroll, KeyboardNavigationMode.Continue);
        _termsDocumentScroll.KeyDown += OnTermsDocumentKeyDown;

        var termsFrame = new Border { Classes = { "terms-document-frame" }, Child = _termsDocumentScroll };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        var footerNote = BuildInfoNote("Draft Terms only · no files, credentials, or OS permissions are handled by this preview.");
        Grid.SetRow(termsFrame, 1);
        Grid.SetRow(footerNote, 2);
        layout.Children.Add(content);
        layout.Children.Add(termsFrame);
        layout.Children.Add(footerNote);
        return layout;
    }

    private Control BuildLocationStep()
    {
        var installPath = new TextBox
        {
            Text = @"%LocalAppData%\Programs\DeskMate",
            Classes = { "form-input" },
            IsReadOnly = true,
            MinHeight = 42
        };
        Avalonia.Automation.AutomationProperties.SetName(installPath, "Mock per-user install folder");

        var browse = new Button
        {
            Content = "Browse",
            Classes = { "phase-secondary" },
            MinWidth = 92,
            MinHeight = 40
        };
        Avalonia.Automation.AutomationProperties.SetName(browse, "Browse for a mock installation folder");
        _browseButton = browse;
        browse.Click += OnBrowseClick;
        var pathRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 10,
            Children = { installPath, browse }
        };
        Grid.SetColumn(browse, 1);
        _browseFeedback = new TextBlock { Text = "Browse is a mock; no folder was selected.", FontSize = 12, Foreground = Brush("AccessibleTertiaryTextBrush"), IsVisible = false };

        var content = new StackPanel
        {
            Spacing = 18,
            MaxWidth = 680,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new StackPanel
                {
                    Spacing = 5,
                    Children =
                    {
                        new TextBlock { Text = "Choose an install location", FontSize = 21, FontWeight = MediaFontWeight.SemiBold },
                        new TextBlock { Text = "Install DeskMate for this Windows account.", FontSize = 13, Foreground = Brush("SecondaryTextBrush") }
                    }
                },
                new StackPanel
                {
                    Spacing = 7,
                    Children =
                    {
                        new TextBlock { Text = "Install folder", FontSize = 13, FontWeight = MediaFontWeight.Medium },
                        pathRow,
                        new TextBlock { Text = "Per-user installation · no administrator access is required.", FontSize = 12, Foreground = Brush("SecondaryTextBrush") },
                        _browseFeedback
                    }
                }
            }
        };
        return content;
    }

    private Control BuildApiKeyStep()
    {
        _providerSelector = new ComboBox { Classes = { "form-select" }, MinHeight = 40 };
        Avalonia.Automation.AutomationProperties.SetName(_providerSelector, "Provider");
        foreach (var provider in _providers)
        {
            _providerSelector.Items.Add(new ComboBoxItem { Content = provider.DisplayName, Tag = provider.Id });
        }

        if (_providerSelector.Items.Count > 0)
        {
            _providerSelector.SelectedIndex = 0;
        }

        _apiKeyInput = new TextBox
        {
            Text = _apiKeyDraft,
            Classes = { "form-input" },
            PasswordChar = '●',
            MinHeight = 42,
            PlaceholderText = "Enter API key"
        };
        Avalonia.Automation.AutomationProperties.SetName(_apiKeyInput, "Optional API key (masked)");
        _apiKeyInput.TextChanged += (_, _) => _apiKeyDraft = _apiKeyInput.Text ?? string.Empty;
        var content = new StackPanel
        {
            Spacing = 12,
            MaxWidth = 680,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        content.Children.Add(new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = "Connect an AI provider", FontSize = 21, FontWeight = MediaFontWeight.SemiBold },
                new TextBlock { Text = "Optional. Leave blank to skip; a non-empty key follows a mock-only validation path.", FontSize = 13, Foreground = Brush("SecondaryTextBrush"), TextWrapping = TextWrapping.Wrap }
            }
        });
        content.Children.Add(FormField("Provider", _providerSelector));
        content.Children.Add(new TextBlock
        {
            Text = "Fictional provider examples for this mock. No provider is connected.",
            FontSize = 11,
            Foreground = Brush("AccessibleTertiaryTextBrush"),
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(FormField("API key", _apiKeyInput));
        content.Children.Add(new TextBlock
        {
            Text = "The key stays masked. This mock does not send, validate, or store it.",
            FontSize = 11,
            Foreground = Brush("AccessibleTertiaryTextBrush"),
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(BuildInfoCard("Secure credential storage", "The intended storage location is your operating system’s secure credential store. Keys are not written to app settings or logs. This preview does not save keys."));
        content.Children.Add(new TextBlock
        {
            Text = "The selected provider would receive the key for validation; any possible charge would be shown first. This mock sends nothing.",
            FontSize = 12,
            Foreground = Brush("SecondaryTextBrush"),
            TextWrapping = TextWrapping.Wrap
        });
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
    }

    private Control BuildPermissionsStep()
    {
        _permissionRequestButtons.Clear();
        var content = new StackPanel { Spacing = 16, MaxWidth = 690, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = "Review permissions", FontSize = 21, FontWeight = MediaFontWeight.SemiBold },
                new TextBlock { Text = "DeskMate asks before using screen capture or microphone access.", FontSize = 13, Foreground = Brush("SecondaryTextBrush"), TextWrapping = TextWrapping.Wrap }
            }
        });
        content.Children.Add(BuildPermissionCard("Screen capture", "Needed when you choose to share a window or screen source."));
        content.Children.Add(BuildPermissionCard("Microphone", "Used for voice input in live assistance."));
        content.Children.Add(BuildInfoNote("Only approve a request when you’re ready to use that feature. No OS permission prompt is opened in this preview."));
        if (_apiOutcome is not null)
        {
            content.Children.Add(BuildInfoNote(_apiOutcome));
        }
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
    }

    private Control BuildFinishStep()
    {
        var content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 16,
            Children =
            {
                new TextBlock
                {
                    Text = "Setup complete",
                    FontSize = 27,
                    FontWeight = MediaFontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                },
                new TextBlock
                {
                    Text = "Click Finish to complete setup and open DeskMate for the first time.",
                    FontSize = 14,
                    Foreground = Brush("SecondaryTextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 500
                },
                BuildInfoCard("Before your first session", "DeskMate opens with screen and microphone sharing off. Start a session and grant access before sharing begins.")
            }
        };
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
    }

    private Control BuildPermissionCard(string title, string description)
    {
        var status = new TextBlock { Text = "Not requested", FontSize = 12, Foreground = Brush("AccessibleTertiaryTextBrush"), VerticalAlignment = VerticalAlignment.Center };
        var feedback = new TextBlock { Text = "Mock only · no OS prompt opened", FontSize = 11, Foreground = Brush("AccessibleTertiaryTextBrush"), IsVisible = false, TextWrapping = TextWrapping.Wrap };
        var request = new Button { Content = "Request", Classes = { "phase-secondary", "permission-request" } };
        Avalonia.Automation.AutomationProperties.SetName(request, $"Request {title} permission (mock only)");
        request.Click += (_, _) => feedback.IsVisible = true;
        _permissionRequestButtons.Add(request);

        var right = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Children = { status, request } };
        var body = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title, FontSize = 15, FontWeight = MediaFontWeight.SemiBold }, new TextBlock { Text = description, FontSize = 12, Foreground = Brush("SecondaryTextBrush"), TextWrapping = TextWrapping.Wrap }, feedback } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 14, Children = { body, right } };
        Grid.SetColumn(right, 1);
        return new Border { Classes = { "content-card", "permission-card" }, Child = grid };
    }

    private static Control BuildInfoCard(string title, string message)
    {
        var stack = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = title, FontSize = 14, FontWeight = MediaFontWeight.SemiBold },
                new TextBlock { Text = message, FontSize = 13, Foreground = Brush("SecondaryTextBrush"), TextWrapping = TextWrapping.Wrap }
            }
        };
        return new Border { Classes = { "content-card", "installer-info-card" }, Child = stack };
    }

    private static Control BuildInfoNote(string text) => new Border
    {
        Classes = { "installer-info-note" },
        Child = new TextBlock { Text = text, FontSize = 12, Foreground = Brush("SecondaryTextBrush"), TextWrapping = TextWrapping.Wrap }
    };

    private static Control FormField(string label, Control field)
    {
        var content = new StackPanel { Spacing = 6, Children = { new TextBlock { Text = label, FontSize = 13, FontWeight = MediaFontWeight.Medium }, field } };
        return content;
    }

    private static IBrush Brush(string key) =>
        Avalonia.Application.Current?.TryFindResource(key, out var resource) == true && resource is IBrush brush
            ? brush
            : Brushes.Black;

    private static string LoadDraftTerms()
    {
        var bundledTerms = Path.Combine(AppContext.BaseDirectory, "TERMS.md");
        if (File.Exists(bundledTerms))
        {
            return File.ReadAllText(bundledTerms);
        }

#if DEBUG
        var current = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "TERMS.md");
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            current = current.Parent;
        }

        current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "TERMS.md");
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            current = current.Parent;
        }
#endif

        return "Draft TERMS.md could not be found. Keep this setup preview in the repository source tree so the current full Terms draft can be reviewed.";
    }

    private static IReadOnlyList<TextBlock> ParseTermsMarkdown(string markdown)
    {
        var cleaned = Regex.Replace(markdown, @"(?s)<!--.*?-->", string.Empty);
        var lines = cleaned.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var blocks = new List<TextBlock>();
        var paragraph = new StringBuilder();

        void FlushParagraph()
        {
            if (paragraph.Length == 0)
            {
                return;
            }

            blocks.Add(new TextBlock
            {
                Text = FormatInlineMarkdown(paragraph.ToString()),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19
            });
            paragraph.Clear();
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                FlushParagraph();
                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal))
            {
                FlushParagraph();
                var level = line.StartsWith("### ", StringComparison.Ordinal) ? 3 : line.StartsWith("## ", StringComparison.Ordinal) ? 2 : 1;
                var heading = line[(level + 1)..];
                blocks.Add(new TextBlock
                {
                    Text = FormatInlineMarkdown(heading),
                    FontSize = level == 1 ? 18 : level == 2 ? 15 : 14,
                    FontWeight = MediaFontWeight.SemiBold,
                    Margin = new Thickness(0, level == 1 ? 7 : 4, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                FlushParagraph();
                blocks.Add(new TextBlock
                {
                    Text = "•  " + FormatInlineMarkdown(line[2..]),
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 19,
                    Margin = new Thickness(8, 0, 0, 0)
                });
                continue;
            }

            if (line.StartsWith("> ", StringComparison.Ordinal))
            {
                FlushParagraph();
                blocks.Add(new TextBlock
                {
                    Text = FormatInlineMarkdown(line[2..]),
                    FontSize = 12,
                    FontStyle = Avalonia.Media.FontStyle.Italic,
                    Foreground = Brush("SecondaryTextBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
                continue;
            }

            if (line == "---")
            {
                FlushParagraph();
                blocks.Add(new TextBlock { Text = "────────────────────────────────────────", Foreground = Brush("BorderBrush"), FontSize = 10 });
                continue;
            }

            if (paragraph.Length > 0)
            {
                paragraph.Append(' ');
            }

            paragraph.Append(line);
        }

        FlushParagraph();
        return blocks;
    }

    private static string FormatInlineMarkdown(string text)
    {
        var withLinks = Regex.Replace(text, @"\[([^\]]+)\]\(([^)]+)\)", "$1 ($2)");
        return withLinks.Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Replace("*", string.Empty, StringComparison.Ordinal);
    }

    private void OnTermsDocumentKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.PageDown:
                _termsDocumentScroll.PageDown();
                e.Handled = true;
                break;
            case Key.PageUp:
                _termsDocumentScroll.PageUp();
                e.Handled = true;
                break;
            case Key.Home when e.KeyModifiers == KeyModifiers.Control:
                _termsDocumentScroll.ScrollToHome();
                e.Handled = true;
                break;
            case Key.End when e.KeyModifiers == KeyModifiers.Control:
                _termsDocumentScroll.ScrollToEnd();
                e.Handled = true;
                break;
        }
    }

    private void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        _browseFeedback.IsVisible = true;
    }

    private void OnPrimaryClick(object? sender, RoutedEventArgs e)
    {
        switch (_stepIndex)
        {
            case 0:
                ShowStep(1);
                break;
            case 1:
                _termsAcceptedMock = true;
                _ageConfirmedMock = true;
                ShowStep(2);
                break;
            case 2:
                ShowStep(3);
                break;
            case 3:
                // The key draft is retained only in this mock window so Back/Escape does not lose input.
                var hasKeyInput = !string.IsNullOrWhiteSpace(_apiKeyDraft);
                _apiOutcome = hasKeyInput
                    ? "Mock validation was simulated. No provider was contacted and no key was saved."
                    : "API key setup was skipped. No key was saved.";
                ShowStep(4);
                break;
            case 4:
                ShowStep(5);
                break;
            case 5:
                ClearSensitiveMockDraft();
                Close(InstallerWizardResult.Finished);
                break;
        }
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) => ShowStep(_stepIndex - 1);

    private void OnDeclineClick(object? sender, RoutedEventArgs e)
    {
        _termsAcceptedMock = false;
        _ageConfirmedMock = false;
        ClearSensitiveMockDraft();
        Close(InstallerWizardResult.Declined);
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        _termsAcceptedMock = false;
        _ageConfirmedMock = false;
        ClearSensitiveMockDraft();
        Close(InstallerWizardResult.Declined);
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        FocusCurrentStepControl();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        DetachStepHandlers();
        StepContent.Content = null;
        Closed -= OnWindowClosed;
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(false);
        }
    }

    private void DetachStepHandlers()
    {
        if (_termsDocumentScroll is not null)
        {
            _termsDocumentScroll.KeyDown -= OnTermsDocumentKeyDown;
            _termsDocumentScroll = null!;
        }

        if (_browseButton is not null)
        {
            _browseButton.Click -= OnBrowseClick;
            _browseButton = null;
        }

        _providerSelector = null;
        _apiKeyInput = null;
        _permissionRequestButtons.Clear();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        e.Handled = true;
        if (_stepIndex == 0)
        {
            ClearSensitiveMockDraft();
            Close(InstallerWizardResult.Declined);
        }
        else if (_stepIndex == 1)
        {
            _termsAcceptedMock = false;
            _ageConfirmedMock = false;
            ClearSensitiveMockDraft();
            Close(InstallerWizardResult.Declined);
        }
        else
        {
            ShowStep(_stepIndex - 1);
        }
    }

    private void FocusCurrentStepControl()
    {
        switch (_stepIndex)
        {
            case 1 when _termsDocumentScroll is not null:
                _termsDocumentScroll.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
                break;
            case 2 when _browseButton is not null:
                _browseButton.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
                break;
            case 3 when _providerSelector is not null:
                _providerSelector.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
                break;
            case 4 when _permissionRequestButtons.Count > 0:
                _permissionRequestButtons[0].Focus(NavigationMethod.Unspecified, KeyModifiers.None);
                break;
            default:
                PrimaryButton.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
                break;
        }
    }

    private void ClearSensitiveMockDraft()
    {
        _apiKeyDraft = string.Empty;
        _apiKeyInput?.Clear();
    }
}
