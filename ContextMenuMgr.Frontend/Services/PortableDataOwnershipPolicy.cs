#if CONTEXTMENUMGR_IN_PROCESS
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ContextMenuMgr.Frontend.Services;

internal enum PortableDataIdentityComparison { Same, Different, Uncertain }

internal static class PortableDataOwnershipPolicy
{
    public static string? ResolveScoopPersistenceTarget(string dataDirectoryPath)
    {
        try
        {
            var dataDirectory = new DirectoryInfo(Path.GetFullPath(dataDirectoryPath));
            if (!dataDirectory.Exists || (dataDirectory.Attributes & FileAttributes.ReparsePoint) == 0)
                return null;

            // Scoop lays out <root>/apps/<package>/<version>/Data and persists
            // it at <root>/persist/<package>/Data. Accept only the two current
            // package identities and require the resolved link to match exactly.
            var packageDirectory = dataDirectory.Parent?.Parent;
            var appsDirectory = packageDirectory?.Parent;
            if (packageDirectory is null || !string.Equals(appsDirectory?.Name, "apps", StringComparison.OrdinalIgnoreCase)
                || (!string.Equals(packageDirectory.Name, "contextmenumgrplus", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(packageDirectory.Name, "contextmenumgrplus-beta", StringComparison.OrdinalIgnoreCase)))
                return null;

            var scoopRoot = appsDirectory!.Parent;
            if (scoopRoot is null) return null;
            var expectedTarget = Path.GetFullPath(Path.Combine(scoopRoot.FullName, "persist", packageDirectory.Name, "Data"));
            var target = dataDirectory.ResolveLinkTarget(returnFinalTarget: true);
            if (target is null || !string.Equals(Path.GetFullPath(target.FullName), expectedTarget, StringComparison.OrdinalIgnoreCase))
                return null;

            // Only the version's Data entry may be a reparse point; persistence
            // parents must be ordinary directories.
            for (var current = new DirectoryInfo(expectedTarget); current is not null; current = current.Parent)
            {
                if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0) return null;
                if (string.Equals(Path.GetFullPath(current.FullName), Path.GetFullPath(scoopRoot.FullName), StringComparison.OrdinalIgnoreCase))
                    return expectedTarget;
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public static PortableDataIdentityComparison Compare(string left, string right)
    {
        var fullLeft = Path.TrimEndingDirectorySeparator(Path.GetFullPath(left));
        var fullRight = Path.TrimEndingDirectorySeparator(Path.GetFullPath(right));
        if (string.Equals(fullLeft, fullRight, StringComparison.OrdinalIgnoreCase))
            return PortableDataIdentityComparison.Same;

        var leftIdentity = ResolveDirectory(fullLeft);
        var rightIdentity = ResolveDirectory(fullRight);
        if (leftIdentity is not { } leftDirectory || rightIdentity is not { } rightDirectory)
            return PortableDataIdentityComparison.Uncertain;
        return leftDirectory.Volume == rightDirectory.Volume
            && leftDirectory.FileIndex == rightDirectory.FileIndex
            && string.Equals(leftDirectory.MissingSuffix, rightDirectory.MissingSuffix, StringComparison.OrdinalIgnoreCase)
            ? PortableDataIdentityComparison.Same
            : PortableDataIdentityComparison.Different;
    }

    private static (uint Volume, ulong FileIndex, string MissingSuffix)? ResolveDirectory(string path)
    {
        const uint backupSemantics = 0x02000000;
        const uint openReparsePoint = 0x00200000;
        var missing = new Stack<string>();
        while (true)
        {
            using var handle = CreateFile(path, 0x0080, 7, IntPtr.Zero, 3, backupSemantics, IntPtr.Zero);
            if (!handle.IsInvalid)
            {
                if (!GetFileInformationByHandle(handle, out var info)
                    || (info.FileAttributes & (uint)FileAttributes.Directory) == 0)
                    return null;
                return (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow,
                    string.Join(Path.DirectorySeparatorChar, missing));
            }
            if (Marshal.GetLastWin32Error() is not (2 or 3)) return null;

            // Distinguish a missing child from a dangling link or an actual
            // object that could not be resolved. Walk to the nearest existing
            // parent so aliases also compare correctly before Data is created.
            using var entry = CreateFile(path, 0x0080, 7, IntPtr.Zero, 3, backupSemantics | openReparsePoint, IntPtr.Zero);
            if (!entry.IsInvalid || Marshal.GetLastWin32Error() is not (2 or 3)) return null;
            var parent = Path.GetDirectoryName(path);
            if (parent is null) return null;
            missing.Push(Path.GetFileName(path));
            path = parent;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation info);
}
#endif
