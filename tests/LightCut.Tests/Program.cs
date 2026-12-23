using System.IO;
using LightCut.Core;
using LightCut.UI;
using LightCut.UI.Dialogs;

internal static class Program
{
    private static int _passed;

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine($"PASS  {name}");
        _passed++;
    }

    private static Clip Sample(double start, double duration = 1) =>
        new() { TimelineStart = start, SourceDuration = duration, OutPoint = duration };

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var dir = Directory.CreateTempSubdirectory("LightCutTests-");
        try
        {
            TestModel(dir.FullName);
            TestEditing();
            if (args.Length > 0) TestRender(dir.FullName, Path.GetFullPath(args[0]));
            Console.WriteLine($"{_passed} checks passed");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally { dir.Delete(true); }
    }

    private static void TestModel(string dir)
    {
        var project = Project.CreateDefault();
        var track = project.VideoTracks.Single();
        var middle = new Clip { SourceDuration = 12, TimelineStart = 3, InPoint = 4, OutPoint = 8, Speed = 2 };
        track.Clips.AddRange([Sample(0, 2), middle, Sample(6)]);
        track.TrimStart(middle, 3, 4, -10);
        Check(middle.TimelineStart == 2 && middle.InPoint == 2 && middle.TimelineEnd == 5, "左裁剪遇到上一个片段后停止，右端不变");
        track.TrimEnd(middle, 8, 20);
        Check(middle.OutPoint == 10 && middle.TimelineEnd == 6, "右裁剪不越过下一片段");
        var shortClip = Sample(0, 0.06);
        track.TrimStart(shortClip, 0, 0, 1);
        Check(shortClip.SourceLength >= 0.03999, "极短片段可裁剪");
        var dense = new Track();
        for (var i = 0; i < 600; i++) dense.Clips.Add(Sample(i));
        Check(dense.FindFreeStart(0, 1) == 600, "连续 600 段仍能找到空位");
        var hidden = project.AddTrack(TrackKind.Video);
        hidden.Enabled = false;
        hidden.Clips.Add(Sample(100));
        Check(project.Duration == 7, "禁用轨道不延长成片");
        var upper = project.AddTrack(TrackKind.Video);
        upper.Clips.Add(Sample(2));
        Check(project.FirstClipAt(2.5) == upper.Clips[0] && project.FirstClipAt(3) == middle, "上层优先，空隙透出下一层");
        var path = Path.Combine(dir, "剪辑.lcproj");
        ProjectIO.Save(project, path);
        ProjectIO.Save(project, path);
        Check(ProjectIO.Serialize(ProjectIO.Load(path)) == ProjectIO.Serialize(project), "覆盖保存和重开保持项目一致");
        Check(!Directory.EnumerateFiles(dir, "*.tmp").Any(), "工程写入不残留临时文件");
        var bad = ProjectIO.Serialize(project).Replace("\"speed\": 2", "\"speed\": \"NaN\"");
        try { ProjectIO.Deserialize(bad); throw new Exception("允许了非法速度"); }
        catch (InvalidDataException) { Check(true, "拒绝非有限片段参数"); }
        Check(Theme.Timecode(59.999) == "01:00.00" && Theme.Timecode(0.5) == "00:00.50", "时间码正确进位");
    }

    private static void TestEditing()
    {
        using var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new(-5000, -5000) };
        form.Show();
        Application.DoEvents();
        var timeline = form.Controls.OfType<TimelineControl>().Single();
        var preview = form.Controls.OfType<PreviewPanel>().Single();
        var inspector = form.Controls.OfType<InspectorPanel>().Single();
        Button FindButton(string text) => form.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<Button>()).Single(b => b.Text == text);
        var undo = FindButton("撤销");
        var redo = FindButton("重做");
        Check(!undo.Enabled && !redo.Enabled && !FindButton("导出视频").Enabled, "空工程操作状态");
        var audio = timeline.Project!.AudioTracks.Single();
        timeline.AddClip(audio, "demo.wav", new MediaInfo { Duration = 8, HasAudio = true }, 0);
        Check(undo.Enabled && FindButton("导出视频").Enabled, "添加后可以撤销或导出");
        var clip = timeline.SelectedClip!;
        timeline.PlayheadTime = 10;
        Check(!timeline.SplitAtPlayhead() && clip.OutPoint == 8, "播放头在选中片段外时分割无效");
        timeline.PlayheadTime = 3;
        Check(preview.Position == 3, "时间线与预览双向定位的时间线端");
        Check(timeline.SplitAtPlayhead() && audio.Clips.Count == 2 && audio.Clips[1].InPoint == 3, "有效分割");
        timeline.SelectClip(clip.Id);
        var speed = inspector.Controls.OfType<NumericUpDown>().Single(n => n.Maximum == 4);
        speed.Value = 0.5m;
        Check(clip.Speed == 1 && speed.Value == 1, "禁止属性调整造成同轨重叠");
        speed.Value = 2;
        undo.PerformClick();
        Check(timeline.SelectedClip?.Speed == 1 && redo.Enabled, "属性编辑可单步撤销并保留选择");
        timeline.PlayheadTime = 0;
        timeline.SplitAtPlayhead();
        FindButton("整理空轨").PerformClick();
        Check(redo.Enabled, "无效编辑不清空重做历史");
        redo.PerformClick();
        Check(timeline.SelectedClip?.Speed == 2, "重做速度调整");
        for (var i = 0; i < 3; i++) undo.PerformClick();
        Check(timeline.Project!.IsEmpty && !form.Text.EndsWith('*'), "撤销到保存点清除修改标记");
        form.Close();
        using var export = new ExportDialog(new Project { Width = 1080, Height = 1920 }, null);
        export.Controls.OfType<ComboBox>().MinBy(c => c.Left)!.SelectedIndex = 2;
        Check(export.Controls.OfType<Label>().Any(l => l.Text.Contains("720 × 1280")), "竖屏 720p 的预期输出");
    }

    private static void TestRender(string dir, string source)
    {
        var path = Path.Combine(dir, "原始 素材.mp4");
        File.Copy(source, path);
        var project = Project.CreateDefault();
        var clip = Sample(0, 2);
        clip.SourcePath = path;
        project.Tracks[0].Clips.Add(clip);
        RenderResult Render(string target, CancellationToken token = default, bool overwrite = true) =>
            RenderEngine.RenderAsync(project, new RenderOptions { OutputPath = target, Overwrite = overwrite }, token: token).GetAwaiter().GetResult();
        using (var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new(-5000, -5000) })
        {
            var panel = new PreviewPanel { Dock = DockStyle.Fill };
            form.Controls.Add(panel);
            form.Show();
            panel.SetTimeline(2, 0, true);
            var oldRequest = panel.ShowFrameAsync(project);
            panel.Position = 0.8;
            var current = panel.ShowFrameAsync(project);
            var deadline = Environment.TickCount64 + 15000;
            while ((!oldRequest.IsCompleted || !current.IsCompleted) && Environment.TickCount64 < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(20);
            }
            Check(oldRequest.IsCompletedSuccessfully && current.IsCompletedSuccessfully &&
                panel.Controls.OfType<Label>().Any(l => l.Text.StartsWith("定位帧")), "连续定位取消旧任务并显示最新帧");
            form.Close();
        }
        var original = File.ReadAllBytes(path);
        try { ProjectIO.Save(project, path); throw new Exception("允许工程覆盖源素材"); }
        catch (IOException) { Check(File.ReadAllBytes(path).SequenceEqual(original), "保存工程时保护源素材"); }
        Check(!Render(path).Success && File.ReadAllBytes(path).SequenceEqual(original), "拒绝用导出结果覆盖源素材");
        var output = Path.Combine(dir, "output.mp4");
        var adjacent = Path.Combine(dir, "output.part.mp4");
        File.WriteAllText(output, "original");
        File.WriteAllText(adjacent, "keep");
        using var cts = new CancellationTokenSource(150);
        Check(Render(output, cts.Token).Cancelled && File.ReadAllText(output) == "original", "取消渲染保留原成片");
        project.Width = 320;
        project.Height = 180;
        Check(!Render(output, overwrite: false).Success && File.ReadAllText(output) == "original", "禁止覆盖时保留目标");
        Check(Render(output).Success && MediaProbe.Probe(output)?.Width == 320, "允许覆盖时导出成功");
        Check(File.ReadAllText(adjacent) == "keep" && !Directory.EnumerateFiles(dir, ".lightcut-*").Any(), "保留同名 part 文件且清理任务临时文件");
    }
}
