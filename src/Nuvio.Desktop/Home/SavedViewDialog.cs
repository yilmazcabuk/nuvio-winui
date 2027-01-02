using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Domain.Library;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

internal sealed partial class SavedViewDialog : ContentDialog
{
    private readonly TextBox name = Field("Name", 60);
    private readonly TextBox from = Field("From year", 4);
    private readonly TextBox through = Field("Through year", 4);
    private readonly CheckBox pinned = new() { Content = "Pin this smart collection to Home" };
    private readonly CheckBox remove = new() { Content = "Delete this view and its Home row" };
    private readonly TextBlock error = new() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)App.Current.Resources["ErrorText"] };

    internal SavedLibraryView? Result { get; private set; }

    internal SavedViewDialog(HomeViewModel model, bool list, SavedLibraryView? existing)
    {
        var ui = UiStrings.Current;
        var selection = model.CurrentLibrary;
        var source = model.ActiveView;
        var genres = model.LibraryGenres.Where(genre => genre.Length <= 128).ToList();
        if (selection.Genre is { } selected && !genres.Contains(selected)) genres.Add(selected);
        Style = DesignMetrics.Style("SystemSettingsDialog");
        Title = new TextBlock { Text = existing == null ? "New saved view" : "Edit saved view",
            Style = DesignMetrics.Style("DialogHeading") };
        CloseButtonText = ui[LabelKey.ActionCancel];
        PrimaryButtonText = ui[LabelKey.ActionSave];
        var fields = new StackPanel { Spacing = 12, Padding = new Thickness(0, 0, 8, 0) };
        var editor = new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = editor;
        ProfileDialogLayout.Apply(this, editor, 416);
        fields.Children.Add(new TextBlock
        {
            Text = "Auto-updates with your library on this PC. Current search text is excluded.",
            Style = DesignMetrics.Style("CaptionText"), TextWrapping = TextWrapping.Wrap
        });
        name.Text = existing?.Name ?? "";
        fields.Children.Add(name);
        var kind = Choice("Titles", [ui[LabelKey.LibraryWatchedFilterAll], ui[LabelKey.MediaMovies], ui[LabelKey.MediaSeries]],
            selection.Kind switch { "movie" => 1, "series" => 2, _ => 0 });
        var filter = Choice(ui[LabelKey.WindowsFilters], LibraryOptions.FilterChoices.Select(item => item.Label).ToArray(),
            Array.FindIndex(LibraryOptions.FilterChoices, item => item.Value == selection.Filter));
        var genre = Choice(ui[LabelKey.LibraryFilterGenre], [ui[LabelKey.DiscoverAllGenres], .. genres],
            selection.Genre == null ? 0 : genres.IndexOf(selection.Genre) + 1);
        var years = new Grid { ColumnSpacing = 8 };
        years.ColumnDefinitions.Add(new());
        years.ColumnDefinitions.Add(new());
        from.Text = source?.FromYear?.ToString() ?? "";
        through.Text = source?.ThroughYear?.ToString() ?? "";
        from.PlaceholderText = through.PlaceholderText = "Any";
        Grid.SetColumn(through, 1);
        years.Children.Add(from);
        years.Children.Add(through);
        fields.Children.Add(years);
        var sort = Choice(ui[LabelKey.SettingsSortTitles], LibraryOptions.SortChoices.Select(item => item.Label).ToArray(),
            Array.FindIndex(LibraryOptions.SortChoices, item => item.Value == selection.Sort));
        var mode = Choice("Display", [ui[LabelKey.WindowsGridView], ui[LabelKey.WindowsListView]], list ? 1 : 0);
        var style = Choice("Poster style", Enum.GetNames<PosterStyle>(), (int)model.GridAppearance.Style);
        var widths = new[] { 0, 96, 112, 156, 176, 200, 240, 280, 320, model.GridAppearance.PosterWidth }.Distinct().Order().ToArray();
        var size = Choice("Poster width", widths.Select(width => width == 0 ? "Automatic" : $"{width} px").ToArray(),
            Array.IndexOf(widths, model.GridAppearance.PosterWidth));
        pinned.IsChecked = existing?.PinToHome == true;
        fields.Children.Add(pinned);
        if (existing != null)
        {
            fields.Children.Add(remove);
            remove.Click += (_, _) => PrimaryButtonText = remove.IsChecked == true ? "Delete view" : ui[LabelKey.ActionSave];
        }
        fields.Children.Add(error);
        AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        PrimaryButtonClick += async (_, args) =>
        {
            var deferred = args.GetDeferral();
            try
            {
                var delete = existing != null && remove.IsChecked == true;
                var view = delete ? existing! : new SavedLibraryView(existing?.Id ?? Guid.NewGuid(), name.Text.Trim(),
                    LibraryOptions.SortChoices[sort.SelectedIndex].Value, LibraryOptions.FilterChoices[filter.SelectedIndex].Value,
                    kind.SelectedIndex switch { 1 => "movie", 2 => "series", _ => null },
                    genre.SelectedIndex > 0 ? genres[genre.SelectedIndex - 1] : null, Year(from), Year(through),
                    mode.SelectedIndex == 1, (PosterStyle)style.SelectedIndex, widths[size.SelectedIndex], pinned.IsChecked == true);
                if (!delete && !view.IsValid())
                    throw new InvalidDataException("Enter a name and check that the year range is valid.");
                await model.EditViewsAsync(view, delete);
                Result = delete ? null : view;
            }
            catch (OperationCanceledException) when (model.Lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                args.Cancel = true;
                error.Text = ex is InvalidDataException ? ex.Message : "Couldn’t save this view on this PC.";
                error.Visibility = Visibility.Visible;
                error.StartBringIntoView();
            }
            finally { deferred.Complete(); }
        };

        ComboBox Choice(string header, string[] options, int index)
        {
            var choice = new ComboBox { Header = header, ItemsSource = options, SelectedIndex = index,
                Style = DesignMetrics.Style("DialogChoice"), HorizontalAlignment = HorizontalAlignment.Stretch };
            fields.Children.Add(choice);
            return choice;
        }
    }

    private static int? Year(TextBox field) => string.IsNullOrWhiteSpace(field.Text) ? null :
        int.TryParse(field.Text, out var value) ? value : -1;

    private static TextBox Field(string label, int limit) => new()
    {
        Header = label, MaxLength = limit, Style = DesignMetrics.Style("DialogTextBox")
    };
}
