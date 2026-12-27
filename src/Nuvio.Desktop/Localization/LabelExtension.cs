using Microsoft.UI.Xaml.Markup;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Localization;

[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed class LabelExtension : MarkupExtension
{
    public LabelKey Key { get; set; }
    protected override object ProvideValue() => UiStrings.Current[Key];
}
