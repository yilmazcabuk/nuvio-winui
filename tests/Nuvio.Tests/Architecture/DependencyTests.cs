using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;

namespace Nuvio.Tests.Architecture;

public sealed class DependencyTests
{
    private static readonly string Root = FindSolutionDirectory();

    public static TheoryData<string, string[]> ProjectGraph => new()
    {
        { "Domain", [] },
        { "Application", ["Domain"] },
        { "Media", ["Application", "Domain"] },
        { "Infrastructure", ["Application", "Domain"] },
        { "Windows", ["Application", "Domain"] },
        { "Desktop", ["Domain", "Application", "Infrastructure", "Media", "Windows"] }
    };

    [Theory]
    [MemberData(nameof(ProjectGraph))]
    public void ProjectReferencesPointInward(string project, string[] allowed)
    {
        var name = "Nuvio." + project;
        var file = Path.Combine(Root, "src", name, name + ".csproj");
        var xml = XDocument.Load(file);
        foreach (var reference in xml.Descendants("ProjectReference"))
        {
            var dependency = Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value);
            Assert.Contains(dependency, allowed.Select(item => "Nuvio." + item));
        }

        if (project is "Domain" or "Application")
        {
            Assert.Empty(xml.Descendants("PackageReference"));
            Assert.Empty(xml.Descendants("FrameworkReference"));
        }

        if (project != "Desktop") Assert.Empty(xml.Descendants("UseWinUI"));
    }

    [Theory]
    [InlineData("Domain")]
    [InlineData("Application")]
    public void CoreCodeCannotReachPlatformAdapters(string project)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, $"Nuvio.{project}.dll"));
        using var assembly = new PEReader(file);
        var metadata = assembly.GetMetadataReader();
        string[] forbidden = ["System.Net", "System.Data", "System.Text.Json", "System.Xml",
            "System.Windows", "Microsoft.UI", "Windows", "Microsoft.Win32", "System.Diagnostics.Process"];
        foreach (var handle in metadata.TypeReferences)
        {
            var type = metadata.GetTypeReference(handle);
            var name = metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name);
            Assert.DoesNotContain(forbidden, ns => name == ns || name.StartsWith(ns + ".", StringComparison.Ordinal));
            if (name.StartsWith("System.IO.", StringComparison.Ordinal))
                Assert.True(name.EndsWith("Exception", StringComparison.Ordinal), $"Core cannot access {name}");
            if (name.StartsWith("Nuvio.", StringComparison.Ordinal))
                Assert.True(project == "Application" && name.StartsWith("Nuvio.Domain.", StringComparison.Ordinal), name);
        }

        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            var call = metadata.GetString(type.Name) + "." + metadata.GetString(member.Name);
            Assert.DoesNotContain(call, new[] { "TimeProvider.get_System", "DateTime.get_Now", "DateTime.get_UtcNow",
                "DateTimeOffset.get_Now", "DateTimeOffset.get_UtcNow", "Random.get_Shared" });
        }
    }

    private static string FindSolutionDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Nuvio.slnx"))) return directory.FullName;

        throw new DirectoryNotFoundException("Run architecture tests from the Nuvio checkout.");
    }
}
