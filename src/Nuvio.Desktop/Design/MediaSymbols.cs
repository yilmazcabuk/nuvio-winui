using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop;

internal static class MediaSymbols
{
    public static ControlTemplate Library(bool saved) =>
        (ControlTemplate)App.Current.Resources[saved ? "SavedSymbol" : "AddToLibrarySymbol"];

    public static ControlTemplate Watch(bool watched) =>
        (ControlTemplate)App.Current.Resources[watched ? "WatchedSymbol" : "UnwatchedSymbol"];
}
