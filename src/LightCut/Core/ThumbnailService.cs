using System.IO;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Concurrent;

namespace LightCut.Core;

/// <summary>片段缩略图：异步生成 + 内存缓存。</summary>
public static class ThumbnailService
{
    private static readonly ConcurrentDictionary<string, Bitmap?> Cache = new();
    private static readonly ConcurrentQueue<string> Queue = new();
    private static readonly SemaphoreSlim Signal = new(0);
    private static readonly HashSet<string> Pending = new();
    private static readonly object Sync = new();
    private static bool _started;
    private static int _generation;

    public static event Action? ThumbnailReady;

    private static string Key(string path, double time) =>
        $"{path}|{Math.Round(time, 1):0.0}|{_generation}";

    /// <summary>命中缓存立即返回，否则排队生成并返回 null。</summary>
    public static Bitmap? TryGet(string path, double time)
    {
        var key = Key(path, time);
        if (Cache.TryGetValue(key, out var cached)) return cached;

        lock (Sync)
        {
            if (!Pending.Add(key)) return null;
            Queue.Enqueue(key);
        }
        Signal.Release();
        EnsureWorker();
        return null;
    }

    public static void Reset()
    {
        _generation++;
        Cache.Clear();
        try { ThumbnailReady?.Invoke(); } catch { }
    }

    private static void EnsureWorker()
    {
        lock (Sync)
        {
            if (_started) return;
            _started = true;
        }
        var thread = new Thread(Worker) { IsBackground = true, Name = "LightCut-Thumbs" };
        thread.Start();
    }

    private static void Worker()
    {
        while (true)
        {
            Signal.Wait();
            if (!Queue.TryDequeue(out var key)) continue;
            try
            {
                var parts = key.Split('|');
                var path = string.Join("|", parts, 0, parts.Length - 2);
                var time = double.Parse(parts[^2], System.Globalization.CultureInfo.InvariantCulture);
                var bitmap = Capture(path, time);
                Cache[key] = bitmap;
                try { ThumbnailReady?.Invoke(); } catch { }
            }
            catch
            {
                // 忽略单张失败
            }
            finally
            {
                lock (Sync) Pending.Remove(key);
            }
        }
    }

    private static Bitmap? Capture(string path, double time)
    {
        var locator = FFmpegLocator.Instance;
        if (!locator.IsAvailable || locator.FFmpegPath == null) return null;

        var psi = new ProcessStartInfo(locator.FFmpegPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-ss");
        psi.ArgumentList.Add(time.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(path);
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add("scale=200:-2");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("image2pipe");
        psi.ArgumentList.Add("-vcodec");
        psi.ArgumentList.Add("png");
        psi.ArgumentList.Add("pipe:1");

        using var process = Process.Start(psi);
        if (process == null) return null;

        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        var stream = process.StandardOutput.BaseStream;
        while (true)
        {
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read <= 0) break;
            ms.Write(buffer, 0, read);
        }
        process.StandardError.ReadToEnd();
        process.WaitForExit(8000);
        if (ms.Length == 0) return null;
        ms.Position = 0;
        using var temp = new Bitmap(ms);
        // Bitmap(Stream) 会保留对流的引用，必须复制一份独立位图
        return new Bitmap(temp);
    }
}

