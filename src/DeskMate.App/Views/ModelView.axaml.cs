using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DeskMate.Application;
using DeskMate.App.Views.Dialogs;
using DeskMate.Domain;

namespace DeskMate.App.Views;

public partial class ModelView : UserControl
{
    private MockUiStateStore _state = null!;
    private Window _owner = null!;

    public ModelView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) =>
        {
            if (_state is not null && ModelCards.Children.Count == 0)
            {
                RenderCatalog();
            }
        };
        DetachedFromVisualTree += (_, _) => ClearRenderedCards();
    }

    public void Initialize(MockUiStateStore state, Window owner)
    {
        _state = state;
        _owner = owner;
        RenderCatalog();
    }

    private void ClearRenderedCards()
    {
        foreach (var card in ModelCards.Children.OfType<Border>())
        {
            if (card.Child is Grid outerGrid)
            {
                foreach (var button in outerGrid.Children.OfType<Grid>().SelectMany(inner => inner.Children.OfType<Button>()))
                {
                    button.Click -= OnSelectModelClick;
                }
            }
        }

        ModelCards.Children.Clear();
    }

    private void RenderCatalog()
    {
        ClearRenderedCards();
        var settings = _state.Settings;

        foreach (var provider in _state.Providers)
        {
            foreach (var model in provider.Models)
            {
                var isDefault = StringComparer.Ordinal.Equals(settings.SelectedModelId, model.Id);

                var leftColumn = new StackPanel
                {
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center
                };
                leftColumn.Children.Add(new TextBlock
                {
                    Text = model.DisplayName,
                    FontSize = 17,
                    FontWeight = FontWeight.Bold,
                    Classes = { "model-name" }
                });
                leftColumn.Children.Add(new TextBlock
                {
                    Text = model.Description,
                    FontSize = 13.5,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "model-description" }
                });

                var chips = new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    ItemSpacing = 8,
                    LineSpacing = 6,
                    Margin = new Thickness(0, 8, 0, 0)
                };
                if (model.Capabilities is { Count: > 0 } declaredCapabilities)
                {
                    foreach (var capability in declaredCapabilities)
                    {
                        chips.Children.Add(CreateBadge(capability));
                    }
                }
                if (model.SupportsExtendedThinking)
                {
                    var level = isDefault
                        ? settings.ExtendedThinkingLevel ?? model.DefaultExtendedThinkingLevel
                        : model.DefaultExtendedThinkingLevel;
                    chips.Children.Add(CreateBadge($"Default level: {level}"));
                }
                leftColumn.Children.Add(chips);

                var rightTopRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                rightTopRow.Children.Add(new TextBlock
                {
                    Text = provider.DisplayName,
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Classes = { "model-provider" }
                });
                if (model.IsRecommended)
                {
                    rightTopRow.Children.Add(new Border
                    {
                        Classes = { "model-recommended-badge" },
                        Child = new TextBlock
                        {
                            Text = "Recommended",
                            Classes = { "model-recommended-text" }
                        }
                    });
                }

                var action = new Button
                {
                    Content = isDefault ? "Default" : "Set as default",
                    Tag = model.Id
                };
                AutomationProperties.SetName(
                    action,
                    isDefault
                        ? $"{model.DisplayName} is the current default model; activate to review its settings"
                        : $"Set {model.DisplayName} as the default model");
                if (isDefault)
                {
                    action.Classes.Add("phase-primary");
                    action.Classes.Add("model-action");
                    action.Classes.Add("is-default");
                }
                else
                {
                    action.Classes.Add("model-action-outline");
                }
                action.Click += OnSelectModelClick;

                var rightColumn = new Grid
                {
                    RowDefinitions = new RowDefinitions("Auto,Auto"),
                    RowSpacing = 14,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { rightTopRow, action }
                };
                Grid.SetRow(action, 1);
                Grid.SetColumn(rightColumn, 1);

                var cardContent = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    ColumnSpacing = 18,
                    Children = { leftColumn, rightColumn }
                };

                var card = new Border
                {
                    Classes = { "model-card" },
                    Child = cardContent
                };
                if (isDefault)
                {
                    card.Classes.Add("selected");
                }
                ModelCards.Children.Add(card);
            }
        }
    }

    private static Border CreateBadge(string text) => new()
    {
        Classes = { "model-badge" },
        Child = new TextBlock
        {
            Text = text,
            Classes = { "model-badge-text" }
        }
    };

    private async void OnSelectModelClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button action || action.Tag is not string modelId)
        {
            return;
        }

        var model = MockModelCatalog.FindModel(modelId);
        if (model is null)
        {
            return;
        }

        var mainWindow = _owner as MainWindow;
        var previousModelId = _state.Settings.SelectedModelId;
        var previousLevel = _state.Settings.ExtendedThinkingLevel;

        if (model.SupportsExtendedThinking)
        {
            var currentLevel = StringComparer.Ordinal.Equals(_state.Settings.SelectedModelId, model.Id)
                ? _state.Settings.ExtendedThinkingLevel ?? model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low
                : model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low;
            var chosenLevel = mainWindow is not null
                ? await mainWindow.ShowModalDialogAsync<ExtendedThinkingLevel?>(
                    _ => new ThinkingLevelDialog(currentLevel),
                    suppressedResult: null,
                    returnFocusTo: action)
                : await new ThinkingLevelDialog(currentLevel).ShowDialog<ExtendedThinkingLevel?>(_owner);
            if (chosenLevel is null)
            {
                action.Focus();
                return;
            }

            _state.SelectModelFromModelPage(model.Id, chosenLevel.Value);
        }
        else
        {
            _state.SelectModelFromModelPage(model.Id);
        }

        RenderCatalog();
        FocusModelAction(model.Id);
        if (!StringComparer.Ordinal.Equals(previousModelId, _state.Settings.SelectedModelId) ||
            previousLevel != _state.Settings.ExtendedThinkingLevel)
        {
            mainWindow?.ShowToast("Default model updated");
        }
    }

    private void FocusModelAction(string modelId)
    {
        foreach (var card in ModelCards.Children.OfType<Border>())
        {
            if (card.Child is Grid outerGrid)
            {
                var action = outerGrid.Children
                    .OfType<Grid>()
                    .SelectMany(inner => inner.Children.OfType<Button>())
                    .FirstOrDefault(button => StringComparer.Ordinal.Equals(button.Tag as string, modelId));
                if (action is not null)
                {
                    action.Focus();
                    return;
                }
            }
        }
    }
}
