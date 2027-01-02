using ContextMenuMgr.Contracts;
using Microsoft.Win32;

namespace ContextMenuMgr.Backend.Services;

/// <summary>Read-only references in manifests and physical Classes/CommandStore registrations.</summary>
internal sealed class Windows11ClsidImpactIndex
{
    // The scan probes every Classes key it visits; a full machine tree is tens of
    // thousands of keys. Budget probes, not only existing keys: a probe whose key
    // is missing does not return its budget, so the limit cannot be hit only
    // transiently by parallel workers and then hide skipped entries as complete.
    private const int RegistryReferenceScanKeyBudget = 200000;
    private const int MaxScanParallelism = 8;

    private readonly Dictionary<Guid, List<Windows11ClsidReference>> _references = [];
    private readonly List<string> _diagnostics = [];
    private readonly object _sync = new();
    private int _remainingKeys = RegistryReferenceScanKeyBudget;
    private int _budgetDiagnosticReported;
    private volatile bool _budgetExhausted;
    private bool _scanFinished;

    public Windows11ClsidImpactIndex(IReadOnlyList<PackagedContextMenuDefinition> definitions)
    {
        if (definitions.Any(static definition => !definition.DiscoveryComplete))
            _diagnostics.Add("Package discovery was incomplete; other declarations may be unavailable.");
        foreach (var definition in definitions)
        {
            var clsid = Guid.Parse(definition.Clsid);
            if (!_references.TryGetValue(clsid, out var references))
                _references[clsid] = references = [];
            references.AddRange(definition.Verbs.Select(verb => new Windows11ClsidReference
            {
                Kind = "Package", PackageFullName = definition.Package.FullName,
                PackageDisplayName = definition.Package.DisplayName,
                PackageFamilyName = definition.Package.FamilyName, VerbId = verb.Id,
                ContextType = verb.ContextType, ComServerPath = definition.ComServer.Path,
                RegistryPath = definition.Package.ManifestPath
            }));
        }
    }

    public void ReadRegistry(string userSid, CancellationToken cancellationToken)
    {
        foreach (var (hive, path) in new[]
        {
            (RegistryHive.LocalMachine, @"SOFTWARE\Classes"),
            (RegistryHive.Users, $@"{userSid}\Software\Classes")
        })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, NativeView);
                using var classes = root.OpenSubKey(path);
                if (classes is null) { AddDiagnostic($"Missing Classes hive: {hive}\\{path}"); continue; }
                ReadClasses(classes, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            { AddDiagnostic($"{hive}\\{path}: {ex.Message}"); }
        }
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, NativeView);
            using var commands = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell");
            if (commands is not null) ReadCommands(commands, 0, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { AddDiagnostic(ex.Message); }
        MarkRegistryScanComplete();
    }

    /// <summary>Marks the registry part of the index as finished (also used for tests and empty package sets).</summary>
    internal void MarkRegistryScanComplete()
    {
        lock (_sync) _scanFinished = true;
    }

    internal static RegistryView NativeView => Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;

    // Read physical Classes roots instead of the service account's merged HKCR view.
    internal void ReadClasses(RegistryKey classes, CancellationToken cancellationToken)
    {
        var names = classes.GetSubKeyNames();
        var parallelOptions = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, MaxScanParallelism)
        };

        // Classes entries are independent registry keys and every read here is
        // side-effect free. The per-key scan dominates snapshot latency, so read
        // the independent top-level registrations concurrently.
        Parallel.ForEach(names, parallelOptions, name =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsNestedContainer(name)) return;
            ReadChild(classes, name, key => ReadRegistration(key, cancellationToken));
        });

        // CLSID and SystemFileAssociations hold the bulk of the tree. Expand one
        // container at a time and parallelize its children, so nested work never
        // oversubscribes the thread pool.
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsNestedContainer(name)) continue;
            ReadChild(classes, name, key =>
            {
                ReadRegistration(key, cancellationToken);
                Parallel.ForEach(key.GetSubKeyNames(), parallelOptions, child =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ReadChild(key, child, nested => ReadRegistration(nested, cancellationToken));
                });
            });
        }
    }

    private static bool IsNestedContainer(string name) =>
        name.Equals("CLSID", StringComparison.OrdinalIgnoreCase)
        || name.Equals("SystemFileAssociations", StringComparison.OrdinalIgnoreCase);

    private void ReadRegistration(RegistryKey key, CancellationToken cancellationToken)
    {
        ReadMenuLocations(key, cancellationToken);
        ReadChild(key, "Background", background => ReadMenuLocations(background, cancellationToken));
    }

    private void ReadMenuLocations(RegistryKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Most CLSID/ProgID keys have neither shell nor shellex. Probe the two
        // known locations directly instead of materializing every child name.
        ReadChild(key, "shell", shell => ReadCommands(shell, 0, cancellationToken));
        ReadHandlers(key, cancellationToken);
    }

    private void ReadHandlers(RegistryKey key, CancellationToken cancellationToken)
    {
        ReadChild(key, "shellex", extensions =>
        {
            foreach (var kind in extensions.GetSubKeyNames())
                ReadChild(extensions, kind, handlers =>
                {
                    AddClassic(handlers.GetValue(null)?.ToString(), handlers.Name);
                    foreach (var handler in handlers.GetSubKeyNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        ReadChild(handlers, handler, registration =>
                        {
                            var value = registration.GetValue(null)?.ToString();
                            AddClassic(Guid.TryParse(value, out _) ? value : handler, registration.Name);
                        });
                    }
                });
        });
    }

    private void ReadCommands(RegistryKey shell, int depth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (depth > 8) { AddDiagnostic($"Command nesting budget exceeded: {shell.Name}"); return; }
        foreach (var name in shell.GetSubKeyNames())
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadChild(shell, name, command =>
            {
                AddClassic(command.GetValue("ExplorerCommandHandler")?.ToString(), command.Name);
                AddClassic(command.GetValue("DelegateExecute")?.ToString(), command.Name);
                ReadChild(command, "command", execution => AddClassic(execution.GetValue("DelegateExecute")?.ToString(), execution.Name));
                ReadChild(command, "DropTarget", target => AddClassic(target.GetValue("CLSID")?.ToString(), target.Name));
                ReadChild(command, "shell", children => ReadCommands(children, depth + 1, cancellationToken));
            });
        }
    }

    private void ReadChild(RegistryKey parent, string name, Action<RegistryKey> read)
    {
        if (!TryReserveKey())
        {
            ReportBudgetExceeded();
            return;
        }
        try
        {
            using var child = parent.OpenSubKey(name);
            if (child is not null)
                read(child);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { AddDiagnostic($"{parent.Name}\\{name}: {ex.Message}"); }
    }

    private bool TryReserveKey()
    {
        while (true)
        {
            var remaining = Volatile.Read(ref _remainingKeys);
            if (remaining <= 0)
            {
                _budgetExhausted = true;
                return false;
            }
            if (Interlocked.CompareExchange(ref _remainingKeys, remaining - 1, remaining) == remaining) return true;
        }
    }

    private void ReportBudgetExceeded()
    {
        if (Interlocked.Exchange(ref _budgetDiagnosticReported, 1) == 0)
            AddDiagnostic("Registry reference scan key budget exceeded.");
    }

    private void AddClassic(string? value, string path)
    {
        if (!Guid.TryParse(value, out var guid)) return;
        lock (_sync)
        {
            if (_references.TryGetValue(guid, out var references))
                references.Add(new Windows11ClsidReference { Kind = "Classic", RegistryPath = path });
        }
    }

    private void AddDiagnostic(string message)
    {
        lock (_sync)
        {
            if (_diagnostics.Count < 8 && !_diagnostics.Contains(message)) _diagnostics.Add(message);
        }
    }

    /// <summary>Whether the package and registry reference scan has finished without gaps.</summary>
    internal bool IsComplete
    {
        get
        {
            lock (_sync) return _scanFinished && !_budgetExhausted && _diagnostics.Count == 0;
        }
    }

    public Windows11ClsidImpact Get(string clsid)
    {
        var key = Guid.Parse(clsid);
        lock (_sync)
        {
            return new Windows11ClsidImpact
            {
                IsComplete = _scanFinished && !_budgetExhausted && _diagnostics.Count == 0,
                // Concurrent registry walks complete in nondeterministic order;
                // keep the public evidence order stable for logs and comparisons.
                References = _references[key].Distinct()
                    .OrderBy(static reference => reference.Kind, StringComparer.Ordinal)
                    .ThenBy(static reference => reference.RegistryPath, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static reference => reference.VerbId, StringComparer.Ordinal)
                    .ToArray(),
                Diagnostics = _diagnostics.ToArray()
            };
        }
    }
}
