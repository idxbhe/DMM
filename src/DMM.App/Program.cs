// DMM entry point
using System.Runtime.InteropServices;
using DMM.Cli;
using DMM.Core.Logging;
using DMM.Core.State;

namespace DMM.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Any argument means a CLI command ("status", "--version", ...): run it in the terminal instead of opening the window.
        // Git Bash and other shells resolve "dmm" to DMM.exe (not DMM.com), so their commands land here.
        if (args.Length > 0)
            return RunCli(args);

        // first, before anything can create a window: .NET refuses to change the mode afterwards and that ended DMM before it
        // opened on some PCs (seen on Windows 10). If it is refused anyway, DMM still starts; errors then use the default handler
        try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); }
        catch (InvalidOperationException) { }
        Application.ThreadException += (_, e) => ShowCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowCrash((Exception)e.ExceptionObject);
        ApplicationConfiguration.Initialize();
        AppConfig config = AppConfig.Load();
        DmmContext.ApplyColorMode(config.Theme);
        Theme.UseFonts(config);
        Application.AddMessageFilter(new MiddleDragScroll());
        Application.Run(new DmmContext(config));
        return 0;
    }

    private static int RunCli(string[] args)
    {
        AttachParentConsole();
        return new CliApp(Console.Out, Console.Error).Run(args);
    }

    private const int AttachParentProcess = -1;

    // A WinExe has no console of its own. When a terminal launches DMM.exe directly its handles are usually
    // inherited; if not (e.g. started with "start"), attach to the parent console so the output is still shown.
    private static void AttachParentConsole()
    {
        if (!OperatingSystem.IsWindows())
            return;
        bool outRedirected = Console.IsOutputRedirected;
        bool errRedirected = Console.IsErrorRedirected;
        if (outRedirected && errRedirected)
            return;
        if (!AttachConsole(AttachParentProcess))
            return;
        if (!outRedirected)
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        if (!errRedirected)
            Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int dwProcessId);

    private static void ShowCrash(Exception e)
    {
        Log.Error("Unexpected error: " + e);
        string message = e.Message + (Log.FilePath != null ? $"\n\nDetails are in {Log.FilePath}" : "");
        // the themed dialog needs the UI thread; errors from other threads get the plain one
        if (Application.MessageLoop)
            MessageForm.Info(null, "DMM hit an error", message, Tone.Bad);
        else
            MessageBox.Show(message, "DMM", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
