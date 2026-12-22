using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text;

namespace SharePointDiff.Core;

public sealed record FileIdentity(ulong VolumeSerial, string FileId, long Size, long CreationTime, long LastWriteTime, long ChangeTime);

internal static class NativeFileInfo
{
    [StructLayout(LayoutKind.Sequential)] private struct BasicInfo { public long Creation, Access, Write, Change; public uint Attributes; }
    [StructLayout(LayoutKind.Sequential)] private struct IdInfo { public ulong Volume, Low, High; }
    [StructLayout(LayoutKind.Sequential)] private struct StandardInfo { public long Allocation, Length; public uint Links; public byte DeletePending, Directory; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out BasicInfo info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out IdInfo info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out StandardInfo info, uint size);
    public static FileIdentity? TryRead(FileStream file) => TryRead(file.SafeFileHandle);
    private static FileIdentity? TryRead(SafeFileHandle file)
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (!GetFileInformationByHandleEx(file, 0, out BasicInfo basic, (uint)Marshal.SizeOf<BasicInfo>()) ||
            !GetFileInformationByHandleEx(file, 18, out IdInfo id, (uint)Marshal.SizeOf<IdInfo>()) ||
            !GetFileInformationByHandleEx(file, 1, out StandardInfo standard, (uint)Marshal.SizeOf<StandardInfo>())) return null;
        IoMetrics.Add("Identity.Reads");
        return new(id.Volume, id.Low.ToString("x16") + id.High.ToString("x16"), standard.Length, basic.Creation, basic.Write, basic.Change);
    }
    public static FileIdentity? DirectoryIdentity(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        const uint backupSemantics = 0x02000000;
        using var handle = CreateFileW(Path.TrimEndingDirectorySeparator(path), 0, 7, IntPtr.Zero, 3, backupSemantics, IntPtr.Zero);
        return handle.IsInvalid ? null : TryRead(handle);
    }
    public static bool SameObject(FileIdentity? a, FileIdentity? b) => a != null && b != null && a.VolumeSerial == b.VolumeSerial && a.FileId == b.FileId;
    public static string? FinalPath(FileStream file)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var text = new StringBuilder(512);
        uint size = GetFinalPathNameByHandleW(file.SafeFileHandle, text, (uint)text.Capacity, 0);
        if (size == 0) return null;
        if (size >= text.Capacity)
        {
            if (size > 32768) return null;
            text.EnsureCapacity((int)size + 1);
            if (GetFinalPathNameByHandleW(file.SafeFileHandle, text, (uint)text.Capacity, 0) == 0) return null;
        }
        string path = text.ToString();
        return path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..] : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);
    /// <summary>Bytes the current user may still write in this folder. Asks for the folder itself: DriveInfo knows drive letters only, not \\server\share.</summary>
    public static long FreeBytes(string folder)
    {
        if (!OperatingSystem.IsWindows()) return new DriveInfo(folder).AvailableFreeSpace;
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        // .NET adds the prefix for long paths itself; a direct call must do so where Windows long paths are off (the default).
        if (path.Length >= 240 && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            path = path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
        if (GetDiskFreeSpaceExW(path, out ulong available, out _, out _)) return (long)Math.Min(available, long.MaxValue);
        int error = Marshal.GetLastPInvokeError();
        throw new IOException($"Could not read the free space of {folder}: {Marshal.GetPInvokeErrorMessage(error)}", unchecked((int)0x80070000) | error);
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetDiskFreeSpaceExW(string folder, out ulong available, out ulong total, out ulong free);
    public static bool SupportsCache(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { var drive = new DriveInfo(Path.GetPathRoot(path)!); return drive.DriveType == DriveType.Fixed && drive.DriveFormat == "NTFS"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
    public static int ManualHashParallelism(string root)
    {
        if (!SupportsCache(root)) return 1;
        using var volume = CreateFileW(@"\\.\" + Path.GetPathRoot(root)!.TrimEnd('\\'), 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid) return 1;
        byte[] query = new byte[12]; query[0] = 7; // StorageDeviceSeekPenaltyProperty, PropertyStandardQuery
        byte[] descriptor = new byte[12];
        return DeviceIoControl(volume, 0x002D1400, query, query.Length, descriptor, descriptor.Length, out int returned, IntPtr.Zero) &&
            returned >= 9 && descriptor[8] == 0 ? Math.Clamp(Environment.ProcessorCount / 2, 2, 4) : 1;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
