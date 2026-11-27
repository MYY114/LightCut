using System.IO;
using LightCut.Cli;
using LightCut.Core;
using LightCut.UI;

namespace LightCut;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (CliRunner.ShouldHandle(args)) return CliRunner.Run(args);

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => CrashLog.Write(e.Exception, "ThreadException");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject as Exception, "UnhandledException");
        Application.Run(new MainForm(FindProjectArgument(args)));
        return 0;
    }

    private static string? FindProjectArgument(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg.StartsWith("--")) continue;
            if (arg.EndsWith(".lcproj", StringComparison.OrdinalIgnoreCase) && File.Exists(arg))
                return arg;
        }
        return null;
    }
}

