using LightCut.Core;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using WF = System.Windows.Forms;

namespace LightCut.UI;

/// <summary>预览区：低清代理视频的播放与时间轴拖动。</summary>
public sealed class PreviewPanel : WF.UserControl
{
    private readonly ElementHost _host;
    private readonly MediaElement _player;
    private readonly WF.Timer _timer;
    private readonly WF.Button _playButton;
    private readonly WF.Button _renderButton;
    private readonly ScrubBar _scrub;
    private readonly WF.Label _timeLabel;
    private readonly WF.Label _totalLabel;
    private readonly WF.Label _statusLabel;

    private string? _path;
    private double _duration;
    private bool _updating;
    private bool _isPlaying;

    public event EventHandler? RenderRequested;

    public PreviewPanel()
    {
        SetStyle(WF.ControlStyles.OptimizedDoubleBuffer | WF.ControlStyles.AllPaintingInWmPaint | WF.ControlStyles.UserPaint | WF.ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;

        _player = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            Stretch = Stretch.Uniform,
            Volume = 0.8,
            ScrubbingEnabled = true
        };
        _player.MediaOpened += OnMediaOpened;
        _player.MediaEnded += OnMediaEnded;
        _player.MediaFailed += OnMediaFailed;

        _host = new ElementHost { Child = _player, BackColor = System.Drawing.Color.Black, Visible = false };

        _playButton = Theme.CreateButton("▶", true, 34);
        _playButton.Height = 26;
        _playButton.Click += (_, _) => TogglePlay();

        _renderButton = Theme.CreateButton("生成预览", false, 84);
        _renderButton.Height = 26;
        _renderButton.Click += (_, _) => RenderRequested?.Invoke(this, EventArgs.Empty);

        _scrub = new ScrubBar { BackColor = Theme.Bg, Maximum = 1 };
        _scrub.ValuePreview += (_, v) => SeekTo(v);
        _scrub.ValueChanged += (_, v) => SeekTo(v);

        _timeLabel = new WF.Label { Text = "00:00.00", Font = Theme.Mono, ForeColor = Theme.Text, AutoSize = false, BackColor = System.Drawing.Color.Transparent, TextAlign = System.Drawing.ContentAlignment.MiddleLeft };
        _totalLabel = new WF.Label { Text = "00:00.00", Font = Theme.Mono, ForeColor = Theme.TextDim, AutoSize = false, BackColor = System.Drawing.Color.Transparent, TextAlign = System.Drawing.ContentAlignment.MiddleRight };
        _statusLabel = new WF.Label { Text = "尚未生成预览", Font = Theme.UiSmall, ForeColor = Theme.TextFaint, AutoSize = false, BackColor = System.Drawing.Color.Transparent, TextAlign = System.Drawing.ContentAlignment.MiddleRight };

        Controls.Add(_host);
        Controls.Add(_playButton);
        Controls.Add(_renderButton);
        Controls.Add(_scrub);
        Controls.Add(_timeLabel);
        Controls.Add(_totalLabel);
        Controls.Add(_statusLabel);

        _timer = new WF.Timer { Interval = 200 };
        _timer.Tick += (_, _) => UpdatePosition();
        _timer.Start();
    }

    public bool HasMedia => _path != null;

    public double MediaDuration => _duration;

    private void OnMediaOpened(object? sender, System.Windows.RoutedEventArgs e)
    {
        BeginInvoke(new Action(() =>
        {
            _duration = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan.TotalSeconds : 0;
            _scrub.Maximum = Math.Max(0.01, _duration);
            _totalLabel.Text = Theme.Timecode(_duration);
            _statusLabel.Text = "代理预览";
            _statusLabel.ForeColor = Theme.TextDim;
        }));
    }

    private void OnMediaEnded(object? sender, System.Windows.RoutedEventArgs e)
    {
        BeginInvoke(new Action(() =>
        {
            _isPlaying = false;
            _playButton.Text = "▶";
            _timer.Stop();
            _player.Position = TimeSpan.Zero;
            _scrub.Value = 0;
        }));
    }

    private void OnMediaFailed(object? sender, System.Windows.ExceptionRoutedEventArgs e)
    {
        var message = e.ErrorException?.Message ?? "播放失败";
        BeginInvoke(new Action(() =>
        {
            _statusLabel.Text = "播放失败：" + message;
            _statusLabel.ForeColor = Theme.Danger;
        }));
    }

    public void LoadPreview(string path, double startSeconds = 0)
    {
        _path = path;
        _duration = 0;
        _host.Visible = true;
        _player.Stop();
        _player.Source = new Uri(path);
        _player.LoadedBehavior = MediaState.Manual;
        _player.Position = TimeSpan.FromSeconds(Math.Max(0, startSeconds));
        _statusLabel.Text = "代理预览";
        _statusLabel.ForeColor = Theme.TextDim;
        _isPlaying = false;
        _playButton.Text = "▶";
        Invalidate();
    }

    public void SetStatus(string text, bool error = false)
    {
        _statusLabel.Text = text;
        _statusLabel.ForeColor = error ? Theme.Danger : Theme.TextFaint;
    }

    public void ClearPreview(string? message = null)
    {
        _path = null;
        _duration = 0;
        _player.Stop();
        _player.Source = null;
        _host.Visible = false;
        _scrub.Value = 0;
        _scrub.Maximum = 1;
        _timeLabel.Text = "00:00.00";
        _totalLabel.Text = "00:00.00";
        _statusLabel.Text = message ?? "尚未生成预览";
        _statusLabel.ForeColor = Theme.TextFaint;
        _playButton.Text = "▶";
        Invalidate();
    }

    public void TogglePlay()
    {
        if (_path == null)
        {
            RenderRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (_isPlaying) Pause();
        else Play();
    }

    public void Play()
    {
        if (_path == null) return;
        _player.Play();
        _isPlaying = true;
        _playButton.Text = "❚❚";
        _timer.Start();
    }

    public void Pause()
    {
        if (_path == null) return;
        _player.Pause();
        _isPlaying = false;
        _playButton.Text = "▶";
        _timer.Stop();
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Position
    {
        get => _player.Position.TotalSeconds;
        set => SeekTo(value);
    }

    private void SeekTo(double seconds)
    {
        if (_path == null) return;
        var target = Math.Clamp(seconds, 0, Math.Max(0.01, _duration));
        _updating = true;
        _player.Position = TimeSpan.FromSeconds(target);
        _updating = false;
        _timeLabel.Text = Theme.Timecode(target);
        _scrub.Value = target;
    }

    private void UpdatePosition()
    {
        if (_path == null || _updating) return;
        var pos = _player.Position.TotalSeconds;
        _timeLabel.Text = Theme.Timecode(pos);
        if (!_scrubIsDragging()) _scrub.Value = Math.Min(pos, _scrub.Maximum);
    }

    private bool _scrubIsDragging()
    {
        // ScrubBar 内部处理拖拽，这里用鼠标按键状态粗略判断
        return WF.Control.MouseButtons == WF.MouseButtons.Left && _scrub.Bounds.Contains(PointToClient(WF.Cursor.Position));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutChildren();
    }

    private void LayoutChildren()
    {
        const int padding = 10;
        const int transportHeight = 40;

        var area = new Rectangle(padding, padding, Width - padding * 2, Height - padding * 2 - transportHeight);
        var targetH = area.Height;
        var targetW = (int)Math.Round(targetH * 16.0 / 9.0);
        if (targetW > area.Width)
        {
            targetW = area.Width;
            targetH = (int)Math.Round(targetW * 9.0 / 16.0);
        }
        var video = new Rectangle(area.X + (area.Width - targetW) / 2, area.Y + (area.Height - targetH) / 2, targetW, targetH);
        _host.Bounds = video;

        var y = Height - transportHeight + 7;
        _playButton.Location = new Point(padding, y);
        _timeLabel.Bounds = new Rectangle(padding + 40, y, 66, 26);
        _scrub.Bounds = new Rectangle(padding + 110, y + 4, Width - padding * 2 - 110 - 60 - 96 - 90 - 10, 18);
        _totalLabel.Bounds = new Rectangle(Width - padding - 96 - 90 - 4, y, 90, 26);
        _renderButton.Location = new Point(Width - padding - 88, y);
        _statusLabel.Bounds = new Rectangle(padding + 2, y - 20, Width - padding * 2 - 100, 16);
        _statusLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
    }

    protected override void OnPaint(WF.PaintEventArgs e)
    {
        try
        {
            PaintCore(e);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "PreviewPanel.OnPaint");
            e.Graphics.Clear(Theme.Bg);
        }
    }

    private void PaintCore(WF.PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Theme.Bg);

        const int padding = 10;
        var area = new Rectangle(padding, padding, Width - padding * 2, Height - padding * 2 - 40);
        using (var brush = new SolidBrush(System.Drawing.Color.Black))
            g.FillRectangle(brush, area);

        if (_path == null)
        {
            using var title = new SolidBrush(Theme.TextDim);
            using var sub = new SolidBrush(Theme.TextFaint);
            var titleSize = g.MeasureString("还没有预览", Theme.Title);
            g.DrawString("还没有预览", Theme.Title, title, area.X + (area.Width - titleSize.Width) / 2, area.Y + area.Height / 2 - 26);
            var hint = "点『生成预览』把整条时间线渲染成低清代理";
            var hintSize = g.MeasureString(hint, Theme.UiSmall);
            g.DrawString(hint, Theme.UiSmall, sub, area.X + (area.Width - hintSize.Width) / 2, area.Y + area.Height / 2 + 6);
        }

        using (var pen = new System.Drawing.Pen(Theme.BorderSoft))
            g.DrawRectangle(pen, area);
    }
}



