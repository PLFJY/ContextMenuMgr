using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace ContextMenuMgr.PortableArtifactVerifier;

public sealed record BundleEntry(string Path, string Type, long Offset, long Size, long CompressedSize);

public sealed record DebugDirectoryObservation(string Type, int DataSize);

public sealed record ManagedAssemblyObservation(
    string Path,
    string Sha256,
    bool IsProductAssembly,
    string? InputSha256,
    bool? MatchesUnbundledInput,
    IReadOnlyList<DebugDirectoryObservation> DebugDirectory,
    IReadOnlyList<string> AssemblyReferences);

public sealed record ProbeHostObservation(
    string ResourceName,
    string Architecture,
    string Machine,
    long Bytes,
    string Sha256,
    string? NativeInputSha256,
    bool? MatchesNativeInput);

public sealed record PortableArtifactInventory(
    string SourceExecutable,
    string SourceSha256,
    long SourceBytes,
    string? FinalAsset,
    string? FinalAssetSha256,
    long? FinalAssetBytes,
    string? FinalAssetFileName,
    string RuntimeIdentifier,
    string DistributionMode,
    string ProductVersion,
    string Machine,
    uint BundleMajorVersion,
    string BundleId,
    IReadOnlyList<BundleEntry> Entries,
    IReadOnlyList<ManagedAssemblyObservation> ManagedAssemblies,
    IReadOnlyList<ProbeHostObservation> ProbeHosts,
    IReadOnlyList<string> ExpectedProbeHostArchitectures);

public static class PortableBundleInspector
{
    private static readonly byte[] BundleSignature =
    [
        0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38,
        0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
        0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18,
        0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae
    ];

    private const int MaximumBundleEntries = 100_000;
    private const long MaximumExecutableBytes = 512L * 1024 * 1024;
    private const long MaximumBundleEntryBytes = 256L * 1024 * 1024;
    private const long MaximumManagedEntriesBytes = 512L * 1024 * 1024;
    private const int MaximumEmbeddedResourceBytes = 128 * 1024 * 1024;
    private static readonly HashSet<string> ProductAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "ContextMenuManagerPlus.Portable.dll",
        "ContextMenuMgr.Core.dll",
        "ContextMenuMgr.Contracts.dll"
    };
    private static readonly HashSet<string> ForbiddenProjectionAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.Windows.SDK.NET",
        "WinRT.Runtime"
    };

    private static readonly HashSet<string> SupportedCultures = new(StringComparer.OrdinalIgnoreCase)
    {
        "en", "en-US", "zh", "zh-CN", "zh-TW", "zh-Hans", "zh-Hant"
    };

    public static PortableArtifactInventory Inspect(
        string executablePath,
        string publishDirectory,
        string runtimeIdentifier,
        string distributionMode,
        string version,
        string? unbundledInputDirectory = null,
        string? probeHostInputRoot = null,
        string? finalAssetPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(publishDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        runtimeIdentifier = NormalizeRid(runtimeIdentifier);
        if (distributionMode is not ("self-contained" or "framework-dependent"))
            throw new InvalidDataException($"Unsupported distribution mode '{distributionMode}'.");

        var exe = Path.GetFullPath(executablePath);
        var publishRoot = Path.GetFullPath(publishDirectory);
        if (!File.Exists(exe)) throw new FileNotFoundException("Portable executable was not found.", exe);
        if (!Directory.Exists(publishRoot)) throw new DirectoryNotFoundException(publishRoot);
        var executableLength = new FileInfo(exe).Length;
        if (executableLength <= 0 || executableLength > MaximumExecutableBytes)
            throw new InvalidDataException($"Portable executable length {executableLength} is outside the supported inspection limit.");

        var publishedFiles = Directory.EnumerateFiles(publishRoot, "*", SearchOption.AllDirectories)
            .Select(Path.GetFullPath).ToArray();
        var unexpectedSymbols = publishedFiles.Where(x => Path.GetExtension(x).Equals(".pdb", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (unexpectedSymbols.Length > 0)
            throw new InvalidDataException($"Portable publish directory contains unexpected symbol files: {string.Join(", ", unexpectedSymbols)}");
        if (publishedFiles.Length != 1 || !PathEquals(publishedFiles[0], exe) || !Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Portable publish directory must contain exactly the requested EXE. Found: {string.Join(", ", publishedFiles)}");

        var fileBytes = File.ReadAllBytes(exe);
        var machine = ReadPeMachine(fileBytes);
        var expectedMachine = ExpectedMachine(runtimeIdentifier);
        if (machine != expectedMachine)
            throw new InvalidDataException($"PE architecture mismatch for {runtimeIdentifier}: expected 0x{expectedMachine:X4}, found 0x{machine:X4}.");

        var productVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? string.Empty;
        if (!productVersion.StartsWith(version, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Product version '{productVersion}' does not match '{version}'.");

        var (bundleId, bundleVersion, headerOffset, entries) = ReadBundleManifest(fileBytes);
        ValidateBundleEntries(entries, runtimeIdentifier, distributionMode, headerOffset, fileBytes.LongLength);

        var entryByPath = entries.ToDictionary(x => x.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var required in new[] { "ContextMenuMgr.Contracts.dll", "ContextMenuMgr.Core.dll", "ContextMenuManagerPlus.Portable.dll" })
        {
            if (!entryByPath.ContainsKey(required)) throw new InvalidDataException($"Bundle is missing required managed entry '{required}'.");
            if (GetEntryType(entryByPath[required].Type) != 1) throw new InvalidDataException($"Required product entry '{required}' is not a managed Assembly bundle entry.");
        }

        var systemCore = entries.Any(x => Path.GetFileName(x.Path).Equals("System.Private.CoreLib.dll", StringComparison.OrdinalIgnoreCase));
        var presentation = entries.Any(x => Path.GetFileName(x.Path).Equals("PresentationFramework.dll", StringComparison.OrdinalIgnoreCase));
        if (distributionMode == "self-contained" && (!systemCore || !presentation))
            throw new InvalidDataException("SC bundle is missing required shared runtime entries.");
        if (distributionMode == "framework-dependent" && (systemCore || presentation))
            throw new InvalidDataException("FD bundle unexpectedly contains shared runtime entries.");

        var inputRoot = string.IsNullOrWhiteSpace(unbundledInputDirectory) ? null : Path.GetFullPath(unbundledInputDirectory);
        var managed = new List<ManagedAssemblyObservation>();
        var assemblyBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long totalManagedBytes = 0;
        foreach (var entry in entries.Where(x => GetEntryType(x.Type) == 1 && x.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
        {
            if (entry.Size > MaximumManagedEntriesBytes - totalManagedBytes)
                throw new InvalidDataException($"Managed bundle entries exceed the supported total inspection limit of {MaximumManagedEntriesBytes} bytes.");
            totalManagedBytes += entry.Size;
            var bytes = ReadEntry(fileBytes, entry);
            assemblyBytes.Add(entry.Path, bytes);
            var product = ProductAssemblies.Contains(Path.GetFileName(entry.Path));
            var debug = InspectManagedAssemblyDebugDirectory(bytes, entry.Path);
            ValidateProductAssemblyDebugDirectory(entry.Path, debug);
            var assemblyReferences = InspectManagedAssemblyReferences(bytes, entry.Path);
            ValidateNoForbiddenProjectionReferences(entry.Path, assemblyReferences);

            string? inputHash = null;
            bool? matchesInput = null;
            if (inputRoot is not null)
            {
                var inputPath = ResolveContainedInputPath(inputRoot, entry.Path);
                if (File.Exists(inputPath))
                {
                    inputHash = HashFile(inputPath);
                    matchesInput = inputHash.Equals(HashBytes(bytes), StringComparison.OrdinalIgnoreCase);
                    if (matchesInput == false)
                        throw new InvalidDataException($"Bundled assembly '{entry.Path}' differs from its unbundled input.");
                }
                else
                {
                    throw new FileNotFoundException($"Unbundled assembly input is missing for '{entry.Path}'.", inputPath);
                }
            }

            managed.Add(new ManagedAssemblyObservation(entry.Path, HashBytes(bytes), product, inputHash, matchesInput, debug, assemblyReferences));
        }

        var frontEndEntry = entryByPath["ContextMenuManagerPlus.Portable.dll"];
        var frontEndBytes = assemblyBytes.TryGetValue(frontEndEntry.Path, out var cached)
            ? cached
            : ReadEntry(fileBytes, frontEndEntry);
        ValidateCoreResources(assemblyBytes[entryByPath["ContextMenuMgr.Core.dll"].Path]);
        var probeHosts = ReadProbeHosts(frontEndBytes, runtimeIdentifier, probeHostInputRoot);
        ValidateRequiredResources(frontEndBytes, probeHosts);

        string? finalPath = null;
        string? finalHash = null;
        long? finalBytes = null;
        string? finalName = null;
        var sourceHash = HashBytes(fileBytes);
        if (!string.IsNullOrWhiteSpace(finalAssetPath))
        {
            finalPath = Path.GetFullPath(finalAssetPath);
            if (!File.Exists(finalPath)) throw new FileNotFoundException("Final versioned Portable asset is missing.", finalPath);
            finalHash = HashFile(finalPath);
            finalBytes = new FileInfo(finalPath).Length;
            finalName = Path.GetFileName(finalPath);
            var architectureLabel = runtimeIdentifier switch { "win-x86" => "x86", "win-x64" => "x64", "win-arm64" => "arm64", _ => throw new InvalidDataException("Unsupported Portable architecture.") };
            var expectedName = $"ContextMenuMgrPlus-{version}-{architectureLabel}-{distributionMode}-portable.exe";
            if (!finalName.Equals(expectedName, StringComparison.Ordinal))
                throw new InvalidDataException($"Final Portable asset filename '{finalName}' does not match expected '{expectedName}'.");
            if (!sourceHash.Equals(finalHash, StringComparison.OrdinalIgnoreCase) || finalBytes != fileBytes.LongLength)
                throw new InvalidDataException("Final versioned Portable asset is not byte-for-byte identical to the inspected publish executable.");
        }

        return new PortableArtifactInventory(
            exe, sourceHash, fileBytes.LongLength, finalPath, finalHash, finalBytes, finalName,
            runtimeIdentifier, distributionMode, productVersion, $"0x{machine:X4}", bundleVersion, bundleId,
            entries, managed.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToArray(),
            probeHosts.OrderBy(x => x.Architecture, StringComparer.Ordinal).ToArray(),
            ExpectedProbeHosts(runtimeIdentifier));
    }

    public static void ValidateBundleEntries(
        IReadOnlyList<BundleEntry> entries,
        string runtimeIdentifier,
        string distributionMode,
        long headerOffset = long.MaxValue,
        long fileLength = long.MaxValue)
    {
        if (entries.Count == 0) throw new InvalidDataException("Bundle manifest contains no entries.");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ranges = new List<(long Start, long End, string Path)>();
        foreach (var entry in entries)
        {
            var normalized = NormalizeEntryPath(entry.Path);
            if (!paths.Add(normalized)) throw new InvalidDataException($"Bundle contains duplicate entry path '{normalized}'.");
            var type = GetEntryType(entry.Type);
            if (type == 0) throw new InvalidDataException($"Bundle contains an unclassified entry '{entry.Path}'.");
            if (entry.Size <= 0 || entry.Size > MaximumBundleEntryBytes || entry.Offset < 0 || entry.CompressedSize < 0)
                throw new InvalidDataException($"Bundle entry '{entry.Path}' has invalid bounds.");
            var storedSize = entry.CompressedSize == 0 ? entry.Size : entry.CompressedSize;
            if (entry.Offset > fileLength || storedSize > fileLength - entry.Offset || entry.Offset + storedSize > headerOffset)
                throw new InvalidDataException($"Bundle entry '{entry.Path}' extends outside the payload region.");
            ranges.Add((entry.Offset, entry.Offset + storedSize, entry.Path));

            var leaf = Path.GetFileName(normalized);
            var ext = Path.GetExtension(leaf);
            if (ext.Length == 0 || ext.ToLowerInvariant() is not (".dll" or ".exe" or ".json"))
                throw new InvalidDataException($"Bundle contains an unexpected payload type '{normalized}'.");
            if (type == 5 || ext.Equals(".pdb", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Bundle contains an independent PDB entry '{normalized}'.");

            if (IsForbiddenProductPayload(leaf)) throw new InvalidDataException($"Bundle contains forbidden Service or TrayHost payload '{normalized}'.");
            if (IsForbiddenProjectionPayload(leaf)) throw new InvalidDataException($"Bundle contains forbidden Windows SDK projection payload '{normalized}'.");
            if (IsArchiveExtension(ext)) throw new InvalidDataException($"Bundle contains unexpected nested archive '{normalized}'.");
            if (IsForbiddenPersistentPayload(normalized)) throw new InvalidDataException($"Bundle contains persistent data or verification payload '{normalized}'.");
            if (leaf.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase) && !HasSupportedCultureRoot(normalized))
                throw new InvalidDataException($"Bundle contains unsupported or unscoped satellite assembly '{normalized}'.");
            if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase) && !IsRuntimeJsonName(leaf))
                throw new InvalidDataException($"Bundle contains unexpected JSON payload '{normalized}'.");
            if (ext.Equals(".log", StringComparison.OrdinalIgnoreCase) || ext.Equals(".trx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".jsonl", StringComparison.OrdinalIgnoreCase) || ext.Equals(".csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Bundle contains unexpected report or log payload '{normalized}'.");
        }

        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (var i = 1; i < ranges.Count; i++)
        {
            if (ranges[i].Start < ranges[i - 1].End)
                throw new InvalidDataException($"Bundle payload ranges overlap: '{ranges[i - 1].Path}' and '{ranges[i].Path}'.");
        }

        var pathsByLeaf = entries.Select(x => Path.GetFileName(x.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var required in new[] { "ContextMenuMgr.Contracts.dll", "ContextMenuMgr.Core.dll", "ContextMenuManagerPlus.Portable.dll" })
        {
            var match = entries.SingleOrDefault(x => Path.GetFileName(x.Path).Equals(required, StringComparison.OrdinalIgnoreCase));
            if (match is null) throw new InvalidDataException($"Bundle is missing required managed assembly '{required}'.");
            if (GetEntryType(match.Type) != 1) throw new InvalidDataException($"Required product entry '{required}' is not a managed Assembly bundle entry.");
        }

        var hasCoreLib = pathsByLeaf.Contains("System.Private.CoreLib.dll");
        var hasPresentation = pathsByLeaf.Contains("PresentationFramework.dll");
        if (distributionMode == "self-contained" && (!hasCoreLib || !hasPresentation))
            throw new InvalidDataException("SC bundle is missing required runtime entries.");
        if (distributionMode == "framework-dependent" && (hasCoreLib || hasPresentation))
            throw new InvalidDataException("FD bundle unexpectedly contains shared runtime entries.");

        _ = ExpectedProbeHosts(runtimeIdentifier);
    }

    public static string NormalizeEntryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("Bundle contains an empty entry path.");
        var normalized = path.Replace('\\', '/');
        if (normalized.StartsWith('/') || normalized.Contains(':') || normalized.Contains('\0'))
            throw new InvalidDataException($"Bundle entry path is rooted or malformed: '{path}'.");
        var segments = normalized.Split('/');
        if (segments.Any(x => x.Length == 0 || x is "." or ".."))
            throw new InvalidDataException($"Bundle entry path contains an empty or traversal segment: '{path}'.");
        if (normalized.Any(c => c < 32 || c is '*' or '?' or '"' or '<' or '>' or '|'))
            throw new InvalidDataException($"Bundle entry path contains an invalid character: '{path}'.");
        return normalized;
    }

    public static ushort ReadPeMachine(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 64 || BinaryPrimitives.ReadUInt16LittleEndian(bytes) != 0x5a4d)
            throw new InvalidDataException("Executable is missing a valid DOS header.");
        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes[0x3c..]);
        if (peOffset < 64 || peOffset > bytes.Length - 24 || BinaryPrimitives.ReadUInt32LittleEndian(bytes[peOffset..]) != 0x00004550)
            throw new InvalidDataException("Executable is missing a valid PE header.");
        try
        {
            using var pe = new PEReader(new MemoryStream(bytes.ToArray(), writable: false), PEStreamOptions.LeaveOpen);
            if (pe.PEHeaders.CoffHeader is null || pe.PEHeaders.PEHeader is null)
                throw new InvalidDataException("PE file does not contain complete COFF and optional headers.");
            return (ushort)pe.PEHeaders.CoffHeader.Machine;
        }
        catch (BadImageFormatException ex)
        {
            throw new InvalidDataException("Executable has malformed PE headers.", ex);
        }
    }

    public static void ValidateProbeHostSet(IReadOnlyList<ProbeHostObservation> observed, string runtimeIdentifier)
    {
        var expected = ExpectedProbeHosts(runtimeIdentifier);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var payload in observed)
        {
            if (!names.Add(payload.Architecture)) throw new InvalidDataException($"Duplicate ProbeHost architecture resource '{payload.Architecture}'.");
            var expectedMachine = ExpectedMachineForArchitecture(payload.Architecture);
            if (payload.Machine != $"0x{expectedMachine:X4}")
                throw new InvalidDataException($"ProbeHost resource '{payload.ResourceName}' machine mismatch: expected 0x{expectedMachine:X4}, found {payload.Machine}.");
            if (payload.Bytes <= 0 || !IsSha256(payload.Sha256))
                throw new InvalidDataException($"ProbeHost resource '{payload.ResourceName}' has invalid bytes or SHA-256.");
            if (payload.MatchesNativeInput == false)
                throw new InvalidDataException($"Embedded ProbeHost '{payload.ResourceName}' differs from its native build input.");
        }
        if (!names.SetEquals(expected))
            throw new InvalidDataException($"ProbeHost resource architecture set mismatch. Expected=[{string.Join(",", expected)}], observed=[{string.Join(",", names.OrderBy(x => x, StringComparer.Ordinal))}].");
    }

    private static (string BundleId, uint MajorVersion, long HeaderOffset, IReadOnlyList<BundleEntry> Entries) ReadBundleManifest(byte[] bytes)
    {
        var footerOffset = FindBundleFooter(bytes);
        var headerOffset = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(footerOffset - sizeof(long), sizeof(long)));
        if (headerOffset <= footerOffset + BundleSignature.Length || headerOffset >= bytes.LongLength)
            throw new InvalidDataException("Bundle marker contains an invalid manifest offset.");
        using var stream = new MemoryStream(bytes, writable: false);
        stream.Position = headerOffset;
        using var reader = new BinaryReader(stream, new UTF8Encoding(false, true), leaveOpen: true);
        try
        {
            var major = reader.ReadUInt32();
            var minor = reader.ReadUInt32();
            if (major is < 1 or > 6 || minor > 0) throw new InvalidDataException($"Unsupported bundle version {major}.{minor}.");
            var count = reader.ReadInt32();
            if (count < 1 || count > MaximumBundleEntries || count > stream.Length - stream.Position)
                throw new InvalidDataException($"Bundle manifest has invalid entry count {count}.");
            var bundleId = ReadBoundedString(reader, 128, "Bundle ID");
            if (string.IsNullOrWhiteSpace(bundleId) || bundleId.Length > 128) throw new InvalidDataException("Bundle ID is invalid.");
            if (major >= 2)
            {
                _ = reader.ReadInt64(); _ = reader.ReadInt64();
                _ = reader.ReadInt64(); _ = reader.ReadInt64();
                _ = reader.ReadUInt64();
            }

            var entries = new List<BundleEntry>(count);
            for (var i = 0; i < count; i++)
            {
                var offset = reader.ReadInt64();
                var size = reader.ReadInt64();
                var compressedSize = major >= 6 ? reader.ReadInt64() : 0;
                var type = reader.ReadByte();
                if (type > 5) throw new InvalidDataException($"Bundle entry {i} has unknown type {type}.");
                var path = ReadBoundedString(reader, 16 * 1024, "Bundle entry path");
                var normalizedPath = NormalizeEntryPath(path);
                entries.Add(new BundleEntry(normalizedPath, EntryTypeName(type), offset, size, compressedSize));
            }
            if (stream.Position > stream.Length) throw new InvalidDataException("Bundle manifest extends beyond the executable.");
            return (bundleId, major, headerOffset, entries);
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("Bundle manifest is truncated.", ex);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("Bundle manifest contains invalid UTF-8.", ex);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Bundle manifest contains an invalid length-prefixed string.", ex);
        }
    }

    private static string ReadBoundedString(BinaryReader reader, int maximumByteLength, string description)
    {
        var length = reader.Read7BitEncodedInt();
        if (length < 0 || length > maximumByteLength || length > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException($"{description} length is outside the supported bundle manifest limit.");
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private static int FindBundleFooter(byte[] bytes)
    {
        if (bytes.Length < BundleSignature.Length + sizeof(long)) throw new InvalidDataException("Executable has no single-file bundle footer.");
        for (var pos = bytes.Length - BundleSignature.Length; pos >= sizeof(long); pos--)
        {
            if (!bytes.AsSpan(pos, BundleSignature.Length).SequenceEqual(BundleSignature)) continue;
            var offset = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(pos - sizeof(long), sizeof(long)));
            if (offset > pos + BundleSignature.Length && offset < bytes.LongLength) return pos;
        }
        throw new InvalidDataException("Executable has no valid single-file bundle footer.");
    }

    private static byte[] ReadEntry(byte[] bundle, BundleEntry entry)
    {
        if (entry.Size <= 0 || entry.Size > MaximumBundleEntryBytes)
            throw new InvalidDataException($"Bundle entry '{entry.Path}' exceeds the supported inspection size.");
        var size = entry.CompressedSize == 0 ? entry.Size : entry.CompressedSize;
        if (size > int.MaxValue || size > bundle.LongLength || entry.Offset < 0 || entry.Offset > bundle.LongLength - size)
            throw new InvalidDataException($"Bundle entry '{entry.Path}' has an invalid payload range.");
        using var input = new MemoryStream(bundle, checked((int)entry.Offset), checked((int)size), writable: false);
        if (entry.CompressedSize == 0)
        {
            var result = new byte[checked((int)entry.Size)];
            input.ReadExactly(result);
            return result;
        }

        using var deflate = new DeflateStream(input, CompressionMode.Decompress, leaveOpen: false);
        var expectedLength = checked((int)entry.Size);
        var output = new byte[expectedLength];
        var written = 0;
        while (written < expectedLength)
        {
            var read = deflate.Read(output, written, expectedLength - written);
            if (read == 0) break;
            written += read;
        }
        if (written != expectedLength || deflate.ReadByte() != -1)
            throw new InvalidDataException($"Compressed bundle entry '{entry.Path}' does not expand to its declared size of {entry.Size} bytes.");
        return output;
    }

    public static IReadOnlyList<DebugDirectoryObservation> InspectManagedAssemblyDebugDirectory(byte[] bytes, string path)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            if (!pe.HasMetadata) throw new InvalidDataException($"Managed bundle entry '{path}' has no CLR metadata.");
            return pe.ReadDebugDirectory().Select(x => new DebugDirectoryObservation(x.Type.ToString(), x.DataSize)).ToArray();
        }
        catch (BadImageFormatException ex)
        {
            throw new InvalidDataException($"Managed bundle entry '{path}' is not a valid managed PE.", ex);
        }
    }

    public static IReadOnlyList<string> InspectManagedAssemblyReferences(byte[] bytes, string path)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            if (!pe.HasMetadata) throw new InvalidDataException($"Managed bundle entry '{path}' has no CLR metadata.");
            var metadata = pe.GetMetadataReader();
            return metadata.AssemblyReferences
                .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (BadImageFormatException ex)
        {
            throw new InvalidDataException($"Managed bundle entry '{path}' has malformed assembly references.", ex);
        }
    }

    public static void ValidateNoForbiddenProjectionReferences(string path, IReadOnlyList<string> references)
    {
        var forbidden = references.FirstOrDefault(ForbiddenProjectionAssemblies.Contains);
        if (forbidden is not null)
            throw new InvalidDataException($"Managed assembly '{path}' has forbidden Windows SDK projection reference '{forbidden}'.");
    }

    public static void ValidateProductAssemblyDebugDirectory(string path, IReadOnlyList<DebugDirectoryObservation> entries)
    {
        if (ProductAssemblies.Contains(Path.GetFileName(path)) && entries.Any(x => x.Type == "EmbeddedPortablePdb"))
            throw new InvalidDataException($"Product assembly '{path}' contains an embedded Portable PDB.");
    }

    private static IReadOnlyList<ProbeHostObservation> ReadProbeHosts(byte[] frontEndBytes, string rid, string? nativeInputRoot)
    {
        using var pe = new PEReader(new MemoryStream(frontEndBytes, writable: false));
        if (!pe.HasMetadata || pe.PEHeaders.CorHeader is null) throw new InvalidDataException("Portable Frontend entry is not a managed PE.");
        var metadata = pe.GetMetadataReader();
        var probeResources = metadata.ManifestResources
            .Select(h => metadata.GetManifestResource(h))
            .Select(r => (Resource: r, Name: metadata.GetString(r.Name)))
            .Where(x => x.Name.Contains("ProbeHost", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var observations = new List<ProbeHostObservation>();
        foreach (var resource in probeResources)
        {
            if (!resource.Resource.Implementation.IsNil) throw new InvalidDataException($"ProbeHost resource '{resource.Name}' is linked instead of embedded.");
            var resourceData = ReadManifestResource(pe, resource.Resource.Offset);
            byte[]? nativeBytes = null;
            if (!string.IsNullOrWhiteSpace(nativeInputRoot))
            {
                var match = System.Text.RegularExpressions.Regex.Match(resource.Name,
                    "^ContextMenuMgr\\.Frontend\\.ProbeHost\\.(x86|x64|arm64)\\.exe$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                if (!match.Success) throw new InvalidDataException($"Unrecognized ProbeHost resource name '{resource.Name}'.");
                var architecture = match.Groups[1].Value.ToLowerInvariant();
                var nativePath = Path.Combine(Path.GetFullPath(nativeInputRoot), architecture, "ContextMenuMgr.ProbeHost.exe");
                if (!File.Exists(nativePath)) throw new FileNotFoundException($"Native ProbeHost build input is missing for {architecture}.", nativePath);
                nativeBytes = File.ReadAllBytes(nativePath);
            }
            observations.Add(InspectProbeHostResource(resource.Name, resourceData, nativeBytes));
        }
        ValidateProbeHostSet(observations, rid);
        return observations;
    }

    public static ProbeHostObservation InspectProbeHostResource(string resourceName, byte[] bytes, byte[]? expectedNativeBytes = null)
    {
        var match = System.Text.RegularExpressions.Regex.Match(resourceName,
            "^ContextMenuMgr\\.Frontend\\.ProbeHost\\.(x86|x64|arm64)\\.exe$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success) throw new InvalidDataException($"Unrecognized ProbeHost resource name '{resourceName}'.");
        if (bytes.Length == 0) throw new InvalidDataException($"ProbeHost resource '{resourceName}' is empty.");
        var architecture = match.Groups[1].Value.ToLowerInvariant();
        var machine = ReadPeMachine(bytes);
        var expectedMachine = ExpectedMachineForArchitecture(architecture);
        if (machine != expectedMachine)
            throw new InvalidDataException($"ProbeHost resource '{resourceName}' has PE machine 0x{machine:X4}, expected 0x{expectedMachine:X4}.");
        var hash = HashBytes(bytes);
        var nativeHash = expectedNativeBytes is null ? null : HashBytes(expectedNativeBytes);
        bool? matchesInput = nativeHash is null ? null : nativeHash.Equals(hash, StringComparison.OrdinalIgnoreCase);
        if (matchesInput == false) throw new InvalidDataException($"Embedded ProbeHost '{resourceName}' differs from its native build input.");
        return new ProbeHostObservation(resourceName, architecture, $"0x{machine:X4}", bytes.LongLength, hash, nativeHash, matchesInput);
    }

    private static byte[] ReadManifestResource(PEReader pe, long offset)
    {
        var resourceDirectory = pe.PEHeaders.CorHeader!.ResourcesDirectory;
        if (resourceDirectory.RelativeVirtualAddress == 0 || offset < 0 || offset > int.MaxValue) throw new InvalidDataException("Managed PE resource directory is missing or invalid.");
        var block = pe.GetSectionData(resourceDirectory.RelativeVirtualAddress);
        var all = block.GetContent();
        if (offset > all.Length - sizeof(int)) throw new InvalidDataException("Managed resource offset is outside its resource directory.");
        var length = BinaryPrimitives.ReadInt32LittleEndian(all.AsSpan(checked((int)offset), sizeof(int)));
        if (length <= 0 || length > MaximumEmbeddedResourceBytes || length > all.Length - offset - sizeof(int))
            throw new InvalidDataException("Managed resource has an invalid or unsupported length prefix.");
        return all.AsSpan(checked((int)offset + sizeof(int)), length).ToArray();
    }

    private static void ValidateRequiredResources(byte[] frontEndBytes, IReadOnlyList<ProbeHostObservation> probeHosts)
    {
        using var pe = new PEReader(new MemoryStream(frontEndBytes, writable: false));
        var metadata = pe.GetMetadataReader();
        var names = metadata.ManifestResources.Select(h => metadata.GetString(metadata.GetManifestResource(h).Name)).ToArray();
        foreach (var name in new[]
        {
            "ContextMenuMgr.Frontend.Resources.Strings.resources",
            "ContextMenuMgr.Frontend.Resources.EnhanceMenusDic.xml",
            "ContextMenuMgr.Frontend.Resources.DetailedEditDic.xml",
            "ContextMenuMgr.Frontend.Notices.GPL-3.0-only.txt",
            "ContextMenuMgr.Frontend.Notices.nlohmann-json-LICENSE.MIT"
        })
        {
            if (names.Count(x => x.Equals(name, StringComparison.Ordinal)) != 1)
                throw new InvalidDataException($"Portable Frontend must contain exactly one embedded resource named '{name}'.");
        }
        if (probeHosts.Count == 0) throw new InvalidDataException("Portable Frontend has no embedded ProbeHost resources.");
    }

    private static void ValidateCoreResources(byte[] coreBytes)
    {
        using var pe = new PEReader(new MemoryStream(coreBytes, writable: false));
        if (!pe.HasMetadata) throw new InvalidDataException("Portable Core entry has no managed metadata.");
        var metadata = pe.GetMetadataReader();
        const string required = "ContextMenuMgr.Core.Resources.GuidInfosDic.ini";
        var count = metadata.ManifestResources.Count(h => metadata.GetString(metadata.GetManifestResource(h).Name).Equals(required, StringComparison.Ordinal));
        if (count != 1) throw new InvalidDataException($"Portable Core must contain exactly one embedded resource named '{required}'.");
    }

    private static int GetEntryType(string type)
    {
        if (byte.TryParse(type, out var value) && value <= 5) return value;
        return type switch
        {
            "Unknown" => 0,
            "Assembly" => 1,
            "NativeBinary" => 2,
            "DepsJson" => 3,
            "RuntimeConfigJson" => 4,
            "Symbols" => 5,
            _ => throw new InvalidDataException($"Unknown bundle entry type '{type}'.")
        };
    }

    private static string EntryTypeName(byte type) => type switch
    {
        0 => "Unknown",
        1 => "Assembly",
        2 => "NativeBinary",
        3 => "DepsJson",
        4 => "RuntimeConfigJson",
        5 => "Symbols",
        _ => throw new InvalidDataException($"Unknown bundle entry type '{type}'.")
    };

    private static bool IsForbiddenProductPayload(string leaf)
    {
        var name = Path.GetFileNameWithoutExtension(leaf);
        return new[] { "ContextMenuManagerPlus.Service", "ContextMenuMgr.Backend", "ContextMenuManagerPlus.TrayHost", "ContextMenuMgr.TrayHost" }
            .Any(forbidden => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsForbiddenProjectionPayload(string leaf) =>
        leaf.Equals("Microsoft.Windows.SDK.NET.dll", StringComparison.OrdinalIgnoreCase)
        || leaf.Equals("WinRT.Runtime.dll", StringComparison.OrdinalIgnoreCase);

    private static bool IsArchiveExtension(string extension) => extension.ToLowerInvariant() is ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".nupkg" or ".msi" or ".cab";

    private static bool IsForbiddenPersistentPayload(string path)
    {
        var forbiddenSegments = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Data", "Logs", "Log", "Cache", "Caches", "Backups", "Quarantine", "Migration", "Migrations", "Verification", "Evidence", "artifacts", "GeneratedPrograms", "MenuListCache"
        };
        return path.Split('/').Any(forbiddenSegments.Contains)
            || Path.GetExtension(path).Equals(".log", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(path).Equals(".bak", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(path).Equals(".trx", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasSupportedCultureRoot(string path)
    {
        var segments = path.Split('/');
        return segments.Length >= 2 && SupportedCultures.Contains(segments[0]);
    }

    private static bool IsRuntimeJsonName(string leaf) => leaf.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)
        || leaf.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)
        || leaf.EndsWith(".runtimeconfig.dev.json", StringComparison.OrdinalIgnoreCase);

    private static string ResolveContainedInputPath(string root, string relativePath)
    {
        var combined = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Bundle entry escaped its input directory.");
        return combined;
    }

    private static string NormalizeRid(string rid) => rid.ToLowerInvariant() switch
    {
        "win-x86" => "win-x86",
        "win-x64" => "win-x64",
        "win-arm64" => "win-arm64",
        _ => throw new InvalidDataException($"Unsupported Windows RID '{rid}'.")
    };

    private static string[] ExpectedProbeHosts(string rid) => NormalizeRid(rid) switch
    {
        "win-x86" => ["x86"],
        "win-x64" => ["x86", "x64"],
        "win-arm64" => ["x86", "x64", "arm64"],
        _ => throw new InvalidDataException($"Unsupported Windows RID '{rid}'.")
    };

    private static ushort ExpectedMachine(string rid) => NormalizeRid(rid) switch
    {
        "win-x86" => 0x014c,
        "win-x64" => 0x8664,
        "win-arm64" => 0xaa64,
        _ => throw new InvalidDataException($"Unsupported Windows RID '{rid}'.")
    };

    private static ushort ExpectedMachineForArchitecture(string architecture) => architecture switch
    {
        "x86" => 0x014c,
        "x64" => 0x8664,
        "arm64" => 0xaa64,
        _ => throw new InvalidDataException($"Unknown ProbeHost architecture '{architecture}'.")
    };

    private static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);
    private static string HashBytes(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static string HashFile(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    private static bool PathEquals(string left, string right) => string.Equals(left.TrimEnd(Path.DirectorySeparatorChar), right.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
}
