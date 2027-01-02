using System.Text;

namespace ContextMenuMgr.Backend.Services;

/// <summary>
/// Shares the registry reference scan between snapshots for the same interactive
/// user. Package declarations are indexed immediately; the slower registry walk runs
/// in the background and the cache keeps serving the last completed index while a
/// refresh is in flight. The index is rebound when the declarations actually change,
/// not merely when discovery hands out a fresh list instance.
/// </summary>
internal sealed class Windows11ClsidImpactCache
{
    private readonly Action<string, Windows11ClsidImpactIndex> _scan;
    private readonly TimeSpan _lifetime;
    private readonly Dictionary<string, CacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    public Windows11ClsidImpactCache(
        Action<string, Windows11ClsidImpactIndex>? scan = null,
        TimeSpan? lifetime = null)
    {
        _scan = scan ?? Scan;
        _lifetime = lifetime ?? TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// Returns the index for these declarations without waiting for the registry scan.
    /// The returned index always contains the package references; its
    /// <see cref="Windows11ClsidImpactIndex.IsComplete"/> is false until the registry
    /// walk has finished. Callers must not use incomplete evidence for automatic
    /// isolation, but may show the package evidence while the scan runs.
    /// </summary>
    public Task<Windows11ClsidImpactIndex> GetAsync(
        string userSid,
        IReadOnlyList<PackagedContextMenuDefinition> definitions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var signature = Signature(definitions);
        lock (_sync)
        {
            if (_entries.TryGetValue(userSid, out var entry) && entry.Signature == signature)
            {
                if (!entry.Refreshing && DateTimeOffset.UtcNow - entry.RefreshedAtUtc >= _lifetime)
                    StartRefresh(entry, userSid, definitions);
                return Task.FromResult(entry.Index);
            }

            entry = new CacheEntry
            {
                Definitions = definitions,
                Signature = signature,
                Index = new Windows11ClsidImpactIndex(definitions),
                RefreshedAtUtc = DateTimeOffset.UtcNow,
            };
            _entries[userSid] = entry;
            if (definitions.Count == 0)
            {
                // Nothing can match a package reference, so no registry walk is needed.
                entry.Index.MarkRegistryScanComplete();
            }
            else
            {
                entry.Refreshing = true;
                var index = entry.Index;
                _ = Task.Run(() =>
                {
                    try { _scan(userSid, index); }
                    catch (Exception) { /* The index stays incomplete and automatic isolation stays suspended. */ }
                    lock (_sync)
                    {
                        if (ReferenceEquals(_entries.GetValueOrDefault(userSid), entry))
                        {
                            entry.RefreshedAtUtc = DateTimeOffset.UtcNow;
                            entry.Refreshing = false;
                        }
                    }
                });
            }
            return Task.FromResult(entry.Index);
        }
    }

    private void StartRefresh(CacheEntry entry, string userSid, IReadOnlyList<PackagedContextMenuDefinition> definitions)
    {
        entry.Refreshing = true;
        var replacement = new Windows11ClsidImpactIndex(definitions);
        // Keep serving the previous complete index until the replacement finishes. The new
        // index becomes visible when the scan ends, complete or not: a failed or truncated
        // replacement must suspend automatic policy instead of leaving stale complete evidence.
        _ = Task.Run(() =>
        {
            try { _scan(userSid, replacement); }
            catch (Exception) { /* The replacement stays incomplete; the next expiry tries again. */ }
            lock (_sync)
            {
                if (!ReferenceEquals(_entries.GetValueOrDefault(userSid), entry))
                {
                    // Entry was replaced by one for newer declarations.
                    return;
                }
                entry.Index = replacement;
                entry.RefreshedAtUtc = DateTimeOffset.UtcNow;
                entry.Refreshing = false;
            }
        });
    }

    private static string Signature(IReadOnlyList<PackagedContextMenuDefinition> definitions)
    {
        var text = new StringBuilder();
        foreach (var definition in definitions)
        {
            text.Append(definition.Clsid).Append('\u001f')
                .Append(definition.DisplayName).Append('\u001f')
                .Append(definition.DiscoveryComplete).Append('\u001f')
                .Append(definition.Package.FullName).Append('\u001f')
                .Append(definition.Package.FamilyName).Append('\u001f')
                .Append(definition.Package.Name).Append('\u001f')
                .Append(definition.Package.DisplayName).Append('\u001f')
                .Append(definition.Package.PublisherDisplayName).Append('\u001f')
                .Append(definition.Package.InstallPath).Append('\u001f')
                .Append(definition.Package.ManifestPath).Append('\u001f')
                .Append(definition.ComServer.Clsid).Append('\u001f')
                .Append(definition.ComServer.Path).Append('\u001f')
                .Append(definition.ComServer.DeclaredPath).Append('\u001f')
                .Append(definition.ComServer.ServerDisplayName).Append('\u001f')
                .Append(definition.ComServer.ClassDisplayName).Append('\u001f')
                .Append(definition.ComServer.ServerKind).Append('\u001e');
            foreach (var verb in definition.Verbs)
                text.Append(verb.Id).Append('\u001f').Append(verb.Clsid).Append('\u001f').Append(verb.ContextType).Append('\u001f');
            text.Append('\u001e');
            foreach (var contextType in definition.ContextTypes)
                text.Append(contextType).Append('\u001f');
            text.Append('\u001e');
        }
        return text.ToString();
    }

    private static void Scan(string userSid, Windows11ClsidImpactIndex index) =>
        index.ReadRegistry(userSid, CancellationToken.None);

    private sealed class CacheEntry
    {
        public IReadOnlyList<PackagedContextMenuDefinition> Definitions { get; init; } = null!;
        public string Signature { get; init; } = string.Empty;
        public Windows11ClsidImpactIndex Index { get; set; } = null!;
        public DateTimeOffset RefreshedAtUtc { get; set; }
        public bool Refreshing { get; set; }
    }
}
