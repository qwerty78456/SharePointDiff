using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SharePointDiff.Cli;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>QA (1.5.0): command line, saved plans and the pinned-target catalog helpers.</summary>
[Collection(nameof(ProcessEnvironmentCollection))]
public sealed class CliContractTests : IDisposable
{
    private const string Client = "11111111-1111-1111-1111-111111111111";
    private const string UnicodeFile = "Docs/Bản vẽ 東京.txt";
    private const string Generic = "The operation could not complete. Check the diagnostic log or report.";
    private static string Account => new('A', 64);
    private readonly string? previous = Environment.GetEnvironmentVariable("SPDIFF_SETTINGS_PATH");
    private readonly string settings = Path.Combine(Path.GetTempPath(), "spdiff-qacli-" + Guid.NewGuid().ToString("N"));

    public CliContractTests()
    {
        Directory.CreateDirectory(settings);
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", Path.Combine(settings, "preferences.json"));
    }
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", previous);
        if (Directory.Exists(settings)) Directory.Delete(settings, true);
    }

    // ---- JSON schema --------------------------------------------------------------------------------

    /// <summary>1.5.0 added ScanResult.Installed ([JsonIgnore]); the CLI projection must not grow new members (schemaVersion stays 1).</summary>
    [Fact]
    public async Task CompareAndApplyJsonKeepSchemaWithoutInstalledDigest()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1, 2, 3]), [1, 2, 3]);
        var edit = await mirror.LocalAsync("Docs/edit.txt", [9]);
        remote.Add(Fixture.Remote(edit.RelativePath, [8]), [8]);
        var applied = await Run(remote, ["apply", "--overwrite", "all", .. Connection(mirror)]);
        Assert.Equal(0, applied.Code);
        Assert.Equal(["command", "data", "error", "exitCode", "message", "permissions", "reportDirectory", "schemaVersion", "warnings"],
            Names(applied.Json));
        Assert.Equal(Names(applied.Json), Names(JsonDocument.Parse(applied.Text).RootElement));
        Assert.Equal(["scan", "skipped", "statistics", "stopReason", "transfers"], Names(applied.Data));
        Assert.Equal(["attempts", "backupPath", "bytesDownloaded", "diagnostic", "error", "newSha256", "oldSha256", "path", "preservedPath",
            "sharePointHash", "stalls", "status"], Names(applied.Data.GetProperty("transfers")[0]));

        // The manifest now has records, so the full scan carries Installed: it must stay out of the output.
        await File.WriteAllBytesAsync(edit.FullPath, [7]);
        var compared = await Run(remote, ["compare", .. Connection(mirror)]);
        Assert.Equal(0, compared.Code);
        Assert.Equal(1, compared.Json.GetProperty("schemaVersion").GetInt32());
        string[] scanKeys = ["counts", "entries", "estimate", "isPartial", "issues", "libraries", "mappingWarnings", "remoteReads", "reportDirectory",
            "root", "savedPlan", "scannedAt", "selected", "site", "statistics"];
        Assert.Equal(scanKeys, Names(compared.Data));
        Assert.Equal(scanKeys, Names(applied.Data.GetProperty("scan")));
        foreach (var entry in compared.Data.GetProperty("entries").EnumerateArray())
            Assert.Equal(["issue", "local", "path", "sharePoint", "status"], Names(entry));
        Assert.DoesNotContain("\"installed", compared.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"installed", applied.Text, StringComparison.OrdinalIgnoreCase);
        // scan.json is written from the ScanResult itself.
        string scanJson = await File.ReadAllTextAsync(Path.Combine(compared.Json.GetProperty("reportDirectory").GetString()!, "scan.json"));
        Assert.DoesNotContain("\"Installed\"", scanJson, StringComparison.OrdinalIgnoreCase);
    }

    // ---- Exit codes and explanations ----------------------------------------------------------------

    /// <summary>Every code the CLI maps explicitly keeps its exit code and a specific explanation (BackgroundCheckOff and PinnedTargetChanged are new in 1.5.0).</summary>
    [Theory]
    [InlineData("SignInRequired", 3)]
    [InlineData("AccessDenied", 3)]
    [InlineData("AuthenticationFailed", 3)]
    [InlineData("SignInAccountChanged", 3)]
    [InlineData("PlanAccountChanged", 3)]
    [InlineData("PlanAccountUnavailable", 3)]
    [InlineData("BackgroundCheckOff", 2)]
    [InlineData("PinnedTargetChanged", 2)]
    [InlineData("AgentNotReady", 2)]
    [InlineData("SettingsRead", 2)]
    [InlineData("InvalidSite", 2)]
    [InlineData("InvalidRoot", 2)]
    [InlineData("InvalidProfile", 2)]
    [InlineData("NoLibrariesSelected", 2)]
    [InlineData("PlanWorkspaceChanged", 2)]
    [InlineData("PlanVersionUnavailable", 2)]
    [InlineData("PlanWorkspaceIdentityUnavailable", 2)]
    [InlineData("WorkspaceBusy", 5)]
    [InlineData("TokenCacheUnavailable", 5)]
    [InlineData("AuthNetworkFailed", 5)]
    [InlineData("SettingsBusy", 5)]
    [InlineData("LibraryFolderCollision", 5)]
    [InlineData("RetryLater", 5)]
    public async Task ExpectedFailureCodesMapToDocumentedExitCodes(string code, int exit)
    {
        using var mirror = new Fixture();
        var result = await Run(new FakeRemote(), ["compare", .. Connection(mirror)], connectFault: new OperationException(code, "resource"));
        Assert.Equal(exit, result.Code);
        Assert.Equal(exit, result.Json.GetProperty("exitCode").GetInt32());
        var error = result.Json.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal("Sign in", error.GetProperty("stage").GetString());
        Assert.Equal("resource", error.GetProperty("path").GetString());
        string reason = error.GetProperty("reason").GetString()!;
        Assert.NotEqual(Generic, reason);
        Assert.All(reason, c => Assert.True(c is >= ' ' and <= '~', $"non-ASCII in {code}"));
    }

    [Theory]
    [InlineData("http", 5, "HttpRequestException")]
    [InlineData("io", 5, "IOException")]
    [InlineData("access", 5, "UnauthorizedAccessException")]
    [InlineData("fault", 1, "InvalidOperationException")]
    public async Task UnexpectedAndInfrastructureExceptionsKeepTheirExitCodes(string kind, int exit, string code)
    {
        using var mirror = new Fixture();
        Exception fault = kind switch
        {
            "http" => new HttpRequestException("down"), "io" => new IOException("disk"),
            "access" => new UnauthorizedAccessException("denied"), _ => new InvalidOperationException("bug")
        };
        var result = await Run(new FakeRemote(), ["compare", .. Connection(mirror)], connectFault: fault);
        Assert.Equal(exit, result.Code);
        Assert.Equal(code, result.Error);
        Assert.Equal("test.log", result.Json.GetProperty("error").GetProperty("log").GetString());
    }

    /// <summary>Real failures produced by the CLI pipeline (not injected codes), each with its documented exit code.</summary>
    [Theory]
    [InlineData("InvalidSite", 2)]
    [InlineData("InvalidRoot", 2)]
    [InlineData("InvalidProfile", 2)]
    [InlineData("NoLibrariesSelected", 2)]
    [InlineData("AgentNotReady", 2)]
    [InlineData("SettingsRead", 2)]
    [InlineData("PlanAccountUnavailable", 3)]
    [InlineData("PlanVersionUnavailable", 2)]
    [InlineData("LibraryMappingsInvalid", 5)]
    [InlineData("StopSignIn", 3)]
    [InlineData("StopRetryLater", 5)]
    [InlineData("LibraryFault", 1)]
    [InlineData("SelectionCancelled", 130)]
    public async Task RealCliFailuresUseDocumentedExitCodes(string scenario, int exit)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        string[] connection = Connection(mirror);
        string[] command = ["compare", .. connection];
        bool nullAccount = false, redirected = true;
        string input = "";
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        string plan = Path.Combine(Path.GetDirectoryName(mirror.Root)!, "plan.json");
        switch (scenario)
        {
            case "InvalidSite": command = ["compare", "--site", "http://contoso.sharepoint.com/sites/review", "--root", mirror.Root, .. connection[4..]]; break;
            case "InvalidRoot": command = ["compare", "--site", Fixture.Site, "--root", mirror.Root + "-missing", .. connection[4..]]; break;
            case "InvalidProfile": command = ["compare", .. connection[..4], "--tenant", "contoso onmicrosoft", "--client-id", Client]; break;
            case "NoLibrariesSelected": remote.Libraries.Clear(); break;
            case "AgentNotReady":
                Directory.CreateDirectory(dataRoot);
                await File.WriteAllTextAsync(Path.Combine(dataRoot, LibrarySelectionStore.FileName), "{\"Known\":[\"list\"],");
                break;
            case "SettingsRead":
                await File.WriteAllTextAsync(CatalogStore.ProfilesPath, "{\"Version\":1,\"Profiles\":[{]}");
                command = ["compare", .. connection[..4], "--profile", "Any"];
                break;
            case "PlanAccountUnavailable": nullAccount = true; command = ["compare", "--save-plan", plan, .. connection]; break;
            case "PlanVersionUnavailable":
                remote.Add(Fixture.Remote(UnicodeFile, [1], etag: ""), [1]);
                command = ["compare", "--save-plan", plan, .. connection];
                break;
            case "LibraryMappingsInvalid":
                Directory.CreateDirectory(dataRoot);
                await File.WriteAllTextAsync(Path.Combine(dataRoot, "library-mappings.json"), "[1]");
                break;
            case "StopSignIn": remote.OnDownload = _ => throw new OperationException("SignInRequired"); command = ["apply", .. connection]; break;
            case "StopRetryLater": remote.OnDownload = _ => throw new OperationException("RetryLater"); command = ["apply", .. connection]; break;
            case "LibraryFault": remote.LibrariesFault = new InvalidOperationException("bug"); break;
            case "SelectionCancelled":
                var local = await mirror.LocalAsync("Docs/edit.txt", [2]);
                remote.Add(Fixture.Remote(local.RelativePath, [3]), [3]);
                command = ["apply", "--overwrite", "ask", .. connection];
                redirected = false; input = "q\n";
                break;
        }
        var result = await Run(remote, command, nullAccount: nullAccount, redirected: redirected, input: input);
        Assert.Equal(exit, result.Code);
        if (scenario.StartsWith("Stop", StringComparison.Ordinal))
            Assert.Equal(scenario == "StopSignIn" ? "SignInRequired" : "RetryLater", result.Data.GetProperty("stopReason").GetString());
        else if (scenario == "LibraryFault") Assert.Equal("InvalidOperationException", result.Error);
        else Assert.Equal(scenario, result.Error);
        Assert.False(File.Exists(plan));
        if (!scenario.StartsWith("Stop", StringComparison.Ordinal)) Assert.Equal(0, remote.Downloads);
    }

    /// <summary>CLAUDE.md: "a new code needs ... Explain". No test checks it. Every code that Core or the CLI can hand to the
    /// command line (thrown or reported as an issue / transfer error / stop reason) should have a specific explanation.</summary>
    [Fact]
    public void ExplainCoversEveryCodeTheCliCanPrint()
    {
        var explain = typeof(CommandLine).GetMethod("Explain", BindingFlags.NonPublic | BindingFlags.Static)!;
        var codes = SourceCodes("SharePointDiff.Core", "SharePointDiff.Cli");
        Assert.Contains("BackgroundCheckOff", codes); Assert.Contains("PinnedTargetChanged", codes); Assert.Contains("MetadataStoreCorrupt", codes);
        // Only the desktop app can produce these: agent pin resolution, legacy import, the idle scrubber.
        // DeltaExpired is always answered by one full read inside the reader; SelectionCancelled is a CliInputException with its own message.
        string[] appOnly = ["PinnedHistoryMissing", "PinnedProfileMissing", "PinnedLibraryMissing", "ImportProfileConflict", "HashCacheMismatch",
            "DeltaExpired", "SelectionCancelled"];
        var generic = codes.Except(appOnly).Where(c => (string)explain.Invoke(null, [c])! == Generic).ToArray();
        Assert.True(generic.Length == 0, "Explain falls back to the generic text for: " + string.Join(", ", generic));
    }

    /// <summary>Text output of a stopped apply prints the explanation; a stop reason must not read as an unknown failure.</summary>
    [Fact]
    public async Task StoppedApplyTextNamesTheReason()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        remote.OnDownload = _ => throw new OperationException("MetadataStoreCorrupt");
        var result = await Run(remote, ["apply", .. Connection(mirror)], json: false);
        Assert.Equal(5, result.Code);
        string line = result.Stderr.Split('\n').Single(l => l.StartsWith("Apply stopped:", StringComparison.Ordinal));
        Assert.DoesNotContain(Generic, line);
    }

    // ---- Saved plans: encodings, size threshold, corruption ---------------------------------------------

    /// <summary>JsonFiles.Read switched to a stream parser at 1 MiB in 1.5.0. Plans re-saved by Windows PowerShell 5.1
    /// (Out-File = UTF-16 LE BOM, -Encoding utf8 = UTF-8 BOM, BigEndianUnicode, UTF32) must still apply on both sides of the threshold.</summary>
    [Theory]
    [InlineData("utf8", 0)]
    [InlineData("utf8", JsonFiles.StreamReadThreshold - 1)]
    [InlineData("utf8", JsonFiles.StreamReadThreshold)]
    [InlineData("utf8bom", 0)]
    [InlineData("utf8bom", JsonFiles.StreamReadThreshold - 1)]
    [InlineData("utf8bom", JsonFiles.StreamReadThreshold)]
    [InlineData("utf8bom", 3 * JsonFiles.StreamReadThreshold)]
    [InlineData("utf16le", 0)]
    [InlineData("utf16le", 2 * JsonFiles.StreamReadThreshold)]
    [InlineData("utf16be", 0)]
    [InlineData("utf16be", 2 * JsonFiles.StreamReadThreshold)]
    [InlineData("utf32le", 0)]
    [InlineData("utf32le", 2 * JsonFiles.StreamReadThreshold)]
    public async Task SavedPlanAppliesInEveryWindowsEncodingAcrossTheStreamThreshold(string encoding, long size)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1, 2, 3]), [1, 2, 3]);
        var edit = await mirror.LocalAsync("Docs/Sửa đổi.txt", [4]);
        remote.Add(Fixture.Remote(edit.RelativePath, [5]), [5]);
        string path = await SavePlanAsync(mirror, remote, "--overwrite", "all");
        long written = Rewrite(path, encoding, size);
        if (size > 0 && encoding.StartsWith("utf8", StringComparison.Ordinal)) Assert.Equal(size, written);
        if (size > 0) Assert.True(written >= size - 4);

        using (var metrics = IoMetrics.Begin("qa"))
        {
            var plan = SavedPlan.Read(path);
            Assert.Equal(new[] { edit.RelativePath, UnicodeFile }.Order(StringComparer.Ordinal), plan.Items.Select(i => i.Path).Order(StringComparer.Ordinal));
            bool stream = written >= JsonFiles.StreamReadThreshold && encoding.StartsWith("utf8", StringComparison.Ordinal);
            Assert.Equal(stream ? 1 : 0, metrics.Snapshot().Counters.GetValueOrDefault("Metadata.StreamReads"));
        }
        var applied = await Run(remote, ["apply", "--plan", path]);
        Assert.Equal(0, applied.Code);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(Path.Combine(mirror.Root, UnicodeFile)));
        Assert.Equal(new byte[] { 5 }, await File.ReadAllBytesAsync(edit.FullPath));
        Assert.Equal(2, applied.Data.GetProperty("transfers").GetArrayLength());
    }

    /// <summary>A real plan with thousands of items (over 1 MiB, read from the stream) keeps every item and only re-checks them.</summary>
    [Fact]
    public async Task LargeRealPlanIsReadFromStreamAndNeverGainsItems()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        const int count = 4000;
        var files = new List<RemoteFile>();
        for (int i = 0; i < count; i++)
        {
            byte[] bytes = BitConverter.GetBytes(i);
            var file = Fixture.Remote($"Docs/Thư mục {i % 7}/Tệp {i:D5}.txt", bytes) with { ItemId = "item" + i, ListItemId = i.ToString() };
            remote.Add(file, bytes); files.Add(file);
        }
        string path = await SavePlanAsync(mirror, remote);
        Assert.True(new FileInfo(path).Length >= JsonFiles.StreamReadThreshold, "plan is " + new FileInfo(path).Length + " bytes");
        // Everything but two items changed on SharePoint; a new candidate appears too.
        for (int i = 2; i < count; i++) remote.Add(files[i] with { ETag = "v2" }, BitConverter.GetBytes(i));
        remote.Add(Fixture.Remote("Docs/new.txt", [1]) with { ItemId = "new" }, [1]);

        var applied = await Run(remote, ["apply", "--plan", path]);
        Assert.Equal(4, applied.Code);
        Assert.Equal(2, applied.Data.GetProperty("transfers").GetArrayLength());
        var skipped = applied.Data.GetProperty("skipped").EnumerateArray().Select(s => s.GetProperty("code").GetString()).ToArray();
        Assert.Equal(count - 2, skipped.Length);
        Assert.All(skipped, code => Assert.Equal("RemoteChanged", code));
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Docs", "new.txt")));
        Assert.Equal(2, remote.Downloads);
        Assert.True(File.Exists(Path.Combine(applied.Json.GetProperty("reportDirectory").GetString()!, "cli-skipped.json")));
    }

    /// <summary>A plan re-saved in an ANSI code page (Windows PowerShell 5.1 Set-Content) is not valid UTF-8. Whatever the size,
    /// it must end as a handled outcome (never exit 1) and never install a file under a garbled name.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2 * JsonFiles.StreamReadThreshold)]
    public async Task AnsiSavedPlanIsHandledOnBothSidesOfTheThreshold(long size)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote("Docs/Café.txt", [1]), [1]);
        string path = await SavePlanAsync(mirror, remote);
        Rewrite(path, "latin1", size);
        var applied = await Run(remote, ["apply", "--plan", path]);
        Assert.NotEqual(1, applied.Code);
        Assert.Equal(0, remote.Downloads);
        Assert.Empty(Directory.EnumerateFiles(mirror.Root, "*", SearchOption.AllDirectories));
        // Both read paths decode invalid UTF-8 as U+FFFD, so the item is not found and is skipped, whatever the plan size.
        Assert.Equal(4, applied.Code);
        Assert.Equal("RemoteMissingOrUnreadable", applied.Data.GetProperty("skipped")[0].GetProperty("code").GetString());
    }

    /// <summary>Invalid UTF-8 in a large plan, in a value, a property name or a skipped member, is InvalidPlan (exit 2), not a fault.</summary>
    [Theory]
    [InlineData("value")]
    [InlineData("name")]
    [InlineData("unknown")]
    public void LargePlanWithInvalidUtf8IsInvalidPlan(string where)
    {
        using var mirror = new Fixture();
        string path = Path.Combine(Path.GetDirectoryName(mirror.Root)!, "bad.json");
        byte[] bad = [0xC3, 0x28];
        var body = new List<byte>();
        body.AddRange("{\"FormatVersion\":1,"u8.ToArray());
        if (where == "name") { body.Add((byte)'"'); body.AddRange(bad); body.AddRange("\":1,"u8.ToArray()); }
        if (where == "unknown") { body.AddRange("\"Extra\":\""u8.ToArray()); body.AddRange(bad); body.AddRange("\","u8.ToArray()); }
        body.AddRange("\"Site\":\""u8.ToArray());
        if (where == "value") body.AddRange(bad);
        body.AddRange("\",\"Padding\":\""u8.ToArray());
        body.AddRange(Enumerable.Repeat((byte)'x', (int)JsonFiles.StreamReadThreshold));
        body.AddRange("\"}"u8.ToArray());
        File.WriteAllBytes(path, body.ToArray());
        var ex = Assert.ThrowsAny<Exception>(() => SavedPlan.Read(path));
        Assert.Equal("InvalidPlan", Assert.IsType<CliInputException>(ex).Code);
    }

    [Theory]
    [InlineData("truncated")]
    [InlineData("null")]
    [InlineData("array")]
    [InlineData("version")]
    [InlineData("nullItem")]
    [InlineData("nullLibrary")]
    [InlineData("duplicateCase")]
    [InlineData("unknownLibrary")]
    [InlineData("replaceWithoutHashes")]
    [InlineData("badSha")]
    [InlineData("traversal")]
    [InlineData("rootFile")]
    [InlineData("siteNotNormalized")]
    [InlineData("siteQuery")]
    [InlineData("rootRelative")]
    [InlineData("rootDotDot")]
    [InlineData("shortAccount")]
    [InlineData("noLibraries")]
    [InlineData("createdDefault")]
    [InlineData("negativeSize")]
    [InlineData("hugeSize")]
    [InlineData("folderTwoParts")]
    [InlineData("noProfile")]
    [InlineData("comments")]
    [InlineData("directory")]
    [InlineData("missing")]
    public async Task CorruptSavedPlanIsInvalidPlanBeforeSignIn(string corruption)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        var edit = await mirror.LocalAsync("Docs/edit.txt", [4]);
        remote.Add(Fixture.Remote(edit.RelativePath, [5]), [5]);
        string path = await SavePlanAsync(mirror, remote, "--overwrite", "all");
        var node = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        var items = node["Items"]!.AsArray();
        JsonNode Item(bool replace) => items.First(i => i!["Replace"]!.GetValue<bool>() == replace)!;
        string? text = null;
        switch (corruption)
        {
            case "truncated": text = node.ToJsonString()[..^10]; break;
            case "null": text = "null"; break;
            case "array": text = "[]"; break;
            case "version": node["FormatVersion"] = 2; break;
            case "nullItem": items.Add(null); break;
            case "nullLibrary": node["Libraries"]!.AsArray().Add(null); break;
            case "duplicateCase": items.Add(JsonNode.Parse(Item(false).ToJsonString().Replace("Docs/", "DOCS/"))); break;
            case "unknownLibrary": Item(false)["LibraryId"] = "other"; break;
            case "replaceWithoutHashes": Item(true)["LocalHashes"] = null; break;
            case "badSha": Item(true)["LocalHashes"]!["Sha256"] = "xyz"; break;
            case "traversal": Item(false)["Path"] = "Docs/../../outside.txt"; break;
            case "rootFile": Item(false)["Path"] = "loose.txt"; break;
            case "siteNotNormalized": node["Site"] = Fixture.Site + "/"; break;
            case "siteQuery": node["Site"] = Fixture.Site + "?x=1"; break;
            case "rootRelative": node["Root"] = "mirror"; break;
            case "rootDotDot": node["Root"] = mirror.Root + "\\..\\mirror"; break;
            case "shortAccount": node["AccountIdentity"] = "abc"; break;
            case "noLibraries": node["Libraries"] = new JsonArray(); break;
            case "createdDefault": node["CreatedAt"] = "0001-01-01T00:00:00+00:00"; break;
            case "negativeSize": Item(false)["Size"] = -1; break;
            case "hugeSize": text = node.ToJsonString().Replace("\"Size\":1,", "\"Size\":1e40,"); break;
            case "folderTwoParts": node["Libraries"]![0]!["Folder"] = "Docs/Sub"; break;
            case "noProfile": node["Profile"] = null; break;
            case "comments": text = "// edited\n" + node.ToJsonString(); break;
            case "directory": File.Delete(path); Directory.CreateDirectory(path); break;
            case "missing": File.Delete(path); break;
        }
        if (corruption is not ("directory" or "missing")) await File.WriteAllTextAsync(path, text ?? node.ToJsonString());
        if (corruption == "hugeSize") Assert.Contains("1e40", await File.ReadAllTextAsync(path));
        int connects = 0;
        var result = await Run(remote, ["apply", "--plan", path], onConnect: _ => connects++);
        Assert.Equal(2, result.Code);
        Assert.Equal("InvalidPlan", result.Error);
        Assert.Equal("Read saved plan", result.Json.GetProperty("error").GetProperty("stage").GetString());
        Assert.Equal(path, result.Json.GetProperty("error").GetProperty("path").GetString());
        Assert.Equal(0, connects);
        Assert.Equal(new byte[] { 4 }, await File.ReadAllBytesAsync(edit.FullPath));
        Assert.False(File.Exists(Path.Combine(mirror.Root, UnicodeFile)));
    }

    /// <summary>A hand-edited plan with Windows separators and a GUID library ID in another form still matches.</summary>
    [Fact]
    public async Task SavedPlanAcceptsBackslashPathsAndGuidLibraryIdForms()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        string id = "6f1c2a3b-0000-4000-8000-00000000abcd";
        remote.Libraries[0] = Fixture.Library with { Id = id };
        remote.Add(Fixture.Remote(UnicodeFile, [1]) with { LibraryId = id }, [1]);
        string path = await SavePlanAsync(mirror, remote);
        var node = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        node["Libraries"]![0]!["Id"] = "{" + id.ToUpperInvariant() + "}";
        node["Items"]![0]!["Path"] = UnicodeFile.Replace('/', '\\');
        await File.WriteAllTextAsync(path, node.ToJsonString());
        var applied = await Run(remote, ["apply", "--plan", path]);
        Assert.Equal(0, applied.Code);
        Assert.True(File.Exists(Path.Combine(mirror.Root, UnicodeFile)));
    }

    // ---- --files-from as Windows PowerShell 5.1 writes it ------------------------------------------------

    [Theory]
    [InlineData("utf16le", 0)]
    [InlineData("utf8bom", 0)]
    [InlineData("latin1", 2)]
    public async Task FileListEncodings(string encoding, int exit)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote("Docs/Café.txt", [1]), [1]);
        string list = Path.Combine(Path.GetDirectoryName(mirror.Root)!, "list.txt");
        File.WriteAllText(list, "Docs/Café.txt\r\n", encoding switch
        {
            "utf16le" => new UnicodeEncoding(false, true), "utf8bom" => new UTF8Encoding(true), _ => Encoding.Latin1
        });
        var result = await Run(remote, ["compare", "--files-from", list, .. Connection(mirror)]);
        Assert.Equal(exit, result.Code);
        if (exit == 0) Assert.Equal("Docs/Café.txt", Assert.Single(result.Data.GetProperty("entries").EnumerateArray()).GetProperty("path").GetString());
        else Assert.Equal("FileListReadFailed", result.Error);
    }

    // ---- library-selection.json in the CLI --------------------------------------------------------------

    [Fact]
    public async Task DamagedLibrarySelectionIsAgentNotReadyUnlessLibraryIsGiven()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        string selection = Path.Combine(dataRoot, LibrarySelectionStore.FileName);
        await File.WriteAllTextAsync(selection, "{ not json");
        var failed = await Run(remote, ["compare", .. Connection(mirror)]);
        Assert.Equal(2, failed.Code);
        Assert.Equal("AgentNotReady", failed.Error);
        Assert.Equal(selection, failed.Json.GetProperty("error").GetProperty("path").GetString());
        Assert.Contains("--library", failed.Json.GetProperty("error").GetProperty("reason").GetString());
        Assert.Equal(0, remote.InventoryCalls);
        var explicitLibrary = await Run(remote, ["compare", "--library", "LIST", .. Connection(mirror)]);
        Assert.Equal(0, explicitLibrary.Code);
        Assert.Equal("{ not json", await File.ReadAllTextAsync(selection)); // never rewritten by the CLI
    }

    /// <summary>A selection file that parses but holds null IDs (hand edit, partial write by another tool) is damaged too:
    /// it must be AgentNotReady (exit 2) like any other damaged selection, not a programming fault (exit 1).</summary>
    [Theory]
    [InlineData("{\"Known\":[\"list\"],\"Included\":[null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}")]
    [InlineData("{\"Known\":[\"list\"],\"Included\":[\"list\",null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}")]
    public async Task LibrarySelectionWithNullIdIsAgentNotReady(string content)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        await File.WriteAllTextAsync(Path.Combine(dataRoot, LibrarySelectionStore.FileName), content);
        var result = await Run(remote, ["apply", .. Connection(mirror)]);
        Assert.Equal("AgentNotReady", result.Error);
        Assert.Equal(2, result.Code);
        Assert.Equal(0, remote.Downloads);
    }

    /// <summary>"Included": null is damage too. Today it reads as "no saved selection" and widens apply to every library,
    /// including one the user left out of the group.</summary>
    [Fact]
    public async Task NullIncludedSelectionDoesNotWidenApplyScope()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Libraries.Add(new("other", "drive2", "Other", "/sites/review/Other", "Other", 1));
        remote.Add(Fixture.Remote("Docs/in.txt", [1]), [1]);
        remote.Add(Fixture.Remote("Other/out.txt", [2]) with { LibraryId = "other", DriveId = "drive2" }, [2]);
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        string selection = Path.Combine(dataRoot, LibrarySelectionStore.FileName);
        await File.WriteAllTextAsync(selection, "{\"Known\":[\"list\",\"other\"],\"Included\":[\"list\"],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        var scoped = await Run(remote, ["apply", .. Connection(mirror)]);
        Assert.Equal(0, scoped.Code);
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Other", "out.txt")));
        File.Delete(Path.Combine(mirror.Root, "Docs", "in.txt"));
        await File.WriteAllTextAsync(selection, "{\"Known\":[\"list\",\"other\"],\"Included\":null,\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        var damaged = await Run(remote, ["apply", .. Connection(mirror)]);
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Other", "out.txt")), "a damaged selection widened apply to the excluded library");
        Assert.Equal(2, damaged.Code);
        Assert.Equal("AgentNotReady", damaged.Error);
    }

    /// <summary>Mirrors ViewModels.cs after a clean Compare in the main window: read the previous selection (a damaged file
    /// counts as none), merge, write. A null ID in the previous file must not crash Merge (a fault ends the window with exit 1
    /// after every Compare, because the file is never rewritten), and the file must heal.</summary>
    [Fact]
    public async Task MainWindowSelectionMergeHealsNullIds()
    {
        using var mirror = new Fixture();
        var workspace = new Workspace(Fixture.Site, mirror.Root);
        string path = Path.Combine(workspace.DataRoot, LibrarySelectionStore.FileName);
        await File.WriteAllTextAsync(path, "{\"Known\":[\"list\",null],\"Included\":[null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        LibrarySelection? before;
        try { before = LibrarySelectionStore.Read(workspace.DataRoot); } catch (OperationException) { before = null; }
        var merged = LibrarySelectionStore.Merge(before, [Fixture.Library], [Fixture.Library], DateTimeOffset.Now);
        await LibrarySelectionStore.WriteAsync(workspace, merged, default);
        Assert.Equal(["list"], LibrarySelectionStore.Read(workspace.DataRoot)!.Included);
    }

    /// <summary>The same damage in the Core logon check (the fallback used without pinned IDs) is AgentNotReady too.</summary>
    [Fact]
    public async Task CheckAsyncWithNullSelectionIdIsAgentNotReady()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        await File.WriteAllTextAsync(Path.Combine(dataRoot, LibrarySelectionStore.FileName), "{\"Known\":null,\"Included\":[\"list\"],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => new DiffService(remote).CheckAsync(Fixture.Site, mirror.Root, null, CancellationToken.None));
        Assert.Equal("AgentNotReady", Assert.IsType<OperationException>(ex).Code);
    }

    // ---- CatalogStore.Resolve / EnsureSamePin ------------------------------------------------------------

    private static async Task<(HistoryEntry Entry, HistoryEntry Other, ConnectionProfile Profile)> PinnedAsync(string root)
    {
        ConnectionProfile profile = null!;
        await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, p => profile = p.Save(new("Hồ sơ", "contoso.onmicrosoft.com", Client)));
        HistoryEntry entry = null!, other = null!;
        await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, h =>
        {
            other = h.Visit(Fixture.Site, root + "-other", profile.Id, []);
            entry = h.Visit(Fixture.Site, root, profile.Id, []);
        });
        return (entry, other, profile);
    }

    [Fact]
    public async Task EnsureSamePinNormalizesGuidFormsAndIgnoresDuplicates()
    {
        string root = Path.Combine(settings, "mirror");
        var (entry, _, _) = await PinnedAsync(root);
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var pin = new BackgroundTarget(entry.Id, [a.ToString("D"), b.ToString("D"), a.ToString("D")]);
        Assert.Equal(entry.Id, CatalogStore.EnsureSamePin(pin, entry.Id, [a.ToString("B").ToUpperInvariant(), b.ToString("N"), b.ToString("P")]).Id);
        // Non-GUID IDs compare case-insensitively, without other normalisation.
        var named = new BackgroundTarget(entry.Id, ["Shared-Docs", "Ảnh"]);
        Assert.Equal(entry.Id, CatalogStore.EnsureSamePin(named, entry.Id, ["shared-docs", "ẢNH"]).Id);
        Assert.Equal("PinnedTargetChanged", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(named, entry.Id, ["shared-docs", "Anh"])).Code);
    }

    [Fact]
    public async Task EnsureSamePinRefusesMissingOrWiderCheckedTargets()
    {
        string root = Path.Combine(settings, "mirror");
        var (entry, other, _) = await PinnedAsync(root);
        string a = Guid.NewGuid().ToString(), b = Guid.NewGuid().ToString();
        var pin = new BackgroundTarget(entry.Id, [a, b]);
        Assert.Equal("PinnedTargetChanged", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(pin, null, [a, b])).Code);
        Assert.Equal("PinnedTargetChanged", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(pin, entry.Id, [])).Code);
        Assert.Equal("PinnedTargetChanged", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(pin, entry.Id, [a, b, Guid.NewGuid().ToString()])).Code);
        Assert.Equal("PinnedTargetChanged", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(pin, Guid.Empty, [a, b])).Code);
        Assert.Equal("PinnedTargetChanged", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(new(other.Id, [a, b]), entry.Id, [a, b])).Code);
        var error = Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(pin, null, []));
        Assert.Equal(SettingsStore.PathName, error.ItemPath);
    }

    /// <summary>Resolve runs first: a pin to a removed history entry or profile is reported as such, not as a changed target.</summary>
    [Fact]
    public async Task EnsureSamePinReportsMissingPinTargetsBeforeComparing()
    {
        string root = Path.Combine(settings, "mirror");
        var (entry, _, profile) = await PinnedAsync(root);
        string a = Guid.NewGuid().ToString();
        Assert.Equal("PinnedHistoryMissing", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(new(Guid.NewGuid(), [a]), entry.Id, [a])).Code);
        Assert.Equal("BackgroundCheckOff", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(null, null, [])).Code);
        await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, p => { p.Profiles.Clear(); p.DefaultId = null; });
        var missing = Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(new(entry.Id, [a]), entry.Id, [a]));
        Assert.Equal(("PinnedProfileMissing", CatalogStore.ProfilesPath), (missing.Code, missing.ItemPath));
        await File.WriteAllTextAsync(CatalogStore.HistoryPath, "{\"Version\":1,\"Entries\":[{\"Id\":null}]}");
        var damaged = Assert.Throws<OperationException>(() => CatalogStore.Resolve(new(entry.Id, [a])));
        Assert.Equal(("SettingsRead", CatalogStore.HistoryPath), (damaged.Code, damaged.ItemPath));
        Assert.NotNull(profile);
    }

    /// <summary>A pin in preferences.json with an invalid library list is a damaged settings file (SettingsRead), never a null pin
    /// (BackgroundCheckOff) and never a crash.</summary>
    [Theory]
    [InlineData("{\"Version\":1,\"Target\":{\"EntryId\":\"00000000-0000-0000-0000-000000000000\",\"LibraryIds\":[\"a\"]}}")]
    [InlineData("{\"Version\":1,\"Target\":{\"EntryId\":\"6f1c2a3b-0000-4000-8000-00000000abcd\",\"LibraryIds\":[]}}")]
    [InlineData("{\"Version\":1,\"Target\":{\"EntryId\":\"6f1c2a3b-0000-4000-8000-00000000abcd\",\"LibraryIds\":null}}")]
    [InlineData("{\"Version\":1,\"Target\":{\"EntryId\":\"6f1c2a3b-0000-4000-8000-00000000abcd\",\"LibraryIds\":[\" \"]}}")]
    [InlineData("{\"Version\":1,\"Target\":{\"EntryId\":\"6f1c2a3b-0000-4000-8000-00000000abcd\",\"LibraryIds\":[null]}}")]
    [InlineData("{\"Version\":1,\"Target\":{\"EntryId\":\"6f1c2a3b-0000-4000-8000-00000000abcd\"}}")]
    public async Task DamagedPinIsSettingsRead(string content)
    {
        await File.WriteAllTextAsync(SettingsStore.PathName, content);
        var error = Assert.Throws<OperationException>(() => SettingsStore.LoadExisting());
        Assert.Equal("SettingsRead", error.Code);
    }

    [Fact]
    public async Task PreferencesWithoutTargetResolveToBackgroundCheckOff()
    {
        await File.WriteAllTextAsync(SettingsStore.PathName, "{\"Version\":1,\"Target\":null}");
        var prefs = SettingsStore.LoadExisting();
        Assert.NotNull(prefs);
        Assert.False(prefs!.StartWithWindows);
        Assert.Equal("BackgroundCheckOff", Assert.Throws<OperationException>(() => CatalogStore.Resolve(prefs.Target)).Code);
    }

    // ---- Resource checks stay meaningful for the new keys -------------------------------------------------

    /// <summary>Mutation check: the resource tests must see the new 1.5.0 codes in Core and App and require them in all three files.</summary>
    [Fact]
    public void ResourceCodeScanSeesTheNewCodes()
    {
        var codes = SourceCodes("SharePointDiff.Core", "SharePointDiff.App");
        foreach (string code in new[] { "BackgroundCheckOff", "PinnedTargetChanged", "AgentNotReady", "PinnedHistoryMissing", "PinnedProfileMissing" })
        {
            Assert.Contains(code, codes);
            foreach (string file in new[] { "Strings.resx", "Strings.en-US.resx", "Strings.vi-VN.resx" })
                Assert.Contains("name=\"Error" + code + "\"", File.ReadAllText(Path.Combine(RepoRoot(), "src", "SharePointDiff.App", "Resources", file)));
        }
    }

    // ---- helpers ------------------------------------------------------------------------------------------

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
        Assert.NotNull(dir); return dir!.FullName;
    }

    /// <summary>Same extraction as ResourceTests.EveryErrorCodeHasLocalizedString, over the given projects.</summary>
    private static SortedSet<string> SourceCodes(params string[] projects)
    {
        var direct = new[]
        {
            @"OperationException\(\s*""(\w+)""", @"(?:issues|Issues)\.Add\(new\(""(\w+)""", @"(?:Issue|problem)\s*\??=\s*new\(""(\w+)""",
            @"\?\s*new\(""(\w+)""", @"new OperationIssue\(""(\w+)""", @"FailAsync\(\w+, \w+, ""(\w+)""\)"
        };
        var codes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string project in projects)
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", project), "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
                foreach (string line in File.ReadLines(file))
                {
                    foreach (string pattern in direct) foreach (Match m in Regex.Matches(line, pattern)) codes.Add(m.Groups[1].Value);
                    foreach (string anchor in new[] { "op.Code", "?.Code ??", "OperationException(status", "Code: \"", "ShowProblem(" })
                        for (int at = line.IndexOf(anchor, StringComparison.Ordinal); at >= 0; at = line.IndexOf(anchor, at + anchor.Length, StringComparison.Ordinal))
                        {
                            string tail = line[at..]; int stop = tail.IndexOfAny([';', '}']); if (stop >= 0) tail = tail[..stop];
                            foreach (Match m in Regex.Matches(tail, @"""([A-Z][A-Za-z]+)""")) codes.Add(m.Groups[1].Value);
                        }
                }
        // Pure UI/state words picked up by the anchors, not codes.
        codes.RemoveWhere(c => c is "Applying" or "Hashing" or "Downloading" or "Verified" or "Error");
        return codes;
    }

    private static string[] Names(JsonElement element) => element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

    private static string[] Connection(Fixture f) =>
        ["--site", Fixture.Site, "--root", f.Root, "--tenant", "contoso.onmicrosoft.com", "--client-id", Client];

    private static async Task<string> SavePlanAsync(Fixture mirror, FakeRemote remote, params string[] extra)
    {
        string path = Path.Combine(Path.GetDirectoryName(mirror.Root)!, "plan-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        var compared = await Run(remote, ["compare", .. extra, "--save-plan", path, .. Connection(mirror)]);
        Assert.Equal(0, compared.Code);
        Assert.True(File.Exists(path));
        remote.ResetCounters();
        return path;
    }

    /// <summary>Re-encodes a plan the way an editor or Windows PowerShell 5.1 would: raw Unicode, CRLF, optional BOM, padded with whitespace.</summary>
    private static long Rewrite(string path, string encoding, long size)
    {
        var node = JsonNode.Parse(File.ReadAllText(path))!;
        string text = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
            .Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n";
        Encoding enc = encoding switch
        {
            "utf8" => new UTF8Encoding(false), "utf8bom" => new UTF8Encoding(true), "utf16le" => new UnicodeEncoding(false, true),
            "utf16be" => new UnicodeEncoding(true, true), "utf32le" => new UTF32Encoding(false, true), "latin1" => Encoding.Latin1,
            _ => throw new ArgumentException(encoding)
        };
        byte[] preamble = enc.GetPreamble();
        long current = preamble.Length + enc.GetByteCount(text);
        if (size > current)
        {
            int unit = enc.GetByteCount(" ");
            text = "{" + new string(' ', (int)((size - current) / unit)) + text[1..];
        }
        byte[] bytes = [.. preamble, .. enc.GetBytes(text)];
        File.WriteAllBytes(path, bytes);
        return bytes.LongLength;
    }

    private sealed record RunResult(int Code, string Text, string Stderr)
    {
        public JsonElement Json { get { using var doc = JsonDocument.Parse(Text); return doc.RootElement.Clone(); } }
        public JsonElement Data => Json.GetProperty("data");
        public string? Error => Json.GetProperty("error").GetProperty("code").GetString();
    }

    private static async Task<RunResult> Run(FakeRemote remote, string[] args, bool redirected = true, string input = "", bool nullAccount = false,
        Action<bool>? onConnect = null, Exception? connectFault = null, bool json = true, CancellationToken ct = default)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader(input);
        var cli = new CommandLine(stdin, stdout, stderr, redirected, (_, _, _) => "test.log", "1.5.0")
        {
            Connect = (_, _, interactive, _) =>
            {
                onConnect?.Invoke(interactive);
                if (connectFault != null) throw connectFault;
                return Task.FromResult(new CliSession(remote, nullAccount ? null : Account, []));
            }
        };
        int code = await cli.RunAsync(json ? [.. args, "--format", "json"] : args, ct);
        return new(code, stdout.ToString(), stderr.ToString());
    }
}
