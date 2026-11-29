#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
using System.Reflection;
using System.Xml.Linq;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class PortableEmbeddedResourceTests
{
    [Fact]
    public void EmbeddedRuleDictionariesRetainTheSourceDefinitionsAndLoadThroughTheCatalog()
    {
        var assembly = typeof(RuleDictionaryCatalogService).Assembly;
        using var enhance = assembly.GetManifestResourceStream("ContextMenuMgr.Frontend.Resources.EnhanceMenusDic.xml");
        using var detailed = assembly.GetManifestResourceStream("ContextMenuMgr.Frontend.Resources.DetailedEditDic.xml");
        Assert.NotNull(enhance);
        Assert.NotNull(detailed);
        var enhanceBytes = ReadAll(enhance!);
        var detailedBytes = ReadAll(detailed!);

        var sourceRoot = FindRepositoryRoot();
        Assert.Equal(File.ReadAllBytes(Path.Combine(sourceRoot, "ContextMenuMgr.Frontend", "Resources", "EnhanceMenusDic.xml")), enhanceBytes);
        Assert.Equal(File.ReadAllBytes(Path.Combine(sourceRoot, "ContextMenuMgr.Frontend", "Resources", "DetailedEditDic.xml")), detailedBytes);
        Assert.NotEmpty(XDocument.Load(new MemoryStream(enhanceBytes)).Root!.Elements("Group"));
        Assert.NotEmpty(XDocument.Load(new MemoryStream(detailedBytes)).Root!.Elements("Group"));

        var settings = new FrontendSettingsService(null, Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
        var catalog = new RuleDictionaryCatalogService(new LocalizationService(settings), portableUser: null);
        Assert.NotEmpty(catalog.LoadEnhanceMenuGroups());
        Assert.NotEmpty(catalog.LoadDetailedEditGroups());
    }

    [Fact]
    public void EmbeddedGuidMetadataIsReadByItsOwningCoreAssembly()
    {
        var assembly = typeof(GuidMetadataCatalog).Assembly;
        using var embedded = assembly.GetManifestResourceStream("ContextMenuMgr.Core.Resources.GuidInfosDic.ini");
        Assert.NotNull(embedded);
        Assert.Equal(File.ReadAllBytes(Path.Combine(FindRepositoryRoot(), "ContextMenuMgr.Core", "Resources", "GuidInfosDic.ini")), ReadAll(embedded!));

        var (path, index) = GuidMetadataCatalog.GetIconLocation(new Guid("20d04fe0-3aea-1069-a2d8-08002b30309d"));
        Assert.EndsWith("imageres.dll", path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(-109, index);
    }

    [Fact]
    public void ExternalDictionaryFilesCannotOverrideTheEmbeddedDefinitions()
    {
        var assembly = typeof(RuleDictionaryCatalogService).Assembly;
        var resourceDirectory = Path.Combine(AppContext.BaseDirectory, "Resources");
        var enhancePath = Path.Combine(resourceDirectory, "EnhanceMenusDic.xml");
        var detailedPath = Path.Combine(resourceDirectory, "DetailedEditDic.xml");
        var originalEnhance = File.Exists(enhancePath) ? File.ReadAllBytes(enhancePath) : null;
        var originalDetailed = File.Exists(detailedPath) ? File.ReadAllBytes(detailedPath) : null;
        const string marker = "UNTRUSTED_EXTERNAL_OVERRIDE";

        try
        {
            Directory.CreateDirectory(resourceDirectory);
            using var enhanceStream = assembly.GetManifestResourceStream("ContextMenuMgr.Frontend.Resources.EnhanceMenusDic.xml");
            using var detailedStream = assembly.GetManifestResourceStream("ContextMenuMgr.Frontend.Resources.DetailedEditDic.xml");
            Assert.NotNull(enhanceStream);
            Assert.NotNull(detailedStream);

            var enhanceDocument = XDocument.Load(enhanceStream!);
            var enhanceGroup = new XElement(enhanceDocument.Root!.Elements("Group").First());
            enhanceGroup.Elements("Text").Remove();
            enhanceGroup.AddFirst(new XElement("Text", new XAttribute("Value", marker)));
            enhanceDocument.Root.Add(enhanceGroup);
            enhanceDocument.Save(enhancePath);

            var detailedDocument = XDocument.Load(detailedStream!);
            var detailedGroup = new XElement(detailedDocument.Root!.Elements("Group").First());
            detailedGroup.Elements("Text").Remove();
            detailedGroup.AddFirst(new XElement("Text", new XAttribute("Value", marker)));
            detailedDocument.Root.Add(detailedGroup);
            detailedDocument.Save(detailedPath);

            var settings = new FrontendSettingsService(null, Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
            var catalog = new RuleDictionaryCatalogService(new LocalizationService(settings), portableUser: null);
            Assert.DoesNotContain(catalog.LoadEnhanceMenuGroups(), group => group.Title == marker);
            Assert.DoesNotContain(catalog.LoadDetailedEditGroups(), group => group.Title == marker);
        }
        finally
        {
            RestoreFile(enhancePath, originalEnhance);
            RestoreFile(detailedPath, originalDetailed);
            if (Directory.Exists(resourceDirectory) && !Directory.EnumerateFileSystemEntries(resourceDirectory).Any())
                Directory.Delete(resourceDirectory);
        }
    }

    [Fact]
    public void ProbeHostExecutablesAndLicenseNoticesAreEmbeddedInStableResources()
    {
        var assembly = typeof(RuleDictionaryCatalogService).Assembly;
        var names = assembly.GetManifestResourceNames();
        Assert.Contains("ContextMenuMgr.Frontend.ProbeHost.x86.exe", names);
        Assert.Contains("ContextMenuMgr.Frontend.ProbeHost.x64.exe", names);
        Assert.Contains("ContextMenuMgr.Frontend.Notices.GPL-3.0-only.txt", names);
        Assert.Contains("ContextMenuMgr.Frontend.Notices.nlohmann-json-LICENSE.MIT", names);

        using var gpl = assembly.GetManifestResourceStream("ContextMenuMgr.Frontend.Notices.GPL-3.0-only.txt");
        using var mit = assembly.GetManifestResourceStream("ContextMenuMgr.Frontend.Notices.nlohmann-json-LICENSE.MIT");
        Assert.NotNull(gpl);
        Assert.NotNull(mit);
        var sourceRoot = FindRepositoryRoot();
        Assert.Equal(File.ReadAllBytes(Path.Combine(sourceRoot, "LICENSE")), ReadAll(gpl!));
        Assert.Equal(File.ReadAllBytes(Path.Combine(sourceRoot, "ContextMenuMgr.ProbeHost", "third_party", "nlohmann", "nlohmann-json-LICENSE.MIT")), ReadAll(mit!));
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void RestoreFile(string path, byte[]? original)
    {
        if (original is null)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }
        File.WriteAllBytes(path, original);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ContextMenuMgr.slnx"))) return directory.FullName;
        }
        throw new DirectoryNotFoundException("Could not find the ContextMenuMgr source tree for embedded-resource equivalence tests.");
    }
}
#endif
