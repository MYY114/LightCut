using System.Diagnostics;
using System.IO;
using LightCut.Core;

namespace LightCut.UI.Dialogs;

/// <summary>只读的进度条，风格与主界面一致。</summary>
public sealed class ProgressLine : Control
{
    private double _value;

    public ProgressLine()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 6;
        BackColor = Theme.PanelAlt;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, 0, 1);
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.PanelAlt);
        var width = (int)(Width * _value);
        if (width <= 0) return;
        using var brush = new SolidBrush(Theme.Accent);
        g.FillRectangle(brush, 0, 0, width, Height);
    }
}

public sealed class ProjectSettingsDialog : Form
{
    private readonly ComboBox _preset;
    private readonly NumericUpDown _width;
    private readonly NumericUpDown _height;
    private readonly NumericUpDown _fps;
    private readonly Button _colorButton;
    private readonly Label _colorHint;

    public int OutputWidth { get; private set; }
    public int OutputHeight { get; private set; }
    public double Fps { get; private set; }
    public string BackgroundColor { get; private set; } = "#000000";

    public ProjectSettingsDialog(Project project)
    {
        Text = "项目设置";
        ClientSize = new Size(430, 336);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Ui;

        OutputWidth = project.Width;
        OutputHeight = project.Height;
        Fps = project.Fps;
        BackgroundColor = project.BackgroundColor;

        var title = new Label
        {
            Text = "输出规格",
            Font = Theme.Title,
            ForeColor = Theme.Text,
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(22, 18)
        };

        _preset = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = Theme.Ui,
            Location = new Point(24, 70),
            Width = 380
        };
        _preset.Items.AddRange(new object[] { "1920 × 1080（横屏 16:9）", "1280 × 720（720p）", "854 × 480（480p）", "1080 × 1920（竖屏 9:16）", "自定义" });
        _preset.SelectedIndexChanged += (_, _) => ApplyPreset();

        _width = MakeNumber(project.Width, 64, 7680);
        _height = MakeNumber(project.Height, 64, 4320);
        _fps = MakeNumber((decimal)project.Fps, 1, 120);
        _fps.DecimalPlaces = 3;
        _width.ValueChanged += (_, _) => { if (!_applying) _preset.SelectedIndex = 4; };
        _height.ValueChanged += (_, _) => { if (!_applying) _preset.SelectedIndex = 4; };

        var lblSize = MakeLabel("分辨率", 24, 118);
        _width.Location = new Point(24, 142);
        _height.Location = new Point(166, 142);
        var x = MakeLabel("×", 128, 145);

        var lblFps = MakeLabel("帧率", 24, 186);
        _fps.Location = new Point(24, 210);
        _fps.Width = 90;

        var lblColor = MakeLabel("黑边填充色", 24, 254);
        _colorButton = Theme.CreateButton("选择颜色", false, 96);
        _colorButton.Location = new Point(140, 250);
        _colorButton.Click += (_, _) => PickColor();
        _colorHint = MakeLabel(BackgroundColor, 248, 256);

        var ok = Theme.CreateButton("确定", true, 88);
        ok.Location = new Point(ClientSize.Width - 24 - ok.Width, ClientSize.Height - 24 - ok.Height);
        ok.Click += (_, _) =>
        {
            OutputWidth = (int)_width.Value;
            OutputHeight = (int)_height.Value;
            Fps = (double)_fps.Value;
            DialogResult = DialogResult.OK;
            Close();
        };
        var cancel = Theme.CreateButton("取消", false, 88);
        cancel.Location = new Point(ok.Left - 8 - cancel.Width, ok.Top);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        Controls.AddRange(new Control[] { title, _preset, lblSize, _width, x, _height, lblFps, _fps, lblColor, _colorButton, _colorHint, ok, cancel });

        AcceptButton = ok;
        CancelButton = cancel;
        SelectPreset(project.Width, project.Height);
    }

    private static Label MakeLabel(string text, int x, int y) => new()
    {
        Text = text,
        ForeColor = Theme.TextDim,
        Font = Theme.UiSmall,
        AutoSize = true,
        BackColor = Color.Transparent,
        Location = new Point(x, y)
    };

    private static NumericUpDown MakeNumber(decimal value, decimal min, decimal max) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = value,
        BackColor = Theme.PanelAlt,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Font = Theme.Mono,
        TextAlign = HorizontalAlignment.Right,
        Width = 108,
        Height = 26
    };

    private void SelectPreset(int w, int h)
    {
        var index = (w, h) switch
        {
            (1920, 1080) => 0,
            (1280, 720) => 1,
            (854, 480) => 2,
            (1080, 1920) => 3,
            _ => 4
        };
        _preset.SelectedIndex = index;
    }

    private bool _applying;

    private void ApplyPreset()
    {
        if (_applying) return;
        _applying = true;
        switch (_preset.SelectedIndex)
        {
            case 0: _width.Value = 1920; _height.Value = 1080; break;
            case 1: _width.Value = 1280; _height.Value = 720; break;
            case 2: _width.Value = 854; _height.Value = 480; break;
            case 3: _width.Value = 1080; _height.Value = 1920; break;
        }
        _applying = false;
    }

    private void PickColor()
    {
        using var dialog = new ColorDialog { Color = ColorTranslator.FromHtml(BackgroundColor), FullOpen = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        BackgroundColor = ToHex(dialog.Color);
        _colorHint.Text = BackgroundColor;
    }

    private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}

public sealed class FfmpegSetupDialog : Form
{
    private readonly Label _status;
    private readonly TextBox _path;
    private readonly Button _download;
    private readonly Button _browse;
    private readonly ProgressLine _progress;
    private readonly Label _detail;
    private readonly Button _close;

    private CancellationTokenSource? _cts;

    public FfmpegSetupDialog()
    {
        Text = "FFmpeg 设置";
        ClientSize = new Size(580, 300);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Ui;

        var title = new Label
        {
            Text = "FFmpeg 运行环境",
            Font = Theme.Title,
            ForeColor = Theme.Text,
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(22, 18)
        };
        var desc = new Label
        {
            Text = "LightCut 使用 FFmpeg 读取和导出本地素材。\n可选择现有的 ffmpeg.exe，或下载后离线使用。",
            Font = Theme.UiSmall,
            ForeColor = Theme.TextDim,
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(24, 48)
        };

        _status = new Label
        {
            Text = "检测中…",
            Font = Theme.Ui,
            ForeColor = Theme.Text,
            AutoSize = false,
            BackColor = Color.Transparent,
            Location = new Point(24, 96),
            Size = new Size(530, 20)
        };

        _path = new TextBox
        {
            ReadOnly = true,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.TextDim,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.MonoSmall,
            Location = new Point(24, 120),
            Width = 530
        };

        _download = Theme.CreateButton("自动下载 FFmpeg", true, 190);
        _download.Location = new Point(24, 160);
        _download.Click += (_, _) => StartDownload();

        _browse = Theme.CreateButton("手动指定 ffmpeg.exe", false, 170);
        _browse.Location = new Point(226, 160);
        _browse.Click += (_, _) => Browse();

        _progress = new ProgressLine { Location = new Point(24, 206), Width = 530 };
        _detail = new Label
        {
            Text = "",
            Font = Theme.MonoSmall,
            ForeColor = Theme.TextFaint,
            AutoSize = false,
            BackColor = Color.Transparent,
            Location = new Point(24, 218),
            Size = new Size(530, 18)
        };

        _close = Theme.CreateButton("关闭", false, 88);
        _close.Location = new Point(ClientSize.Width - 24 - _close.Width, ClientSize.Height - 24 - _close.Height);
        _close.Click += (_, _) => Close();

        Controls.AddRange(new Control[] { title, desc, _status, _path, _download, _browse, _progress, _detail, _close });
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var locator = FFmpegLocator.Instance;
        var ok = locator.IsAvailable;
        _status.Text = ok ? "已就绪：可以直接导出与生成预览" : "未检测到 FFmpeg";
        _status.ForeColor = ok ? Color.FromArgb(120, 210, 160) : Theme.Danger;
        _path.Text = locator.FFmpegPath ?? "(未找到)";
        _download.Text = ok ? "重新下载" : "自动下载 FFmpeg";
    }

    private void Browse()
    {
        using var dialog = new OpenFileDialog { Filter = "ffmpeg.exe|ffmpeg.exe", Title = "选择 ffmpeg.exe" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var probe = Path.Combine(Path.GetDirectoryName(dialog.FileName) ?? "", "ffprobe.exe");
        if (!File.Exists(probe))
        {
            MessageBox.Show(this, "同一目录下还需要 ffprobe.exe。\n请把 ffmpeg.exe 和 ffprobe.exe 放在一起再选择。", "LightCut",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        FFmpegLocator.SaveConfiguredPath(dialog.FileName);
        RefreshStatus();
    }

    private async void StartDownload()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _download.Enabled = false;
        _browse.Enabled = false;
        _progress.Value = 0;
        _detail.Text = "连接下载源…";

        var progress = new Progress<DownloadProgress>(p =>
        {
            if (IsDisposed || _cts == null || _cts.IsCancellationRequested) return;
            if (p.TotalBytes > 0) _progress.Value = p.Fraction;
            _detail.Text = $"{p.MegaBytesReceived:0.0} MB" + (p.TotalBytes > 0 ? $" / {p.TotalBytes / 1024.0 / 1024.0:0.0} MB" : "");
        });

        try
        {
            await FFmpegLocator.Instance.DownloadAsync(progress, _cts.Token);
            if (IsDisposed || _cts.IsCancellationRequested) return;
            _progress.Value = 1;
            _detail.Text = "安装完成";
            RefreshStatus();
            MessageBox.Show(this, "FFmpeg 已安装完成，可以开始剪辑了。", "LightCut", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _detail.Text = "下载失败";
            MessageBox.Show(this, "下载失败：\n" + ex.Message + "\n\n也可以手动下载 FFmpeg，然后用『手动指定』指向 ffmpeg.exe。", "LightCut",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (!IsDisposed) _download.Enabled = _browse.Enabled = true;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cts?.Cancel();
        base.OnFormClosing(e);
    }
}

public sealed class ExportDialog : Form
{
    private readonly Project _project;
    private readonly TextBox _outputPath;
    private readonly Button _browse;
    private readonly ComboBox _sizeCombo;
    private readonly ComboBox _fpsCombo;
    private readonly ComboBox _qualityCombo;
    private readonly CheckBox _audioCheck;
    private readonly Button _start;
    private readonly Button _close;
    private readonly ProgressLine _progress;
    private readonly Label _status;
    private readonly TextBox _log;

    private CancellationTokenSource? _cts;
    private bool _running;
    private string? _lastOutput;
    private bool _closeWhenDone;
    private readonly Button _reveal = Theme.CreateButton("打开所在文件夹", false, 132);
    private readonly Label _summary = Theme.CreateLabel("", Theme.TextDim);

    public ExportDialog(Project project, string? projectPath)
    {
        _project = project.Clone();
        Text = "导出视频";
        ClientSize = new Size(600, 430);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Ui;

        var title = new Label
        {
            Text = "导出视频",
            Font = Theme.Title,
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(22, 16)
        };

        _outputPath = new TextBox
        {
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.MonoSmall,
            Location = new Point(24, 62),
            Width = 440
        };
        _outputPath.Text = DefaultOutputPath(project, projectPath);

        _browse = Theme.CreateButton("浏览…", false, 84);
        _browse.Location = new Point(472, 60);
        _browse.Height = 24;
        _browse.Click += (_, _) => BrowseOutput();

        _sizeCombo = MakeCombo(new[] { "跟随项目", "1080p", "720p", "480p" }, 24, 106, 170);
        _fpsCombo = MakeCombo(new[] { "跟随项目", "24", "25", "30", "60" }, 206, 106, 130);
        _qualityCombo = MakeCombo(new[] { "高（画质优先）", "标准", "小体积" }, 352, 106, 200);
        _qualityCombo.SelectedIndex = 1;

        _audioCheck = new CheckBox
        {
            Text = "包含音频",
            Checked = true,
            Font = Theme.Ui,
            ForeColor = Theme.Text,
            BackColor = Color.Transparent,
            FlatStyle = FlatStyle.Flat,
            AutoSize = true,
            Location = new Point(24, 148)
        };

        _progress = new ProgressLine { Location = new Point(24, 296), Width = 550 };
        _status = new Label
        {
            Text = "准备就绪",
            Font = Theme.UiSmall,
            ForeColor = Theme.TextDim,
            AutoSize = false,
            BackColor = Color.Transparent,
            Location = new Point(24, 306),
            Size = new Size(550, 18)
        };

        _log = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.TextDim,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.MonoSmall,
            Location = new Point(24, 186),
            Size = new Size(550, 96),
            Visible = false
        };

        _start = Theme.CreateButton("开始导出", true, 110);
        _start.Location = new Point(ClientSize.Width - 24 - 110, ClientSize.Height - 24 - 30);
        _start.Click += (_, _) => _ = StartExportAsync();

        _close = Theme.CreateButton("关闭", false, 88);
        _close.Location = new Point(_start.Left - 8 - 88, _start.Top);
        _close.Click += (_, _) =>
        {
            if (_running) { _cts?.Cancel(); return; }
            Close();
        };

        Controls.AddRange(new Control[]
        {
            title, _outputPath, _browse, _sizeCombo, _fpsCombo, _qualityCombo, _audioCheck,
            _progress, _status, _log, _start, _close
        });

        _reveal.Location = new Point(24, _start.Top);
        _reveal.Visible = false;
        _reveal.Click += (_, _) => RevealOutput();
        _summary.Location = new Point(148, 149);
        Controls.AddRange([_reveal, _summary]);
        foreach (var (text, combo) in new[] { ("分辨率", _sizeCombo), ("帧率", _fpsCombo), ("画质", _qualityCombo) })
        {
            var label = Theme.CreateLabel(text, Theme.TextDim, Theme.UiSmall);
            label.Location = new Point(combo.Left, 87);
            Controls.Add(label);
            combo.SelectedIndexChanged += (_, _) => UpdateSummary();
        }
        _audioCheck.CheckedChanged += (_, _) => UpdateSummary();
        _outputPath.TextChanged += (_, _) => _reveal.Visible = false;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var (width, height, fps, _) = ResolveSettings();
        _summary.Text = $"{width} × {height}   ·   {fps:0.###} fps   ·   {Theme.Timecode(_project.Duration)}   ·   MP4 / H.264";
    }

    private static ComboBox MakeCombo(string[] items, int x, int y, int width)
    {
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = Theme.Ui,
            Location = new Point(x, y),
            Width = width
        };
        combo.Items.AddRange(items);
        combo.SelectedIndex = 0;
        return combo;
    }

    private static string DefaultOutputPath(Project project, string? projectPath)
    {
        var name = string.IsNullOrWhiteSpace(project.Name) ? "未命名项目" : project.Name;
        var dir = projectPath != null ? Path.GetDirectoryName(projectPath) : null;
        if (string.IsNullOrEmpty(dir))
            dir = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrEmpty(dir)) dir = Path.GetTempPath();
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        var path = Path.Combine(dir, name + ".mp4");
        for (var i = 1; File.Exists(path); i++)
            path = Path.Combine(dir, $"{name} ({i}).mp4");
        return path;
    }

    private void BrowseOutput()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "MP4 视频 (*.mp4)|*.mp4",
            FileName = Path.GetFileName(_outputPath.Text),
            InitialDirectory = Path.GetDirectoryName(_outputPath.Text),
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) _outputPath.Text = dialog.FileName;
    }

    private (int Width, int Height, double Fps, int Crf) ResolveSettings()
    {
        var baseW = _project.Width;
        var baseH = _project.Height;
        int width = baseW, height = baseH;

        if (_sizeCombo.SelectedIndex > 0)
        {
            var shortSide = _sizeCombo.SelectedIndex switch { 1 => 1080, 2 => 720, _ => 480 };
            var scale = shortSide / (double)Math.Min(baseW, baseH);
            width = (int)Math.Round(baseW * scale);
            height = (int)Math.Round(baseH * scale);
        }
        width += width % 2;
        height += height % 2;

        var fps = _fpsCombo.SelectedIndex switch
        {
            1 => 24d,
            2 => 25d,
            3 => 30d,
            4 => 60d,
            _ => _project.Fps
        };

        var crf = _qualityCombo.SelectedIndex switch { 0 => 18, 2 => 26, _ => 22 };
        return (width, height, fps, crf);
    }

    private async Task StartExportAsync()
    {
        if (_running) return;

        var output = _outputPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(output))
        {
            MessageBox.Show(this, "先选一个输出位置。", "LightCut", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!output.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) output += ".mp4";

        if (!FFmpegLocator.Instance.IsAvailable)
        {
            MessageBox.Show(this, "FFmpeg 还没准备好，请先在『设置 → FFmpeg 设置』里安装。", "LightCut",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            output = Path.GetFullPath(output);
            if (_project.UsesSource(output)) throw new IOException("不能覆盖源素材，请另选文件名。");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "请检查输出路径", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _outputPath.Text = output;
        var overwrite = File.Exists(output);
        if (overwrite && MessageBox.Show(this, $"文件已存在，确定要替换吗？\n\n{output}", "确认覆盖",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        var (width, height, fps, crf) = ResolveSettings();
        var clone = _project.Clone();
        clone.Width = width;
        clone.Height = height;
        clone.Fps = fps;

        _running = true;
        _cts = new CancellationTokenSource();
        _start.Enabled = _browse.Enabled = _outputPath.Enabled = _sizeCombo.Enabled =
            _fpsCombo.Enabled = _qualityCombo.Enabled = _audioCheck.Enabled = false;
        _reveal.Visible = false;
        _status.ForeColor = Theme.TextDim;
        _close.Text = "取消导出";
        _progress.Value = 0;
        _status.Text = "准备渲染…";
        _log.Visible = false;

        var job = _cts;
        var speed = 0d;
        var progress = new Progress<RenderProgressInfo>(p =>
        {
            if (_cts != job || job.IsCancellationRequested || !_running) return;
            if (p.Fraction >= 0) _progress.Value = p.Fraction;
            if (p.Speed > 0) speed = p.Speed;
            _status.Text = $"渲染中  {_progress.Value:P1}";
            if (speed > 0) _status.Text += $"   ·   {speed:0.0}×   ·   预计剩余 {Theme.ShortTime(clone.Duration * (1 - _progress.Value) / speed)}";
        });

        var result = await RenderEngine.RenderAsync(clone, new RenderOptions
        {
            OutputPath = output, Overwrite = overwrite, Preset = "veryfast",
            Crf = crf, IncludeAudio = _audioCheck.Checked
        }, progress, job.Token);

        _running = false;
        _cts = null;
        job.Dispose();
        if (IsDisposed) return;
        if (_closeWhenDone) { Close(); return; }
        _start.Enabled = _browse.Enabled = _outputPath.Enabled = _sizeCombo.Enabled =
            _fpsCombo.Enabled = _qualityCombo.Enabled = _audioCheck.Enabled = true;
        _close.Text = "关闭";

        if (result.Success)
        {
            _lastOutput = result.OutputPath;
            _progress.Value = 1;
            _status.Text = $"完成：{Path.GetFileName(result.OutputPath)} · 耗时 {result.Elapsed.TotalSeconds:0.#} 秒";
            _status.ForeColor = Color.FromArgb(120, 210, 160);
            _start.Text = "再导一次";
            _reveal.Visible = true;
        }
        else if (result.Cancelled)
        {
            _status.Text = "已取消，未更改目标文件";
            _progress.Value = 0;
        }
        else
        {
            _status.Text = "导出失败";
            _status.ForeColor = Theme.Danger;
            _log.Text = result.Message + Environment.NewLine + Environment.NewLine + result.Log;
            _log.Visible = true;
        }
    }

    private void RevealOutput()
    {
        if (_lastOutput == null) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{_lastOutput}\"", UseShellExecute = true });
        }
        catch
        {
            // 忽略
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_running)
        {
            var result = MessageBox.Show(this, "正在导出，确定要中止吗？", "LightCut", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            e.Cancel = true;
            _closeWhenDone = true;
            _cts?.Cancel();
        }
        base.OnFormClosing(e);
    }
}
