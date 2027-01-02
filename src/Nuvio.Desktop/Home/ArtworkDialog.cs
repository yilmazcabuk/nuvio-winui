using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Artwork;
using Nuvio.Desktop.Details;
using Nuvio.Domain.Library;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    private async void EditArtwork(DetailsView details)
    {
        if (cancelled || CurrentPage != details) return;
        details.StopPreview();
        var dialog = new ArtworkDialog(model, details, window.Id) { XamlRoot = details.XamlRoot };
        if (await home.ShowProfileDialogAsync(dialog) != ContentDialogResult.Primary || cancelled) return;
        foreach (var page in pages.Children.OfType<DetailsView>())
            page.SetArtwork(model.Personal.ArtworkFor(page.Entry));
        home.RefreshUserArtwork();
    }
}

internal sealed partial class ArtworkDialog : ContentDialog
{
    private readonly TextBlock error = new() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)App.Current.Resources["ErrorText"] };
    private readonly StackPanel content = new() { Spacing = 14, Padding = new Thickness(0, 0, 8, 4) };
    private readonly CancellationTokenSource lifetime;
    private readonly WindowId owner;
    private TitleArtworkChoice draft;

    internal ArtworkDialog(HomeViewModel model, DetailsView details, WindowId owner)
    {
        this.owner = owner;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(model.Lifetime);
        Closed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
        var entry = details.Entry;
        draft = model.Personal.ArtworkFor(entry) ?? new();
        Style = DesignMetrics.Style("SystemSettingsDialog");
        Title = new TextBlock { Text = "Custom artwork", Style = DesignMetrics.Style("DialogHeading") };
        PrimaryButtonText = UiStrings.Current[LabelKey.ActionSave];
        CloseButtonText = UiStrings.Current[LabelKey.ActionCancel];
        var editor = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = editor;
        ProfileDialogLayout.Apply(this, editor, 420);
        content.Children.Add(new TextBlock { Text = entry.Title.Name, Style = DesignMetrics.Style("FieldLabel"),
            TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock
        {
            Text = "Pick a JPG, PNG or WebP up to 12 MB. Keep the files in place. These choices stay on this PC.",
            Style = DesignMetrics.Style("CaptionText"), TextWrapping = TextWrapping.Wrap
        });
        AddRow("Poster", draft.Poster, path => draft = draft with { Poster = path });
        AddRow("Backdrop", draft.Backdrop, path => draft = draft with { Backdrop = path });
        AddRow("Logo", draft.Logo, path => draft = draft with { Logo = path });
        content.Children.Add(error);
        PrimaryButtonClick += async (_, args) =>
        {
            var deferred = args.GetDeferral();
            try { await model.Personal.ChooseArtworkAsync(entry, draft, model.Lifetime); }
            catch (OperationCanceledException) when (model.Lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or IOException)
            {
                args.Cancel = true;
                ShowError("Couldn’t save these choices on this PC.");
            }
            finally { deferred.Complete(); }
        };
    }

    private void AddRow(string title, string? path, Action<string?> update)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var preview = new CoverImage { FitToBounds = true, DecodeWidth = 200, Width = 70,
            Height = 76, Background = (Brush)App.Current.Resources["PosterSurface"], UserImage = path };
        var select = new Button { Content = title, Style = DesignMetrics.Style("DialogAction"),
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var reset = new Button { Content = new FontIcon { Glyph = "\uE777", FontSize = 16 },
            Style = DesignMetrics.Style("IconButton"), IsEnabled = path != null };
        AutomationProperties.SetName(select, $"Choose {title.ToLowerInvariant()}");
        AutomationProperties.SetName(reset, $"Restore default {title.ToLowerInvariant()}");
        ToolTipService.SetToolTip(reset, AutomationProperties.GetName(reset));
        Grid.SetColumn(select, 1);
        Grid.SetColumn(reset, 2);
        row.Children.Add(preview);
        row.Children.Add(select);
        row.Children.Add(reset);
        content.Children.Add(row);
        reset.Click += (_, _) => Set(null);
        select.Click += async (_, _) =>
        {
            var ct = lifetime.Token;
            IsPrimaryButtonEnabled = false;
            content.IsHitTestVisible = false;
            try
            {
                var picker = new FileOpenPicker(owner) { Title = $"Choose {title.ToLowerInvariant()}" };
                foreach (var extension in new[] { ".jpg", ".jpeg", ".webp", ".png" }) picker.FileTypeFilter.Add(extension);
                if ((await picker.PickSingleFileAsync().AsTask(ct))?.Path is not { } selected || ct.IsCancellationRequested) return;
                var image = await CoverImage.ReadUserImageAsync(selected, 200, ct);
                if (ct.IsCancellationRequested) return;
                if (image == null) ShowError("Choose a readable local image under 12 MB and 64 megapixels.");
                else Set(selected);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!ct.IsCancellationRequested) ShowError("Couldn’t open this picture. Choose another local file.");
            }
            finally { if (!ct.IsCancellationRequested) IsPrimaryButtonEnabled = content.IsHitTestVisible = true; }
        };
        void Set(string? value)
        {
            error.Visibility = Visibility.Collapsed;
            reset.IsEnabled = value != null;
            preview.UserImage = value;
            update(value);
        }
    }

    private void ShowError(string message)
    {
        error.Text = message;
        error.Visibility = Visibility.Visible;
        error.StartBringIntoView();
    }
}
