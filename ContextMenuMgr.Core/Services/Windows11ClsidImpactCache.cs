namespace ContextMenuMgr.Backend.Services;

/// <summary>
/// Shares the registry reference scan between snapshots for the same interactive
/// user. The index is bound to the package declarations it was built from and
/// expires on its own so classic registrations are refreshed even when package
/// discovery is unchanged.
/// </summary>
internal sealed class Windows11ClsidImpactCache
{
    private readonly Func<string, IReadOnlyList<PackagedContextMenuDefinition>, Windows11ClsidImpactIndex> _build;
    private readonly TimeSpan _lifetime;
    private readonly TimeSpan _maxBlockingWait;
    private readonly Dictionary<string, CacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    public Windows11ClsidImpactCache(
        Func<string, IReadOnlyList<PackagedContextMenuDefinition>, Windows11ClsidImpactIndex>? build = null,
        TimeSpan? lifetime = null,
        TimeSpan? maxBlockingWait = null)
    {
        _build = build ?? Build;
        _lifetime = lifetime ?? TimeSpan.FromSeconds(30);
        _maxBlockingWait = maxBlockingWait ?? TimeSpan.FromSeconds(8);
    }

    /// <summary>
    /// Returns the cached index, or starts the shared scan and waits at most the
    /// configured budget. Null means the scan is still running in the background;
    /// the caller must treat impact as unknown rather than as empty evidence.
    /// </summary>
    public async Task<Windows11ClsidImpactIndex?> GetAsync(
        string userSid,
        IReadOnlyList<PackagedContextMenuDefinition> definitions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CacheEntry entry;
        lock (_sync)
        {
            var rebuild = !_entries.TryGetValue(userSid, out entry!);
            if (!rebuild)
            {
                rebuild = !ReferenceEquals(entry.Definitions, definitions)
                    || entry.Task.IsFaulted
                    || entry.Task.IsCanceled
                    || entry.Task.IsCompletedSuccessfully
                       && DateTimeOffset.UtcNow - entry.CompletedAtUtc >= _lifetime;
                if (rebuild && entry.Task.IsFaulted) _ = entry.Task.Exception;
            }
            if (rebuild)
            {
                entry = new CacheEntry { Definitions = definitions };
                _entries[userSid] = entry;
                entry.Task = Task.Run(() =>
                {
                    var index = _build(userSid, definitions);
                    entry.CompletedAtUtc = DateTimeOffset.UtcNow;
                    return index;
                });
            }
        }

        if (entry.Task.IsCompletedSuccessfully) return entry.Task.Result;
        // Once a build has exceeded the blocking budget, later snapshots return
        // immediately until the shared scan completes instead of stalling again.
        if (entry.WaitBudgetExhausted) return null;
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        wait.CancelAfter(_maxBlockingWait);
        try
        {
            // A caller timing out must not cancel the scan shared by later snapshots.
            return await entry.Task.WaitAsync(wait.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            entry.WaitBudgetExhausted = true;
            return null;
        }
    }

    private static Windows11ClsidImpactIndex Build(
        string userSid,
        IReadOnlyList<PackagedContextMenuDefinition> definitions)
    {
        var index = new Windows11ClsidImpactIndex(definitions);
        // With no package declarations no reference can match, so the registry
        // walk would only add latency.
        if (definitions.Count > 0) index.ReadRegistry(userSid, CancellationToken.None);
        return index;
    }

    private sealed class CacheEntry
    {
        public IReadOnlyList<PackagedContextMenuDefinition> Definitions { get; init; } = null!;
        public Task<Windows11ClsidImpactIndex> Task { get; set; } = null!;
        public DateTimeOffset CompletedAtUtc { get; set; }
        public volatile bool WaitBudgetExhausted;
    }
}
