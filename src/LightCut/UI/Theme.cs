using System.Drawing.Drawing2D;

namespace LightCut.UI;

public static class Theme
{
    public static readonly Color Bg = Color.FromArgb(23, 24, 28);
    public static readonly Color Panel = Color.FromArgb(31, 33, 39);
    public static readonly Color PanelAlt = Color.FromArgb(38, 41, 48);
    public static readonly Color PanelHover = Color.FromArgb(46, 50, 58);
    public static readonly Color Border = Color.FromArgb(54, 58, 68);
    public static readonly Color BorderSoft = Color.FromArgb(44, 47, 55);
    public static readonly Color Text = Color.FromArgb(228, 231, 237);
    public static readonly Color TextDim = Color.FromArgb(177, 187, 204);
    public static readonly Color TextFaint = Color.FromArgb(139, 149, 168);
    public static readonly Color Accent = Color.FromArgb(78, 146, 255);
    public static readonly Color AccentDark = Color.FromArgb(40, 78, 140);
    public static readonly Color Danger = Color.FromArgb(228, 92, 92);
    public static readonly Color VideoClip = Color.FromArgb(52, 100, 168);
    public static readonly Color VideoClipTop = Color.FromArgb(66, 122, 198);
    public static readonly Color AudioClip = Color.FromArgb(42, 132, 108);
    public static readonly Color AudioClipTop = Color.FromArgb(56, 156, 128);

    public static readonly Font MuteIcon = new("Segoe UI Emoji", 8f);
    public static readonly Font FilmIcon = new("Segoe UI Emoji", 14f);
    public static readonly Font Ui = new("Microsoft YaHei UI", 9f);
    public static readonly Font UiSmall = new("Microsoft YaHei UI", 8.25f);
    public static readonly Font UiBold = new("Microsoft YaHei UI", 9f, FontStyle.Bold);
    public static readonly Font Title = new("Microsoft YaHei UI", 11f, FontStyle.Bold);
    public static readonly Font Mono = new("Consolas", 9.5f);
    public static readonly Font MonoSmall = new("Consolas", 8.5f);

    public static GraphicsPath RoundRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(rect);
            return path;
        }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static string Timecode(double seconds)
    {
        if (seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Round(seconds, 2));
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}"
            : $"{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}";
    }

    public static string ShortTime(double seconds)
    {
        if (seconds < 0) seconds = 0;
        var total = (int)Math.Round(seconds);
        var h = total / 3600;
        var m = (total % 3600) / 60;
        var s = total % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }

    private sealed class DarkButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled) { base.OnPaint(e); return; }
            e.Graphics.Clear(PanelAlt);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, TextFaint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    public static Button CreateButton(string text, bool primary = false, int width = 0)
    {
        var button = new DarkButton
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Color.FromArgb(39, 101, 206) : Color.FromArgb(46, 51, 62),
            ForeColor = primary ? Color.White : Text,
            Font = Ui,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(0)
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(53, 119, 227) : Color.FromArgb(60, 68, 82);
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(58, 120, 220) : Border;
        if (width > 0) button.Width = width;
        else button.AutoSize = false;
        button.Height = 30;
        return button;
    }

    public static Label CreateLabel(string text, Color? color = null, Font? font = null)
        => new()
        {
            Text = text,
            ForeColor = color ?? Text,
            Font = font ?? Ui,
            AutoSize = true,
            BackColor = Color.Transparent
        };
}
