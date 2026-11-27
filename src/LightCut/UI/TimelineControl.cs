using System.IO;
using LightCut.Core;
using System.Drawing.Drawing2D;

namespace LightCut.UI;

/// <summary>多轨时间线：拖拽移动、边缘裁剪、缩放、吸附、播放头。</summary>
public sealed class TimelineControl : Control
{
    private const int HeaderWidth = 136;
    private const int RulerHeight = 26;
    private const int VideoTrackHeight = 58;
    private const int AudioTrackHeight = 44;
    private const int ScrollBarHeight = 12;
    private const int HandleWidth = 7;

    private enum DragMode { None, Move, TrimStart, TrimEnd, Scrub, ScrollBar }

    private Project? _project;
    private string? _selectedClipId;
    private double _playhead;
    private double _zoom = 60;
    private double _scrollSeconds;
    private int _verticalOffset;

    private DragMode _drag;
    private Point _dragOrigin;
    private Clip? _dragClip;
    private Track? _dragTrack;
    private double _origStart, _origIn, _origOut;
    private double _snapTime = -1;
    private double _scrollGrab;

    public TimelineControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Bg;
        TabStop = true;
        AllowDrop = true;
        ThumbnailService.ThumbnailReady += () =>
        {
            if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Invalidate));
        };
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool SnapEnabled { get; set; } = true;

    public event EventHandler? SelectionChanged;
    public event EventHandler? PlayheadChanged;
    public event EventHandler? BeginEdit;
    public event EventHandler? Changed;
    public event EventHandler<string>? StatusMessage;
    public event EventHandler<Clip>? ClipActivated;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Project? Project
    {
        get => _project;
        set
        {
            _project = value;
            _selectedClipId = null;
            _verticalOffset = 0;
            _scrollSeconds = 0;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? SelectedClipId
    {
        get => _selectedClipId;
        set
        {
            if (_selectedClipId == value) return;
            _selectedClipId = value;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Clip? SelectedClip
    {
        get
        {
            if (_project == null || _selectedClipId == null) return null;
            return _project.Locate(_selectedClipId)?.Clip;
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double PlayheadTime
    {
        get => _playhead;
        set
        {
            var v = Math.Max(0, value);
            if (Math.Abs(v - _playhead) < 1e-9) return;
            _playhead = v;
            EnsurePlayheadVisible();
            Invalidate();
            PlayheadChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Zoom
    {
        get => _zoom;
        set
        {
            _zoom = Math.Clamp(value, 12, 400);
            ClampScroll();
            Invalidate();
        }
    }

    public void RefreshProject() => Invalidate();

    public void SelectClip(string? clipId, bool raiseEvent = true)
    {
        if (_selectedClipId == clipId) return;
        _selectedClipId = clipId;
        Invalidate();
        if (raiseEvent) SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public double TotalDuration => _project?.Duration ?? 0;

    public double VisibleDuration => Math.Max(0.1, (Width - HeaderWidth) / _zoom);

    private double TimeToX(double seconds) => HeaderWidth + (seconds - _scrollSeconds) * _zoom;

    private double XToTime(double x) => (x - HeaderWidth) / _zoom + _scrollSeconds;

    private void ClampScroll()
    {
        var max = Math.Max(0, TotalDuration + 4 - VisibleDuration);
        _scrollSeconds = Math.Clamp(_scrollSeconds, 0, max);
    }

    private void EnsurePlayheadVisible()
    {
        var visible = VisibleDuration;
        if (_playhead < _scrollSeconds) _scrollSeconds = _playhead;
        else if (_playhead > _scrollSeconds + visible - 0.2) _scrollSeconds = _playhead - visible + 0.2;
        ClampScroll();
    }

    public void ZoomToFit()
    {
        var duration = Math.Max(4, TotalDuration);
        _zoom = Math.Clamp((Width - HeaderWidth - 20) / duration, 12, 400);
        _scrollSeconds = 0;
        Invalidate();
    }

    public void ScrollBy(double seconds)
    {
        _scrollSeconds += seconds;
        ClampScroll();
        Invalidate();
    }

    private sealed record TrackLayout(Track Track, Rectangle Header, Rectangle Lane);

    private List<TrackLayout> BuildLayout()
    {
        var list = new List<TrackLayout>();
        if (_project == null) return list;

        var y = RulerHeight - _verticalOffset;
        var videos = _project.VideoTracks.Reverse().ToList();
        var audios = _project.AudioTracks.ToList();

        foreach (var track in videos.Concat(audios))
        {
            var height = track.Kind == TrackKind.Video ? VideoTrackHeight : AudioTrackHeight;
            list.Add(new TrackLayout(track,
                new Rectangle(0, y, HeaderWidth, height),
                new Rectangle(HeaderWidth, y, Math.Max(0, Width - HeaderWidth), height - 1)));
            y += height;
        }
        return list;
    }

    private Rectangle ClipRect(Clip clip, TrackLayout layout)
    {
        var x = (float)TimeToX(clip.TimelineStart);
        var w = (float)Math.Max(6, clip.Duration * _zoom);
        return Rectangle.FromLTRB((int)x, layout.Lane.Y + 4, (int)(x + w), layout.Lane.Bottom - 4);
    }

    private (Track Track, Clip Clip, TrackLayout Layout)? HitTest(Point p)
    {
        foreach (var layout in BuildLayout())
        {
            if (p.Y < layout.Lane.Top || p.Y > layout.Lane.Bottom) continue;
            foreach (var clip in layout.Track.Clips)
            {
                var rect = ClipRect(clip, layout);
                if (p.X >= rect.Left && p.X <= rect.Right) return (layout.Track, clip, layout);
            }
        }
        return null;
    }

    // ---------------- 绘制 ----------------

    protected override void OnPaint(PaintEventArgs e)
    {
        try
        {
            PaintCore(e);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "TimelineControl.OnPaint");
            using var brush = new SolidBrush(Theme.Bg);
            e.Graphics.FillRectangle(brush, ClientRectangle);
        }
    }

    private void PaintCore(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Bg);

        if (_project == null) return;

        var layouts = BuildLayout();
        var laneArea = new Rectangle(HeaderWidth, RulerHeight, Math.Max(0, Width - HeaderWidth), Math.Max(0, Height - RulerHeight - ScrollBarHeight));

        // 轨道头与背景
        for (var i = 0; i < layouts.Count; i++)
        {
            var layout = layouts[i];
            if (layout.Lane.Bottom < RulerHeight || layout.Lane.Top > Height) continue;

            var headerRect = new Rectangle(0, layout.Header.Y, HeaderWidth - 1, layout.Header.Height);
            var hovered = layout.Header.Contains(PointToClient(Cursor.Position));
            using (var brush = new SolidBrush(hovered ? Theme.PanelAlt : Theme.Panel))
                g.FillRectangle(brush, headerRect);

            var accent = layout.Track.Kind == TrackKind.Video ? Theme.VideoClipTop : Theme.AudioClipTop;
            using (var brush = new SolidBrush(accent))
                g.FillRectangle(brush, new Rectangle(0, layout.Header.Y, 3, layout.Header.Height));

            using (var brush = new SolidBrush(Theme.Text))
                g.DrawString(layout.Track.Name, Theme.UiBold, brush, new RectangleF(12, layout.Header.Y + 7, HeaderWidth - 46, 18), new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter });

            var kindText = layout.Track.Kind == TrackKind.Video ? "视频" : "音频";
            using (var brush = new SolidBrush(Theme.TextFaint))
                g.DrawString(kindText, Theme.UiSmall, brush, 12, layout.Header.Y + 26);

            // 静音按钮
            var muteRect = MuteRect(layout);
            using (var brush = new SolidBrush(layout.Track.Muted ? Theme.Danger : Theme.TextFaint))
                g.DrawString(layout.Track.Muted ? "🔇" : "🔊", new Font("Segoe UI Emoji", 8f), brush, muteRect.X, muteRect.Y);

            using (var pen = new Pen(Theme.BorderSoft))
                g.DrawLine(pen, 0, layout.Header.Bottom - 1, Width, layout.Header.Bottom - 1);

            // 轨道底色
            using (var brush = new SolidBrush(Color.FromArgb(27, 29, 34)))
                g.FillRectangle(brush, layout.Lane);
            using (var pen = new Pen(Color.FromArgb(36, 39, 46)))
                g.DrawLine(pen, layout.Lane.Left, layout.Lane.Bottom - 1, layout.Lane.Right, layout.Lane.Bottom - 1);
        }

        // 片段
        foreach (var layout in layouts)
        {
            if (layout.Lane.Bottom < RulerHeight || layout.Lane.Top > Height) continue;
            foreach (var clip in layout.Track.Clips)
                DrawClip(g, clip, layout);
        }

        // 吸附指示
        if (_snapTime >= 0)
        {
            var x = (float)TimeToX(_snapTime);
            using var pen = new Pen(Color.FromArgb(120, 255, 196, 84), 1) { DashStyle = DashStyle.Dash };
            g.DrawLine(pen, x, RulerHeight, x, Height - ScrollBarHeight);
        }

        // 播放头
        var playX = (float)TimeToX(_playhead);
        if (playX >= HeaderWidth - 2 && playX <= Width + 2)
        {
            using (var pen = new Pen(Theme.Accent, 2))
                g.DrawLine(pen, playX, RulerHeight, playX, Height - ScrollBarHeight);
            using (var brush = new SolidBrush(Theme.Accent))
                g.FillPolygon(brush, new[]
                {
                    new PointF(playX - 5, RulerHeight), new PointF(playX + 5, RulerHeight), new PointF(playX, RulerHeight + 8)
                });
        }

        DrawRuler(g);
        DrawScrollBar(g);
        DrawEmptyHint(g, laneArea);

        // 顶部/左侧分隔线
        using (var pen = new Pen(Theme.Border))
        {
            g.DrawLine(pen, 0, RulerHeight - 1, Width, RulerHeight - 1);
            g.DrawLine(pen, HeaderWidth - 1, 0, HeaderWidth - 1, Height);
        }
    }

    private Rectangle MuteRect(TrackLayout layout) => new(HeaderWidth - 26, layout.Header.Y + 8, 18, 18);

    private void DrawRuler(Graphics g)
    {
        var rect = new Rectangle(0, 0, Width, RulerHeight);
        using (var brush = new SolidBrush(Theme.Panel))
            g.FillRectangle(brush, rect);

        var step = PickStep();
        var minor = step / 5;
        var start = Math.Floor(_scrollSeconds / minor) * minor;
        var end = _scrollSeconds + VisibleDuration;

        using var tickPen = new Pen(Color.FromArgb(70, 75, 86));
        using var majorPen = new Pen(Color.FromArgb(96, 102, 116));
        using var textBrush = new SolidBrush(Theme.TextDim);

        for (var t = start; t <= end + minor; t += minor)
        {
            var x = (float)TimeToX(t);
            if (x < HeaderWidth - 1 || x > Width) continue;
            var isMajor = Math.Abs(Math.Round(t / step) * step - t) < 1e-6;
            var pen = isMajor ? majorPen : tickPen;
            g.DrawLine(pen, x, isMajor ? 8 : 16, x, RulerHeight - 2);
            if (isMajor && t >= 0)
                g.DrawString(RulerLabel(t, step), Theme.MonoSmall, textBrush, x + 3, 2);
        }

        using (var brush = new SolidBrush(Theme.Panel))
            g.FillRectangle(brush, 0, 0, HeaderWidth, RulerHeight);
        using (var brush = new SolidBrush(Theme.TextFaint))
            g.DrawString("时间码", Theme.UiSmall, brush, 12, 6);
    }

    private static string RulerLabel(double t, double step)
    {
        if (step >= 1) return Theme.ShortTime(t);
        var minutes = (int)Math.Floor(t / 60);
        var seconds = t - minutes * 60;
        var whole = (int)Math.Floor(seconds);
        var tenth = (int)Math.Round((seconds - whole) * 10);
        if (tenth >= 10) { whole++; tenth = 0; }
        return $"{minutes:00}:{whole:00}.{tenth}";
    }

    private double PickStep()
    {
        var candidates = new[] { 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600 };
        foreach (var c in candidates)
            if (c * _zoom >= 64) return c;
        return 600;
    }

    private void DrawClip(Graphics g, Clip clip, TrackLayout layout)
    {
        var rect = ClipRect(clip, layout);
        if (rect.Right < HeaderWidth || rect.Left > Width) return;

        var selected = clip.Id == _selectedClipId;
        var top = layout.Track.Kind == TrackKind.Video ? Theme.VideoClipTop : Theme.AudioClipTop;
        var bottom = layout.Track.Kind == TrackKind.Video ? Theme.VideoClip : Theme.AudioClip;
        if (!clip.Enabled) { top = Color.FromArgb(70, 74, 84); bottom = Color.FromArgb(52, 56, 64); }

        using var path = Theme.RoundRect(rect, 5);
        using (var brush = new LinearGradientBrush(new Rectangle(rect.X, rect.Y, Math.Max(1, rect.Width), rect.Height), top, bottom, 90f))
            g.FillPath(brush, path);

        // 缩略图：铺满整段的胶片条，再压一层暗色渐变保证文字可读
        if (layout.Track.Kind == TrackKind.Video && rect.Width > 46)
        {
            var thumb = ThumbnailService.TryGet(clip.SourcePath, clip.InPoint);
            if (thumb != null)
            {
                var tileWidth = Math.Max(1, (int)(thumb.Width * (double)rect.Height / Math.Max(1, thumb.Height)));
                var src = new Rectangle(0, 0, thumb.Width, thumb.Height);
                g.SetClip(path, CombineMode.Intersect);
                for (var x = rect.X; x < rect.Right; x += tileWidth)
                    g.DrawImage(thumb, new Rectangle(x, rect.Y, tileWidth, rect.Height), src, GraphicsUnit.Pixel);
                using (var veil = new LinearGradientBrush(rect,
                           Color.FromArgb(200, 16, 24, 38), Color.FromArgb(96, 16, 24, 38), 0f))
                    g.FillRectangle(veil, rect);
                g.ResetClip();
            }
        }

        if (selected)
        {
            using var pen = new Pen(Color.FromArgb(255, 255, 255), 2);
            g.DrawPath(pen, path);
        }
        else
        {
            using var pen = new Pen(Color.FromArgb(120, 140, 170), 1);
            g.DrawPath(pen, path);
        }

        // 文字：底部半透明暗底板，避免压在胶片条上看不清
        var label = clip.Label;
        using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        {
            var titleWidth = Math.Min(Math.Max(40, (int)g.MeasureString(label, Theme.UiSmall).Width + 14), rect.Width - 8);
            var titlePlate = new Rectangle(rect.X + 4, rect.Y + 3, titleWidth, 19);
            using (var platePath = Theme.RoundRect(titlePlate, 4))
            using (var plateBrush = new SolidBrush(Color.FromArgb(clip.Enabled ? 180 : 120, 10, 16, 26)))
                g.FillPath(plateBrush, platePath);
            using (var brush = new SolidBrush(Color.White))
                g.DrawString(label, Theme.UiSmall, brush, new Rectangle(titlePlate.X + 5, titlePlate.Y + 2, titlePlate.Width - 10, 16), fmt);

            var info = $"{clip.Duration:0.0}s";
            if (Math.Abs(clip.Speed - 1) > 0.001) info += $"  {clip.Speed:0.##}×";
            if (clip.Volume <= 0.001) info += "  🔇";
            if (rect.Width > 88)
            {
                var infoWidth = Math.Min(Math.Max(44, (int)g.MeasureString(info, Theme.MonoSmall).Width + 12), rect.Width - 8);
                var infoPlate = new Rectangle(rect.X + 4, rect.Bottom - 20, infoWidth, 16);
                using (var platePath = Theme.RoundRect(infoPlate, 4))
                using (var plateBrush = new SolidBrush(Color.FromArgb(clip.Enabled ? 165 : 110, 10, 16, 26)))
                    g.FillPath(plateBrush, platePath);
                using (var brush = new SolidBrush(Color.FromArgb(215, 225, 238, 255)))
                    g.DrawString(info, Theme.MonoSmall, brush, new Rectangle(infoPlate.X + 5, infoPlate.Y + 1, infoPlate.Width - 8, 15), fmt);
            }
        }

        if (selected && rect.Width > 14)
        {
            using var brush = new SolidBrush(Color.FromArgb(230, 255, 255, 255));
            g.FillRectangle(brush, new Rectangle(rect.X + 2, rect.Y + rect.Height / 2 - 9, 3, 18));
            g.FillRectangle(brush, new Rectangle(rect.Right - 5, rect.Y + rect.Height / 2 - 9, 3, 18));
        }
    }

    private void DrawScrollBar(Graphics g)
    {
        var track = new Rectangle(HeaderWidth, Height - ScrollBarHeight, Math.Max(0, Width - HeaderWidth), ScrollBarHeight);
        using (var brush = new SolidBrush(Theme.Panel))
            g.FillRectangle(brush, track);

        var total = Math.Max(TotalDuration + 4, VisibleDuration);
        var ratio = VisibleDuration / total;
        if (ratio >= 0.999) return;

        var thumbWidth = Math.Max(28, (int)(track.Width * ratio));
        var maxScroll = total - VisibleDuration;
        var offset = maxScroll > 0 ? (int)((track.Width - thumbWidth) * (_scrollSeconds / maxScroll)) : 0;
        var thumb = new Rectangle(track.X + offset, track.Y + 3, thumbWidth, ScrollBarHeight - 6);
        using (var brush = new SolidBrush(Color.FromArgb(80, 86, 98)))
            g.FillRectangle(brush, thumb);
    }

    private void DrawEmptyHint(Graphics g, Rectangle area)
    {
        if (_project != null && _project.Tracks.Any(t => t.Clips.Count > 0)) return;
        using var brush = new SolidBrush(Theme.TextFaint);
        var text = "把素材拖进来，或双击左侧素材库";
        var size = g.MeasureString(text, Theme.Ui);
        g.DrawString(text, Theme.Ui, brush, area.X + (area.Width - size.Width) / 2, area.Y + Math.Max(20, area.Height / 2 - 8));
    }

    // ---------------- 交互 ----------------

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_project == null) return;

        // 滚动条
        var scrollTrack = new Rectangle(HeaderWidth, Height - ScrollBarHeight, Math.Max(0, Width - HeaderWidth), ScrollBarHeight);
        if (scrollTrack.Contains(e.Location) && TotalDuration * _zoom > Width - HeaderWidth)
        {
            _drag = DragMode.ScrollBar;
            _scrollGrab = XToTime(e.X);
            return;
        }

        // 标尺
        if (e.Y < RulerHeight && e.X >= HeaderWidth)
        {
            _drag = DragMode.Scrub;
            SetPlayheadFromX(e.X);
            return;
        }

        // 轨道头
        if (e.X < HeaderWidth)
        {
            foreach (var layout in BuildLayout())
            {
                if (!layout.Header.Contains(e.Location)) continue;
                if (MuteRect(layout).Contains(e.Location))
                {
                    BeginEdit?.Invoke(this, EventArgs.Empty);
                    layout.Track.Muted = !layout.Track.Muted;
                    Changed?.Invoke(this, EventArgs.Empty);
                    StatusMessage?.Invoke(this, (layout.Track.Muted ? "已静音 " : "已取消静音 ") + layout.Track.Name);
                    Invalidate();
                }
                return;
            }
            return;
        }

        var hit = HitTest(e.Location);
        if (hit == null)
        {
            SelectClip(null);
            _drag = DragMode.Scrub;
            SetPlayheadFromX(e.X);
            return;
        }

        SelectClip(hit.Value.Clip.Id);
        var rect = ClipRect(hit.Value.Clip, hit.Value.Layout);

        DragMode mode;
        if (e.X - rect.Left <= HandleWidth) mode = DragMode.TrimStart;
        else if (rect.Right - e.X <= HandleWidth) mode = DragMode.TrimEnd;
        else mode = DragMode.Move;

        BeginEdit?.Invoke(this, EventArgs.Empty);
        _drag = mode;
        _dragOrigin = e.Location;
        _dragClip = hit.Value.Clip;
        _dragTrack = hit.Value.Track;
        _origStart = _dragClip.TimelineStart;
        _origIn = _dragClip.InPoint;
        _origOut = _dragClip.OutPoint;
        _snapTime = -1;
        Invalidate();
    }

    private void SetPlayheadFromX(int x)
    {
        var t = Math.Clamp(XToTime(x), 0, Math.Max(0.1, TotalDuration));
        _playhead = t;
        Invalidate();
        PlayheadChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_drag == DragMode.None)
        {
            UpdateCursor(e.Location);
            return;
        }

        if (_drag == DragMode.Scrub)
        {
            SetPlayheadFromX(e.X);
            return;
        }

        if (_drag == DragMode.ScrollBar)
        {
            var delta = _scrollGrab - XToTime(e.X) + _scrollSeconds;
            _scrollSeconds = Math.Max(0, delta);
            ClampScroll();
            Invalidate();
            return;
        }

        if (_dragClip == null || _dragTrack == null || _project == null) return;

        var deltaSeconds = (e.X - _dragOrigin.X) / _zoom;

        switch (_drag)
        {
            case DragMode.Move:
            {
                var duration = _dragClip.Duration;
                var rawStart = Math.Max(0, _origStart + deltaSeconds);
                _snapTime = -1;

                // 跨轨
                var target = FindTrackAt(e.Y, _dragTrack.Kind);
                if (target != null && target != _dragTrack)
                {
                    _dragTrack.Clips.Remove(_dragClip);
                    _dragTrack = target;
                    target.Clips.Add(_dragClip);
                    target.SortClips();
                }

                if (SnapEnabled && !ModifierKeys.HasFlag(Keys.Shift))
                {
                    var snappedStart = SnapTime(rawStart, _dragClip, 8 / _zoom);
                    if (Math.Abs(snappedStart - rawStart) > 1e-9) rawStart = snappedStart;
                    else
                    {
                        var snappedEnd = SnapTime(rawStart + duration, _dragClip, 8 / _zoom);
                        if (Math.Abs(snappedEnd - (rawStart + duration)) > 1e-9) rawStart = Math.Max(0, snappedEnd - duration);
                    }
                }

                // 同轨防重叠
                var free = _dragTrack.FindFreeStart(rawStart, duration, _dragClip.Id);
                if (Math.Abs(free - rawStart) > 1e-6 && !ModifierKeys.HasFlag(Keys.Shift))
                {
                    // 允许吸附到相邻片段边缘，否则向后顺延
                    var before = _dragTrack.Clips.Where(c => c.Id != _dragClip.Id && c.TimelineEnd <= rawStart + 1e-6)
                                               .Select(c => c.TimelineEnd).DefaultIfEmpty(0).Max();
                    free = Math.Max(rawStart, before);
                    if (_dragTrack.Overlapping(free, free + duration, _dragClip.Id).Any())
                        free = _dragTrack.FindFreeStart(free, duration, _dragClip.Id);
                }

                _dragClip.TimelineStart = Math.Max(0, free);
                _dragTrack.SortClips();
                break;
            }
            case DragMode.TrimStart:
            {
                var speed = _dragClip.Speed;
                var newIn = _origIn + deltaSeconds * speed;
                newIn = Math.Clamp(newIn, 0, _origOut - 0.1);
                var shift = (newIn - _origIn) / speed;
                var newStart = Math.Max(0, _origStart + shift);
                _dragClip.InPoint = newIn;
                _dragClip.TimelineStart = newStart;
                if (_dragClip.TimelineEnd > _dragClip.SourceDuration / speed + 0.01)
                    _dragClip.OutPoint = Math.Min(_dragClip.SourceDuration, _origOut);
                _dragTrack.SortClips();
                break;
            }
            case DragMode.TrimEnd:
            {
                var speed = _dragClip.Speed;
                var newOut = _origOut + deltaSeconds * speed;
                newOut = Math.Min(_dragClip.SourceDuration, Math.Max(_origIn + 0.1, newOut));
                _dragClip.OutPoint = newOut;
                _dragTrack.SortClips();
                break;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    private Track? FindTrackAt(int y, TrackKind kind)
    {
        foreach (var layout in BuildLayout())
        {
            if (layout.Track.Kind != kind) continue;
            if (y >= layout.Lane.Top && y <= layout.Lane.Bottom) return layout.Track;
        }
        return null;
    }

    private double SnapTime(double time, Clip exclude, double threshold)
    {
        var candidates = new List<double> { 0, _playhead, TotalDuration };
        foreach (var track in _project!.Tracks)
            foreach (var clip in track.Clips)
            {
                if (clip.Id == exclude.Id) continue;
                candidates.Add(clip.TimelineStart);
                candidates.Add(clip.TimelineEnd);
            }

        var best = time;
        var bestDelta = threshold;
        foreach (var candidate in candidates)
        {
            var delta = Math.Abs(candidate - time);
            if (delta < bestDelta)
            {
                bestDelta = delta;
                best = candidate;
            }
        }
        _snapTime = Math.Abs(best - time) > 1e-9 ? best : -1;
        return best;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (_drag is DragMode.Move or DragMode.TrimStart or DragMode.TrimEnd)
        {
            var clip = _dragClip;
            if (clip != null)
            {
                clip.OutPoint = Math.Min(clip.SourceDuration, Math.Max(clip.InPoint + 0.1, clip.OutPoint));
                clip.TimelineStart = Math.Max(0, clip.TimelineStart);
            }
            Changed?.Invoke(this, EventArgs.Empty);
            StatusMessage?.Invoke(this, "片段已更新");
        }

        _drag = DragMode.None;
        _dragClip = null;
        _dragTrack = null;
        _snapTime = -1;
        Invalidate();
    }

    private void UpdateCursor(Point p)
    {
        if (_project == null) return;
        if (p.Y < RulerHeight && p.X >= HeaderWidth) { Cursor = Cursors.Hand; return; }

        var hit = HitTest(p);
        if (hit == null) { Cursor = Cursors.Default; return; }
        var rect = ClipRect(hit.Value.Clip, hit.Value.Layout);
        Cursor = p.X - rect.Left <= HandleWidth || rect.Right - p.X <= HandleWidth ? Cursors.SizeWE : Cursors.SizeAll;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_project == null) return;

        if (ModifierKeys.HasFlag(Keys.Control))
        {
            var anchorTime = XToTime(e.X);
            var factor = e.Delta > 0 ? 1.18 : 1 / 1.18;
            var newZoom = Math.Clamp(_zoom * factor, 12, 400);
            var anchorX = e.X - HeaderWidth;
            _zoom = newZoom;
            _scrollSeconds = Math.Max(0, anchorTime - anchorX / _zoom);
            ClampScroll();
        }
        else if (ModifierKeys.HasFlag(Keys.Shift))
        {
            _verticalOffset = Math.Max(0, _verticalOffset - e.Delta);
        }
        else
        {
            _scrollSeconds -= e.Delta / 3.0 / _zoom;
            ClampScroll();
        }
        Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var hit = HitTest(e.Location);
        if (hit != null) ClipActivated?.Invoke(this, hit.Value.Clip);
    }

    // ---------------- 编辑命令 ----------------

    public bool SplitAtPlayhead()
    {
        if (_project == null) return false;
        var located = _project.Locate(_selectedClipId ?? "") ?? _project.Tracks
            .SelectMany(t => t.Clips.Select(c => (Track: t, Clip: c)))
            .Where(x => _playhead > x.Clip.TimelineStart + 0.05 && _playhead < x.Clip.TimelineEnd - 0.05)
            .Select(x => ((Track, Clip)?)(x.Track, x.Clip))
            .FirstOrDefault();

        if (located == null) return false;
        var (track, clip) = located.Value;

        BeginEdit?.Invoke(this, EventArgs.Empty);
        var cutSource = clip.InPoint + (_playhead - clip.TimelineStart) * clip.Speed;
        var right = new Clip
        {
            SourcePath = clip.SourcePath,
            DisplayName = clip.DisplayName,
            SourceDuration = clip.SourceDuration,
            InPoint = cutSource,
            OutPoint = clip.OutPoint,
            Speed = clip.Speed,
            TimelineStart = _playhead,
            Volume = clip.Volume,
            FadeOut = clip.FadeOut,
            Enabled = clip.Enabled
        };
        clip.OutPoint = cutSource;
        clip.FadeOut = 0;
        track.Clips.Add(right);
        track.SortClips();
        Changed?.Invoke(this, EventArgs.Empty);
        SelectClip(right.Id);
        StatusMessage?.Invoke(this, "已在播放头处分割");
        return true;
    }

    public bool DeleteSelected()
    {
        if (_project == null || _selectedClipId == null) return false;
        var located = _project.Locate(_selectedClipId);
        if (located == null) return false;
        BeginEdit?.Invoke(this, EventArgs.Empty);
        located.Value.Track.Clips.Remove(located.Value.Clip);
        SelectClip(null);
        Changed?.Invoke(this, EventArgs.Empty);
        StatusMessage?.Invoke(this, "片段已删除");
        Invalidate();
        return true;
    }

    public bool DuplicateSelected()
    {
        if (_project == null || _selectedClipId == null) return false;
        var located = _project.Locate(_selectedClipId);
        if (located == null) return false;
        var (track, clip) = located.Value;
        BeginEdit?.Invoke(this, EventArgs.Empty);
        var copy = clip.Clone();
        copy.TimelineStart = track.FindFreeStart(clip.TimelineEnd, clip.Duration);
        track.Clips.Add(copy);
        track.SortClips();
        SelectClip(copy.Id);
        Changed?.Invoke(this, EventArgs.Empty);
        Invalidate();
        return true;
    }

    public void AddClip(Track track, string path, MediaInfo info, double start)
    {
        if (_project == null) return;
        BeginEdit?.Invoke(this, EventArgs.Empty);

        var clip = new Clip
        {
            SourcePath = path,
            DisplayName = Path.GetFileNameWithoutExtension(path),
            SourceDuration = Math.Max(0.1, info.Duration),
            InPoint = 0,
            OutPoint = Math.Max(0.1, info.Duration),
            Speed = 1,
            TimelineStart = Math.Max(0, start)
        };
        clip.TimelineStart = track.FindFreeStart(clip.TimelineStart, clip.Duration);
        track.Clips.Add(clip);
        track.SortClips();
        SelectClip(clip.Id);
        Changed?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    public void AddClipToAppropriate(string path, MediaInfo info, double start)
    {
        if (_project == null) return;
        Track track;
        if (info.HasVideo)
            track = _project.VideoTracks.LastOrDefault() ?? _project.AddTrack(TrackKind.Video);
        else
            track = _project.AudioTracks.FirstOrDefault() ?? _project.AddTrack(TrackKind.Audio);
        AddClip(track, path, info, start);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ClampScroll();
        Invalidate();
    }

    // ---------------- 拖放 ----------------

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (_project == null) return;
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

        var client = PointToClient(new Point(e.X, e.Y));
        var dropTime = Math.Max(0, XToTime(client.X));
        var layoutHit = BuildLayout().FirstOrDefault(l => client.Y >= l.Lane.Top && client.Y <= l.Lane.Bottom);
        var preferred = layoutHit?.Track;

        foreach (var file in files)
        {
            var info = MediaProbe.Probe(file);
            if (info == null) continue;

            Track? track = null;
            if (preferred != null)
            {
                var wanted = info.HasVideo ? TrackKind.Video : TrackKind.Audio;
                if (preferred.Kind == wanted) track = preferred;
            }
            track ??= info.HasVideo
                ? _project.VideoTracks.LastOrDefault() ?? _project.AddTrack(TrackKind.Video)
                : _project.AudioTracks.FirstOrDefault() ?? _project.AddTrack(TrackKind.Audio);

            AddClip(track, file, info, dropTime);
            dropTime = track.Duration;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) => true;
}



