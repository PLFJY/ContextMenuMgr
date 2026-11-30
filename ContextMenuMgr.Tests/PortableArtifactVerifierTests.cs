using ContextMenuMgr.PortableArtifactVerifier;
using ContextMenuMgr.PortableArtifactVerifier.TestFixtures;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Xunit;

namespace ContextMenuMgr.Tests.Build;

public sealed class PortableArtifactVerifierTests
{
    [Theory]
    [InlineData("win-x86", "self-contained")]
    [InlineData("win-x86", "framework-dependent")]
    [InlineData("win-x64", "self-contained")]
    [InlineData("win-x64", "framework-dependent")]
    [InlineData("win-arm64", "self-contained")]
    [InlineData("win-arm64", "framework-dependent")]
    public void AcceptsExpectedArchitectureAndDistributionEntries(string rid, string mode)
    {
        var entries = RequiredEntries(mode);
        PortableBundleInspector.ValidateBundleEntries(entries, rid, mode);
    }

    [Theory]
    [InlineData("Symbols", "opaque.bin")]
    [InlineData("NativeBinary", "debug.pdb")]
    public void RejectsIndependentSymbols(string type, string path)
    {
        var entries = RequiredEntries("framework-dependent");
        entries.Add(new BundleEntry(path, type, 50, 1, 0));
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateBundleEntries(entries, "win-x64", "framework-dependent"));
    }

    [Theory]
    [InlineData("ContextMenuManagerPlus.Service.dll")]
    [InlineData("ContextMenuManagerPlus.TrayHost.resources.dll")]
    [InlineData("en-GB/ContextMenuMgr.Frontend.resources.dll")]
    [InlineData("loose-payload")]
    [InlineData("Data/frontend-settings.json")]
    [InlineData("reports/build.trx")]
    public void RejectsHostSatellitePersistentOrReportPayloads(string path)
    {
        var entries = RequiredEntries("framework-dependent");
        entries.Add(new BundleEntry(path, "NativeBinary", 50, 1, 0));
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateBundleEntries(entries, "win-x64", "framework-dependent"));
    }

    [Fact]
    public void RejectsMissingProductAssembly()
    {
        var entries = RequiredEntries("framework-dependent");
        entries.RemoveAll(x => x.Path == "ContextMenuMgr.Core.dll");
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateBundleEntries(entries, "win-x64", "framework-dependent"));
    }

    [Theory]
    [InlineData("Microsoft.Windows.SDK.NET.dll")]
    [InlineData("WinRT.Runtime.dll")]
    public void RejectsStandaloneWinRtProjectionPayloads(string name)
    {
        var entries = RequiredEntries("framework-dependent");
        entries.Add(new BundleEntry(name, "Assembly", 50, 1, 0));

        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateBundleEntries(
            entries, "win-x64", "framework-dependent"));
    }

    [Fact]
    public void RejectsManagedAssemblyReferencesToWinRtProjectionAssemblies()
    {
        var bytes = File.ReadAllBytes(typeof(ForbiddenProjectionReferenceFixture).Assembly.Location);
        var references = PortableBundleInspector.InspectManagedAssemblyReferences(bytes, "fixture.dll");

        Assert.Contains("Microsoft.Windows.SDK.NET", references, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("WinRT.Runtime", references, StringComparer.OrdinalIgnoreCase);
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateNoForbiddenProjectionReferences(
            "ContextMenuMgr.Core.dll", references));
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateNoForbiddenProjectionReferences(
            "ThirdParty.Library.dll", references));
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateNoForbiddenProjectionReferences(
            "ThirdParty.Library.dll", ["WinRT.Runtime"]));
        PortableBundleInspector.ValidateNoForbiddenProjectionReferences("ThirdParty.Library.dll", ["System.Runtime"]);
    }

    [Theory]
    [InlineData("../escape.dll")]
    [InlineData("/rooted.dll")]
    [InlineData("a//b.dll")]
    [InlineData("C:/drive.dll")]
    public void RejectsMalformedEntryPaths(string path)
    {
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.NormalizeEntryPath(path));
    }

    [Fact]
    public void RejectsCaseInsensitiveDuplicatePaths()
    {
        var entries = RequiredEntries("framework-dependent");
        entries.Add(new BundleEntry("contextmenumgr.core.dll", "Assembly", 50, 1, 0));
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateBundleEntries(entries, "win-x64", "framework-dependent"));
    }

    [Fact]
    public void RejectsBundleEntryOutsideSupportedInspectionSize()
    {
        var entries = RequiredEntries("framework-dependent");
        entries.Add(new BundleEntry("large.dll", "Assembly", 5, 256L * 1024 * 1024 + 1, 0));

        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateBundleEntries(
            entries, "win-x64", "framework-dependent"));
    }

    [Fact]
    public void RejectsCompressedEntryThatExpandsPastItsDeclaredSize()
    {
        var method = typeof(PortableBundleInspector).GetMethod("ReadEntry", BindingFlags.NonPublic | BindingFlags.Static)!;
        byte[] compressed;
        using (var buffer = new MemoryStream())
        {
            using (var deflate = new DeflateStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
                deflate.Write(Encoding.UTF8.GetBytes("payload exceeds declared length"));
            compressed = buffer.ToArray();
        }

        var entry = new BundleEntry("payload.dll", "Assembly", 0, 8, compressed.Length);
        var invocation = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, [compressed, entry]));

        Assert.IsType<InvalidDataException>(invocation.InnerException);
    }

    [Fact]
    public void RejectsOverlappingAndOutOfFileBundlePayloadRanges()
    {
        var overlapping = RequiredEntries("framework-dependent");
        overlapping[1] = overlapping[1] with { Offset = overlapping[0].Offset };
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateBundleEntries(
            overlapping, "win-x64", "framework-dependent"));

        var outside = RequiredEntries("framework-dependent");
        outside[0] = outside[0] with { Offset = long.MaxValue };
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateBundleEntries(
            outside, "win-x64", "framework-dependent", headerOffset: 100, fileLength: 100));
    }

    [Fact]
    public void RejectsEmbeddedPdbOnlyForProductAssemblies()
    {
        var bytes = File.ReadAllBytes(typeof(EmbeddedPdbFixture).Assembly.Location);
        var pdb = PortableBundleInspector.InspectManagedAssemblyDebugDirectory(bytes, "ContextMenuMgr.Core.dll");
        Assert.Contains(pdb, x => x.Type == "EmbeddedPortablePdb");
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateProductAssemblyDebugDirectory("ContextMenuMgr.Core.dll", pdb));
        PortableBundleInspector.ValidateProductAssemblyDebugDirectory("ThirdParty.Library.dll", pdb);
    }

    [Fact]
    public void ValidatesProbeHostResourceNameArchitectureAndInputHash()
    {
        var machine = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "where.exe");
        var bytes = File.ReadAllBytes(machine);
        var architecture = PortableBundleInspector.ReadPeMachine(bytes) switch
        {
            0x014C => "x86",
            0x8664 => "x64",
            0xAA64 => "arm64",
            var value => throw new InvalidDataException($"Unexpected test host executable machine 0x{value:X4}.")
        };
        var observation = PortableBundleInspector.InspectProbeHostResource($"ContextMenuMgr.Frontend.ProbeHost.{architecture}.exe", bytes, bytes);
        Assert.Equal(architecture, observation.Architecture);
        Assert.True(observation.MatchesNativeInput);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(), observation.Sha256);

        var differentArchitecture = architecture == "x64" ? "x86" : "x64";
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.InspectProbeHostResource("ProbeHost.x64.exe", bytes));
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.InspectProbeHostResource($"ContextMenuMgr.Frontend.ProbeHost.{architecture}.exe", bytes, [.. bytes, 0]));
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.InspectProbeHostResource($"ContextMenuMgr.Frontend.ProbeHost.{differentArchitecture}.exe", bytes));
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.InspectProbeHostResource($"ContextMenuMgr.Frontend.ProbeHost.{architecture}.exe", [0x4d, 0x5a, 0x00]));
    }

    [Theory]
    [InlineData("win-x86", new[] { "x86" })]
    [InlineData("win-x64", new[] { "x86", "x64" })]
    [InlineData("win-arm64", new[] { "x86", "x64", "arm64" })]
    public void RequiresExactProbeHostArchitectureSet(string rid, string[] architectures)
    {
        var observations = architectures.Select(ProbeHost).ToArray();
        PortableBundleInspector.ValidateProbeHostSet(observations, rid);
        Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateProbeHostSet(observations[..^1], rid));
        if (rid == "win-x86")
            Assert.Throws<InvalidDataException>(() => PortableBundleInspector.ValidateProbeHostSet([.. observations, ProbeHost("x64")], rid));
    }

    private static ProbeHostObservation ProbeHost(string architecture)
    {
        var machine = architecture switch { "x86" => "0x014C", "x64" => "0x8664", "arm64" => "0xAA64", _ => throw new ArgumentOutOfRangeException(nameof(architecture)) };
        return new ProbeHostObservation($"ContextMenuMgr.Frontend.ProbeHost.{architecture}.exe", architecture, machine, 1, new string('A', 64), null, null);
    }

    private static List<BundleEntry> RequiredEntries(string mode)
    {
        var entries = new List<BundleEntry>
        {
            new("ContextMenuMgr.Contracts.dll", "Assembly", 0, 1, 0),
            new("ContextMenuMgr.Core.dll", "Assembly", 1, 1, 0),
            new("ContextMenuManagerPlus.Portable.dll", "Assembly", 2, 1, 0)
        };
        if (mode == "self-contained")
        {
            entries.Add(new BundleEntry("System.Private.CoreLib.dll", "Assembly", 3, 1, 0));
            entries.Add(new BundleEntry("PresentationFramework.dll", "Assembly", 4, 1, 0));
        }
        return entries;
    }
}
