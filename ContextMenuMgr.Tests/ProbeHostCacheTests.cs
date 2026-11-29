#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using ContextMenuMgr.Frontend.Services;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class ProbeHostCacheTests
{
    private sealed class DirectFileIdentity : IInteractiveFileOperationIdentity
    {
        public T RunAsInteractiveUser<T>(Func<T> action) => action();
    }

    private sealed class FailFirstFileIdentity : IInteractiveFileOperationIdentity
    {
        private int _calls;

        public T RunAsInteractiveUser<T>(Func<T> action)
        {
            if (Interlocked.Increment(ref _calls) == 1)
                throw new Win32Exception(5, "Controlled interactive-token failure.");
            return action();
        }
    }

    [Fact]
    public void EmbeddedPayloadsExtractAndUnchangedFilesAreReused()
    {
        var root = CreateRoot();
        try
        {
            var cache = ProbeHostCacheService.FromEmbeddedResources(root, new DirectFileIdentity());
            cache.Initialize();

            var assembly = typeof(ProbeHostCacheService).Assembly;
            var resources = assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("ContextMenuMgr.Frontend.ProbeHost.", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(resources);
            foreach (var resource in resources)
            {
                var architecture = resource.Split('.')[3];
                var expectedPath = Path.Combine(root, "ProbeHost", architecture, "ContextMenuMgr.ProbeHost.exe");
                Assert.True(File.Exists(expectedPath));
                Assert.Equal(expectedPath, cache.ResolveVerifiedPath(architecture switch
                {
                    "x86" => ProbeHostArchitecture.X86,
                    "x64" => ProbeHostArchitecture.X64,
                    "arm64" => ProbeHostArchitecture.Arm64,
                    _ => ProbeHostArchitecture.Unknown
                }));
            }

            var cachedFile = Directory.GetFiles(Path.Combine(root, "ProbeHost"), "ContextMenuMgr.ProbeHost.exe", SearchOption.AllDirectories)[0];
            var marker = DateTime.UtcNow.AddDays(-2);
            File.SetLastWriteTimeUtc(cachedFile, marker);
            cache.Initialize();
            Assert.Equal(marker, File.GetLastWriteTimeUtc(cachedFile));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void MissingAndCorruptedPayloadsAreRepairedFromTheEmbeddedBytes()
    {
        var root = CreateRoot();
        try
        {
            var payload = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x51));
            var cache = CreateCache(root, payload);
            cache.Initialize();
            var path = Path.Combine(root, "ProbeHost", "x64", "ContextMenuMgr.ProbeHost.exe");
            File.Delete(path);
            cache.Initialize();
            Assert.Equal(payload.Bytes, File.ReadAllBytes(path));

            File.WriteAllBytes(path, [1, 2, 3, 4]);
            cache.Initialize();
            Assert.Equal(payload.Bytes, File.ReadAllBytes(path));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void ChangedEmbeddedBytesReplaceAnOutdatedCacheAtomically()
    {
        var root = CreateRoot();
        try
        {
            var oldPayload = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x61));
            CreateCache(root, oldPayload).Initialize();
            var newPayload = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x72));
            CreateCache(root, newPayload).Initialize();
            Assert.Equal(newPayload.Bytes, File.ReadAllBytes(Path.Combine(root, "ProbeHost", "x64", "ContextMenuMgr.ProbeHost.exe")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void FailedReplacementPreservesThePreviouslyExtractedBinary()
    {
        var root = CreateRoot();
        var path = Path.Combine(root, "ProbeHost", "x64", "ContextMenuMgr.ProbeHost.exe");
        try
        {
            var original = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x35));
            CreateCache(root, original).Initialize();
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);

            var updated = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x46));
            var updatedCache = CreateCache(root, updated);
            updatedCache.Initialize();

            Assert.Equal(original.Bytes, File.ReadAllBytes(path));
            Assert.Null(updatedCache.ResolveVerifiedPath(ProbeHostArchitecture.X64));
            Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally
        {
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            TryDelete(root);
        }
    }

    [Fact]
    public void WrongArchitectureAndInvalidPayloadsAreRejectedBeforeWriting()
    {
        var root = CreateRoot();
        try
        {
            Assert.Throws<InvalidDataException>(() => CreateCache(root,
                new EmbeddedProbeHostPayload(ProbeHostArchitecture.X86, CreatePe(0x8664, 0x1))));
            Assert.Throws<InvalidDataException>(() => CreateCache(root,
                new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, [1, 2, 3])));
            Assert.False(Directory.Exists(Path.Combine(root, "ProbeHost")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void OneInvalidDestinationDoesNotStopOtherArchitectureExtraction()
    {
        var root = CreateRoot();
        try
        {
            var x86 = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X86, CreatePe(0x014c, 0x11));
            var x64 = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x22));
            Directory.CreateDirectory(Path.Combine(root, "ProbeHost", "x86", "ContextMenuMgr.ProbeHost.exe"));
            var cache = CreateCache(root, x86, x64);
            cache.Initialize();

            Assert.Null(cache.ResolveVerifiedPath(ProbeHostArchitecture.X86));
            Assert.True(File.Exists(Path.Combine(root, "ProbeHost", "x64", "ContextMenuMgr.ProbeHost.exe")));
            Assert.Null(cache.ResolveVerifiedPath(ProbeHostArchitecture.Arm64));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void HardLinkedDestinationIsRejectedWithoutReplacingEitherName()
    {
        var root = CreateRoot();
        try
        {
            var existing = CreatePe(0x8664, 0x11);
            var replacement = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x22));
            var original = Path.Combine(root, "control.bin");
            var directory = Directory.CreateDirectory(Path.Combine(root, "ProbeHost", "x64"));
            var destination = Path.Combine(directory.FullName, "ContextMenuMgr.ProbeHost.exe");
            File.WriteAllBytes(original, existing);
            if (!CreateHardLink(destination, original, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the NTFS hard link fixture.");

            var cache = CreateCache(root, replacement);
            cache.Initialize();

            Assert.Null(cache.ResolveVerifiedPath(ProbeHostArchitecture.X64));
            Assert.Equal(existing, File.ReadAllBytes(original));
            Assert.Equal(existing, File.ReadAllBytes(destination));
            Assert.Empty(Directory.EnumerateFiles(directory.FullName, "*.tmp"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string linkPath, string existingPath, IntPtr securityAttributes);

    [Fact]
    public void InteractiveTokenFailureForOneArchitectureDoesNotStopOtherArchitectures()
    {
        var root = CreateRoot();
        try
        {
            var x86 = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X86, CreatePe(0x014c, 0x31));
            var x64 = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x42));
            var cache = new ProbeHostCacheService(root, new FailFirstFileIdentity(), [x86, x64]);

            cache.Initialize();

            Assert.False(File.Exists(Path.Combine(root, "ProbeHost", "x86", "ContextMenuMgr.ProbeHost.exe")));
            Assert.Equal(x64.Bytes, File.ReadAllBytes(Path.Combine(root, "ProbeHost", "x64", "ContextMenuMgr.ProbeHost.exe")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task ConcurrentInitializationLeavesOneCompleteVerifiedPayload()
    {
        var root = CreateRoot();
        try
        {
            var payload = new EmbeddedProbeHostPayload(ProbeHostArchitecture.X64, CreatePe(0x8664, 0x4a));
            var cache = CreateCache(root, payload);

            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(cache.Initialize)));

            var path = Path.Combine(root, "ProbeHost", "x64", "ContextMenuMgr.ProbeHost.exe");
            Assert.Equal(payload.Bytes, File.ReadAllBytes(path));
            Assert.Equal(path, cache.ResolveVerifiedPath(ProbeHostArchitecture.X64));
            Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static ProbeHostCacheService CreateCache(string root, params EmbeddedProbeHostPayload[] payloads)
        => new(root, new DirectFileIdentity(), payloads);

    private static byte[] CreatePe(ushort machine, byte marker)
    {
        var bytes = new byte[96];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x3c, sizeof(int)), 0x40);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x40, sizeof(uint)), 0x00004550);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x44, sizeof(ushort)), machine);
        bytes[^1] = marker;
        return bytes;
    }

    private static string CreateRoot()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ProbeHost Cache 测试", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDelete(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
#endif
