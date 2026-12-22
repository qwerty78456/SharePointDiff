using System.Globalization;
using System.Runtime.InteropServices;
using SharePointDiff.Cli;
using SharePointDiff.Core;

namespace SharePointDiff.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (UseDesktop(args))
        {
            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler stop = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += stop;
        var host = ConsoleHost.Current();
        string copies = OutputCopy.BaseName(DateTime.Now, Environment.ProcessId);
        using var output = host.OutputIsLost ? new OutputCopy(Console.Out, () => Path.Combine(SettingsStore.LogDirectory, copies + ".out.txt")) : null;
        using var error = host.ErrorIsLost ? new OutputCopy(Console.Error, () => Path.Combine(SettingsStore.LogDirectory, copies + ".err.txt")) : null;
        try
        {
            return new CommandLine(Console.In, output ?? Console.Out, error ?? Console.Error, !host.CanAsk, ErrorDetails.Save,
                typeof(Program).Assembly.GetName().Version!.ToString(3))
            {
                AllowBrowser = host.CanOpenBrowser,
                ProgressInterval = error == null ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromMinutes(1)
            }.RunAsync(args, cancellation.Token).GetAwaiter().GetResult();
        }
        finally { Console.CancelKeyPress -= stop; }
    }

    private static bool UseDesktop(string[] args)
    {
        if (args.Length != 0)
            return args[0] is "--gui" or StartupCommand.Flag or "--demo" or "--ui-smoke" or "--fatal-smoke";
        // An older Windows build may give an Explorer launch a new, private console.
        // An inherited console, including Windows Terminal's pseudoconsole, has other processes.
        if (GetConsoleProcessList(new uint[2], 2) > 1) return false;
        return GetFileType(GetStdHandle(-11)) is not (1 or 3); // Output redirected to a disk file or pipe.
    }

    [DllImport("kernel32.dll")] private static extern uint GetConsoleProcessList([Out] uint[] processList, uint processCount);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int kind);
    [DllImport("kernel32.dll")] private static extern uint GetFileType(IntPtr handle);
}
