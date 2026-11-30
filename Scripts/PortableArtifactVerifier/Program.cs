using System.Text.Json;
using ContextMenuMgr.PortableArtifactVerifier;

try
{
    var options = Parse(args);
    var inventory = PortableBundleInspector.Inspect(
        options["exe"], options["publish-dir"], options["rid"], options["mode"], options["version"],
        options.GetValueOrDefault("inputs-dir"), options.GetValueOrDefault("probehost-input-root"),
        options.GetValueOrDefault("final-asset"));
    Console.WriteLine(JsonSerializer.Serialize(inventory, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Portable artifact verification failed: {ex.Message}");
    return 1;
}

static Dictionary<string, string> Parse(string[] args)
{
    if (args.Length == 0 || args[0] is "-h" or "--help")
        throw new ArgumentException("Usage: ContextMenuMgr.PortableArtifactVerifier inspect --exe <path> --publish-dir <path> --rid <win-x86|win-x64|win-arm64> --mode <self-contained|framework-dependent> --version <version> [--inputs-dir <path>] [--probehost-input-root <path>] [--final-asset <path>]");

    if (args[0] != "inspect") throw new ArgumentException($"Unknown command '{args[0]}'. Expected 'inspect'.");
    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 1; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
            throw new ArgumentException($"Expected a named option and value near '{args[i]}'.");
        var key = args[i][2..];
        if (!values.TryAdd(key, args[++i])) throw new ArgumentException($"Duplicate option '--{key}'.");
    }
    foreach (var required in new[] { "exe", "publish-dir", "rid", "mode", "version" })
        if (!values.ContainsKey(required)) throw new ArgumentException($"Missing required option '--{required}'.");
    var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "exe", "publish-dir", "rid", "mode", "version", "inputs-dir", "probehost-input-root", "final-asset" };
    var unknown = values.Keys.FirstOrDefault(x => !allowed.Contains(x));
    if (unknown is not null) throw new ArgumentException($"Unknown option '--{unknown}'.");
    return values;
}
