using System.IO;
using System.Diagnostics;
using System.Collections.Concurrent;

namespace LightCut.Core;

/// <summary>片段缩略图：异步生成 + 内存缓存。</summary>
public static class ThumbnailService
{
    private readonly record struct Request(string Path, double Time, int Generation);
    private static readonly ConcurrentDictionary<Request, Bitmap?> Cache = new();
    private static readonly ConcurrentQueue<Request> Queue = new();
    private static readonly SemaphoreSlim Signal = new(0);
    private static readonly HashSet<Request> Pending = new();
    private static readonly object Sync = new();
    private static bool _started;
    private static int _generation;

    public static event Action? ThumbnailReady;

    /// <summary>命中缓存立即返回，否则排队生成并返回 null。</summary>
    public static Bitmap? TryGet(string path, double time)
    {
        var key = new Request(path, Math.Round(time, 1), _generation);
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
        // 只从 UI 线程切换工程，避免释放正在绘制的位图。
        lock (Sync)
        {
            _generation++;
            foreach (var bitmap in Cache.Values) bitmap?.Dispose();
            Cache.Clear();
        }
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
                if (key.Generation != _generation) continue;
                var bitmap = Capture(key.Path, key.Time);
                lock (Sync)
                {
                    if (key.Generation != _generation) { bitmap?.Dispose(); continue; }
                    Cache[key] = bitmap;
                }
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

    internal static Bitmap? Capture(string path, double time, bool preview = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(path)) return null;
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
        psi.ArgumentList.Add(preview ? "scale=960:540:force_original_aspect_ratio=decrease" : "scale=200:-2");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("image2pipe");
        psi.ArgumentList.Add("-vcodec");
        psi.ArgumentList.Add("png");
        psi.ArgumentList.Add("pipe:1");

        using var process = Process.Start(psi);
        if (process == null) return null;

        using var ms = new MemoryStream();
        var image = process.StandardOutput.BaseStream.CopyToAsync(ms);
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        if (!MediaProbe.WaitForProcess(process, 8000, token)) return null;
        Task.WaitAll(image, errors);
        if (ms.Length == 0) return null;
        ms.Position = 0;
        using var temp = new Bitmap(ms);
        // Bitmap(Stream) 会保留对流的引用，必须复制一份独立位图
        return new Bitmap(temp);
    }
}

