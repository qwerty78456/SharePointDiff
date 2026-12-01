using System.Globalization;

namespace SharePointDiff.Core;

public static class RemoteFileVersion
{
    public static IReadOnlyList<SourceChange> Compare(RemoteFile before, RemoteFile after, bool allowNewHash = false)
    {
        var changes = new List<SourceChange>();
        void CompareField(string field, string? a, string? b, bool required = false)
        {
            if (a != b || required && string.IsNullOrWhiteSpace(a))
                changes.Add(new(field, a, b));
        }
        CompareField("LibraryId", before.LibraryId, after.LibraryId, true);
        CompareField("DriveId", before.DriveId, after.DriveId, true);
        CompareField("ItemId", before.ItemId, after.ItemId, true);
        CompareField("ListItemId", before.ListItemId, after.ListItemId, true);
        CompareField("Path", before.RelativePath, after.RelativePath, true);
        CompareField("Size", before.Size.ToString(CultureInfo.InvariantCulture), after.Size.ToString(CultureInfo.InvariantCulture));
        CompareField("ETag", before.ETag, after.ETag, true);
        string? oldHash = string.IsNullOrEmpty(before.QuickXorHash) ? null : before.QuickXorHash;
        string? newHash = string.IsNullOrEmpty(after.QuickXorHash) ? null : after.QuickXorHash;
        if (!allowNewHash || oldHash != null)
            CompareField("QuickXorHash", oldHash, newHash);
        return changes;
    }

    internal static void EnsureSame(RemoteFile before, RemoteFile after, string stage, bool allowNewHash = false)
    {
        var changes = Compare(before, after, allowNewHash);
        if (changes.Count > 0)
            throw new OperationException("RemoteChanged", before.RelativePath) { Diagnostic = new(stage, Changes: changes) };
    }
}
