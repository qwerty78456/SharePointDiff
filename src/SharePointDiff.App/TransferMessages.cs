using SharePointDiff.Core;

namespace SharePointDiff.App;

internal static class TransferMessages
{
    public static string Format(LocalizationService l, string code, TransferDiagnostic? d)
    {
        var lines = new List<string> { l["Error" + code] };
        if (d == null) return lines[0];

        lines.Add(l.Format("TransferStage", l["Stage" + d.Stage]));
        if (d.ExpectedBytes is long expected && d.ObservedBytes is long observed && expected != observed)
            lines.Add(l.Format(d.ObservedIsMinimum ? "TransferBytesMinimum" : "TransferBytes", expected, observed));
        if (d.ExpectedHash != null && d.ActualHash != null)
            lines.Add(l.Format("TransferHashes", d.ExpectedHash, d.ActualHash));
        if (d.Changes != null)
            foreach (var change in d.Changes)
                lines.Add(l.Format("TransferValue", l["Changed" + change.Field], Value(change.Before), Value(change.After)));
        if (d.RecheckError != null)
            lines.Add(l.Format("TransferRecheckFailed", l["Error" + d.RecheckError]));
        return string.Join(Environment.NewLine, lines);

        string Value(string? raw) => string.IsNullOrEmpty(raw) ? l["TransferMissingValue"] :
            raw == "Present" ? l["TransferPresent"] : raw == "RemoteMissing" ? l["ErrorRemoteMissing"] : raw;
    }
}
