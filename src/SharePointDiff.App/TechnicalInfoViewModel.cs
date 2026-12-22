using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using SharePointDiff.Core;

namespace SharePointDiff.App;

/// <summary>Diagnostics the main window used to show in its footer, now behind Settings: last I/O, memory, folders.</summary>
public sealed partial class MainViewModel
{
    private string? statisticsKind;
    private DateTimeOffset? statisticsAt;
    /// <summary>Records the counters of a finished operation together with what it was and when it ended.</summary>
    private void SetStatistics(IoStatistics? value, string kind)
    {
        statistics = value; statisticsKind = kind; statisticsAt = DateTimeOffset.Now;
        Raise(nameof(IoSummary)); Raise(nameof(IoSource));
    }
    internal IoStatistics? LastStatistics => statistics;
    public string IoSource => statisticsKind == null || statisticsAt is not { } at ? "" :
        L.Format("TechIoSource", statisticsKind switch { "Connect" => L["Connect"], "Compare" => L["Compare"], "Apply" => L["Apply"], _ => L["RecheckFile"] },
            at.ToLocalTime().ToString("T", L.Culture));
    internal string FormatIo(IoStatistics s) => L.Format("IoSummary", FileRow.FormatBytes(s.Counters.GetValueOrDefault("Content.ReadBytes"), L.Culture),
        FileRow.FormatBytes(s.Counters.GetValueOrDefault("Metadata.WriteBytes"), L.Culture), s.Counters.GetValueOrDefault("Network.GraphRequests") + s.Counters.GetValueOrDefault("Network.RestRequests"));
    internal DateTimeOffset? ScannedAt => scan?.ScannedAt;
    /// <summary>The _SPDiff data folder of the last scan, computed without creating or touching anything; null in demo or before a scan.</summary>
    internal string? TechnicalDataRoot
    {
        get
        {
            if (Demo || scan is not { } current) return null;
            try { return Workspace.DataRootFor(current.SiteUrl, current.LocalRoot); }
            catch (OperationException) { return null; }
        }
    }
}

public sealed record TechnicalSection(string Title, IReadOnlyList<MetadataDisplay> Rows, string Note = "");

/// <summary>Read-only view of local figures. It never contacts SharePoint and never writes a file.</summary>
public sealed class TechnicalInfoViewModel : Observable, IDisposable
{
    private readonly DispatcherTimer timer;
    private readonly DateTime started;
    private IReadOnlyList<TechnicalSection> sections = [];
    private IReadOnlyList<MetadataDisplay> workspaceFiles = [];
    private string lastScanFile = "", copyStatus = "";
    private int ticks;
    public MainViewModel Main { get; }
    public LocalizationService L => Main.L;
    public int Samples { get; private set; }
    /// <summary>Timer refreshes only (Samples also counts refreshes caused by events), so a smoke test can prove the window is live.</summary>
    public int Ticks => ticks;
    public bool Disposed { get; private set; }
    public IReadOnlyList<TechnicalSection> Sections { get => sections; private set => Set(ref sections, value); }
    public string CopyStatus { get => copyStatus; private set => Set(ref copyStatus, value); }
    public RelayCommand CopyCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public TechnicalInfoViewModel(MainViewModel main)
    {
        Main = main;
        using (var self = Process.GetCurrentProcess()) started = self.StartTime;
        CopyCommand = new(Copy);
        RefreshCommand = new(() => { ReadFiles(); Sample(); });
        // Created stopped: it runs only while the window is visible (SetLive).
        timer = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Tick();
        Main.PropertyChanged += MainChanged;
        Main.WorkspaceChanged += ReadFilesAndSample;
        L.PropertyChanged += LanguageChanged;
        ReadFiles(); Sample();
    }
    /// <summary>Samples only while the window is visible.</summary>
    public void SetLive(bool live) { if (Disposed) return; if (live) { Sample(); timer.Start(); } else timer.Stop(); }
    private void Tick()
    {
        // File sizes change slowly; reading them every few seconds is enough and keeps each tick to one system call.
        if (++ticks % 5 == 0) ReadFiles();
        Sample();
    }
    private void MainChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IoSummary) or nameof(MainViewModel.IoSource)) Sample();
    }
    private void LanguageChanged(object? sender, PropertyChangedEventArgs e) => ReadFilesAndSample();
    private void ReadFilesAndSample() { ReadFiles(); Sample(); }

    private void ReadFiles()
    {
        string? root = Main.TechnicalDataRoot;
        if (root == null) { lastScanFile = Main.Demo ? L["TechNotCompared"] : Main.ScannedAt == null ? L["TechNotCompared"] : L["UnknownTime"]; workspaceFiles = []; return; }
        lastScanFile = Describe(Path.Combine(root, "last-scan-io.json"));
        var rows = new List<MetadataDisplay>();
        foreach (string name in new[] { "installed-manifest.json", "remote-snapshot.json", "local-hash-cache.json" })
            rows.Add(new(name, Describe(Path.Combine(root, name))));
        string state = Path.Combine(root, "remote-state");
        try
        {
            // remote-state holds a few files per library; runs\ and cache\ are never enumerated (tens of thousands of files).
            var files = Directory.Exists(state) ? new DirectoryInfo(state).EnumerateFiles("*", SearchOption.AllDirectories).ToArray() : [];
            rows.Add(new(L.Format("TechRemoteStateFolder", files.Length), FileRow.FormatBytes(files.Sum(f => f.Length), L.Culture)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rows.Add(new("remote-state", L.Format("TechFileUnreadable", ex.Message))); }
        workspaceFiles = rows;
    }
    private string Describe(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? L.Format("TechFileWritten", FileRow.FormatBytes(info.Length, L.Culture), info.LastWriteTime.ToString("g", L.Culture)) : L["TechFileMissing"];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return L.Format("TechFileUnreadable", ex.Message); }
    }

    private void Sample()
    {
        if (Disposed) return;
        Samples++;
        var memory = new List<MetadataDisplay>();
        if (ProcessMemory.TryRead(out var counters))
        {
            memory.Add(new(L["TechWorkingSet"], FileRow.FormatBytes(counters.WorkingSet, L.Culture)));
            memory.Add(new(L["TechPrivateBytes"], FileRow.FormatBytes(counters.Private, L.Culture)));
            memory.Add(new(L["TechPeak"], L.Format("TechPeakValue", FileRow.FormatBytes(counters.PeakWorkingSet, L.Culture), FileRow.FormatBytes(counters.PeakPrivate, L.Culture))));
        }
        var gc = GC.GetGCMemoryInfo();
        long loh = gc.GenerationInfo.Length > 3 ? gc.GenerationInfo[3].SizeAfterBytes : 0;
        memory.Add(new(L["TechManagedHeap"], L.Format("TechManagedHeapValue", FileRow.FormatBytes(gc.HeapSizeBytes, L.Culture), FileRow.FormatBytes(loh, L.Culture), FileRow.FormatBytes(gc.FragmentedBytes, L.Culture), gc.Index)));
        memory.Add(new(L["TechCollections"], L.Format("TechCollectionsValue", GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2))));
        memory.Add(new(L["TechRows"], Main.Rows.Count.ToString("N0", L.Culture)));
        memory.Add(new(L["TechSkipped"], Main.SkippedCount.ToString("N0", L.Culture)));

        var now = new List<MetadataDisplay> { new(L["TechNow"], Main.StatusText + (Main.ProgressPath.Length > 0 ? " · " + Main.ProgressPath : "")) };

        var compare = new List<MetadataDisplay>
        {
            new(L["TechComparedAt"], Main.ScannedAt?.ToLocalTime().ToString("g", L.Culture) ?? L["TechNotCompared"]),
            new(L["TechHashes"], Main.HashSummary),
        };
        if (Main.RemoteReadSummary.Length > 0) compare.Add(new(L["TechRemoteRead"], Main.RemoteReadSummary));
        compare.Add(new(L["TechLastScanFile"], lastScanFile));

        var io = new List<MetadataDisplay>();
        foreach (var (phase, live) in IoMetrics.Running()) io.Add(new(L.Format("TechIoLive", phase), Main.FormatIo(live) + " · " + Downloaded(live)));
        if (Main.LastStatistics is { } last)
        {
            io.Add(new(L["TechIoLast"], Main.IoSource));
            io.Add(new(L["TechIoTotals"], Main.IoSummary));
            io.Add(new(L["TechDownloaded"], Downloaded(last)));
        }
        else if (io.Count == 0) io.Add(new(L["TechIoLast"], L["TechIoNone"]));

        string version = typeof(TechnicalInfoViewModel).Assembly.GetName().Version?.ToString(3) ?? "";
        var app = new List<MetadataDisplay>
        {
            new(L["TechVersion"], version + " · .NET " + Environment.Version + " · " + RuntimeInformation.OSDescription),
            new(L["TechStarted"], started.ToString("g", L.Culture)),
            new(L["TechSettingsFolder"], SettingsStore.Folder),
        };
        if (Main.TechnicalDataRoot is { } dataRoot) app.Add(new(L["TechDataFolder"], dataRoot));

        var list = new List<TechnicalSection>
        {
            new(L["TechMemory"], memory, L["TechMemoryHint"]),
            new(L["TechNow"], now),
            new(L["TechLastCompare"], compare),
            new(L["TechIo"], io),
            new(L["IdleVerification"], [new(L["IdleVerification"], Main.IdleInfo)]),
        };
        if (workspaceFiles.Count > 0) list.Add(new(L["TechWorkspaceFiles"], workspaceFiles));
        list.Add(new(L["TechApp"], app));
        list.Add(new(L["TechSafety"], [new(L["TechSafety"], L["BackupNotice"])]));
        Sections = list;
    }
    private string Downloaded(IoStatistics s) =>
        L.Format("TechDownloadedValue", FileRow.FormatBytes(s.Counters.GetValueOrDefault("Network.FilePayloadBytes"), L.Culture), s.Counters.GetValueOrDefault("Network.ContentRequests"));

    /// <summary>Plain text for a bug report: the labels in the current language, then every counter with its invariant name.</summary>
    internal string BuildReport()
    {
        var text = new StringBuilder();
        text.AppendLine(L["AppName"] + " (SharePointDiff) " + (typeof(TechnicalInfoViewModel).Assembly.GetName().Version?.ToString(3) ?? "") + " · " + DateTimeOffset.Now.ToString("u"));
        foreach (var section in Sections)
        {
            text.AppendLine().AppendLine("[" + section.Title + "]");
            foreach (var row in section.Rows) text.AppendLine(row.Label + ": " + row.Value);
        }
        foreach (var (phase, live) in IoMetrics.Running()) AppendCounters(text, phase, live);
        if (Main.LastStatistics is { } last) AppendCounters(text, "last", last);
        return text.ToString();
    }
    private static void AppendCounters(StringBuilder text, string title, IoStatistics statistics)
    {
        text.AppendLine().AppendLine("[counters: " + title + "]");
        foreach (var (name, value) in statistics.Counters) text.AppendLine(name + " = " + value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    private void Copy()
    {
        try { Clipboard.SetText(BuildReport()); CopyStatus = L["TechCopied"]; }
        catch (ExternalException) { CopyStatus = L["TechCopyFailed"]; } // the clipboard is held by another program
    }
    public void Dispose()
    {
        if (Disposed) return;
        Disposed = true; timer.Stop();
        Main.PropertyChanged -= MainChanged; Main.WorkspaceChanged -= ReadFilesAndSample; L.PropertyChanged -= LanguageChanged;
    }
}

/// <summary>This process's memory counters in one system call (what Task Manager reads).</summary>
internal static class ProcessMemory
{
    internal readonly record struct Counters(long WorkingSet, long PeakWorkingSet, long Private, long PeakPrivate);
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx
    {
        public uint Size, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool K32GetProcessMemoryInfo(IntPtr process, out ProcessMemoryCountersEx counters, uint size);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    public static bool TryRead(out Counters counters)
    {
        if (!K32GetProcessMemoryInfo(GetCurrentProcess(), out var raw, (uint)Marshal.SizeOf<ProcessMemoryCountersEx>())) { counters = default; return false; }
        counters = new((long)raw.WorkingSetSize, (long)raw.PeakWorkingSetSize, (long)raw.PrivateUsage, (long)raw.PeakPagefileUsage);
        return true;
    }
}
