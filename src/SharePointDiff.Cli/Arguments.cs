using SharePointDiff.Core;

namespace SharePointDiff.Cli;

internal enum ReplaceMode { Keep, Ask, Selected, All }

internal sealed class Arguments
{
    private readonly Dictionary<string, List<string>> options = new(StringComparer.Ordinal);
    public string Command { get; private set; } = "help";
    public string? ProfileCommand { get; private set; }
    public string? Name { get; private set; }
    public bool Help => Command == "help" || Has("--help");
    public bool Json => Get("--format") == "json";
    public ReplaceMode Mode => Get("--overwrite") switch
    {
        "ask" => ReplaceMode.Ask, "selected" => ReplaceMode.Selected, "all" => ReplaceMode.All, _ => ReplaceMode.Keep
    };
    public bool Has(string key) => options.ContainsKey(key);
    public string? Get(string key) => Values(key).FirstOrDefault();
    public IReadOnlyList<string> Values(string key) => options.TryGetValue(key, out var values) ? values : [];

    private static readonly string[] Common = ["--help", "--format"];
    private static readonly string[] Connection = ["--site", "--root", "--profile", "--tenant", "--client-id", "--non-interactive"];
    private static readonly string[] Scope = ["--library", "--file", "--files-from", "--overwrite", "--rehash-all", "--full-remote"];
    private static readonly HashSet<string> Switches = new(["--help", "--non-interactive", "--rehash-all", "--full-remote", "--exit-code", "--version"]);

    public static Arguments Parse(string[] args)
    {
        var parsed = new Arguments();
        int i = 0;
        if (args.Length > 0 && !args[0].StartsWith('-'))
        {
            parsed.Command = args[i++];
            if (parsed.Command == "profile" && i < args.Length && !args[i].StartsWith('-'))
                parsed.ProfileCommand = args[i++];
            if (parsed.ProfileCommand is "add" or "use" && i < args.Length && !args[i].StartsWith("--", StringComparison.Ordinal))
                parsed.Name = args[i++];
        }
        string[] allowed = parsed.Command switch
        {
            "help" => [.. Common, "--version"],
            "profile" when parsed.ProfileCommand is "add" => [.. Common, "--tenant", "--client-id"],
            "profile" when parsed.ProfileCommand is null or "list" or "use" => Common,
            "libraries" => [.. Common, .. Connection],
            "compare" => [.. Common, .. Connection, .. Scope, "--save-plan", "--exit-code"],
            "apply" => [.. Common, .. Connection, .. Scope, "--plan"],
            _ => throw Invalid("Unknown command or profile subcommand.")
        };
        while (i < args.Length)
        {
            var key = args[i++];
            if (!allowed.Contains(key)) throw Invalid("Unknown option: " + key);
            if (parsed.Has(key) && key is not ("--library" or "--file")) throw Invalid("Duplicate option: " + key);
            if (!parsed.options.TryGetValue(key, out var values)) parsed.options[key] = values = [];
            if (Switches.Contains(key)) continue;
            if (i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(args[i]))
                throw Invalid("Missing value for " + key + ".");
            values.Add(args[i++]);
        }
        if (parsed.Get("--format") is not (null or "text" or "json")) throw Invalid("--format must be text or json.");
        if (parsed.Get("--overwrite") is not (null or "keep" or "ask" or "selected" or "all"))
            throw Invalid("--overwrite must be keep, ask, selected, or all.");
        if (parsed.Has("--help")) return parsed;
        if (parsed.Has("--tenant") != parsed.Has("--client-id") || (parsed.Has("--tenant") && parsed.Has("--profile")))
            throw Invalid("Use --tenant and --client-id together, or use --profile.");
        if (parsed.ProfileCommand == "add" && !parsed.Has("--tenant"))
            throw Invalid("profile add requires --tenant and --client-id.");
        if (parsed.ProfileCommand is "add" or "use" && string.IsNullOrWhiteSpace(parsed.Name))
            throw Invalid("Enter a profile name.");
        if (parsed.Mode == ReplaceMode.Selected && !parsed.Has("--file") && !parsed.Has("--files-from"))
            throw Invalid("--overwrite selected requires --file or --files-from.");
        if (parsed.Has("--plan") && (Connection.Where(k => k != "--non-interactive").Any(parsed.Has) ||
            Scope.Where(k => k is not ("--rehash-all" or "--full-remote")).Any(parsed.Has)))
            throw Invalid("A saved plan fixes the site, folder, profile, libraries, files, and overwrite decisions.");
        return parsed;
    }

    public static CliInputException Invalid(string message, string? path = null) => new("InvalidArguments", message, path);
}

internal sealed class CliInputException(string code, string message, string? path = null, Exception? inner = null)
    : Exception(message, inner)
{
    public string Code { get; } = code;
    public string? Path { get; } = path;
}
