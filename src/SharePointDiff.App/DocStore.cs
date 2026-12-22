using System.IO;
using System.Reflection;
using System.Text;
using SharePointDiff.Core;

namespace SharePointDiff.App;

/// <summary>The documents embedded in the EXE (see the help/ items of the project file), named by their repo path. Nothing is read before the documentation window opens.</summary>
internal static class DocStore
{
    private const string Prefix = "help/";
    internal const string Guide = "README.md", Changelog = "CHANGELOG.md", Verification = "docs/Verification.md", License = "LICENSE", Notices = "THIRD-PARTY-NOTICES.md", RuntimeNotices = "DOTNET-THIRD-PARTY-NOTICES.txt";
    private static readonly Assembly Source = typeof(DocStore).Assembly;
    internal static string Version { get; } = Source.GetName().Version?.ToString(3) ?? "";
    internal static string ReleaseNotes => "docs/releases/v" + Version + ".md";
    internal static IReadOnlyList<string> Names { get; } = Source.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Select(n => n[Prefix.Length..]).Order(StringComparer.Ordinal).ToArray();
    internal static string? Find(string path) => Names.FirstOrDefault(n => n.Equals(path, StringComparison.OrdinalIgnoreCase));
    internal static MdDocument Load(string name)
    {
        var document = name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? MarkdownLite.Parse(Read(name)) : MarkdownLite.Plain(Read(name));
        // One page, as in the THIRD-PARTY-NOTICES.md of the ZIP. The runtime's text is not Markdown and is never read as such.
        return name == Notices ? new([.. document.Blocks, .. MarkdownLite.Plain(Read(RuntimeNotices)).Blocks]) : document;
    }
    private static string Read(string name)
    {
        using var stream = Source.GetManifestResourceStream(Prefix + name) ?? throw new InvalidOperationException("Not embedded: " + name);
        using var reader = new StreamReader(stream, Encoding.UTF8); return reader.ReadToEnd();
    }
}
