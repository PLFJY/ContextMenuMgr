#if CONTEXTMENUMGR_IN_PROCESS
using System.Security.Cryptography;
using ContextMenuMgr.Frontend.Services;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class PortableLegacyDataInspectorTests
{
    [Fact]
    public void InspectionReportsPendingRecoveryAndOpenWithDataWithoutChangingFiles()
    {
        var root = CreateRoot();
        try
        {
            const string fingerprint = "trusted-host-fingerprint";
            var state = """
                {
                  "schemaVersion": 3,
                  "hostIdentity": { "fingerprint": "trusted-host-fingerprint" },
                  "states": {
                    "ordinary-disabled": { "isPendingApproval": false, "isDeleted": false, "desiredEnabled": false, "observedEnabled": false },
                    "pending-disabled": { "isPendingApproval": true, "isDeleted": false, "desiredEnabled": false, "observedEnabled": false },
                    "deleted": { "isPendingApproval": true, "isDeleted": true, "desiredEnabled": false, "observedEnabled": false },
                    "windows11-pending": { "isPendingApproval": true, "isDeleted": false, "isWindows11ContextMenu": true },
                    "special:wps-office-association:document-formats": { "isPendingApproval": true, "isDeleted": false, "isWindows11ContextMenu": false }
                  },
                  "openWith": {
                    "rules": { "sid|path": { "sid": "S-1-5-21-1", "path": "Applications\\app.exe" } },
                    "users": { "S-1-5-21-1": {
                      "registrations": { "path": "command" },
                      "reviews": { "path": "New" },
                      "generations": { "path": "g" },
                      "reviewVersions": { "path": "v" },
                      "missingRegistrations": ["missing"],
                      "pendingIsolations": { "path": "New" },
                      "quarantines": { "path": "stamp" },
                      "visibilityIntents": { "path": { "beforeGeneration": "g", "commandIdentity": "c", "contentGeneration": "v" } }
                    } }
                  }
                }
                """;
            var statePath = Path.Combine(root, "context-menu-state.json");
            File.WriteAllText(statePath, state);
            File.WriteAllText(Path.Combine(root, "frontend-settings.json"), "{\"language\":\"System\",\"keepBackgroundAfterClose\":true,\"autoStartOnLogin\":true,\"showTrayIcon\":false,\"removePortableServiceOnExit\":true,\"lockNewContextMenuItems\":false}");
            File.WriteAllText(Path.Combine(root, "context-menu-state.json.bak"), "{}");
            File.WriteAllText(Path.Combine(root, "backend-protection-settings.json"), "{\"lockNewContextMenuItems\":true}");
            File.WriteAllText(Path.Combine(root, "portable-startup-transaction.marker"), "pending");
            var before = SHA256.HashData(File.ReadAllBytes(statePath));

            var inspection = PortableLegacyDataInspector.Inspect(root, fingerprint);

            Assert.True(inspection.Kind == PortableDataInspectionKind.InterruptedTransaction, string.Join("; ", inspection.Issues));
            Assert.True(inspection.HasFrontendSettings);
            Assert.True(inspection.LegacyProtectionEnabled);
            Assert.True(inspection.LegacyAutoStartEnabled);
            Assert.False(inspection.LegacyShowTrayIcon);
            Assert.True(inspection.LegacyBackgroundClose);
            Assert.True(inspection.LegacyRemoveServiceOnExit);
            Assert.False(inspection.LegacyFrontendProtectionEnabled);
            Assert.True(inspection.LegacyProtectionEnabled);
            Assert.Equal(4, inspection.PendingClassicApprovals);
            Assert.Equal(1, inspection.PendingWindows11Approvals);
            Assert.Equal(1, inspection.PendingWpsApprovals);
            Assert.Equal(1, inspection.DeletedItems);
            Assert.Equal(1, inspection.OpenWithRules);
            Assert.Equal(1, inspection.OpenWithReviews);
            Assert.Equal(1, inspection.OpenWithRegistrations);
            Assert.Equal(1, inspection.OpenWithGenerations);
            Assert.Equal(1, inspection.OpenWithReviewVersions);
            Assert.Equal(1, inspection.OpenWithMissingRegistrations);
            Assert.Equal(1, inspection.OpenWithPendingIsolations);
            Assert.Equal(1, inspection.OpenWithQuarantines);
            Assert.Equal(1, inspection.OpenWithVisibilityIntents);
            Assert.True(inspection.HasStateBackup);
            Assert.True(inspection.HasStartupTransaction);
            Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(statePath)));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void ForeignHostEnvelopeIsReportedAndNeverModified()
    {
        var root = CreateRoot();
        try
        {
            var statePath = Path.Combine(root, "context-menu-state.json");
            File.WriteAllText(statePath, """{"schemaVersion":3,"hostIdentity":{"fingerprint":"other-host"},"states":{},"openWith":{"users":{},"rules":{}}}""");
            var before = File.ReadAllBytes(statePath);

            var inspection = PortableLegacyDataInspector.Inspect(root, "current-host");

            Assert.True(inspection.Kind == PortableDataInspectionKind.ForeignHost, string.Join("; ", inspection.Issues));
            Assert.Equal(before, File.ReadAllBytes(statePath));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void CorruptStateIsReportedWithoutRecoverySideEffects()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "context-menu-state.json");
            File.WriteAllText(path, "{ invalid");

            var inspection = PortableLegacyDataInspector.Inspect(root, "current-host");

            Assert.Equal(PortableDataInspectionKind.CorruptOrUncertain, inspection.Kind);
            Assert.True(File.Exists(path));
            Assert.False(Directory.Exists(Path.Combine(root, "Quarantine")));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void SchemaThreeWithoutOpenWithSectionIsNotClassifiedCompatible()
    {
        var root = CreateRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "context-menu-state.json"),
                """{"schemaVersion":3,"hostIdentity":{"fingerprint":"current-host"},"states":{}}""");

            var inspection = PortableLegacyDataInspector.Inspect(root, "current-host");

            Assert.Equal(PortableDataInspectionKind.CorruptOrUncertain, inspection.Kind);
            Assert.Contains(inspection.Issues, issue => issue.Contains("no Open With section", StringComparison.Ordinal));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void MalformedOpenWithVisibilityIntentIsPreservedAsUncertain()
    {
        var root = CreateRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "context-menu-state.json"), """
                {"schemaVersion":3,"hostIdentity":{"fingerprint":"current-host"},"states":{},
                 "openWith":{"rules":{},"users":{"S-1-5-21-1":{"visibilityIntents":{"p":{"beforeGeneration":"g"}}}}}}
                """);

            var inspection = PortableLegacyDataInspector.Inspect(root, "current-host");

            Assert.Equal(PortableDataInspectionKind.CorruptOrUncertain, inspection.Kind);
            Assert.Contains(inspection.Issues, issue => issue.Contains("visibility transaction", StringComparison.Ordinal));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void LockedMetadataIsReportedAsUnavailableRatherThanCorrupt()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "frontend-settings.json");
            File.WriteAllText(path, "{}");
            using var writer = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var inspection = PortableLegacyDataInspector.Inspect(root, "current-host");

            Assert.Equal(PortableDataInspectionKind.ReadUnavailableOrUncertain, inspection.Kind);
            Assert.True(inspection.BlocksWritableStartup);
            Assert.Empty(inspection.FileHashes);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void MetadataDirectoryIsNotMistakenForAnAbsentFile()
    {
        var root = CreateRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "frontend-settings.json"));

            var inspection = PortableLegacyDataInspector.Inspect(root, "current-host");

            Assert.Equal(PortableDataInspectionKind.UnsafeMetadataTarget, inspection.Kind);
            Assert.True(inspection.BlocksWritableStartup);
            Assert.Contains(inspection.Issues, issue => issue.Contains("is a directory", StringComparison.Ordinal));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void UnfinishedStartupBlocksWritableStartupEvenWithCorruptState()
    {
        var root = CreateRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "context-menu-state.json"), "{ invalid");
            var marker = Path.Combine(root, "portable-startup-transaction.marker");
            File.WriteAllText(marker, "pending");

            var inspection = PortableLegacyDataInspector.Inspect(root, "current-host");

            Assert.Equal(PortableDataInspectionKind.CorruptOrUncertain, inspection.Kind);
            Assert.True(inspection.HasStartupTransaction);
            Assert.True(inspection.BlocksWritableStartup);
            Assert.Equal("pending", File.ReadAllText(marker));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void EmptyDataIsClassifiedFresh()
    {
        var root = CreateRoot();
        try
        {
            var inspection = PortableLegacyDataInspector.Inspect(root, "current-host");
            Assert.Equal(PortableDataInspectionKind.Fresh, inspection.Kind);
            Assert.False(inspection.HasLegacyRuntimeState);
        }
        finally { TryDelete(root); }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-PortableReadOnlyInspection-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void TryDelete(string root)
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
#endif
