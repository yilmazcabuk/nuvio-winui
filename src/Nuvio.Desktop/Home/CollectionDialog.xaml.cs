using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Collections;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Collections;
using global::Windows.System;

namespace Nuvio.Desktop.Home;

public sealed partial class CollectionDialog : ContentDialog
{
    private readonly EditCollections editor;
    private readonly CancellationToken lifetime;
    private readonly LibraryTitle[] titles;
    private readonly CollectionSource[] catalogs;
    private CollectionBook draft;
    private MediaCollection? Group => Groups.SelectedItem as MediaCollection;
    private MediaFolder? Folder => Folders.SelectedItem as MediaFolder;

    internal CollectionDialog(EditCollections editor, HomeViewModel model)
    {
        this.editor = editor;
        lifetime = model.Lifetime;
        draft = editor.Current;
        InitializeComponent();
        ProfileDialogLayout.Apply(this, Editor, maxWidth: 440);
        titles = model.Shelf.Concat(model.Tracked).Concat(model.Catalogs.SelectMany(s => s.Items))
            .Where(card => card.Entry.Title.CatalogKey() != null).Select(card => card.Entry.Title)
            .DistinctBy(t => t.CatalogKey()).OrderBy(t => t.Name).ToArray();
        catalogs = model.Catalogs.Select(s => new CollectionSource("addon", s.Row.Request.Manifest,
            s.Row.Request.Catalog.Type, s.Row.Request.Catalog.Id)).ToArray();
        Available.ItemsSource = model.Catalogs.Select(s => $"{UiStrings.Current[LabelKey.DiscoverCatalog]} · {s.Heading}")
            .Concat(titles.Select(t => t.Name)).ToArray();
        Actions(GroupActions, Groups, EditGroup);
        Actions(FolderActions, Folders, EditFolder);
        Actions(ItemActions, Contents, index => EditContent(index, false));
        Actions(SourceActions, Sources, index => EditContent(index, true));
        AutomationProperties.SetName(CreateGroup, $"{CreateGroup.Content} · {Groups.Header}");
        AutomationProperties.SetName(CreateFolderButton, $"{CreateFolderButton.Content} · {Folders.Header}");
        Render(0, 0);
    }

    private static void Actions(StackPanel parent, ComboBox list, Action<int> action)
    {
        var up = AddButton("\uE74A", LabelKey.WindowsMoveUp, -1);
        var down = AddButton("\uE74B", LabelKey.WindowsMoveDown, 1);
        var remove = AddButton("\uE711", LabelKey.ActionRemove, 0);
        list.SelectionChanged += (_, _) =>
        {
            var index = list.SelectedIndex;
            up.IsEnabled = index > 0;
            down.IsEnabled = index >= 0 && index < list.Items.Count - 1;
            remove.IsEnabled = index >= 0;
        };

        Button AddButton(string glyph, LabelKey label, int delta)
        {
            var button = new Button { Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["IconButton"],
                Content = new FontIcon { Glyph = glyph, FontSize = 14 }, Width = 30, Height = 32, IsEnabled = false };
            var hint = $"{UiStrings.Current[label]} · {list.Header}";
            AutomationProperties.SetName(button, hint);
            ToolTipService.SetToolTip(button, hint);
            button.Click += (_, _) =>
            {
                int selected = list.SelectedIndex;
                if (selected >= 0) action(delta == 0 ? -1 : selected + delta);
            };
            parent.Children.Add(button);
            return button;
        }
    }

    private void Render(int group, int folder)
    {
        Summary.Text = $"{UiStrings.Current[LabelKey.CollectionsHeader]}  {draft.Collections.Length}    ·    {Folders.Header}  {draft.Collections.Sum(g => g.Folders.Length)}";
        Summary.Visibility = Existing.Visibility = draft.Collections.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Groups.ItemsSource = draft.Collections;
        Groups.SelectedIndex = Math.Min(group, Groups.Items.Count - 1);
        Folders.SelectedIndex = Math.Min(folder, Folders.Items.Count - 1);
    }

    private void SelectGroup(object sender, SelectionChangedEventArgs args)
    {
        Folders.ItemsSource = Group?.Folders;
        Folders.SelectedIndex = Folders.Items.Count > 0 ? 0 : -1;
    }

    private void SelectFolder(object sender, SelectionChangedEventArgs args)
    {
        UpdateAppend();
        Contents.ItemsSource = Folder?.Items;
        Sources.ItemsSource = Folder?.Sources.Select(s => $"{s.CatalogId ?? s.Provider} · {s.MediaType}").ToArray();
        Contents.SelectedIndex = Contents.Items.Count - 1;
        Sources.SelectedIndex = Sources.Items.Count - 1;
    }

    private void SelectAvailable(object sender, SelectionChangedEventArgs args) => UpdateAppend();
    private void UpdateAppend() => Append.IsEnabled = Folder != null && Available.SelectedIndex >= 0;

    private void NameChanged(object sender, TextChangedEventArgs args)
    {
        var field = (TextBox)sender;
        var button = field == GroupName ? CreateGroup : CreateFolderButton;
        button.IsEnabled = !string.IsNullOrWhiteSpace(field.Text);
    }

    private void SubmitName(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        if (ReferenceEquals(sender, GroupName)) AddCollection();
        else AddFolder();
    }

    private void CreateCollection(object sender, RoutedEventArgs args) => AddCollection();
    private void CreateFolder(object sender, RoutedEventArgs args) => AddFolder();

    private void AddCollection()
    {
        var name = GroupName.Text.Trim();
        if (name.Length == 0) return;
        var favorites = new MediaFolder(Guid.NewGuid(), UiStrings.Current[LabelKey.WindowsFavorites], [], []);
        draft = draft.Replace(new(Guid.NewGuid(), name, [favorites]));
        GroupName.Text = "";
        Render(draft.Collections.Length - 1, 0);
    }

    private void AddFolder()
    {
        var name = FolderName.Text.Trim();
        if (name.Length == 0 || Group is not { } group) return;
        draft = draft.Replace(group with { Folders = [.. group.Folders, new(Guid.NewGuid(), name, [], [])] });
        FolderName.Text = "";
        Render(Groups.SelectedIndex, group.Folders.Length);
    }

    private void EditGroup(int position)
    {
        draft = draft with { Collections = Edit(draft.Collections, Groups.SelectedIndex, position) };
        if (draft.Collections.Length == 0) FolderName.Text = "";
        Render(Math.Max(0, position), 0);
    }

    private void EditFolder(int position)
    {
        if (Group is not { } group) return;
        draft = draft.Replace(group with { Folders = Edit(group.Folders, Folders.SelectedIndex, position) });
        Render(Groups.SelectedIndex, Math.Max(0, position));
    }

    private static T[] Edit<T>(T[] values, int index, int position) => position == -1
        ? values.Where((_, i) => i != index).ToArray() : CollectionBook.Move(values, index, position);

    private void Add(object sender, RoutedEventArgs args)
    {
        var i = Available.SelectedIndex;
        if (Folder is not { } folder || i < 0) return;
        if (i < catalogs.Length)
            Replace(folder with { Sources = folder.Sources.Append(catalogs[i]).Distinct().ToArray() });
        else Replace(folder with { Items = folder.Items.Append(titles[i - catalogs.Length]).DistinctBy(t => t.CatalogKey()).ToArray() });
    }

    private void EditContent(int position, bool source)
    {
        if (Folder is not { } folder) return;
        Replace(source ? folder with { Sources = Edit(folder.Sources, Sources.SelectedIndex, position) }
            : folder with { Items = Edit(folder.Items, Contents.SelectedIndex, position) });
        (source ? Sources : Contents).SelectedIndex = position;
    }

    private void Replace(MediaFolder folder)
    {
        if (Group is not { } group) return;
        draft = draft.Replace(group with { Folders = group.Folders.Select(f => f.Id == folder.Id ? folder : f).ToArray() });
        Render(Groups.SelectedIndex, Folders.SelectedIndex);
    }

    private Task SaveDraftAsync()
    {
        // A pending folder belongs to the selected collection, before creating another one.
        AddFolder();
        AddCollection();
        return editor.ApplyAsync(editor.Current, draft, lifetime);
    }

    private async void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferred = args.GetDeferral();
        try { await SaveDraftAsync(); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or IOException)
        {
            args.Cancel = true;
            Error.Text = UiStrings.Current[LabelKey.WindowsCollectionSaveFailed];
            Error.Visibility = Visibility.Visible;
            Error.StartBringIntoView();
        }
        finally { deferred.Complete(); }
    }
}
