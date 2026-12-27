using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Nuvio.Application.Collections;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Collections;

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
        ProfileDialogLayout.Apply(this, Editor);
        titles = model.Shelf.Concat(model.Tracked).Concat(model.Catalogs.SelectMany(s => s.Items))
            .Where(card => card.Entry.File == null).Select(card => card.Entry.Title)
            .DistinctBy(t => t.CatalogKey()).OrderBy(t => t.Name).ToArray();
        catalogs = model.Catalogs.Select(s => new CollectionSource("addon", s.Row.Request.Manifest,
            s.Row.Request.Catalog.Type, s.Row.Request.Catalog.Id)).ToArray();
        Available.ItemsSource = model.Catalogs.Select(s => $"{UiStrings.Current[LabelKey.DiscoverCatalog]} · {s.Heading}")
            .Concat(titles.Select(t => t.Name)).ToArray();
        Actions(GroupActions, Groups, "collection", EditGroup, true);
        Actions(FolderActions, Folders, "folder", EditFolder, true);
        Actions(ItemActions, Contents, "title", index => EditContent(index, false));
        Actions(SourceActions, Sources, "catalog", index => EditContent(index, true));
        Render(0, 0);
    }

    private static void Actions(StackPanel parent, ComboBox list, string type, Action<int> action, bool create = false)
    {
        if (create) AddButton("\uE710", UiStrings.Current[LabelKey.LibraryCreateListAction], -2);
        AddButton("\uE74A", "Move up", 1);
        AddButton("\uE74B", "Move down", 2);
        AddButton("\uE711", UiStrings.Current[LabelKey.ActionRemove], -1);

        void AddButton(string glyph, string label, int kind)
        {
            var button = new Button { Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["IconButton"],
                Content = new FontIcon { Glyph = glyph, FontSize = 14 }, Width = 30, Height = 32 };
            var hint = $"{label} {type}";
            AutomationProperties.SetName(button, hint);
            ToolTipService.SetToolTip(button, hint);
            button.Click += (_, _) =>
            {
                int selected = list.SelectedIndex;
                if (kind < 0) { if (selected >= 0 || kind == -2) action(kind); return; }
                int target = selected + (kind == 1 ? -1 : 1);
                if (selected >= 0 && target >= 0 && target < list.Items.Count) action(target);
            };
            parent.Children.Add(button);
        }
    }

    private void Render(int group, int folder)
    {
        Summary.Text = $"Collections  {draft.Collections.Length}      Folders  {draft.Collections.Sum(g => g.Folders.Length)}";
        Groups.ItemsSource = draft.Collections;
        Groups.SelectedIndex = Math.Min(group, Groups.Items.Count - 1);
        Folders.SelectedIndex = Math.Min(folder, Folders.Items.Count - 1);
    }

    private void SelectGroup(object sender, SelectionChangedEventArgs args)
    {
        Folders.ItemsSource = Group?.Folders;
        Folders.SelectedIndex = Folders.Items.Count > 0 ? 0 : -1;
        FolderActions.IsHitTestVisible = Group != null;
    }

    private void SelectFolder(object sender, SelectionChangedEventArgs args)
    {
        Append.IsEnabled = Folder != null;
        Contents.ItemsSource = Folder?.Items;
        Sources.ItemsSource = Folder?.Sources.Select(s => $"{s.CatalogId ?? s.Provider} · {s.MediaType}").ToArray();
        Contents.SelectedIndex = Contents.Items.Count - 1;
        Sources.SelectedIndex = Sources.Items.Count - 1;
    }

    private string? ReadLabel()
    {
        var label = Label.Text.Trim();
        Error.Text = label.Length == 0 ? "Enter a name first." : "";
        Label.Text = "";
        return label.Length > 0 ? label : null;
    }

    private void EditGroup(int position)
    {
        if (position == -2)
        {
            if (ReadLabel() is not { } label) return;
            draft = draft.Replace(new(Guid.NewGuid(), label, [new(Guid.NewGuid(), "Favorites", [], [])]));
            Render(draft.Collections.Length - 1, 0);
            return;
        }
        draft = draft with { Collections = Edit(draft.Collections, Groups.SelectedIndex, position) };
        Render(Math.Max(0, position), 0);
    }

    private void EditFolder(int position)
    {
        if (Group is not { } group) return;
        if (position == -2)
        {
            if (ReadLabel() is not { } label) return;
            draft = draft.Replace(group with { Folders = [.. group.Folders, new(Guid.NewGuid(), label, [], [])] });
            Render(Groups.SelectedIndex, group.Folders.Length);
            return;
        }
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

    private async void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferred = args.GetDeferral();
        try { await editor.ApplyAsync(editor.Current, draft, lifetime); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or IOException)
        {
            args.Cancel = true;
            Error.Text = "Couldn't save this collection. Check its contents and local storage.";
        }
        finally { deferred.Complete(); }
    }
}
