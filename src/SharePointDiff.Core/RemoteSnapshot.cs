using System.Text.Json;

namespace SharePointDiff.Core;

internal static class RemoteSnapshot
{
    public static async Task PublishAsync(Workspace workspace, RemoteInventory inventory, bool readAll, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string path = Path.Combine(workspace.DataRoot, "remote-snapshot.json");
        if (inventory.Issues.Count != 0 && inventory.SnapshotFingerprint != null)
            inventory = inventory with { SnapshotFingerprint = null };
        if (readAll || inventory.SnapshotChanged || inventory.SnapshotFingerprint is not { } fingerprint ||
            !string.Equals(await ReadFingerprintAsync(path, ct), fingerprint, StringComparison.Ordinal))
        {
            await JsonFiles.WriteAsync(path, inventory, ct, compact: true);
            IoMetrics.Add("Remote.SnapshotWrites");
        }
    }

    private static async Task<string?> ReadFingerprintAsync(string path, CancellationToken ct)
    {
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                bufferSize: 1, FileOptions.Asynchronous);
            byte[] header = new byte[256];
            int length = await file.ReadAtLeastAsync(header, header.Length, false, ct);
            IoMetrics.Add("Metadata.Reads");
            IoMetrics.Add("Metadata.ReadBytes", length);
            IoMetrics.Add("Remote.SnapshotHeaderBytes", length);
            return ParseFingerprint(header.AsSpan(0, length));
        }
        catch (FileNotFoundException) { return null; }
        catch (JsonException) { return null; }
    }

    private static string? ParseFingerprint(ReadOnlySpan<byte> header)
    {
        var reader = new Utf8JsonReader(header, isFinalBlock: false, state: default);
        if (reader.Read() && reader.TokenType == JsonTokenType.StartObject &&
            reader.Read() && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("SnapshotFingerprint"u8) &&
            reader.Read() && reader.TokenType == JsonTokenType.String && System.Text.Unicode.Utf8.IsValid(reader.ValueSpan))
        { // a damaged byte is "no fingerprint" (rewrite), not an InvalidOperationException from GetString
            string? value = reader.GetString();
            if (reader.Read() && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("Files"u8) &&
                reader.Read() && reader.TokenType == JsonTokenType.StartArray)
                return value;
        }
        return null;
    }
}
