#if CONTEXTMENUMGR_IN_PROCESS
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using ContextMenuMgr.Contracts;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace ContextMenuMgr.Frontend.Services;

internal enum PortableDataInspectionKind
{
    Fresh,
    Compatible,
    ForeignHost,
    CorruptOrUncertain,
    UnsafeMetadataTarget,
    ReadUnavailableOrUncertain,
    InterruptedTransaction
}

internal sealed record PortableLegacyDataInspection(
    PortableDataInspectionKind Kind,
    bool HasFrontendSettings,
    bool? LegacyProtectionEnabled,
    bool? LegacyAutoStartEnabled,
    bool? LegacyShowTrayIcon,
    bool? LegacyBackgroundClose,
    bool? LegacyRemoveServiceOnExit,
    bool? LegacyFrontendProtectionEnabled,
    int PendingClassicApprovals,
    int PendingWindows11Approvals,
    int PendingWpsApprovals,
    int DeletedItems,
    int OpenWithRules,
    int OpenWithReviews,
    int OpenWithRegistrations,
    int OpenWithGenerations,
    int OpenWithReviewVersions,
    int OpenWithMissingRegistrations,
    int OpenWithPendingIsolations,
    int OpenWithQuarantines,
    int OpenWithVisibilityIntents,
    bool HasStateBackup,
    bool HasStartupTransaction,
    IReadOnlyDictionary<string, string> FileHashes,
    IReadOnlyList<string> Issues)
{
    public bool HasLegacyRuntimeState => HasFrontendSettings || FileHashes.Count > 0;
    public bool HasMatchingStateFingerprint { get; init; }
    public bool BlocksWritableStartup => HasStartupTransaction
        || Kind is PortableDataInspectionKind.UnsafeMetadataTarget or PortableDataInspectionKind.ReadUnavailableOrUncertain;
}

/// <summary>
/// Reads migration-relevant Data without invoking recovery-capable stores. It
/// never quarantines, resets, creates or rewrites user files.
/// </summary>
internal static class PortableLegacyDataInspector
{
    private const int MaximumMetadataBytes = 128 * 1024 * 1024;
    private static readonly string[] MetadataFiles =
    [
        ServiceMetadata.PortableStartupTransactionMarkerFileName,
        "frontend-settings.json",
        "context-menu-state.json",
        "context-menu-state.json.bak",
        "backend-protection-settings.json",
        "host-identity.json"
    ];

    public static PortableLegacyDataInspection Inspect(string dataRoot, string currentFingerprint)
    {
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var issues = new List<string>();
        var present = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var hasStartupTransaction = false;
        var matchingFingerprint = false;
        try
        {
            foreach (var name in MetadataFiles)
            {
                var path = Path.Combine(dataRoot, name);
                FileAttributes attributes;
                try { attributes = File.GetAttributes(path); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                if (name == ServiceMetadata.PortableStartupTransactionMarkerFileName)
                    hasStartupTransaction = true;
                if ((attributes & FileAttributes.Directory) != 0)
                    throw new InvalidDataException($"Migration metadata path is a directory: {name}.");
                var bytes = ReadSafeBoundedFile(path);
                present.Add(name, bytes);
                hashes.Add(name, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
            }
        }
        catch (InvalidDataException ex)
        {
            issues.Add(ex.Message);
            return Result(PortableDataInspectionKind.UnsafeMetadataTarget, false, null, null, null, null, null, null,
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                present.ContainsKey("context-menu-state.json.bak"), hasStartupTransaction, hashes, issues);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.SecurityException or ArgumentException)
        {
            issues.Add(ex.Message);
            return Result(PortableDataInspectionKind.ReadUnavailableOrUncertain, false, null, null, null, null, null, null,
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                present.ContainsKey("context-menu-state.json.bak"), hasStartupTransaction, hashes, issues);
        }

        var hasSettings = present.ContainsKey("frontend-settings.json");
        bool? protection = null;
        bool? autoStart = null;
        bool? showTrayIcon = null;
        bool? keepBackground = null;
        bool? removeServiceOnExit = null;
        bool? frontendProtection = null;
        var pending = 0;
        var pendingWindows11 = 0;
        var pendingWps = 0;
        var deleted = 0;
        var openWithRules = 0;
        var openWithReviews = 0;
        var openWithRegistrations = 0;
        var openWithGenerations = 0;
        var openWithReviewVersions = 0;
        var openWithMissingRegistrations = 0;
        var openWithPendingIsolations = 0;
        var openWithQuarantines = 0;
        var visibilityIntents = 0;
        var kind = present.Count == 0 ? PortableDataInspectionKind.Fresh : PortableDataInspectionKind.Compatible;

        try
        {
            if (present.TryGetValue("frontend-settings.json", out var settings))
            {
                ValidateObject(settings, "frontend-settings.json");
                using var settingsDocument = JsonDocument.Parse(settings, new JsonDocumentOptions { MaxDepth = 16 });
                var settingsRoot = settingsDocument.RootElement;
                autoStart = TryReadOptionalBoolean(settingsRoot, "autoStartOnLogin");
                showTrayIcon = TryReadOptionalBoolean(settingsRoot, "showTrayIcon");
                keepBackground = TryReadOptionalBoolean(settingsRoot, "keepBackgroundAfterClose");
                removeServiceOnExit = TryReadOptionalBoolean(settingsRoot, "removePortableServiceOnExit");
                frontendProtection = TryReadOptionalBoolean(settingsRoot, "lockNewContextMenuItems");
            }

            if (present.TryGetValue("backend-protection-settings.json", out var protectionBytes))
            {
                using var protectionDocument = JsonDocument.Parse(protectionBytes, new JsonDocumentOptions { MaxDepth = 16 });
                if (protectionDocument.RootElement.ValueKind != JsonValueKind.Object
                    || !TryReadBoolean(protectionDocument.RootElement, "lockNewContextMenuItems", out protection))
                    throw new InvalidDataException("backend-protection-settings.json has an unsupported or ambiguous shape.");
            }

            if (present.TryGetValue("context-menu-state.json", out var stateBytes))
            {
                using var stateDocument = JsonDocument.Parse(stateBytes, new JsonDocumentOptions { MaxDepth = 64 });
                var root = stateDocument.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("context-menu-state.json root is not an object.");

                JsonElement states;
                if (root.TryGetProperty("schemaVersion", out var schemaElement))
                {
                    if (!schemaElement.TryGetInt32(out var schema) || schema is < 2 or > 3
                        || !root.TryGetProperty("states", out states) || states.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("context-menu-state.json has an unsupported or invalid envelope.");
                    if (root.TryGetProperty("hostIdentity", out var identity)
                        && identity.ValueKind == JsonValueKind.Object
                        && identity.TryGetProperty("fingerprint", out var fingerprintElement)
                        && fingerprintElement.ValueKind == JsonValueKind.String)
                    {
                        var fingerprint = fingerprintElement.GetString();
                        matchingFingerprint = !string.IsNullOrWhiteSpace(fingerprint)
                            && string.Equals(fingerprint, currentFingerprint, StringComparison.OrdinalIgnoreCase);
                        if (!string.IsNullOrWhiteSpace(fingerprint)
                            && !string.Equals(fingerprint, currentFingerprint, StringComparison.OrdinalIgnoreCase))
                            kind = PortableDataInspectionKind.ForeignHost;
                    }
                    else if (schema == 3)
                    {
                        throw new InvalidDataException("Schema 3 state has no verifiable host identity.");
                    }

                    var openWithElement = TryGetObject(root, "openWith");
                    if (schema == 3 && openWithElement is null)
                        throw new InvalidDataException("Schema 3 state has no Open With section.");
                    if (openWithElement is { } openWith)
                    {
                        openWithRules = CountObjectEntries(openWith, "rules");
                        var users = TryGetObject(openWith, "users");
                        ValidateOpenWithRules(openWith);
                        if (users is not null)
                        {
                            foreach (var user in users.Value.EnumerateObject())
                            {
                                if (string.IsNullOrWhiteSpace(user.Name) || user.Value.ValueKind != JsonValueKind.Object)
                                    throw new InvalidDataException("An Open With user record is invalid.");
                                openWithReviews += CountObjectEntries(user.Value, "reviews");
                                openWithRegistrations += CountObjectEntries(user.Value, "registrations");
                                openWithGenerations += CountObjectEntries(user.Value, "generations");
                                openWithReviewVersions += CountObjectEntries(user.Value, "reviewVersions");
                                openWithPendingIsolations += CountObjectEntries(user.Value, "pendingIsolations");
                                openWithQuarantines += CountObjectEntries(user.Value, "quarantines");
                                visibilityIntents += CountObjectEntries(user.Value, "visibilityIntents");
                                openWithMissingRegistrations += CountArrayEntries(user.Value, "missingRegistrations");
                                ValidateOpenWithUser(user.Value);
                            }
                        }
                    }
                }
                else
                {
                    states = root; // Released legacy dictionary format.
                }

                foreach (var state in states.EnumerateObject())
                {
                    if (state.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("A persisted menu state is not an object.");
                    if (TryReadBoolean(state.Value, "isPendingApproval", out var isPending) && isPending == true) pending++;
                    if (TryReadBoolean(state.Value, "isDeleted", out var isDeleted) && isDeleted == true) deleted++;
                    if (isPending == true)
                    {
                        if (TryReadBoolean(state.Value, "isWindows11ContextMenu", out var isWindows11) && isWindows11 == true)
                            pendingWindows11++;
                        if (state.Name.StartsWith("special:wps-", StringComparison.OrdinalIgnoreCase)) pendingWps++;
                    }
                }
            }

            if (present.TryGetValue("host-identity.json", out var identityBytes))
                ValidateObject(identityBytes, "host-identity.json");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or FormatException)
        {
            issues.Add(ex.Message);
            kind = PortableDataInspectionKind.CorruptOrUncertain;
        }

        if (kind == PortableDataInspectionKind.ForeignHost)
            issues.Add("Persisted menu state fingerprint differs from the verified interactive-user identity; it cannot authorize current-machine cleanup.");

        if (hasStartupTransaction && kind == PortableDataInspectionKind.Compatible)
        {
            kind = PortableDataInspectionKind.InterruptedTransaction;
            issues.Add("A Portable startup transaction marker remains. Writable startup is blocked until its original transaction is verified and recovered.");
        }

        return Result(kind, hasSettings, protection, autoStart, showTrayIcon, keepBackground, removeServiceOnExit, frontendProtection,
            pending, pendingWindows11, pendingWps, deleted, openWithRules, openWithReviews, openWithRegistrations,
            openWithGenerations, openWithReviewVersions, openWithMissingRegistrations, openWithPendingIsolations,
            openWithQuarantines, visibilityIntents,
            present.ContainsKey("context-menu-state.json.bak"), hasStartupTransaction, hashes, issues)
            with { HasMatchingStateFingerprint = matchingFingerprint };
    }

    private static PortableLegacyDataInspection Result(PortableDataInspectionKind kind, bool settings, bool? protection,
        bool? autoStart, bool? showTrayIcon, bool? keepBackground, bool? removeServiceOnExit, bool? frontendProtection,
        int pending, int pendingWindows11, int pendingWps, int deleted, int rules, int reviews,
        int registrations, int generations, int reviewVersions, int missingRegistrations, int pendingIsolations,
        int quarantines, int intents, bool backup, bool transaction,
        IReadOnlyDictionary<string, string> hashes, IReadOnlyList<string> issues)
        => new(kind, settings, protection, autoStart, showTrayIcon, keepBackground, removeServiceOnExit, frontendProtection,
            pending, pendingWindows11, pendingWps, deleted, rules, reviews, registrations, generations, reviewVersions,
            missingRegistrations, pendingIsolations, quarantines, intents, backup, transaction, hashes, issues);

    private static byte[] ReadSafeBoundedFile(string path)
    {
        // Permit the legacy writer's atomic replace/rename while this read-only
        // inspection holds the old file handle. A deny-delete reader here could
        // make an otherwise valid state save fail during startup inspection.
        using var handle = CreateFile(path, 0x80000000, 1 | 2 | 4, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new IOException($"Could not open migration metadata safely: {Path.GetFileName(path)}.", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        if (!GetFileInformationByHandle(handle, out var info))
            throw new IOException($"Could not identify migration metadata safely: {Path.GetFileName(path)}.", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        if ((info.Attributes & (uint)FileAttributes.ReparsePoint) != 0 || info.NumberOfLinks != 1)
            throw new InvalidDataException($"Migration metadata is a reparse point or has multiple hard links: {Path.GetFileName(path)}.");
        var length = ((long)info.FileSizeHigh << 32) | info.FileSizeLow;
        if (length < 0 || length > MaximumMetadataBytes) throw new InvalidDataException($"Migration metadata exceeds the read limit: {Path.GetFileName(path)}.");
        using var stream = new FileStream(handle, FileAccess.Read, 81920, isAsync: false);
        if (stream.Length != length) throw new IOException($"Migration metadata changed while being inspected: {Path.GetFileName(path)}.");
        var bytes = new byte[checked((int)length)];
        stream.ReadExactly(bytes);
        if (!GetFileInformationByHandle(handle, out var after)
            || after.FileSizeHigh != info.FileSizeHigh
            || after.FileSizeLow != info.FileSizeLow
            || after.LastWriteTime.dwHighDateTime != info.LastWriteTime.dwHighDateTime
            || after.LastWriteTime.dwLowDateTime != info.LastWriteTime.dwLowDateTime)
            throw new IOException($"Migration metadata changed during read: {Path.GetFileName(path)}.");
        return bytes;
    }

    private static void ValidateObject(byte[] bytes, string name)
    {
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"{name} root is not an object.");
    }

    private static bool TryReadBoolean(JsonElement element, string name, out bool? value)
    {
        value = null;
        foreach (var property in element.EnumerateObject().Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            if (value is not null || property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
            value = property.Value.GetBoolean();
        }
        return value is not null;
    }

    private static int CountObjectEntries(JsonElement element, string name)
    {
        var selected = TryGetObject(element, name);
        return selected is null ? 0 : selected.Value.EnumerateObject().Count();
    }

    private static int CountArrayEntries(JsonElement element, string name)
    {
        var matches = element.EnumerateObject().Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) return 0;
        if (matches.Length != 1 || matches[0].Value.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Migration metadata section '{name}' is invalid.");
        return matches[0].Value.GetArrayLength();
    }

    private static void ValidateOpenWithRules(JsonElement openWith)
    {
        var rules = TryGetObject(openWith, "rules");
        if (rules is null) return;
        foreach (var rule in rules.Value.EnumerateObject())
        {
            if (rule.Value.ValueKind != JsonValueKind.Object
                || string.IsNullOrWhiteSpace(ReadOptionalString(rule.Value, "sid"))
                || string.IsNullOrWhiteSpace(ReadOptionalString(rule.Value, "path"))
                || ReadOptionalInteger(rule.Value, "attempts") is < 0)
                throw new InvalidDataException("An Open With protection rule is invalid.");
        }
    }

    private static void ValidateOpenWithUser(JsonElement user)
    {
        foreach (var name in new[] { "registrations", "reviews", "generations", "reviewVersions", "pendingIsolations", "quarantines" })
        {
            var values = TryGetObject(user, name);
            if (values is null) continue;
            foreach (var entry in values.Value.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException($"An Open With '{name}' value is invalid.");
                if (name.Equals("pendingIsolations", StringComparison.OrdinalIgnoreCase)
                    && entry.Value.GetString() is not ("New" or "Changed" or "ReRegistered"))
                    throw new InvalidDataException("An Open With pending isolation status is invalid.");
            }
        }

        var missing = TryGetArray(user, "missingRegistrations");
        if (missing is { } missingArray && missingArray.EnumerateArray().Any(static item => item.ValueKind != JsonValueKind.String))
            throw new InvalidDataException("An Open With missing-registration record is invalid.");

        var intents = TryGetObject(user, "visibilityIntents");
        if (intents is null) return;
        foreach (var intent in intents.Value.EnumerateObject())
        {
            var value = intent.Value;
            if (value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("An Open With visibility transaction is invalid or uncertain.");
            var status = ReadOptionalString(value, "isolationReviewStatus");
            var enabled = ReadOptionalBoolean(value, "enabled");
            var resolveReview = ReadOptionalBoolean(value, "resolveReview");
            if (string.IsNullOrEmpty(ReadOptionalString(value, "beforeGeneration"))
                || string.IsNullOrEmpty(ReadOptionalString(value, "commandIdentity"))
                || string.IsNullOrEmpty(ReadOptionalString(value, "contentGeneration"))
                || status is not (null or "New" or "Changed" or "ReRegistered")
                || status is not null && (enabled == true || resolveReview == true))
                throw new InvalidDataException("An Open With visibility transaction is invalid or uncertain.");
        }
    }

    private static JsonElement? TryGetArray(JsonElement element, string name)
    {
        var matches = element.EnumerateObject().Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) return null;
        if (matches.Length != 1 || matches[0].Value.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Migration metadata section '{name}' is invalid.");
        return matches[0].Value;
    }

    private static string? ReadOptionalString(JsonElement element, string name)
    {
        var value = TryReadElement(element, name);
        if (value is null) return null;
        if (value.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException($"Migration metadata field '{name}' is invalid.");
        return value.Value.GetString();
    }

    private static int? ReadOptionalInteger(JsonElement element, string name)
    {
        var value = TryReadElement(element, name);
        if (value is null) return null;
        if (!value.Value.TryGetInt32(out var number)) throw new InvalidDataException($"Migration metadata field '{name}' is invalid.");
        return number;
    }

    private static bool? ReadOptionalBoolean(JsonElement element, string name)
        => TryReadOptionalBoolean(element, name);

    private static JsonElement? TryReadElement(JsonElement element, string name)
    {
        var matches = element.EnumerateObject().Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) return null;
        if (matches.Length != 1) throw new InvalidDataException($"Migration metadata field '{name}' is duplicated.");
        return matches[0].Value;
    }

    private static bool? TryReadOptionalBoolean(JsonElement element, string name)
    {
        var matches = element.EnumerateObject().Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) return null;
        if (matches.Length != 1 || matches[0].Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException($"Migration metadata field '{name}' is invalid.");
        return matches[0].Value.GetBoolean();
    }

    private static JsonElement? TryGetObject(JsonElement element, string name)
    {
        var matches = element.EnumerateObject().Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) return null;
        if (matches.Length != 1 || matches[0].Value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Migration metadata section '{name}' is invalid.");
        return matches[0].Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation info);
}
#endif
