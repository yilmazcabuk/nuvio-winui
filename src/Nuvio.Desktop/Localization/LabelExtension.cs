using Microsoft.UI.Xaml.Markup;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Localization;

[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed class LabelExtension : MarkupExtension
{
    public LabelKey Key { get; set; }
    public string? Shortcut { get; set; }

    protected override object ProvideValue()
    {
        var text = UiStrings.Current[Key];
        return string.IsNullOrEmpty(Shortcut) ? text : $"{text} ({Shortcut})";
    }
}
