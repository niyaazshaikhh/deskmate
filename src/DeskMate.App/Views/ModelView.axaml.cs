using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Media;
using DeskMate.Application;
using DeskMate.Domain;
using DeskMate.App.Views.Dialogs;

namespace DeskMate.App.Views;

public partial class ModelView : UserControl
{
    private MockUiStateStore _state = null!;
    private Window _owner = null!;

    public ModelView()
    {
        InitializeComponent();
    }

    public void Initialize(MockUiStateStore state, Window owner)
    {
        _state = state;
        _owner = owner;
        RenderCatalog();
    }

    private void RenderCatalog()
    {
        ModelCards.Children.Clear();
        var settings = _state.Settings;

        foreach (var provider in _state.Providers)
        {
            foreach (var model in provider.Models)
            {
                var isDefault = StringComparer.Ordinal.Equals(settings.SelectedModelId, model.Id);
                var details = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
                var modelName = new TextBlock
                {
                    Text = model.DisplayName,
                    FontSize = 19,
                    FontWeight = Avalonia.Media.FontWeight.SemiBold,
                    Classes = { "model-name" }
                };
                details.Children.Add(modelName);

                var providerName = new TextBlock
                {
                    Text = provider.DisplayName,
                    FontSize = 13,
                    Classes = { "model-provider" }
                };
                details.Children.Add(providerName);

                var description = new TextBlock
                {
                    Text = model.Description,
                    FontSize = 15,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "model-description" }
                };
                details.Children.Add(description);
                if (model.SupportsExtendedThinking)
                {
                    var level = isDefault
                        ? settings.ExtendedThinkingLevel ?? model.DefaultExtendedThinkingLevel
                        : model.DefaultExtendedThinkingLevel;
                    var thinkingInfo = new TextBlock
                    {
                        Text = $"Extended Thinking · Default level: {level}",
                        FontSize = 13,
                        Classes = { "model-thinking-info" }
                    };
                    details.Children.Add(thinkingInfo);
                }

                var action = new Button
                {
                    Content = isDefault ? "Default" : "Set as default",
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = model.Id
                };
                Avalonia.Automation.AutomationProperties.SetName(
                    action,
                    isDefault ? $"{model.DisplayName} is the current default model; activate to review its settings" : $"Set {model.DisplayName} as the default model");
                action.Classes.Add("phase-secondary");
                action.Classes.Add("model-action");
                if (isDefault)
                {
                    action.Classes.Add("is-default");
                }
                action.Click += OnSelectModelClick;

                var cardContent = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    ColumnSpacing = 18,
                    Children = { details, action }
                };
                Grid.SetColumn(action, 1);

                var card = new Border
                {
                    Classes = { "content-card" },
                    Child = cardContent
                };
                ModelCards.Children.Add(card);
            }
        }
    }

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

        if (model.SupportsExtendedThinking)
        {
            var currentLevel = StringComparer.Ordinal.Equals(_state.Settings.SelectedModelId, model.Id)
                ? _state.Settings.ExtendedThinkingLevel ?? model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low
                : model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low;
            var dialog = new ThinkingLevelDialog(currentLevel);
            var chosenLevel = await dialog.ShowDialog<ExtendedThinkingLevel?>(_owner);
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
    }

    private void FocusModelAction(string modelId)
    {
        foreach (var card in ModelCards.Children.OfType<Border>())
        {
            if (card.Child is Grid grid && grid.Children.OfType<Button>().FirstOrDefault(button => StringComparer.Ordinal.Equals(button.Tag as string, modelId)) is { } action)
            {
                action.Focus();
                return;
            }
        }
    }
}
