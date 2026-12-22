using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SharePointDiff.Core;

public enum SkipFolderKind { Text, Regex }
/// <summary>Why a rule cannot be used. The rules window shows it next to the field; in a file it is SettingsRead.</summary>
public enum SkipRuleProblem { Rules, Kind, Pattern, FolderName, Scope, Regex, MatchesEverything }

/// <summary>One folder name to leave out, in every library (Site and LibraryId null) or in one library of one site.</summary>
public sealed class SkipFolderRule
{
    public string Pattern { get; set; } = "";
    public SkipFolderKind Kind { get; set; } = SkipFolderKind.Text;
    public bool MatchCase { get; set; }
    /// <summary>Text only; an expression always sees the name as written.</summary>
    public bool MatchDiacritics { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Site { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LibraryId { get; set; }
    /// <summary>Display only: the rules are listed without connecting. Never used for matching.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LibraryTitle { get; set; }
    [JsonIgnore] public bool IsGlobal => Site == null && LibraryId == null;
    [JsonIgnore] public bool IsBuiltIn => IsGlobal && Kind == SkipFolderKind.Text && !MatchCase && !MatchDiacritics && Pattern == "Recordings";
    /// <summary>A new object each time: the type is mutable.</summary>
    public static SkipFolderRule Recordings => new() { Pattern = "Recordings" };
}

/// <summary>skip-folders.json (<see cref="CatalogStore.SkipFoldersPath"/>). Without the file the defaults below apply in memory; only the user's Save writes it.</summary>
public sealed class SkipFolderSettings : ICatalog
{
    public const int MaxRules = 200, MaxPatternLength = 256;
    // Unrelated names: an expression that matches all of them hides practically every folder.
    private static readonly string[] Probes = ["Drawings", "Hồ sơ dự án", "2026", "x-17_Z", "報告書"];
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public List<SkipFolderRule> Rules { get; set; } = [SkipFolderRule.Recordings];
    public static SkipFolderSettings Default => new();

    // One unusable rule fails the whole file: dropping it silently would let the tray offer what the user chose to skip.
    public void Validate()
    {
        if (Version != 1) throw new JsonException("Unsupported skip-folder format version.");
        if (FirstProblem() is { } bad) throw new JsonException($"Invalid skip-folder rule {bad.Index}: {bad.Problem}.");
    }

    /// <summary>The first unusable rule (index -1 for the list itself), or null.</summary>
    public (int Index, SkipRuleProblem Problem)? FirstProblem()
    {
        if (Rules == null || Rules.Count > MaxRules) return (-1, SkipRuleProblem.Rules);
        for (int i = 0; i < Rules.Count; i++) if (Check(Rules[i]) is { } problem) return (i, problem);
        return null;
    }

    /// <summary>Null when the rule can be used. Never throws. Trims a Text pattern and normalises Site and LibraryId as a side effect.</summary>
    public static SkipRuleProblem? Check(SkipFolderRule? rule)
    {
        if (rule == null) return SkipRuleProblem.Rules;
        if (!Enum.IsDefined(rule.Kind)) return SkipRuleProblem.Kind;
        if (string.IsNullOrWhiteSpace(rule.Pattern)) return SkipRuleProblem.Pattern;
        if (rule.Kind == SkipFolderKind.Text) rule.Pattern = rule.Pattern.Trim();
        if (rule.Pattern.Length > MaxPatternLength) return SkipRuleProblem.Pattern;
        if ((rule.Site == null) != (rule.LibraryId == null) || rule.LibraryId != null && string.IsNullOrWhiteSpace(rule.LibraryId)) return SkipRuleProblem.Scope;
        if (rule.Site != null)
        {
            try { rule.Site = DiffService.NormalizeSite(rule.Site); }
            catch (OperationException) { return SkipRuleProblem.Scope; }
            rule.LibraryId = LibrarySelectionStore.Id(rule.LibraryId!);
        }
        return rule.Kind == SkipFolderKind.Text ? CheckText(rule) : CheckRegex(rule);
    }

    private static SkipRuleProblem? CheckText(SkipFolderRule rule)
    {
        if (rule.Pattern.AsSpan().IndexOfAny('/', '\\') >= 0) return SkipRuleProblem.FolderName;
        try { return SkipFolderText.Fold(rule.Pattern, rule.MatchCase, rule.MatchDiacritics).Length == 0 ? SkipRuleProblem.Pattern : null; }
        catch (ArgumentException) { return SkipRuleProblem.Pattern; } // half of a surrogate pair cannot be normalised
    }

    // A repeat of 1,000 or more: "{1000}", "{1000,}" or "{2,1000}" after an even number of backslashes. No folder name is that long, and the Regex
    // constructor writes a repeated letter out in full: "a{2147483647}b" ends in OutOfMemoryException, smaller counts take gigabytes first.
    private static readonly Regex HugeRepeat = new(@"(?<!\\)(?:\\\\)*\{(?:0*[1-9][0-9]{3,}(?:,[0-9]*)?|[0-9]+,0*[1-9][0-9]{3,})\}", RegexOptions.CultureInvariant);

    private static SkipRuleProblem? CheckRegex(SkipFolderRule rule)
    {
        if (HugeRepeat.IsMatch(rule.Pattern)) return SkipRuleProblem.Regex;
        try
        {
            // Alone first: "a)|(b" is broken, but inside the whole-name wrapper it would be a valid, different expression.
            SkipFolderText.Compile(rule.Pattern, rule.MatchCase);
            var whole = SkipFolderText.CompileWholeName(rule);
            return whole.IsMatch("") || Probes.All(whole.IsMatch) ? SkipRuleProblem.MatchesEverything : null;
        }
        // NonBacktracking refuses lookarounds, backreferences, atomic groups, conditionals and oversized patterns with NotSupportedException.
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or RegexMatchTimeoutException) { return SkipRuleProblem.Regex; }
    }
}

internal static class SkipFolderText
{
    /// <summary>NFC, then optionally without combining marks (and đ/Đ as d/D, which do not decompose), then optionally upper-invariant. No culture is consulted.</summary>
    internal static string Fold(string value, bool matchCase, bool matchDiacritics)
    {
        string text = value.Normalize(NormalizationForm.FormC);
        if (!matchDiacritics)
        {
            var plain = new StringBuilder(text.Length);
            foreach (char c in text.Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
                    plain.Append(c switch { 'đ' => 'd', 'Đ' => 'D', _ => c });
            text = plain.ToString().Normalize(NormalizationForm.FormC);
        }
        return matchCase ? text : text.ToUpperInvariant();
    }

    /// <summary>The expression must match the whole folder name; "contains" is written ".*old.*".</summary>
    internal static Regex CompileWholeName(SkipFolderRule rule) => Compile("^(?:" + rule.Pattern + @")\z", rule.MatchCase);
    // NonBacktracking runs in linear time, so no expression can hang the window or the logon check.
    internal static Regex Compile(string pattern, bool matchCase) => new(pattern.Normalize(NormalizationForm.FormC),
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase), TimeSpan.FromMilliseconds(250));
}

/// <summary>Tells whether a file lies in a skipped folder: any folder name between the library's own folder and the file name matches a rule
/// that applies to that library. It reads paths only. Not thread-safe (it caches answers).</summary>
public sealed class SkipFolderMatcher
{
    private sealed record Compiled(SkipFolderRule Rule, string? Text, Regex? Regex)
    {
        public bool Matches(string name)
        {
            if (Regex == null) return SkipFolderText.Fold(name, Rule.MatchCase, Rule.MatchDiacritics) == Text;
            try { return Regex.IsMatch(name.Normalize(NormalizationForm.FormC)); }
            catch (RegexMatchTimeoutException) { return false; } // never hides a folder it could not test
        }
    }
    private sealed record RuleSet(Compiled[] Rules)
    {
        public Dictionary<string, bool> Names { get; } = new(StringComparer.Ordinal);
    }
    private readonly Dictionary<string, RuleSet> libraries = new(StringComparer.Ordinal);    // SafePaths.Key(library folder)
    private readonly Dictionary<string, RuleSet?> spellings = new(StringComparer.Ordinal);   // first path segment as written
    private readonly Dictionary<string, bool> directories = new(StringComparer.Ordinal);     // directory path as written
    public static SkipFolderMatcher None { get; } = new();
    /// <summary>False when no rule can match anything.</summary>
    public bool Enabled => libraries.Count > 0;
    private SkipFolderMatcher() { }

    /// <summary>Never throws. Null or disabled settings, or no rule for these libraries, give a matcher that skips nothing.</summary>
    /// <param name="site">In <see cref="DiffService.NormalizeSite"/> form.</param>
    public static SkipFolderMatcher Create(SkipFolderSettings? settings, string site, IReadOnlyList<LibraryInfo>? libraries)
    {
        if (settings is not { Enabled: true, Rules: not null } || libraries == null) return None;
        var rules = settings.Rules.Where(r => SkipFolderSettings.Check(r) == null && (r.IsGlobal || StringComparer.OrdinalIgnoreCase.Equals(r.Site, site)))
            .Select(r => r.Kind == SkipFolderKind.Regex ? new Compiled(r, null, SkipFolderText.CompileWholeName(r))
                : new Compiled(r, SkipFolderText.Fold(r.Pattern, r.MatchCase, r.MatchDiacritics), null)).ToArray();
        var matcher = new SkipFolderMatcher();
        foreach (var library in libraries)
        {
            string id = LibrarySelectionStore.Id(library.Id);
            var own = rules.Where(r => r.Rule.IsGlobal || r.Rule.LibraryId == id).ToArray();
            if (own.Length > 0) matcher.libraries[SafePaths.Key(library.LocalFolder)] = new(own);
        }
        return matcher.Enabled ? matcher : None;
    }

    public bool IsSkipped(DiffEntry entry) => IsSkipped(entry.RelativePath, isFile: entry.Local != null || entry.Remote != null);

    /// <param name="isFile">False for an entry that only reports an issue: its path may name a directory, so its last segment is tested too.</param>
    public bool IsSkipped(string relativePath, bool isFile)
    {
        if (!Enabled) return false;
        // Never SafePaths.Parts here: it throws on ".", empty segments and trailing spaces.
        ReadOnlySpan<char> path = relativePath.Replace('\\', '/');
        int first = path.IndexOf('/');
        if (first <= 0) return false; // a loose file in the mirror root, or the library folder itself
        var directory = isFile ? path[..path.LastIndexOf('/')] : path;
        return directory.Length > first && LibraryRules(path[..first]) is { } rules && IsSkippedDirectory(directory, first, rules);
    }

    /// <summary>The entries that are not skipped, in the same order; the same instance when no rule applies.</summary>
    public IReadOnlyList<DiffEntry> Active(IReadOnlyList<DiffEntry> entries) => Enabled ? entries.Where(e => !IsSkipped(e)).ToArray() : entries;

    private RuleSet? LibraryRules(ReadOnlySpan<char> folder)
    {
        if (spellings.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(folder, out var known)) return known;
        string text = folder.ToString();
        return spellings[text] = libraries.GetValueOrDefault(SafePaths.Key(text));
    }

    private bool IsSkippedDirectory(ReadOnlySpan<char> directory, int first, RuleSet rules)
    {
        if (directories.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(directory, out bool known)) return known;
        int cut = directory.LastIndexOf('/');
        bool result = cut > first && IsSkippedDirectory(directory[..cut], first, rules) || IsSkippedName(directory[(cut + 1)..], rules);
        return directories[directory.ToString()] = result;
    }

    private static bool IsSkippedName(ReadOnlySpan<char> name, RuleSet rules)
    {
        if (rules.Names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out bool known)) return known;
        string text = name.ToString();
        return rules.Names[text] = rules.Rules.Any(r => r.Matches(text));
    }
}
