#if CONTEXTMENUMGR_IN_PROCESS
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Frontend.Services;
using Microsoft.Win32;
using Xunit;

namespace ContextMenuMgr.Tests;

[Collection("Registry catalog integration")]
public sealed class PortableApprovalMigrationTests
{
    [Theory]
    [InlineData("before", "unapplied.json")]
    [InlineData("after", "committed.json")]
    [InlineData("external edit", null)]
    public void InterruptedReplacementClassifiesTheAuthoritativeFileWithoutReplayingIt(string current, string? result)
    {
        var root = CreateRoot();
        try
        {
            var evidence = Path.Combine(root, "PortableMigration", "approvals-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence, "before.json"), "before");
            var journal = JsonSerializer.Serialize(new
            {
                schemaVersion = 1, hostFingerprint = "fixture", dataRoot = root,
                action = "convert-detached-approvals", sourceSha256 = Hash("before"), proposedSha256 = Hash("after"),
                converted = 1, unresolved = 0
            });
            File.WriteAllText(Path.Combine(evidence, "prepared.json"), journal);
            var primary = Path.Combine(root, "context-menu-state.json");
            File.WriteAllText(primary, current);

            if (result is null)
                Assert.Throws<InvalidDataException>(() => PortableApprovalMigration.RecoverInterrupted(root, "fixture"));
            else
            {
                PortableApprovalMigration.RecoverInterrupted(root, "fixture");
                PortableApprovalMigration.RecoverInterrupted(root, "fixture");
                Assert.Equal(journal, File.ReadAllText(Path.Combine(evidence, result)));
            }
            Assert.Equal(current, File.ReadAllText(primary));
            Assert.Equal("before", File.ReadAllText(Path.Combine(evidence, "before.json")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task ClassicApprovalReadsDisabledPhysicalSourceAndRejectsReplacement()
    {
        var root = CreateRoot();
        var sid = WindowsIdentity.GetCurrent().User!.Value;
        var name = "ContextMenuMgr.ApprovalMigration." + Guid.NewGuid().ToString("N");
        var subkey = $@"{sid}\Software\Classes\Directory\shell\{name}";
        using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
        try
        {
            using var entry = users.CreateSubKey(subkey);
            using var command = entry.CreateSubKey("command");
            command.SetValue(null, "fixture.exe %1");
            entry.SetValue("LegacyDisable", "");
            var logger = new FileLogger(Path.Combine(root, "backend.log"));
            var catalog = new ContextMenuRegistryCatalog(logger, new ContextMenuStateStore(Path.Combine(root, "state.json")),
                new RegistryBackupService(Path.Combine(root, "backups"), logger),
                new BackendProtectionSettingsStore(Path.Combine(root, "protection.json"), logger));
            var context = new BackendUserContext(sid, Environment.UserName, root, root, root, null);
            var id = $@"Directory\shell|{name}";
            var observed = Assert.Single(await catalog.FindEntriesByIdAsync(id, default, context));
            var state = PersistedContextMenuState.FromEntry(observed);
            state.IsPendingApproval = true;
            state.ObservedEnabled = true;
            state.DesiredEnabled = true;

            Assert.True(await catalog.TryResolvePortableApprovalAsync(state, context, default));
            Assert.False(state.ObservedEnabled);
            Assert.False(state.DesiredEnabled);
            Assert.Equal("", entry.GetValue("LegacyDisable"));
            state.IsPendingApproval = true;
            command.SetValue(null, "different-fixture.exe %1");
            Assert.False(await catalog.TryResolvePortableApprovalAsync(state, context, default));
            Assert.True(state.IsPendingApproval);
            Assert.Equal("different-fixture.exe %1", command.GetValue(null));
        }
        finally
        {
            users.DeleteSubKeyTree(subkey, throwOnMissingSubKey: false);
            Directory.Delete(root, recursive: true);
        }
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    private static string CreateRoot() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ContextMenuMgr-ApprovalMigration-" + Guid.NewGuid().ToString("N"))).FullName;
}
#endif
