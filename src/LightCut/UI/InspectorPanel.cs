using LightCut.Core;

namespace LightCut.UI;

/// <summary>右侧属性面板：片段速度、音量、淡入淡出、起点。</summary>
public sealed class InspectorPanel : UserControl
{
    private readonly Label _title;
    private readonly Label _name;
    private readonly Label _meta;
    private readonly Label _hint;
    private readonly Label _speedLabel;
    private readonly NumericUpDown _speed;
    private readonly Button _speedFast;
    private readonly Button _speedNormal;
    private readonly Button _speedSlow;
    private readonly Label _volumeLabel;
    private readonly ScrubBar _volume;
    private readonly Label _fadeLabel;
    private readonly NumericUpDown _fadeIn;
    private readonly NumericUpDown _fadeOut;
    private readonly Label _startLabel;
    private readonly NumericUpDown _start;
    private readonly CheckBox _enabled;
    private readonly Label _projectInfo;
    private readonly Button _projectButton;

    private Clip? _clip;
    private Project? _project;
    private bool _sync;

    public InspectorPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;

        _title = new Label { Text = "属性", Font = Theme.UiBold, ForeColor = Theme.Text, AutoSize = true, BackColor = Color.Transparent };
        _name = new Label { Text = "未选中片段", Font = Theme.UiBold, ForeColor = Theme.Text, AutoSize = false, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
        _meta = new Label { Text = "", Font = Theme.MonoSmall, ForeColor = Theme.TextFaint, AutoSize = false, BackColor = Color.Transparent };
        _hint = new Label { Text = "在时间线里点选一个片段\n就能在这里调整它的参数", Font = Theme.UiSmall, ForeColor = Theme.TextFaint, AutoSize = false, BackColor = Color.Transparent, TextAlign = ContentAlignment.TopLeft };

        _speedLabel = Section("速度");
        _speed = MakeNumber(0.25m, 4m, 1m, 0.05m, 2);
        _speedFast = SmallButton("2×");
        _speedNormal = SmallButton("1×");
        _speedSlow = SmallButton("0.5×");

        _volumeLabel = Section("音量");
        _volume = new ScrubBar { BackColor = Theme.Panel, Maximum = 100, Value = 100, Height = 18 };
        _volume.AccessibleName = "片段音量";

        _fadeLabel = Section("淡入 / 淡出（秒）");
        _fadeIn = MakeNumber(0m, 10m, 0m, 0.1m, 1);
        _fadeOut = MakeNumber(0m, 10m, 0m, 0.1m, 1);

        _startLabel = Section("起点（秒）");
        _start = MakeNumber(0m, 36000m, 0m, 0.1m, 2);

        _enabled = new CheckBox { Text = "启用这个片段", Font = Theme.Ui, ForeColor = Theme.Text, BackColor = Color.Transparent, FlatStyle = FlatStyle.Flat, AutoSize = true };

        _projectInfo = new Label { Text = "", Font = Theme.MonoSmall, ForeColor = Theme.TextDim, AutoSize = false, BackColor = Color.Transparent };
        _projectButton = Theme.CreateButton("项目设置", false, 96);
        _projectButton.Height = 26;
        _projectButton.Click += (_, _) => ProjectSettingsRequested?.Invoke(this, EventArgs.Empty);

        Controls.AddRange(new Control[]
        {
            _title, _name, _meta, _hint, _speedLabel, _speed, _speedFast, _speedNormal, _speedSlow,
            _volumeLabel, _volume, _fadeLabel, _fadeIn, _fadeOut, _startLabel, _start, _enabled,
            _projectInfo, _projectButton
        });

        _speed.ValueChanged += (_, _) =>
        {
            if (_sync || _clip == null) return;
            ChangeTiming(_clip.TimelineStart, (double)_speed.Value);
        };
        _speedFast.Click += (_, _) => SetSpeed(2);
        _speedNormal.Click += (_, _) => SetSpeed(1);
        _speedSlow.Click += (_, _) => SetSpeed(0.5);

        _volume.ValuePreview += (_, v) =>
        {
            if (_sync || _clip == null) return;
            _volumeLabel.Text = $"音量  {v:0}%";
        };
        _volume.ValueChanged += (_, v) =>
        {
            if (_sync || _clip == null) return;
            _clip.Volume = v / 100.0;
            RaiseChanged();
        };

        _fadeIn.ValueChanged += (_, _) =>
        {
            if (_sync || _clip == null) return;
            _clip.FadeIn = (double)_fadeIn.Value;
            RaiseChanged();
        };
        _fadeOut.ValueChanged += (_, _) =>
        {
            if (_sync || _clip == null) return;
            _clip.FadeOut = (double)_fadeOut.Value;
            RaiseChanged();
        };
        _start.ValueChanged += (_, _) =>
        {
            if (_sync || _clip == null) return;
            ChangeTiming((double)_start.Value, _clip.Speed);
        };
        _enabled.CheckedChanged += (_, _) =>
        {
            if (_sync || _clip == null) return;
            _clip.Enabled = _enabled.Checked;
            RaiseChanged();
        };

        SetClip(null);
    }

    public event EventHandler<string>? StatusMessage;
    public event EventHandler? Changed;
    public event EventHandler? ProjectSettingsRequested;

    private Label Section(string text) => new()
    {
        Text = text,
        Font = Theme.UiSmall,
        ForeColor = Theme.TextDim,
        AutoSize = true,
        BackColor = Color.Transparent
    };

    private NumericUpDown MakeNumber(decimal min, decimal max, decimal value, decimal step, int decimals) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = value,
        Increment = step,
        DecimalPlaces = decimals,
        BackColor = Theme.PanelAlt,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Font = Theme.Mono,
        TextAlign = HorizontalAlignment.Right,
        Width = 82,
        Height = 24
    };

    private Button SmallButton(string text)
    {
        var b = Theme.CreateButton(text, false, 42);
        b.Height = 22;
        b.Font = Theme.UiSmall;
        return b;
    }

    private void SetSpeed(double speed)
    {
        if (_clip != null) _speed.Value = (decimal)speed;
    }

    private void ChangeTiming(double start, double speed)
    {
        if (_clip == null || _project?.Locate(_clip.Id) is not { } found) return;
        var end = start + Math.Max(0.04, _clip.SourceLength / speed);
        if (found.Track.Overlapping(start, end, _clip.Id).Any())
        {
            SetClip(_clip);
            StatusMessage?.Invoke(this, "调整后会与同轨片段重叠，请先移开相邻片段或换轨");
            return;
        }
        _clip.TimelineStart = start;
        _clip.Speed = speed;
        found.Track.SortClips();
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        RefreshMeta();
    }

    public void SetClip(Clip? clip)
    {
        _clip = clip;
        _sync = true;

        var has = clip != null;
        foreach (var control in new Control[] { _name, _meta, _speedLabel, _speed, _speedFast, _speedNormal, _speedSlow, _volumeLabel, _volume, _fadeLabel, _fadeIn, _fadeOut, _startLabel, _start, _enabled })
            control.Visible = has;

        _hint.Visible = !has;
        _projectInfo.Visible = !has;
        _projectButton.Visible = !has;

        if (clip != null)
        {
            _name.Text = clip.Label;
            _speed.Value = (decimal)Math.Clamp(clip.Speed, 0.25, 4.0);
            _volume.Value = Math.Clamp(clip.Volume * 100, 0, 100);
            _fadeIn.Value = (decimal)Math.Clamp(clip.FadeIn, 0, 10);
            _fadeOut.Value = (decimal)Math.Clamp(clip.FadeOut, 0, 10);
            _start.Value = (decimal)Math.Clamp(clip.TimelineStart, 0, 36000);
            _enabled.Checked = clip.Enabled;
            RefreshMeta();
        }

        _sync = false;
        LayoutChildren();
        Invalidate();
    }

    public void SetProject(Project? project)
    {
        _project = project;
        _projectInfo.Text = project == null
            ? ""
            : $"{project.Width}×{project.Height}  {project.Fps:0.##}fps\n{project.Tracks.Count(t => t.Kind == TrackKind.Video)} 视频轨 / {project.Tracks.Count(t => t.Kind == TrackKind.Audio)} 音频轨\n总时长 {Theme.ShortTime(project.Duration)}";
    }

    private void RefreshMeta()
    {
        if (_clip == null) return;
        _volumeLabel.Text = $"音量  {_clip.Volume * 100:0}%";
        _meta.Text = $"{_clip.Duration:0.00}s  ·  源 {_clip.SourceLength:0.00}s";
        _name.Text = _clip.Label;
        if (!_sync) _start.Value = (decimal)Math.Clamp(_clip.TimelineStart, 0, 36000);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutChildren();
    }

    private void LayoutChildren()
    {
        const int pad = 16;
        var w = Width - pad * 2;
        var y = 9;

        _title.Location = new Point(pad, y);
        y += 26;
        _name.Bounds = new Rectangle(pad, y, w, 20);
        y += 20;
        _meta.Bounds = new Rectangle(pad, y, w, 16);
        y += 20;

        _hint.Bounds = new Rectangle(pad, y + 4, w, 48);
        _projectInfo.Bounds = new Rectangle(pad, y + 52, w, 60);
        _projectButton.Location = new Point(pad, y + 120);

        y += 6;
        _speedLabel.Location = new Point(pad, y);
        _speed.Location = new Point(Width - pad - 82, y - 3);
        y += 26;
        _speedSlow.Location = new Point(pad, y);
        _speedNormal.Location = new Point(pad + 48, y);
        _speedFast.Location = new Point(pad + 96, y);
        y += 34;

        _volumeLabel.Location = new Point(pad, y);
        y += 20;
        _volume.Bounds = new Rectangle(pad, y, w, 18);
        y += 28;

        _fadeLabel.Location = new Point(pad, y);
        y += 20;
        _fadeIn.Location = new Point(pad, y);
        _fadeOut.Location = new Point(pad + 96, y);
        y += 32;

        _startLabel.Location = new Point(pad, y);
        y += 20;
        _start.Location = new Point(pad, y);
        _enabled.Location = new Point(pad + 100, y + 1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Panel);
        using (var pen = new Pen(Theme.BorderSoft))
            g.DrawLine(pen, 0, 0, 0, Height);
        using (var brush = new SolidBrush(Theme.BorderSoft))
            g.FillRectangle(brush, 12, 33, Width - 24, 1);
    }
}
