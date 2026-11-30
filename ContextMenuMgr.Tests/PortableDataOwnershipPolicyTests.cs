#if CONTEXTMENUMGR_IN_PROCESS
using ContextMenuMgr.Frontend.Services;
using System.Diagnostics;
using System.Text;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class PortableDataOwnershipPolicyTests
{
    [Fact]
    public void PhysicalDirectoryIdentityDetectsAliases()
    {
        var root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-DataIdentity-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "persist", "Data");
        var package = Path.Combine(root, "apps", "contextmenumgrplus", "current");
        try
        {
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(package);
            var alias = Path.Combine(package, "Data");
            Directory.CreateSymbolicLink(alias, data);

            Assert.Equal(PortableDataIdentityComparison.Same, PortableDataOwnershipPolicy.Compare(data, alias));
            Assert.Equal(PortableDataIdentityComparison.Same,
                PortableDataOwnershipPolicy.Compare(data + Path.DirectorySeparatorChar, data));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void IndependentPortableAndInstallerDataRootsRemainDistinct()
    {
        var root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-DataIdentity-" + Guid.NewGuid().ToString("N"));
        var portable = Path.Combine(root, "portable", "Data");
        var installer = Path.Combine(root, "ProgramData", "ContextMenuMgr");
        try
        {
            Directory.CreateDirectory(portable);
            Directory.CreateDirectory(installer);

            Assert.Equal(PortableDataIdentityComparison.Different, PortableDataOwnershipPolicy.Compare(portable, installer));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void MissingDataUnderAliasedParentsIsStillASharedWriterTarget()
    {
        var root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-DataIdentity-" + Guid.NewGuid().ToString("N"));
        var package = Path.Combine(root, "version");
        var current = Path.Combine(root, "current");
        try
        {
            Directory.CreateDirectory(package);
            Directory.CreateSymbolicLink(current, package);
            var actualData = Path.Combine(package, "Data");
            var aliasedData = Path.Combine(current, "Data");

            Assert.False(Directory.Exists(actualData));
            Assert.Equal(PortableDataIdentityComparison.Same,
                PortableDataOwnershipPolicy.Compare(actualData, aliasedData));
            Assert.Equal(PortableDataIdentityComparison.Different,
                PortableDataOwnershipPolicy.Compare(Path.Combine(root, "independent", "Data"), aliasedData));
        }
        finally { TryDelete(root); }
    }

    [Theory]
    [InlineData("contextmenumgrplus")]
    [InlineData("contextmenumgrplus-beta")]
    public void ScoopVersionDataJunctionResolvesToItsOwnPersistentData(string packageId)
    {
        var root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-ScoopData-" + Guid.NewGuid().ToString("N"));
        var scoopRoot = Path.Combine(root, "scoop");
        var target = Path.Combine(scoopRoot, "persist", packageId, "Data");
        var version = Path.Combine(scoopRoot, "apps", packageId, "1.8.1");
        var current = Path.Combine(scoopRoot, "apps", packageId, "current");
        var data = Path.Combine(version, "Data");
        try
        {
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(Path.GetDirectoryName(data)!);
            CreateJunction(data, target);
            CreateJunction(current, version);

            Assert.Equal(Path.GetFullPath(target), PortableDataOwnershipPolicy.ResolveScoopPersistenceTarget(data));
            Assert.Equal(Path.GetFullPath(target), PortableDataOwnershipPolicy.ResolveScoopPersistenceTarget(Path.Combine(current, "Data")));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void ScoopDataJunctionToDifferentPackageIsRejected()
    {
        var root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-ScoopData-" + Guid.NewGuid().ToString("N"));
        var scoopRoot = Path.Combine(root, "scoop");
        var target = Path.Combine(scoopRoot, "persist", "contextmenumgrplus-beta", "Data");
        var data = Path.Combine(scoopRoot, "apps", "contextmenumgrplus", "1.8.1", "Data");
        try
        {
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(Path.GetDirectoryName(data)!);
            CreateJunction(data, target);

            Assert.Null(PortableDataOwnershipPolicy.ResolveScoopPersistenceTarget(data));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void ScoopDataJunctionToAnotherScoopRootIsRejected()
    {
        var root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-ScoopData-" + Guid.NewGuid().ToString("N"));
        var scoopRoot = Path.Combine(root, "scoop");
        var otherRoot = Path.Combine(root, "other-scoop");
        var target = Path.Combine(otherRoot, "persist", "contextmenumgrplus", "Data");
        var data = Path.Combine(scoopRoot, "apps", "contextmenumgrplus", "1.8.1", "Data");
        try
        {
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(Path.GetDirectoryName(data)!);
            CreateJunction(data, target);

            Assert.Null(PortableDataOwnershipPolicy.ResolveScoopPersistenceTarget(data));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void DanglingAliasCannotProveDataIndependence()
    {
        var root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-DataIdentity-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "portable", "Data");
        try
        {
            Directory.CreateDirectory(data);
            var alias = Path.Combine(root, "old");
            Directory.CreateSymbolicLink(alias, Path.Combine(root, "missing"));

            Assert.Equal(PortableDataIdentityComparison.Uncertain,
                PortableDataOwnershipPolicy.Compare(data, Path.Combine(alias, "Data")));
        }
        finally { TryDelete(root); }
    }

    private static void TryDelete(string root)
    {
        if (!Directory.Exists(root)) return;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var current))
        {
            foreach (var child in Directory.EnumerateDirectories(current))
            {
                var directory = new DirectoryInfo(child);
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                    Directory.Delete(child);
                else
                    pending.Push(child);
            }
        }
        Directory.Delete(root, recursive: true);
    }

    private static void CreateJunction(string junctionPath, string targetPath)
    {
        var script = "$link=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($env:CM_G4_JUNCTION_PATH)); "
            + "$target=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($env:CM_G4_JUNCTION_TARGET)); "
            + "New-Item -ItemType Junction -Path $link -Target $target -ErrorAction Stop | Out-Null";
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(script);
        start.Environment["CM_G4_JUNCTION_PATH"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(junctionPath));
        start.Environment["CM_G4_JUNCTION_TARGET"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(targetPath));
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Windows PowerShell to create an isolated junction fixture.");
        var stderr = process.StandardError.ReadToEnd();
        _ = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"Could not create junction fixture: {stderr}");
    }
}
#endif
