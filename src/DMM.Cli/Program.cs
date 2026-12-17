// DMM CLI entry point and GUI proxy launcher
using System.Diagnostics;

namespace DMM.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0 && TryLaunchGui())
            return CliExit.Ok;
        return new CliApp(Console.Out, Console.Error).Run(args);
    }

    private static bool TryLaunchGui()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        string gui = Path.Combine(AppContext.BaseDirectory, "DMM.exe");
        if (!File.Exists(gui))
            return false;
        Process.Start(new ProcessStartInfo(gui) { UseShellExecute = true });
        return true;
    }
}
