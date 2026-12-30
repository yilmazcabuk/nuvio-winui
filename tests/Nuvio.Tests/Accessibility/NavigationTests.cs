using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Nuvio.Tests.Accessibility;

public sealed class NavigationTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument Read(string view, [CallerFilePath] string source = "") =>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!, "../../../src/Nuvio.Desktop", view + ".xaml"));

    private static XElement Control(XDocument view, string name) =>
        Assert.Single(view.Descendants(), element => element.Attribute(Xaml + "Name")?.Value == name);

    private static readonly Dictionary<string, XElement> SharedStyles = Read("App").Descendants()
        .Where(e => e.Name.LocalName == "ResourceDictionary" && e.Attribute("Source") != null)
        .SelectMany(e => Read(Path.ChangeExtension(e.Attribute("Source")!.Value, null)).Root!.Elements())
        .Where(e => e.Name.LocalName == "Style")
        .ToDictionary(e => "{StaticResource " + e.Attribute(Xaml + "Key")!.Value + "}");

    // A local value overrides the nearest setter in the shared BasedOn chain.
    private static string? EffectiveValue(XElement control, string property)
    {
        if (control.Attribute(property) is { } local) return local.Value;
        var key = control.Attribute("Style")?.Value;
        var visited = new HashSet<string>();
        while (key != null && SharedStyles.TryGetValue(key, out var style))
        {
            Assert.True(visited.Add(key), $"Circular style reference at {key}");
            var setter = style.Elements().SingleOrDefault(e => e.Attribute("Property")?.Value == property);
            if (setter != null) return setter.Attribute("Value")?.Value;
            key = style.Attribute("BasedOn")?.Value;
        }
        return null;
    }

    [Fact]
    public void TitleBarBackIsNamedAndMirrorsWithoutStealingPageFocus()
    {
        var back = Control(Read("MainWindow"), "TitleBarBack");
        Assert.Equal("{loc:Label Key=ActionBack}", back.Attribute("AutomationProperties.Name")?.Value);
        Assert.Equal("False", back.Attribute("AllowFocusOnInteraction")?.Value);
        var icon = Assert.Single(back.Elements(), element => element.Name.LocalName == "FontIcon");
        Assert.Equal("\uE830", icon.Attribute("Glyph")?.Value);
        Assert.Equal("16", icon.Attribute("FontSize")?.Value);
        Assert.Equal("True", icon.Attribute("MirroredWhenRightToLeft")?.Value);
    }

    [Fact]
    public void CompactTrackingRowsKeepReadableLabelsAndDistinctAutomationIds()
    {
        var view = Read("Tracking/TrackingPanel");
        var row = Assert.Single(view.Descendants(), item => item.Attribute(Xaml + "Key")?.Value == "ServiceRow");
        var caption = Assert.Single(view.Descendants(), item => item.Attribute(Xaml + "Key")?.Value == "ServiceCaption");
        var name = Assert.Single(caption.Descendants(), item => item.Attribute("Text")?.Value == "{Binding Name}");
        Assert.Equal("Wrap", EffectiveValue(name, "TextWrapping"));
        var inherited = new XElement("Button", new XAttribute("Style", row.Attribute("BasedOn")!.Value));
        foreach (var provider in new[] { "Trakt", "Simkl", "MdbList" })
        {
            var action = Control(view, provider);
            Assert.Equal("Button", action.Name.LocalName);
            Assert.Equal(provider, action.Attribute("Tag")?.Value);
            Assert.Equal("Tracker" + provider, action.Attribute("AutomationProperties.AutomationId")?.Value);
            Assert.Equal("{StaticResource ServiceRow}", action.Attribute("Style")?.Value);
            string? RowValue(string property) => action.Attribute(property)?.Value ??
                row.Elements().SingleOrDefault(item => item.Attribute("Property")?.Value == property)?.Attribute("Value")?.Value ??
                EffectiveValue(inherited, property);
            Assert.Equal("{StaticResource ServiceCaption}", RowValue("ContentTemplate"));
            Assert.Equal("58", RowValue("MinHeight"));
            Assert.Equal("Transparent", RowValue("Background"));
            Assert.Equal("{StaticResource PrimaryText}", EffectiveValue(name, "Foreground") ?? RowValue("Foreground"));
            Assert.Equal("True", RowValue("UseSystemFocusVisuals"));
        }
    }

    [Theory]
    [InlineData("Recent")]
    [InlineData("Upcoming")]
    public void ContinuationShelfArrowsAreNamedWithoutTakingKeyboardFocus(string shelf)
    {
        var view = Read("Home/HomeView");
        var style = Assert.Single(view.Descendants(), element => element.Attribute(Xaml + "Key")?.Value == "ShelfArrow");
        foreach (var property in new[] { "IsTabStop", "AllowFocusOnInteraction" })
        {
            var setter = Assert.Single(style.Elements(), element => element.Attribute("Property")?.Value == property);
            Assert.Equal("False", setter.Attribute("Value")?.Value);
        }
        foreach (var direction in new[] { "Previous", "Next" })
        {
            var arrow = Control(view, shelf + direction);
            Assert.Equal("{StaticResource ShelfArrow}", arrow.Attribute("Style")?.Value);
            Assert.Equal("{loc:Label Key=Action" + direction + "}", arrow.Attribute("AutomationProperties.Name")?.Value);
        }
    }

    [Fact]
    public void ContinuationArtworkDarkensWithoutAPaleBandAboveTheTitle()
    {
        var card = Assert.Single(Read("Home/HomeView").Descendants(), element => element.Attribute(Xaml + "Key")?.Value == "ContinueCard");
        var stops = card.Descendants().Where(element => element.Name.LocalName == "GradientStop")
            .Select(element => element.Attribute("Color")!.Value).ToArray();
        // Named Transparent interpolates from white. Only opacity should vary across the fade.
        Assert.NotEmpty(stops);
        Assert.All(stops, color => Assert.Matches("^#[0-9a-fA-F]{8}$", color));
        Assert.StartsWith("#00", stops[0]);
        Assert.All(stops, color => Assert.Equal(stops[^1][3..], color[3..]));
    }

    [Theory]
    [InlineData("Accounts/SignInView", "{Binding Heading}")]
    [InlineData("Profiles/ProfilePicker", "{Binding Heading}")]
    [InlineData("Home/HomeView", "{Binding Featured.Name}")]
    [InlineData("Home/HomeView", "{loc:Label Key=LibraryEmptyTitle}")]
    public void PageHeadingsRemainNavigable(string view, string title)
    {
        var heading = Assert.Single(Read(view).Descendants(), element => element.Attribute("Text")?.Value == title);
        Assert.Equal("Level1", EffectiveValue(heading, "AutomationProperties.HeadingLevel"));
    }

    [Fact]
    public void BothSignInLayoutsExposeTheUnmirroredWordmark()
    {
        var logos = Read("Accounts/SignInView").Descendants()
            .Where(item => item.Attribute("Source")?.Value == "ms-appx:///Assets/Wordmark.png").ToList();
        Assert.Equal(2, logos.Count);
        Assert.All(logos, logo =>
        {
            Assert.Equal("Nuvio", logo.Attribute("AutomationProperties.Name")?.Value);
            Assert.Equal("LeftToRight", logo.Attribute("FlowDirection")?.Value);
        });
    }

    [Theory]
    [InlineData("Email", "TextBox")]
    [InlineData("Password", "PasswordBox")]
    public void CredentialFieldsKeepNativeEditingWithPersistentAccessibleNames(string name, string kind)
    {
        var field = Control(Read("Accounts/SignInView"), name);
        Assert.Equal(kind, field.Name.LocalName);
        Assert.Equal("{StaticResource Auth" + kind + "}", field.Attribute("Style")?.Value);
        Assert.Equal("{loc:Label Key=ComposeAuth" + name + "}", field.Attribute("PlaceholderText")?.Value);
        Assert.Equal(field.Attribute("PlaceholderText")!.Value, field.Attribute("AutomationProperties.Name")?.Value);
        Assert.Equal("LeftToRight", field.Attribute("FlowDirection")?.Value);
        if (name == "Password") Assert.Equal("Hidden", field.Attribute("PasswordRevealMode")?.Value);
    }

    [Fact]
    public void AuthEditorKeepsTheNativeTextHostWithoutDuplicateActions()
    {
        var fields = Read("Accounts/AuthFields");
        var host = Control(fields, "ContentElement");
        Assert.Equal("ScrollViewer", host.Name.LocalName);
        Assert.Equal("False", host.Attribute("IsTabStop")?.Value);
        var placeholder = Control(fields, "PlaceholderTextContentPresenter");
        Assert.Equal("False", placeholder.Attribute("IsHitTestVisible")?.Value);
        Assert.Equal("{StaticResource MutedText}", placeholder.Attribute("Foreground")?.Value);
        var template = Assert.Single(host.Ancestors(), element => element.Name.LocalName == "ControlTemplate");
        Assert.DoesNotContain(template.Descendants(), element => element.Name.LocalName is "Button" or "ToggleButton" or "Border");
        Assert.Single(Read("Accounts/SignInView").Descendants(), item => item.Attribute("Click")?.Value == "Reveal");
    }

    [Fact]
    public void ServerEditorRetainsTheLocalizedLabelAndSignInFieldStyle()
    {
        var view = Read("Accounts/ServerConnectionDialog");
        var address = Control(view, "Address");
        Assert.Equal("{StaticResource AuthTextBox}", address.Attribute("Style")?.Value);
        Assert.Equal("{StaticResource AuthField}", address.Parent!.Attribute("Style")?.Value);
        Assert.Equal("{Binding ElementName=AddressLabel}", address.Attribute("AutomationProperties.LabeledBy")?.Value);
        Assert.Equal("LeftToRight", address.Attribute("FlowDirection")?.Value);
        Assert.Equal("Polite", Control(view, "Status").Attribute("AutomationProperties.LiveSetting")?.Value);
        Assert.Equal("RememberAccount", Control(view, "Remember").Attribute("AutomationProperties.AutomationId")?.Value);
    }

    [Theory]
    [InlineData("GroupName", "WindowsNewCollection")]
    [InlineData("FolderName", "WindowsNewFolder")]
    public void CollectionNameDoesNotDependOnTheCurrentInput(string name, string label)
    {
        var field = Control(Read("Home/CollectionDialog"), name);
        Assert.Equal("{loc:Label Key=" + label + "}", field.Attribute("Header")?.Value);
        Assert.Equal("{Binding Header, RelativeSource={RelativeSource Self}}",
            field.Attribute("AutomationProperties.Name")?.Value);
    }

    [Fact]
    public void DetailsLinkTheSynopsisToItsChangingCaption()
    {
        var details = Read("Details/DetailsView");
        var expand = Control(details, "Expand");
        var caption = Assert.Single(expand.Descendants(), element => element.Name.LocalName == "TextBlock");
        Assert.Equal("{Binding ElementName=" + caption.Attribute(Xaml + "Name")!.Value + "}",
            expand.Attribute("AutomationProperties.LabeledBy")?.Value);
    }

    [Fact]
    public void EpisodeChoicesHaveLocalizedNamesAndUseOnlyThePageScroller()
    {
        var details = Read("Details/DetailsView");
        Assert.Equal("{loc:Label Key=WindowsSeason}", Control(details, "Seasons").Attribute("AutomationProperties.Name")?.Value);
        Assert.Equal("{loc:Label Key=ComposePlayerEpisodes}", Control(details, "Cards").Attribute("AutomationProperties.Name")?.Value);
        Assert.Equal("Disabled", Control(details, "PageScroll").Attribute("HorizontalScrollMode")?.Value);
        Assert.DoesNotContain(Control(details, "Episodes").Descendants(), element =>
            element.Name.LocalName is "ComboBox" or "ScrollViewer" or "ListView");
    }

    [Fact]
    public void EpisodeActionsFollowGridOrderInBothReadingDirections()
    {
        var view = Read("Streams/StreamsView");
        var row = Control(view, "ChangeEpisode").Parent!;
        var actions = row.Elements().Where(element => element.Name.LocalName == "Button").ToArray();
        Assert.Equal(["ChangeEpisode", "Mark", "AutoPlay"], actions.Select(element => element.Attribute(Xaml + "Name")!.Value));
        Assert.All(actions, button => Assert.Null(button.Attribute("TabIndex")));
        var columns = actions.Select(action => (int?)action.Attribute("Grid.Column") ?? 0).ToArray();
        Assert.Equal(columns.Order(), columns);
    }
}
