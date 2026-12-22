using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SharePointDiff.Cli;

/// <summary>Writes to the console and to a file, for a run whose console nobody sees. The file is created with the first text.
/// A file that cannot be written must not stop the command.</summary>
/// <param name="location">The path of the file, asked for with the first text: a settings folder that cannot be used is reported by the command itself.</param>
public sealed class OutputCopy(TextWriter console, Func<string> location) : TextWriter
{
    /// <summary>Runs whose files stay; one JSON result of a large mirror can have more than 10 MB.</summary>
    public const int KeepRuns = 20;
    private static readonly Regex Name = new(@"^(cli-[0-9]{8}-[0-9]{6}-[0-9]{3}-[0-9]+)\.(out|err)\.txt\z");
    private readonly Lock gate = new();
    private StreamWriter? file;
    private bool failed;
    public override Encoding Encoding => console.Encoding;

    /// <summary>The common part of both file names of this process: "cli-date-time-process".</summary>
    public static string BaseName(DateTime now, int process) =>
        "cli-" + now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + process.ToString(CultureInfo.InvariantCulture);

    public override void Write(char value) => Write(value.ToString());
    public override void Write(string? value)
    {
        console.Write(value);
        if (string.IsNullOrEmpty(value)) return;
        lock (gate)
        {
            if (failed) return;
            try { (file ??= Open()).Write(value); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { failed = true; }
        }
    }
    public override void WriteLine(string? value) => Write(value + Environment.NewLine);
    public override void Flush() => console.Flush();
    protected override void Dispose(bool disposing)
    {
        if (disposing) lock (gate)
            {
                try { file?.Dispose(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                file = null; failed = true;
            }
        base.Dispose(disposing);
    }
    private StreamWriter Open()
    {
        string path = location(), folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var created = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
        // This tool's own copies, not user data: older runs go.
        foreach (var run in new DirectoryInfo(folder).GetFiles("cli-*.txt").Where(f => Name.IsMatch(f.Name))
            .GroupBy(f => Name.Match(f.Name).Groups[1].Value).OrderByDescending(g => g.Key, StringComparer.Ordinal).Skip(KeepRuns))
            foreach (var old in run)
                try { old.Delete(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return created;
    }
}
