using System.Runtime;

namespace SharePointDiff.Core;

/// <summary>One blocking, compacting full collection that also gives the freed memory back to Windows (only Aggressive does).
/// Call it when a Compare, an Apply or an agent check has ended, never during one: every managed thread stops for about 0.2 s.</summary>
public static class MemoryRelief
{
    public static Task AfterOperationAsync() => Task.Run(() =>
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    });
}
