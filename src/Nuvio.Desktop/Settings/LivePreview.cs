using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Domain.Settings;
using Windows.UI;

namespace Nuvio.Desktop.Settings;

/// <summary>A local illustration of the draft. Never changes application resources or starts playback.</summary>
internal sealed class LivePreview : Grid
{
    private readonly ComboBox page = new()
    {
        ItemsSource = new[] { "Home preview", "Details preview", "Player preview" },
        SelectedIndex = 0, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
        Style = DesignMetrics.Style("DialogChoice")
    };
    private readonly Viewbox viewport = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly PlayerCustomizationPreview player = new() { Width = 400, Height = 214 };
    private readonly ImageSource art = new BitmapImage(new Uri("ms-appx:///Assets/Dusk.png")) { DecodePixelWidth = 440 };
    private ProfileSettings? draft;

    public LivePreview()
    {
        ColumnDefinitions.Add(new());
        ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        AutomationProperties.SetName(page, "Live preview");
        page.SelectionChanged += (_, _) => Render();
        Children.Add(page);
        Children.Add(viewport);
        Compact = false;
    }

    internal bool Compact
    {
        set
        {
            SetColumn(viewport, value ? 1 : 0);
            SetRow(viewport, value ? 0 : 1);
            viewport.Margin = value ? new(8, 0, 0, 0) : new(0, 6, 0, 0);
            viewport.Width = value ? 124 : 218;
            viewport.Height = value ? 66 : 117;
            page.VerticalAlignment = VerticalAlignment.Center;
        }
    }

    internal void Update(ProfileSettings value)
    {
        if (draft == value) return;
        draft = value;
        Render();
    }

    internal void ShowDetails() => page.SelectedIndex = 1;
    internal void ShowPlayer() => page.SelectedIndex = 2;
    internal void ShowHome() => page.SelectedIndex = 0;

    private void Render()
    {
        if (draft == null) return;
        var palette = ProfileAppearance.Resolve(draft);
        var options = draft.Appearance;
        if (page.SelectedIndex == 2)
        {
            player.Update(draft);
            viewport.Child = player;
            return;
        }
        var details = page.SelectedIndex == 1;
        var side = !details && draft.DesktopNavigation == DesktopNavigationLayout.Sidebar;
        var width = 400d;
        var scale = options.Scale / 100d;
        var start = (side ? 42 : 13) * scale;
        var height = details ? draft.DetailsLayout == DetailsLayout.Cinematic ? 147 : 104 :
            draft.Home.BannerHeight >= 0 ? draft.Home.BannerHeight * 2.14 :
            draft.HomeLayout switch { HomeLayout.Cinematic => 152, HomeLayout.Compact => 83, _ => 123 };
        var surface = new SolidColorBrush(palette.Surface);
        var panel = new SolidColorBrush(palette.Elevated);
        var glass = new SolidColorBrush(palette.Elevated) { Opacity = options.NavigationOpacity / 100d };
        var accent = new SolidColorBrush(options.DynamicAccent && height > 0 ? ProfileAppearance.ColorOf(0xF6B598) : palette.Accent);
        var ink = new SolidColorBrush(ProfileAppearance.ContrastInk(accent.Color));
        var white = new SolidColorBrush(Microsoft.UI.Colors.White);
        var canvas = new Canvas { Width = width, Height = 214, Background = surface };
        var frame = new Border { Child = canvas, CornerRadius = new(12), BorderThickness = new(1),
            BorderBrush = options.BorderColor is int line ? new SolidColorBrush(ProfileAppearance.ColorOf(line)) : (Brush)App.Current.Resources["FineBorder"] };
        viewport.Child = frame;
        if (!draft.Amoled && options.Background != BackgroundStyle.Solid)
            canvas.Background = new LinearGradientBrush
            {
                EndPoint = new(1, 1), GradientStops =
                {
                    new() { Color = palette.Elevated },
                    new() { Color = palette.Surface, Offset = .9 }
                }
            };
        if (height > 0)
        {
            Add(new Image { Source = art, Stretch = Stretch.UniformToFill, Width = width, Height = height }, 0, 0);
            Box(0, 0, width, height, new LinearGradientBrush
            {
                EndPoint = new(1, .2), GradientStops =
                {
                    new() { Color = Color.FromArgb(210, 8, 10, 14) },
                    new() { Color = Color.FromArgb(20, 8, 10, 14), Offset = 1 }
                }
            }, 0);
            var titleY = Math.Max(side ? 10 : 32, height - 78 * scale);
            if (height >= titleY + 15)
                Label("Afterglow", start, titleY, (draft.Home.UseLogos ? 18 : 14) * scale, white);
            var meta = new[] { (draft.Home.ShowYear, "2026"), (draft.Home.ShowGenres, "Drama"),
                (draft.Home.ShowRuntime, "1h 46m"), (draft.Home.ShowRatings, "★ 8.4") };
            if (height >= titleY + 34 * scale)
                Label(string.Join("   ", meta.Where(pair => details || pair.Item1).Select(pair => pair.Item2)),
                    start, titleY + 23 * scale, 9 * scale, white);
            if (height >= titleY + 64 * scale)
            {
                if (details || draft.Home.ShowSynopsis) Box(start, titleY + 39 * scale, 128 * scale, 2, white, 1);
                Box(start, titleY + 48 * scale, 51 * scale, 18 * scale, accent, 9);
                Label("▶  Play", start + 9 * scale, titleY + 51 * scale, 9 * scale, ink);
            }
        }
        if (!details)
        {
            var icons = draft.Home.NavigationStyle == NavigationStyle.Icons ||
                side && draft.Home.NavigationStyle == NavigationStyle.Automatic;
            var tabs = draft.Home.Navigation.Split(',').Take(3).ToArray();
            var tabWidth = (icons ? 22 : 55) * scale;
            var x = side ? 6 : (width - tabWidth * tabs.Length) / 2;
            Box(x - 2, 6, side ? tabWidth + 4 : tabWidth * tabs.Length + 4, (side ? 63 : 21) * scale, glass, 10);
            for (var i = 0; i < tabs.Length; i++)
            {
                var tx = x + (side ? 0 : tabWidth * i);
                var ty = 8 + (side ? i * 20 * scale : 0);
                var active = tabs[i] == "Home";
                if (active) Box(tx, ty, tabWidth, 17 * scale, accent, 9);
                Label(icons ? new[] { "⌂", "◎", "▥" }[i] : tabs[i], tx + 6 * scale, ty + 2 * scale, 9 * scale, active ? ink : white);
            }
        }
        var y = Math.Max(height + 8, side ? 8 : 38);
        if (details)
        {
            for (int i = 0; i < 3; i++)
            {
                Box(13, y, 374, 30, panel, 5);
                Box(16, y + 3, 43, 24, new SolidColorBrush(ProfileAppearance.ColorOf(0x64516F)), 4);
                Label($"Episode {i + 1}", 70, y + 7, 11, white);
                y += 35;
            }
            return;
        }
        var poster = (draft.Library.PosterWidth == 0 ? draft.HomeLayout switch
            { HomeLayout.Cinematic => 176, HomeLayout.Compact => 112, _ => 156 } : draft.Library.PosterWidth) * .35 * scale;
        if (draft.ShowContinueWatching)
        {
            var w = (draft.WatchStyle switch { ContinueWatchingStyle.Wide => 132, ContinueWatchingStyle.Poster => 42, _ => 96 }) * scale;
            Row(w, draft.WatchStyle == ContinueWatchingStyle.Poster ? w * 1.5 : w * .56, true);
        }
        Row(poster, poster * (draft.Library.Style switch { PosterStyle.Landscape => .56, PosterStyle.Square => 1, _ => 1.5 }), false);

        void Row(double w, double h, bool progress)
        {
            if (y >= 214) return;
            int[] colors = [0x754358, 0x275965, 0x4D4077, 0x905945, 0x304665];
            for (var x = start; x < width; x += w + 6)
            {
                var index = (int)Math.Round((x - start) / (w + 6));
                Box(x, y, w, h, new SolidColorBrush(ProfileAppearance.ColorOf(colors[index % colors.Length])), 6);
                if (progress && draft.Library.Progress != PosterProgress.Hidden)
                    Box(x + 5, y + h - 6, w * .54, draft.Library.Progress == PosterProgress.Thick ? 4 : 2, accent, 1);
                if (!progress && draft.Library.ShowRatings && draft.Library.ShowShelfBadges) Label("★ 8", x + 4, y + 4, 8, white);
            }
            y += h + 9;
        }
        void Label(string text, double x, double top, double size, Brush color) => Add(new TextBlock
        {
            Text = text, FontSize = size, Foreground = color, FontFamily = (FontFamily)App.Current.Resources["StrongFace"],
            IsTextScaleFactorEnabled = false
        }, x, top);
        void Box(double x, double top, double w, double h, Brush brush, double radius) =>
            Add(new Border { Width = w, Height = h, Background = brush,
                CornerRadius = new(radius == 0 ? 0 : ProfileChrome.RadiusFor(options.Corners, radius * 3, radius < 9) / 3) }, x, top);
        void Add(FrameworkElement element, double x, double top)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, top);
            canvas.Children.Add(element);
        }
    }
}
