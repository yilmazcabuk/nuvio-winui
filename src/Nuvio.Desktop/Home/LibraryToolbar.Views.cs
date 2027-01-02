using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Domain.Library;

namespace Nuvio.Desktop.Home;

public sealed partial class LibraryToolbar
{
    private bool regularListMode;

    private void PrepareViews(object sender, object args)
    {
        var menu = SavedViews.Items;
        menu.Clear();
        menu.Add(ActionItem("Save as new view…", () => EditView(null)));
        if (model.ActiveView is { } active)
        {
            menu.Add(ActionItem("Edit current view…", () => EditView(active)));
            menu.Add(ActionItem("Close current view", () => OpenView(null)));
        }

        if (model.Personal.Current.Views.Length == 0) return;
        menu.Add(new MenuFlyoutSeparator { Style = DesignMetrics.Style("CompactMenuSeparator") });
        foreach (var view in model.Personal.Current.Views)
        {
            var item = ActionItem(view.Name, () => OpenView(view));
            if (view.PinToHome) item.Icon = new SymbolIcon(Symbol.Pin);
            menu.Add(item);
        }

        static MenuFlyoutItem ActionItem(string title, Action action)
        {
            var item = new MenuFlyoutItem { Text = title, Style = DesignMetrics.Style("CompactMenuItem") };
            item.Click += (_, _) => action();
            return item;
        }
    }

    internal void OpenView(SavedLibraryView? view)
    {
        if (model.ActiveView == null) regularListMode = ListView;
        ListView = view?.ListView ?? regularListMode;
        UpdateMode();
        model.SelectView(view);
        page.ClearViewSearch();
        ViewChanged?.Invoke();
    }

    private async void EditView(SavedLibraryView? view)
    {
        var dialog = new SavedViewDialog(model, ListView, view) { XamlRoot = XamlRoot };
        if (await page.ShowProfileDialogAsync(dialog) == ContentDialogResult.Primary && !model.Lifetime.IsCancellationRequested)
            OpenView(dialog.Result);
    }
}
