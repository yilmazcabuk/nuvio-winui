using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using global::Windows.UI;

namespace Nuvio.Desktop.Player;

public sealed partial class SubtitleAppearance : UserControl
{
    internal SubtitleAppearance(TextBlock layer, double scale, bool shade, bool top, Action<double, bool, bool> apply)
    {
        InitializeComponent();
        var labels = UiStrings.Current;
        FlowDirection = labels.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var background = new SolidColorBrush(ColorHelper.FromArgb(173, 0, 0, 0));
        FontFamily[] fonts = [(FontFamily)Microsoft.UI.Xaml.Application.Current.Resources["StrongFace"],
            new("Segoe UI"), new("Arial"), new("Georgia"), new("Consolas")];
        foreach (var font in fonts)
            Typefaces.Items.Add(new ComboBoxItem { FontFamily = font, Content = font.Source.Split('#')[^1] });
        Typefaces.SelectedIndex = Array.FindIndex(fonts, font => font.Source == layer.FontFamily.Source);
        SizeSlider.Value = scale;
        Shade.IsOn = shade;
        PlaceAtTop.IsOn = top;
        AddSwatches(layer, Changed);
        Preview();

        Typefaces.SelectionChanged += (_, _) =>
        {
            if (Typefaces.SelectedIndex < 0) return;
            layer.FontFamily = fonts[Typefaces.SelectedIndex];
            Changed();
        };
        SizeSlider.ValueChanged += (_, _) => Changed();
        Shade.Toggled += (_, _) => Changed();
        PlaceAtTop.Toggled += (_, _) => Changed();

        void Changed()
        {
            Preview();
            apply(SizeSlider.Value, Shade.IsOn, PlaceAtTop.IsOn);
        }

        void Preview()
        {
            Sample.FontFamily = layer.FontFamily;
            Sample.Foreground = layer.Foreground;
            Sample.FontSize = 18 * SizeSlider.Value;
            PreviewLine.Background = Shade.IsOn ? background : null;
            PreviewLine.VerticalAlignment = PlaceAtTop.IsOn ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            var percent = $"{SizeSlider.Value:P0}";
            SizeLabel.Text = labels.Format(LabelKey.WindowsBothLayers, labels.IsRightToLeft ? $"\u200e{percent}\u200e" : percent);
        }
    }

    private void AddSwatches(TextBlock layer, Action changed)
    {
        var resources = Microsoft.UI.Xaml.Application.Current.Resources;
        var swatches = new List<(ChoiceButton Button, FontIcon Check, SolidColorBrush Brush, string Name)>();
        Add("White", LabelKey.ThemeWhite, Colors.White);
        Add("Gold", LabelKey.ThemeGold, ColorHelper.FromArgb(255, 255, 207, 100));
        Add("Cyan", LabelKey.WindowsCyan, Colors.Cyan);
        Add("Yellow", LabelKey.WindowsYellow, Colors.Yellow);
        Add("Green", LabelKey.WindowsGreen, Colors.Lime);
        MarkSelection();

        void Add(string id, LabelKey key, Color color)
        {
            var name = UiStrings.Current[key];
            var brush = new SolidColorBrush(color);
            var check = new FontIcon { Glyph = "\uE73E", FontSize = 14, Foreground = new SolidColorBrush(Colors.Black) };
            var button = new ChoiceButton
            {
                Style = (Style)resources["DialogAction"], Padding = new(0), CornerRadius = new(8),
                Content = new Border { Width = 26, Height = 26, CornerRadius = new(13), Background = brush, Child = check }
            };
            AutomationProperties.SetAutomationId(button, "SubtitleColor" + id);
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) =>
            {
                layer.Foreground = brush;
                MarkSelection();
                changed();
            };
            Grid.SetColumn(button, swatches.Count);
            swatches.Add((button, check, brush, name));
            Swatches.Children.Add(button);
        }

        void MarkSelection()
        {
            foreach (var (button, check, brush, name) in swatches)
            {
                bool selected = layer.Foreground is SolidColorBrush current && current.Color == brush.Color;
                button.SetSelection(selected, name);
                button.BorderBrush = (Brush)resources[selected ? "Selection" : "FineBorder"];
                button.Background = (Brush)resources[selected ? "SelectionTint" : "FieldSurface"];
                check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                if (selected) ColorName.Text = name;
            }
        }
    }
}
