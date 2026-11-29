#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.Frontend.Services;

internal interface IInteractiveFileOperationIdentity
{
    T RunAsInteractiveUser<T>(Func<T> action);
}

internal sealed record EmbeddedProbeHostPayload(ProbeHostArchitecture Architecture, byte[] Bytes);

/// <summary>Extracts and validates the embedded, non-elevated analysis helpers.</summary>
internal sealed class ProbeHostCacheService
{
    private const string ExecutableName = "ContextMenuMgr.ProbeHost.exe";
    private static readonly (ProbeHostArchitecture Architecture, string Name, ushort Machine)[] Architectures =
    [
        (ProbeHostArchitecture.X86, "x86", 0x014c),
        (ProbeHostArchitecture.X64, "x64", 0x8664),
        (ProbeHostArchitecture.Arm64, "arm64", 0xaa64)
    ];

    private readonly string _dataRoot;
    private readonly IInteractiveFileOperationIdentity _user;
    private readonly Dictionary<ProbeHostArchitecture, Payload> _payloads = [];

    private const uint FileReadAttributes = 0x0080;
    private const uint FileReadData = 0x0001;
    private const uint FileShareRead = 0x0001;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;

    private sealed class DirectoryLease : IDisposable
    {
        private readonly List<SafeFileHandle> _handles = [];

        public string ArchitectureDirectory { get; set; } = string.Empty;

        public void Add(SafeFileHandle handle) => _handles.Add(handle);

        public void Dispose()
        {
            foreach (var handle in _handles) handle.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    private sealed record Payload(string Name, byte[] Bytes, byte[] Hash, ushort Machine);

    public ProbeHostCacheService(string dataRoot, IInteractiveFileOperationIdentity user,
        IEnumerable<EmbeddedProbeHostPayload> payloads)
    {
        _dataRoot = Path.GetFullPath(dataRoot);
        _user = user;
        LoadPayloads(payloads);
    }

    public static ProbeHostCacheService FromEmbeddedResources(string dataRoot, IInteractiveFileOperationIdentity user)
    {
        var assembly = typeof(ProbeHostCacheService).Assembly;
        var payloads = new List<EmbeddedProbeHostPayload>();
        foreach (var (architecture, name, _) in Architectures)
        {
            using var stream = assembly.GetManifestResourceStream($"ContextMenuMgr.Frontend.ProbeHost.{name}.exe");
            if (stream is null) continue;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            payloads.Add(new EmbeddedProbeHostPayload(architecture, buffer.ToArray()));
        }
        return new ProbeHostCacheService(dataRoot, user, payloads);
    }

    public void Initialize()
    {
        foreach (var (architecture, payload) in _payloads)
        {
            try
            {
                _ = EnsureValid(architecture, payload, repair: true);
            }
            catch (Exception ex) when (IsRecoverableCacheFailure(ex))
            {
                FrontendDebugLog.Warning("ProbeHostCache", $"ProbeHost {payload.Name} is unavailable and may be retried next startup: {ex.Message}");
            }
        }
    }

    public string? ResolveVerifiedPath(ProbeHostArchitecture architecture)
    {
        if (!_payloads.TryGetValue(architecture, out var payload)) return null;
        try { return EnsureValid(architecture, payload, repair: false); }
        catch (Exception ex) when (IsRecoverableCacheFailure(ex))
        {
            FrontendDebugLog.Warning("ProbeHostCache", $"ProbeHost {payload.Name} failed its pre-launch verification: {ex.Message}");
            return null;
        }
    }

    private void LoadPayloads(IEnumerable<EmbeddedProbeHostPayload> payloads)
    {
        foreach (var payload in payloads)
        {
            var architecture = Architectures.FirstOrDefault(item => item.Architecture == payload.Architecture);
            if (architecture.Name is null || !TryGetMachine(payload.Bytes, out var machine) || machine != architecture.Machine)
                throw new InvalidDataException($"Embedded ProbeHost payload '{payload.Architecture}' has the wrong or invalid PE architecture.");
            if (!_payloads.TryAdd(payload.Architecture,
                    new Payload(architecture.Name, payload.Bytes.ToArray(), SHA256.HashData(payload.Bytes), machine)))
                throw new InvalidDataException($"The embedded ProbeHost payload set contains duplicate architecture '{payload.Architecture}'.");
        }
        if (_payloads.Count == 0) throw new InvalidDataException("The single-file build contains no embedded ProbeHost architecture.");
    }

    private string EnsureValid(ProbeHostArchitecture architecture, Payload payload, bool repair)
    {
        var directory = Path.Combine(_dataRoot, "ProbeHost", payload.Name);
        return _user.RunAsInteractiveUser(() =>
        {
            using var directories = EnsureDirectory(directory);
            var destination = Path.Combine(directories.ArchitectureDirectory, ExecutableName);
            if (TryValidateFile(directories.ArchitectureDirectory, destination, payload)) return destination;
            if (!repair) throw new InvalidDataException($"Cached ProbeHost {payload.Name} is missing or does not match the embedded executable.");

            var temporaryPath = Path.Combine(directories.ArchitectureDirectory, $".{ExecutableName}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                           64 * 1024, FileOptions.WriteThrough))
                {
                    output.Write(payload.Bytes);
                    output.Flush(flushToDisk: true);
                }

                if (!TryValidateFile(directories.ArchitectureDirectory, temporaryPath, payload))
                    throw new InvalidDataException($"New ProbeHost {payload.Name} failed hash or PE validation before replacement.");
                if (TryValidateFile(directories.ArchitectureDirectory, destination, payload)) return destination;
                File.Move(temporaryPath, destination, overwrite: true);
                if (!TryValidateFile(directories.ArchitectureDirectory, destination, payload))
                    throw new InvalidDataException($"Replaced ProbeHost {payload.Name} failed post-replacement validation.");
                return destination;
            }
            finally
            {
                try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        });
    }

    private DirectoryLease EnsureDirectory(string directory)
    {
        // InProcessBootstrap resolves only the specifically approved Scoop Data junction.
        // Pin each managed directory without write/delete sharing while paths are in use so
        // another process cannot mutate a checked parent or swap it for a link during replacement.
        var dataParentPath = Path.GetDirectoryName(_dataRoot)
            ?? throw new InvalidDataException("The verified Portable Data directory has no parent path.");
        var lease = new DirectoryLease();
        try
        {
            var dataParent = OpenPinnedDirectory(dataParentPath, followReparse: true);
            lease.Add(dataParent.Handle);
            var dataPath = Path.Combine(dataParent.FinalPath, Path.GetFileName(_dataRoot));
            RejectReparseOrDirectory(dataParent.FinalPath, dataPath, allowMissing: true, expectDirectory: true);
            Directory.CreateDirectory(dataPath);
            var data = OpenPinnedDirectory(dataPath);
            lease.Add(data.Handle);

            var probeHostRoot = Path.Combine(data.FinalPath, "ProbeHost");
            RejectReparseOrDirectory(data.FinalPath, probeHostRoot, allowMissing: true, expectDirectory: true);
            Directory.CreateDirectory(probeHostRoot);
            var probeHost = OpenPinnedDirectory(probeHostRoot);
            lease.Add(probeHost.Handle);

            var architectureDirectory = Path.Combine(probeHost.FinalPath, Path.GetFileName(directory));
            RejectReparseOrDirectory(probeHost.FinalPath, architectureDirectory, allowMissing: true, expectDirectory: true);
            Directory.CreateDirectory(architectureDirectory);
            var architecture = OpenPinnedDirectory(architectureDirectory);
            lease.Add(architecture.Handle);
            lease.ArchitectureDirectory = architecture.FinalPath;
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private static (SafeFileHandle Handle, string FinalPath) OpenPinnedDirectory(string path, bool followReparse = false)
    {
        var handle = CreateFile(path, FileReadAttributes, FileShareRead, IntPtr.Zero,
            OpenExisting, FileFlagBackupSemantics | (followReparse ? 0 : FileFlagOpenReparsePoint), IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error, $"Could not pin ProbeHost cache directory '{path}'.");
        }

        if (!GetFileInformationByHandle(handle, out var information))
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error, $"Could not inspect ProbeHost cache directory '{path}'.");
        }
        if ((information.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0
            || (information.FileAttributes & (uint)FileAttributes.Directory) == 0)
        {
            handle.Dispose();
            throw new IOException($"ProbeHost cache directory is a reparse point or has an unexpected type: {path}");
        }

        var finalPath = new System.Text.StringBuilder(32768);
        var length = GetFinalPathNameByHandle(handle, finalPath, (uint)finalPath.Capacity, 0);
        if (length == 0 || length >= finalPath.Capacity)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error, $"Could not resolve the pinned ProbeHost cache directory '{path}'.");
        }
        var resolvedPath = finalPath.ToString();
        if (resolvedPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            resolvedPath = @"\" + resolvedPath[8..];
        else if (resolvedPath.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase)
            && resolvedPath.Length > 5 && resolvedPath[5] == ':')
            resolvedPath = resolvedPath[4..];
        return (handle, resolvedPath);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, System.Text.StringBuilder path, uint length, uint flags);

    private static bool TryValidateFile(string directory, string path, Payload payload)
    {
        try
        {
            RejectReparseOrDirectory(directory, path, allowMissing: true);
            using var handle = CreateFile(path, FileReadData | FileReadAttributes, FileShareRead, IntPtr.Zero,
                OpenExisting, FileFlagOpenReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                if (error is ErrorFileNotFound or ErrorPathNotFound) return false;
                throw new Win32Exception(error, $"Could not open ProbeHost cache file '{path}' for verification.");
            }
            if (!GetFileInformationByHandle(handle, out var information))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not inspect ProbeHost cache file '{path}'.");
            if ((information.FileAttributes & ((uint)FileAttributes.ReparsePoint | (uint)FileAttributes.Directory)) != 0)
                throw new IOException($"ProbeHost cache file has an unexpected type: {path}");
            if (information.NumberOfLinks != 1)
                throw new IOException($"ProbeHost cache file has an unexpected hard link count: {path}");
            if ((((ulong)information.FileSizeHigh << 32) | information.FileSizeLow) != (ulong)payload.Bytes.Length)
                return false;

            using var stream = new FileStream(handle, FileAccess.Read);
            var bytes = new byte[payload.Bytes.Length];
            stream.ReadExactly(bytes);
            return CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), payload.Hash)
                && TryGetMachine(bytes, out var machine) && machine == payload.Machine;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static void RejectReparseOrDirectory(string parent, string path, bool allowMissing, bool expectDirectory = false)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) when (allowMissing) { return; }
        catch (DirectoryNotFoundException) when (allowMissing) { return; }

        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"ProbeHost cache path is a reparse point: {path}");
        var isDirectory = (attributes & FileAttributes.Directory) != 0;
        if (isDirectory != expectDirectory)
            throw new IOException($"ProbeHost cache path has an unexpected file type: {path}");
        var normalizedParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normalizedPath = Path.GetFullPath(path);
        if (!normalizedPath.StartsWith(normalizedParent, StringComparison.OrdinalIgnoreCase))
            throw new IOException("ProbeHost cache path escaped its fixed architecture directory.");
    }

    private static bool TryGetMachine(ReadOnlySpan<byte> bytes, out ushort machine)
    {
        machine = 0;
        if (bytes.Length < 0x40) return false;
        var offset = BitConverter.ToInt32(bytes.Slice(0x3c, sizeof(int)));
        if (offset <= 0 || offset > bytes.Length - 6 || BitConverter.ToUInt32(bytes.Slice(offset, sizeof(uint))) != 0x00004550)
            return false;
        machine = BitConverter.ToUInt16(bytes.Slice(offset + 4, sizeof(ushort)));
        return true;
    }

    private static bool IsRecoverableCacheFailure(Exception exception)
        => exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
            or SecurityException or Win32Exception or NotSupportedException;
}
#endif
