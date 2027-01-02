using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Domain.Settings;
using Windows.UI;

namespace Nuvio.Desktop.Settings;

internal sealed class AppearancePanel : StackPanel
{
    private readonly ComboBox accent = Choice("Accent colour", "Theme", "Windows", "Custom");
    private readonly ComboBox background = Choice("Background", "Solid", "Gradient", "Acrylic", "Mica");
    private readonly ComboBox corners = Choice("Corners", "Default", "Sharp", "Slightly rounded", "Rounded", "Pill");
    private readonly CheckBox dynamicAccent = new() { Content = "Match navigation and Play to artwork" };
    private readonly Slider scale = Range("Interface scale", 80, 150, 5);
    private readonly Slider navigation = Range("Navigation opacity", 20, 100);
    private readonly Slider menus = Range("Menu opacity", 50, 100);
    private readonly Slider player = Range("Player control opacity", 20, 100);
    private readonly ColorField custom = new("Custom accent", optional: false);
    private readonly ColorField surface = new("Cards and panels");
    private readonly ColorField canvas = new("Page background");
    private readonly ColorField border = new("Borders");
    private bool updating;
    internal event Action? Changed;

    internal AppearancePanel()
    {
        Spacing = 10;
        var layout = new StackPanel { Style = DesignMetrics.Style("DialogCard") };
        layout.Children.Add(accent);
        layout.Children.Add(custom);
        layout.Children.Add(dynamicAccent);
        layout.Children.Add(background);
        layout.Children.Add(new TextBlock
        {
            Text = "AMOLED Black takes priority. Windows can fall back to a solid background.",
            Style = DesignMetrics.Style("CaptionText"), TextWrapping = TextWrapping.Wrap
        });
        layout.Children.Add(corners);
        layout.Children.Add(scale);
        Children.Add(layout);
        var colors = new StackPanel { Spacing = 14 };
        colors.Children.Add(new TextBlock
        {
            Text = "Bright backgrounds and panels are shaded to keep light text readable.",
            Style = DesignMetrics.Style("CaptionText"), TextWrapping = TextWrapping.Wrap
        });
        foreach (var field in new[] { canvas, surface, border }) colors.Children.Add(field);
        foreach (var slider in new[] { navigation, menus, player }) colors.Children.Add(slider);
        Children.Add(new Expander
        {
            Header = "Theme editor and transparency", Content = colors,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        });

        foreach (var choice in new[] { accent, background, corners }) choice.SelectionChanged += (_, _) => Refresh();
        foreach (var slider in new[] { scale, navigation, menus, player }) slider.ValueChanged += (_, _) => Refresh();
        foreach (var field in new[] { custom, canvas, surface, border }) field.Changed += Refresh;
        dynamicAccent.Click += (_, _) => Refresh();
    }

    private AppearanceCustomization ReadControls() => new()
    {
        Accent = (AccentSource)accent.SelectedIndex, CustomAccent = custom.Value!.Value,
        Background = (BackgroundStyle)background.SelectedIndex, Corners = (CornerStyle)corners.SelectedIndex,
        Scale = (int)scale.Value, DynamicAccent = dynamicAccent.IsChecked == true,
        NavigationOpacity = (int)navigation.Value, MenuOpacity = (int)menus.Value, PlayerOpacity = (int)player.Value,
        SurfaceColor = surface.Value, BaseColor = canvas.Value, BorderColor = border.Value
    };

    internal AppearanceCustomization Value
    {
        get => ReadControls();
        set
        {
            updating = true;
            custom.Value = value.CustomAccent;
            surface.Value = value.SurfaceColor;
            canvas.Value = value.BaseColor;
            border.Value = value.BorderColor;
            accent.SelectedIndex = (int)value.Accent;
            background.SelectedIndex = (int)value.Background;
            corners.SelectedIndex = (int)value.Corners;
            scale.Value = value.Scale;
            navigation.Value = value.NavigationOpacity;
            menus.Value = value.MenuOpacity;
            player.Value = value.PlayerOpacity;
            dynamicAccent.IsChecked = value.DynamicAccent;
            Refresh();
            updating = false;
        }
    }

    private void Refresh()
    {
        custom.Visibility = accent.SelectedIndex == (int)AccentSource.Custom ? Visibility.Visible : Visibility.Collapsed;
        if (!updating) Changed?.Invoke();
    }

    private static ComboBox Choice(string label, params string[] choices) => new()
    {
        Header = label, ItemsSource = choices, Style = DesignMetrics.Style("DialogChoice"),
        MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private static Slider Range(string label, int minimum, int maximum, int step = 1)
    {
        var slider = new Slider { Minimum = minimum, Maximum = maximum, StepFrequency = step, Header = label };
        slider.ValueChanged += (_, _) => slider.Header = $"{label}   {slider.Value:0}%";
        AutomationProperties.SetName(slider, label);
        return slider;
    }

    private sealed class ColorField : StackPanel
    {
        private readonly Button sample = new() { Style = DesignMetrics.Style("DialogAction"), HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly Border swatch = new() { Width = 20, Height = 20, CornerRadius = new(6),
            BorderThickness = new(1), BorderBrush = (Brush)App.Current.Resources["FineBorder"] };
        private readonly TextBlock hex = new() { VerticalAlignment = VerticalAlignment.Center };
        internal event Action? Changed;
        internal int? Value
        {
            get;
            set
            {
                field = value;
                hex.Text = value is int rgb ? $"#{rgb:X6}" : "Use theme";
                swatch.Background = value is int color ? new SolidColorBrush(ProfileAppearance.ColorOf(color)) : null;
                AutomationProperties.SetName(sample, $"{((TextBlock)Children[0]).Text} · {hex.Text}");
            }
        }

        internal ColorField(string label, bool optional = true)
        {
            Spacing = 6;
            Children.Add(new TextBlock { Text = label, Style = DesignMetrics.Style("FieldLabel") });
            sample.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { swatch, hex } };
            var group = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(), new() { Width = GridLength.Auto } } };
            group.Children.Add(sample);
            Children.Add(group);
            if (optional)
            {
                var reset = new Button { Content = "Reset", Style = DesignMetrics.Style("DialogAction") };
                AutomationProperties.SetName(reset, $"Reset {label}");
                reset.Click += (_, _) => { Value = null; Changed?.Invoke(); };
                Grid.SetColumn(reset, 1);
                group.Children.Add(reset);
            }
            sample.Click += (_, _) =>
            {
                var picker = new ColorPicker
                {
                    Color = ProfileAppearance.ColorOf(Value ?? (label == "Borders" ? 0x494A50 : 0x17181E)),
                    IsAlphaEnabled = false, IsHexInputVisible = true, IsColorChannelTextInputVisible = false,
                    IsMoreButtonVisible = false, IsColorSliderVisible = false, IsColorPreviewVisible = true
                };
                var flyout = new Flyout { Content = new ScrollViewer
                {
                    Content = picker, MaxHeight = Math.Max(120, XamlRoot.Size.Height - 160), VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                } };
                picker.ColorChanged += (_, args) =>
                {
                    Color color = args.NewColor;
                    Value = color.R << 16 | color.G << 8 | color.B;
                    Changed?.Invoke();
                };
                flyout.ShowAt(sample);
            };
        }
    }
}
