#if CONTEXTMENUMGR_IN_PROCESS
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.Frontend.Services;

internal static class PortableApprovalMigration
{
    private const int MaximumStateBytes = 128 * 1024 * 1024;
    private const int MaximumApprovals = 512;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private const string StateName = "context-menu-state.json";
    private const string RecoveryDirectory = "PortableMigration";
    private const string PreparedName = "prepared.json";
    private const string CommittedName = "committed.json";
    private const string UnappliedName = "unapplied.json";
    private sealed record ApprovalJournal(int SchemaVersion, string HostFingerprint, string DataRoot, string Action,
        string SourceSha256, string ProposedSha256, int Converted, int Unresolved);

    internal static bool IsRequired(PortableLegacyDataInspection data)
        => data.Kind == PortableDataInspectionKind.Compatible && data.HasMatchingStateFingerprint
            && data.PendingClassicApprovals != 0;

    internal static void VerifyDetachedWriters(string dataRoot)
    {
        PortableServiceStartup.EnsureStoppedForPortable();
        foreach (var processName in new[] { "ContextMenuManagerPlus", "ContextMenuManagerPlus.TrayHost", "ContextMenuManagerPlus.Service" })
        {
            var processes = Process.GetProcessesByName(processName);
            try
            {
                foreach (var process in processes)
                {
                    if (process.Id == Environment.ProcessId || process.HasExited) continue;
                    string? image;
                    try { image = process.MainModule?.FileName; }
                    catch (Win32Exception) when (process.HasExited) { continue; }
                    catch (InvalidOperationException) when (process.HasExited) { continue; }
                    if (string.IsNullOrWhiteSpace(image)
                        || PortableDataOwnershipPolicy.Compare(dataRoot, Path.Combine(Path.GetDirectoryName(image)!, "Data"))
                            != PortableDataIdentityComparison.Different)
                        throw new InvalidOperationException($"Close or resolve the legacy {processName} process (PID {process.Id}) before converting this Data.");
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
    }

    // Call only while owning the Data writer lease. A journal can describe a
    // previous attempted state replacement; it cannot authorize a new one.
    internal static void RecoverInterrupted(string dataRoot, string fingerprint)
    {
        var root = Path.Combine(dataRoot, RecoveryDirectory);
        if (!EntryExists(root)) return;
        using var directories = new PortableRuntimeIdentity();
        directories.PinDirectory(root);
        var count = 0;
        foreach (var directory in Directory.EnumerateDirectories(root, "approvals-*"))
        {
            if (++count > 256) throw new InvalidDataException("The migration evidence directory exceeds its inspection budget.");
            var suffix = Path.GetFileName(directory)["approvals-".Length..];
            if (!Guid.TryParseExact(suffix, "N", out _)) continue;
            using var pendingDirectory = new PortableRuntimeIdentity();
            pendingDirectory.PinDirectory(directory);
            var prepared = Path.Combine(directory, PreparedName);
            var committed = Path.Combine(directory, CommittedName);
            var unapplied = Path.Combine(directory, UnappliedName);
            if (!EntryExists(prepared)) continue;
            byte[] bytes;
            using (var readPins = new PortableRuntimeIdentity())
            {
                using var stream = readPins.OpenPinnedRead(prepared, 64 * 1024);
                bytes = new byte[checked((int)stream.Length)];
                stream.ReadExactly(bytes);
            }
            var journal = JsonSerializer.Deserialize<ApprovalJournal>(bytes, JsonOptions);
            if (journal is not { SchemaVersion: 1, Action: "convert-detached-approvals" })
                throw new InvalidDataException($"The pending Portable approval migration needs manual recovery: {directory}.");
            if (EntryExists(committed) || EntryExists(unapplied))
            {
                if (EntryExists(committed) && EntryExists(unapplied))
                    throw new InvalidDataException($"The migration records contradict each other: {directory}.");
                VerifyHash(EntryExists(committed) ? committed : unapplied, Hash(bytes));
                continue;
            }
            if (!string.Equals(journal.HostFingerprint, fingerprint, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(journal.DataRoot, dataRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The pending Portable approval migration needs manual recovery: {directory}.");
            VerifyHash(Path.Combine(directory, "before.json"), journal.SourceSha256);
            using var statePin = new PortableRuntimeIdentity();
            var hash = statePin.PinAndHash(Path.Combine(dataRoot, StateName), MaximumStateBytes);
            if (hash.Equals(journal.ProposedSha256, StringComparison.OrdinalIgnoreCase))
                WriteNew(committed, bytes);
            else if (hash.Equals(journal.SourceSha256, StringComparison.OrdinalIgnoreCase))
                WriteNew(unapplied, bytes);
            else
                throw new InvalidDataException($"The state matches neither verified migration version. Inspect the recovery snapshot before starting Portable: {directory}.");
        }
    }

    internal static async Task<(int Converted, int Unresolved)> ConvertDetachedAsync(string dataRoot, string fingerprint,
        PortableLegacyDataInspection inspection, ContextMenuRegistryCatalog catalog, BackendUserContext context,
        CancellationToken cancellationToken)
    {
        if (!IsRequired(inspection) || !inspection.FileHashes.TryGetValue(StateName, out var expectedInput))
            throw new InvalidOperationException("The approval migration input has not been verified.");

        using var directoryPins = new PortableRuntimeIdentity();
        directoryPins.PinDirectory(dataRoot);
        var statePath = Path.Combine(dataRoot, StateName);
        byte[] before;
        using (var inputPins = new PortableRuntimeIdentity())
        {
            using var stream = inputPins.OpenPinnedRead(statePath, MaximumStateBytes);
            before = new byte[checked((int)stream.Length)];
            stream.ReadExactly(before);
        }
        if (!Hash(before).Equals(expectedInput, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The legacy state changed after inspection. Reopen Portable and verify it again.");
        ContextMenuStateStore.VerifyPortableMigrationPayload(before, fingerprint);
        var document = JsonNode.Parse(before)?.AsObject() ?? throw new InvalidDataException("Expected a state envelope.");
        var states = document["states"]?.AsObject() ?? throw new InvalidDataException("Expected a states dictionary.");

        var converted = 0;
        var unresolved = 0;
        foreach (var (id, rawState) in states)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = rawState.Deserialize<PersistedContextMenuState>(JsonOptions);
            if (state is not { IsPendingApproval: true }) continue;
            if (converted + unresolved >= MaximumApprovals)
                throw new InvalidDataException("The legacy approval count exceeds the startup migration budget.");
            bool verified;
            try
            {
                verified = string.Equals(id, state.Id, StringComparison.OrdinalIgnoreCase)
                    && await catalog.TryResolvePortableApprovalAsync(state, context, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or Win32Exception)
            { verified = false; }
            if (!verified)
            {
                unresolved++;
                continue;
            }

            var item = rawState!.AsObject();
            SetProperty(item, "isPendingApproval", JsonValue.Create(false));
            SetProperty(item, "pendingApprovalChangeKind", null);
            SetProperty(item, "suppressNextDetection", JsonValue.Create(false));
            SetProperty(item, "desiredEnabled", JsonValue.Create(state.DesiredEnabled));
            SetProperty(item, "observedEnabled", JsonValue.Create(state.ObservedEnabled));
            converted++;
        }

        if (converted == 0) return (0, unresolved);
        var after = JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);
        if (after.Length > MaximumStateBytes) throw new InvalidDataException("The converted state exceeds the startup migration budget.");
        ContextMenuStateStore.VerifyPortableMigrationPayload(after, fingerprint);
        cancellationToken.ThrowIfCancellationRequested();
        VerifyDetachedWriters(dataRoot);

        var recoveryRoot = Path.Combine(dataRoot, RecoveryDirectory);
        Directory.CreateDirectory(recoveryRoot);
        directoryPins.PinDirectory(recoveryRoot);
        var recovery = Path.Combine(recoveryRoot, "approvals-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(recovery);
        directoryPins.PinDirectory(recovery);
        var savedBefore = Path.Combine(recovery, "before.json");
        var staged = Path.Combine(recovery, "proposed.json");
        WriteNew(savedBefore, before);
        WriteNew(staged, after);
        var afterHash = Hash(after);
        var journal = JsonSerializer.SerializeToUtf8Bytes(new ApprovalJournal(
            1, fingerprint, dataRoot, "convert-detached-approvals", Hash(before), afterHash, converted, unresolved), JsonOptions);
        WriteNew(Path.Combine(recovery, PreparedName), journal);

        VerifyHash(statePath, expectedInput);
        VerifyHash(staged, afterHash);
        PortableServiceStartup.EnsureStoppedForPortable();
        // One atomic publication. The existing rolling state backup and menu
        // recovery files are untouched. The immutable before-image is separate.
        File.Replace(staged, statePath, destinationBackupFileName: null);
        VerifyHash(statePath, afterHash);
        WriteNew(Path.Combine(recovery, CommittedName), journal);
        return (converted, unresolved);
    }

    private static void SetProperty(JsonObject item, string name, JsonNode? value)
    {
        var matches = item.Select(property => property.Key).Where(key => key.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length > 1) throw new InvalidDataException($"Duplicated approval field: {name}.");
        item[matches.Length == 0 ? name : matches[0]] = value;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static void VerifyHash(string path, string expected)
    {
        using var pins = new PortableRuntimeIdentity();
        if (!pins.PinAndHash(path, MaximumStateBytes).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"Migration file changed during verification: {Path.GetFileName(path)}.");
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path);
        }
        finally { File.Delete(temporary); }
    }

    private static bool EntryExists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
}
#endif
