using System.IO;

namespace LightCut.Core;

public static class CrashLog
{
    public static string FilePath => Path.Combine(FFmpegLocator.UserDataDir, "ui-error.log");

    public static void Write(Exception? ex, string context)
    {
        try
        {
            Directory.CreateDirectory(FFmpegLocator.UserDataDir);
            File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // 日志写入失败时忽略
        }
    }
}
