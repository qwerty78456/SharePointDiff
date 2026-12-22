using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SharePointDiff.Cli;

/// <summary>None: there is no such stream (a program without a console). Redirected: a file, a pipe or NUL.</summary>
public enum StandardStream { None, Console, Redirected }
/// <summary>Terminal: a program such as Windows Terminal, VS Code or an SSH server draws the console.</summary>
public enum ConsoleWindow { None, Hidden, Visible, Terminal }

/// <summary>Who can see this process. A question needs someone who reads the console; the sign-in page also needs a desktop in use.
/// When in doubt nobody is there: the browser stays closed and the output goes to a file as well.</summary>
/// <param name="UserSession">The process runs on the desktop of a signed-in user, not as a service or a task in the background.</param>
/// <param name="DesktopInUse">The desktop is neither locked nor covered by the sign-in screen.</param>
public sealed record ConsoleHost(StandardStream Input, StandardStream Output, StandardStream Error, ConsoleWindow Window, bool UserSession, bool DesktopInUse)
{
    /// <summary>A console window of a background session counts as visible for Windows, but it is on no screen.</summary>
    private bool Seen => Window == ConsoleWindow.Terminal || Window == ConsoleWindow.Visible && UserSession;
    public bool CanAsk => Input == StandardStream.Console && Output == StandardStream.Console && Seen;
    public bool CanOpenBrowser => CanAsk && UserSession && DesktopInUse;
    public bool OutputIsLost => IsLost(Output);
    public bool ErrorIsLost => IsLost(Error);
    private bool IsLost(StandardStream stream) => stream == StandardStream.None || stream == StandardStream.Console && !Seen;

    public static ConsoleHost Current() => new(Stream(-10), Stream(-11), Stream(-12), FindWindow(), Environment.UserInteractive, IsDesktopInUse());

    private static StandardStream Stream(int kind)
    {
        var handle = GetStdHandle(kind);
        if (handle == 0 || handle == -1) return StandardStream.None;
        return GetFileType(handle) switch
        {
            0 => StandardStream.None,
            2 when GetConsoleMode(handle, out _) => StandardStream.Console,
            _ => StandardStream.Redirected
        };
    }
    private static ConsoleWindow FindWindow()
    {
        var window = GetConsoleWindow();
        if (window == 0) return ConsoleWindow.None;
        var name = new StringBuilder(64);
        if (GetClassNameW(window, name, name.Capacity) == 0 || name.ToString() != "PseudoConsoleWindow")
            return IsWindowVisible(window) ? ConsoleWindow.Visible : IsRelayed() ? ConsoleWindow.Terminal : ConsoleWindow.Hidden;
        // The window of a pseudoconsole is never on the screen itself. Its owner, where the terminal sets one, is the real window.
        var owner = GetAncestor(window, 3);
        return owner == 0 || owner == window || IsWindowVisible(owner) ? ConsoleWindow.Terminal : ConsoleWindow.Hidden;
    }
    /// <summary>Older terminals (winpty in Git Bash, ConEmu) keep a hidden console and show its contents themselves; their helper is attached to it.</summary>
    private static bool IsRelayed()
    {
        var processes = new uint[64];
        int count = (int)Math.Min(GetConsoleProcessList(processes, (uint)processes.Length), (uint)processes.Length);
        return processes.Take(count).Any(id =>
        {
            try { using var process = Process.GetProcessById((int)id); return process.ProcessName.ToLowerInvariant() is "winpty-agent" or "conemuc" or "conemuc64"; }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; } // it has ended
        });
    }
    private static bool IsDesktopInUse()
    {
        // The desktop that receives input belongs to Windows itself while the PC is locked: opening it is refused.
        var desktop = OpenInputDesktop(0, false, 1);
        return desktop != 0 && CloseDesktop(desktop);
    }
    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int kind);
    [DllImport("kernel32.dll")] private static extern uint GetFileType(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleMode(nint handle, out uint mode);
    [DllImport("kernel32.dll")] private static extern nint GetConsoleWindow();
    [DllImport("kernel32.dll")] private static extern uint GetConsoleProcessList([Out] uint[] processes, uint count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint kind);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
}
