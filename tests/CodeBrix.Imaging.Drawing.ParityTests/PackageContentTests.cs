using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Guards what the three packages ship. Each is built by a packaging-only project that folds two
/// assemblies into one package (the projects are referenced by this test project so a test build
/// packs them); these tests open the newest package each produced and check its files and its
/// declared dependencies - in particular that the Skia package carries the SVG assembly, depends
/// on CodeBrix.SvgParse and on exactly the SkiaSharp version CodeBrix.Platform locks, and brings
/// nothing else Skia-related (no HarfBuzz); and that the GraphicsCore package depends on
/// CodeBrix.GraphicsCore instead of SkiaSharp, and on no platform package (the application adds
/// the one with the native libraries).
/// </summary>
public class PackageContentTests
{
    private const string SkiaPackageId = "CodeBrix.Imaging.Drawing.ApacheLicenseForever";

    private const string NoSkiaPackageId = "CodeBrix.Imaging.Drawing.NoSkia.ApacheLicenseForever";

    private const string GraphicsCorePackageId = "CodeBrix.Imaging.Drawing.GraphicsCore.ApacheLicenseForever";

    private static string SourceDirectory([CallerFilePath] string thisFilePath = null)
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(thisFilePath))), "src");

    private static string NewestPackage(string projectFolder, string packageId)
    {
        string bin = Path.Combine(SourceDirectory(), projectFolder, "bin");
        FileInfo newest = Directory.Exists(bin)
            ? new DirectoryInfo(bin).GetFiles(packageId + ".1.*.nupkg", SearchOption.AllDirectories)
                .OrderByDescending(file => file.LastWriteTimeUtc).FirstOrDefault()
            : null;
        Assert.True(newest != null, $"No {packageId} package under {bin} - build the solution (it packs).");
        return newest.FullName;
    }

    private static (List<string> Entries, Dictionary<string, string> Dependencies) Read(string packagePath)
    {
        using ZipArchive archive = ZipFile.OpenRead(packagePath);
        List<string> entries = archive.Entries.Select(entry => entry.FullName).ToList();
        ZipArchiveEntry nuspec = archive.Entries.Single(entry => entry.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using Stream stream = nuspec.Open();
        XDocument document = XDocument.Load(stream);
        var dependencies = document.Descendants().Where(element => element.Name.LocalName == "dependency")
            .ToDictionary(element => (string)element.Attribute("id"), element => (string)element.Attribute("version"));
        return (entries, dependencies);
    }

    private static string ReadText(string packagePath, string entryName)
    {
        using ZipArchive archive = ZipFile.OpenRead(packagePath);
        using var reader = new StreamReader(archive.GetEntry(entryName).Open());
        return reader.ReadToEnd();
    }

    [Theory]
    [InlineData("CodeBrix.Imaging.Drawing.Package", SkiaPackageId)]
    [InlineData("CodeBrix.Imaging.Drawing.NoSkia.Package", NoSkiaPackageId)]
    [InlineData("CodeBrix.Imaging.Drawing.GraphicsCore.Package", GraphicsCorePackageId)]
    public void package_carries_the_agent_readme_written_for_it(string projectFolder, string packageId)
    {
        //Arrange
        string package = NewestPackage(projectFolder, packageId);

        //Act
        string firstLines = string.Join("\n", ReadText(package, "AGENT-README.txt").Split('\n').Take(6));

        //Assert - each package's guide names that package in its title block, and no other package
        firstLines.Should().Contain(packageId);
        foreach (string other in new[] { SkiaPackageId, NoSkiaPackageId, GraphicsCorePackageId }.Where(id => id != packageId))
        {
            firstLines.Should().NotContain(other);
        }
    }

    [Fact]
    public void The_skia_package_carries_the_svg_assembly_and_only_the_expected_dependencies()
    {
        //Arrange
        string package = NewestPackage("CodeBrix.Imaging.Drawing.Package", SkiaPackageId);

        //Act
        (List<string> entries, Dictionary<string, string> dependencies) = Read(package);

        //Assert
        entries.Should().Contain("lib/net10.0/CodeBrix.Imaging.Drawing.dll", "lib/net10.0/CodeBrix.Imaging.Drawing.xml",
            "lib/net10.0/CodeBrix.Imaging.Drawing.Svg.dll", "lib/net10.0/CodeBrix.Imaging.Drawing.Svg.xml",
            "AGENT-README.txt", "README.md", "THIRD-PARTY-NOTICES.txt", "icon-codebrix-128.png");
        entries.Where(entry => entry.StartsWith("lib/", StringComparison.Ordinal)).Should().HaveCount(4);
        dependencies.Keys.OrderBy(id => id, StringComparer.Ordinal).Should().Equal(
            "CodeBrix.Imaging.ApacheLicenseForever", "CodeBrix.PolygonTools.MitLicenseForever",
            "CodeBrix.SvgParse.MsplLicenseForever", "SkiaSharp");
        dependencies["SkiaSharp"].Should().Be("4.159.0");
        dependencies["CodeBrix.SvgParse.MsplLicenseForever"].Should().Be("1.0.353.1380");
        entries.Any(entry => entry.Contains("HarfBuzz", StringComparison.OrdinalIgnoreCase)).Should().BeFalse();
        dependencies.Keys.Any(id => id.Contains("HarfBuzz", StringComparison.OrdinalIgnoreCase)).Should().BeFalse();
    }

    [Fact]
    public void The_noskia_package_carries_its_svg_assembly_and_no_skia_dependency()
    {
        //Arrange
        string package = NewestPackage("CodeBrix.Imaging.Drawing.NoSkia.Package", NoSkiaPackageId);

        //Act
        (List<string> entries, Dictionary<string, string> dependencies) = Read(package);

        //Assert
        entries.Should().Contain("lib/net10.0/CodeBrix.Imaging.Drawing.NoSkia.dll", "lib/net10.0/CodeBrix.Imaging.Drawing.NoSkia.Svg.dll");
        dependencies["CodeBrix.SvgParse.MsplLicenseForever"].Should().Be("1.0.353.1380");
        dependencies.Keys.Any(id => id.Contains("Skia", StringComparison.OrdinalIgnoreCase)
            || id.Contains("HarfBuzz", StringComparison.OrdinalIgnoreCase)).Should().BeFalse();
    }

    [Fact]
    public void The_graphicscore_package_carries_its_svg_assembly_and_depends_on_graphicscore_not_skiasharp()
    {
        //Arrange
        string package = NewestPackage("CodeBrix.Imaging.Drawing.GraphicsCore.Package", GraphicsCorePackageId);

        //Act
        (List<string> entries, Dictionary<string, string> dependencies) = Read(package);

        //Assert
        entries.Should().Contain("lib/net10.0/CodeBrix.Imaging.Drawing.GraphicsCore.dll", "lib/net10.0/CodeBrix.Imaging.Drawing.GraphicsCore.xml",
            "lib/net10.0/CodeBrix.Imaging.Drawing.GraphicsCore.Svg.dll", "lib/net10.0/CodeBrix.Imaging.Drawing.GraphicsCore.Svg.xml",
            "AGENT-README.txt", "README.md", "THIRD-PARTY-NOTICES.txt", "icon-codebrix-128.png");
        entries.Where(entry => entry.StartsWith("lib/", StringComparison.Ordinal)).Should().HaveCount(4);
        entries.Should().NotContain(entry => entry.StartsWith("runtimes/", StringComparison.Ordinal));
        dependencies.Keys.OrderBy(id => id, StringComparer.Ordinal).Should().Equal(
            "CodeBrix.GraphicsCore.ApacheLicenseForever", "CodeBrix.Imaging.ApacheLicenseForever",
            "CodeBrix.PolygonTools.MitLicenseForever", "CodeBrix.SvgParse.MsplLicenseForever");
        dependencies["CodeBrix.SvgParse.MsplLicenseForever"].Should().Be("1.0.353.1380");
    }

    [Fact]
    public void The_three_packages_declare_the_same_shared_dependencies_at_the_same_versions()
    {
        //Arrange
        Dictionary<string, string> skia = Read(NewestPackage("CodeBrix.Imaging.Drawing.Package", SkiaPackageId)).Dependencies;
        Dictionary<string, string> noSkia = Read(NewestPackage("CodeBrix.Imaging.Drawing.NoSkia.Package", NoSkiaPackageId)).Dependencies;
        Dictionary<string, string> graphicsCore = Read(NewestPackage("CodeBrix.Imaging.Drawing.GraphicsCore.Package", GraphicsCorePackageId)).Dependencies;

        //Act + Assert - what the NoSkia package depends on, every flavour depends on, at one version
        foreach ((string id, string version) in noSkia)
        {
            skia[id].Should().Be(version);
            graphicsCore[id].Should().Be(version);
        }
    }

    [Theory]
    [InlineData("CodeBrix.Imaging.Drawing.Package", SkiaPackageId)]
    [InlineData("CodeBrix.Imaging.Drawing.NoSkia.Package", NoSkiaPackageId)]
    [InlineData("CodeBrix.Imaging.Drawing.GraphicsCore.Package", GraphicsCorePackageId)]
    public void package_carries_no_font_or_test_asset(string projectFolder, string packageId)
    {
        //Arrange
        string package = NewestPackage(projectFolder, packageId);
        string[] fontExtensions = { ".ttf", ".otf", ".ttc", ".woff", ".woff2" };

        //Act
        (List<string> entries, _) = Read(package);

        //Assert - fonts (and their licence files) are test and sample assets only
        entries.Should().NotContain(entry => fontExtensions.Any(extension => entry.EndsWith(extension, StringComparison.OrdinalIgnoreCase)));
        entries.Should().NotContain(entry => Path.GetFileName(entry).StartsWith("OFL", StringComparison.OrdinalIgnoreCase));
        entries.Should().NotContain(entry => entry.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            || entry.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
    }
}
