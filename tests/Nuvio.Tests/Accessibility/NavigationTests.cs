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

    [Theory]
    [InlineData("Accounts/SignInView", "{Binding Heading}")]
    [InlineData("Profiles/ProfilePicker", "{Binding Heading}")]
    [InlineData("Home/HomeView", "{Binding Featured.Name}")]
    [InlineData("Home/HomeView", "{loc:Label Key=LibraryEmptyTitle}")]
    public void PageHeadingsRemainNavigable(string view, string title)
    {
        var heading = Assert.Single(Read(view).Descendants(), element => element.Attribute("Text")?.Value == title);
        Assert.Equal("Level1", heading.Attribute("AutomationProperties.HeadingLevel")?.Value);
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

    [Fact]
    public void CollectionNameDoesNotDependOnTheCurrentInput()
    {
        var field = Control(Read("Home/CollectionDialog"), "Label");
        Assert.False(string.IsNullOrWhiteSpace(field.Attribute("PlaceholderText")?.Value));
        Assert.Equal("{Binding PlaceholderText, RelativeSource={RelativeSource Self}}",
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
        var shuffle = Control(details, "ShuffleButton");
        var text = Assert.Single(shuffle.Descendants(), element => element.Name.LocalName == "TextBlock");
        Assert.Equal(text.Attribute("Text")!.Value, shuffle.Attribute("AutomationProperties.Name")?.Value);
        Assert.Equal("{loc:Label Key=ComposePlayerEpisodes}", Control(details, "Cards").Attribute("AutomationProperties.Name")?.Value);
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
