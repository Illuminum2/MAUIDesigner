using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Xunit;

namespace MauiDesigner.VisualStudio.Tests
{
    /// <summary>
    /// Checks the private gallery registration that lets Visual Studio's Extensions > Updates
    /// offer new releases (docs/RELEASES.md).
    /// </summary>
    /// <remarks>
    /// A wrong URL or a pkgdef that is not packed fails silently: the extension installs and
    /// works, and simply never hears about a new version. Packaging itself needs the VSSDK on
    /// Windows, so this checks the inputs the VSSDK packs from.
    /// </remarks>
    public sealed class ExtensionGalleryTests
    {
        private const string PkgdefName = "ExtensionGallery.pkgdef";
        private const string FeedUrl =
            "https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/vs-gallery.atom";

        private static readonly XNamespace Vsx = "http://schemas.microsoft.com/developer/vsx-schema/2011";
        private static readonly XNamespace VsxDesign = "http://schemas.microsoft.com/developer/vsx-schema-design/2011";

        [Fact]
        public void The_manifest_declares_the_pkgdef_as_a_package_asset()
        {
            var manifest = XDocument.Load(Path.Combine(ExtensionDirectory(), "source.extension.vsixmanifest"));

            var asset = manifest.Root!.Element(Vsx + "Assets")!.Elements(Vsx + "Asset")
                .SingleOrDefault(element => element.Attribute("Path")?.Value == PkgdefName);

            Assert.True(asset is not null, $"source.extension.vsixmanifest has no asset for {PkgdefName}.");
            Assert.Equal("Microsoft.VisualStudio.VsPackage", asset!.Attribute("Type")?.Value);
            Assert.Equal("File", asset.Attribute(VsxDesign + "Source")?.Value);
        }

        [Fact]
        public void The_project_packs_the_pkgdef_into_the_vsix()
        {
            var project = XDocument.Load(Path.Combine(ExtensionDirectory(), "MauiDesigner.VisualStudio.csproj"));

            var item = project.Descendants()
                .SingleOrDefault(element => element.Name.LocalName == "Content"
                                            && element.Attribute("Include")?.Value == PkgdefName);

            Assert.True(item is not null, $"MauiDesigner.VisualStudio.csproj has no Content item for {PkgdefName}.");
            Assert.Equal(
                "true",
                item!.Elements().SingleOrDefault(child => child.Name.LocalName == "IncludeInVSIX")?.Value.Trim());
        }

        [Fact]
        public void The_pkgdef_registers_the_release_feed_as_an_atom_gallery()
        {
            var lines = File.ReadAllLines(Path.Combine(ExtensionDirectory(), PkgdefName))
                .Select(line => line.Trim())
                .Where(line => line.Length > 0 && !line.StartsWith(";", StringComparison.Ordinal))
                .ToList();

            var key = Regex.Match(
                lines[0],
                @"^\[\$RootKey\$\\ExtensionManager\\Repositories\\\{(?<guid>[0-9a-fA-F-]{36})\}\]$");
            Assert.True(key.Success, $"Unexpected key: {lines[0]}");

            var values = lines.Skip(1).ToDictionary(
                line => line.Substring(0, line.IndexOf('=')),
                line => line.Substring(line.IndexOf('=') + 1));
            Assert.Equal($"\"{FeedUrl}\"", values["@"]);
            Assert.Equal("\"Atom Feed\"", values["\"Protocol\""]);
            Assert.Matches(@"^dword:[0-9a-fA-F]{8}$", values["\"Priority\""]);
            Assert.Equal("\"MAUI Designer\"", values["\"DisplayName\""]);
            Assert.Equal(5, lines.Count);

            // The repository key is the gallery's identity; reusing a GUID of the package,
            // the editor factory or a tool window would merge unrelated registry keys.
            var gallery = Guid.Parse(key.Groups["guid"].Value);
            var otherGuids = Directory.EnumerateFiles(ExtensionDirectory(), "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                               && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}")
                    .Cast<Match>()
                    .Select(match => Guid.Parse(match.Value)));
            Assert.DoesNotContain(gallery, otherGuids);
        }

        [Fact]
        public void The_feed_url_is_the_one_the_release_contract_publishes()
        {
            var releases = File.ReadAllText(Path.Combine(RepositoryDirectory(), "docs", "RELEASES.md"));

            Assert.Contains(FeedUrl, releases);
        }

        private static string ExtensionDirectory() => Path.Combine(RepositoryDirectory(), "hosts", "visualstudio");

        private static string RepositoryDirectory()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MauiDesigner.slnx")))
            {
                directory = directory.Parent;
            }

            Assert.True(directory is not null, "Could not locate the repository root from the test output path.");
            return directory!.FullName;
        }
    }
}
