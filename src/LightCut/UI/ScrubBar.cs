using System.Drawing.Drawing2D;

namespace LightCut.UI;

/// <summary>时间线/播放器用的细长进度条。</summary>
public sealed class ScrubBar : Control
{
    private double _maximum = 1;
    private double _value;
    private bool _dragging;
    private bool _hover;

    public event EventHandler<double>? ValueChanged;
    public event EventHandler<double>? ValuePreview;

    public ScrubBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 18;
        Cursor = Cursors.Hand;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Maximum
    {
        get => _maximum;
        set { _maximum = Math.Max(0.001, value); Invalidate(); }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, 0, _maximum);
            if (Math.Abs(v - _value) < 1e-9) return;
            _value = v;
            Invalidate();
        }
    }

    public bool IsDragging => _dragging;

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 16 || Height < 6)
        {
            e.Graphics.Clear(BackColor);
            return;
        }

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        var bar = new RectangleF(6, Height / 2f - 2, Width - 12, 4);
        using (var track = new SolidBrush(Color.FromArgb(64, 68, 78)))
            g.FillRectangle(track, bar);

        var progress = _maximum > 0 ? (float)(_value / _maximum) : 0;
        var filled = new RectangleF(bar.X, bar.Y, Math.Max(0, bar.Width * progress), bar.Height);
        using (var fill = new SolidBrush(_dragging || _hover ? Theme.Accent : Color.FromArgb(70, 120, 200)))
            g.FillRectangle(fill, filled);

        var x = bar.X + bar.Width * progress;
        var radius = _dragging || _hover ? 6f : 4.5f;
        using (var brush = new SolidBrush(Color.White))
            g.FillEllipse(brush, x - radius, Height / 2f - radius, radius * 2, radius * 2);
    }

    private void UpdateFromX(int x)
    {
        var usable = Math.Max(1, Width - 12);
        var ratio = Math.Clamp((x - 6f) / usable, 0, 1);
        _value = ratio * _maximum;
        Invalidate();
        ValuePreview?.Invoke(this, _value);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        UpdateFromX(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var wasHover = _hover;
        _hover = true;
        if (!wasHover) Invalidate();
        if (_dragging) UpdateFromX(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging)
        {
            Commit();
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _dragging) Commit();
    }

    private void Commit()
    {
        _dragging = false;
        Invalidate();
        ValueChanged?.Invoke(this, _value);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
    }
}
