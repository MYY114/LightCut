using System.IO;
using LightCut.Core;

namespace LightCut.UI;

/// <summary>左侧素材库：导入、预览、拖拽到时间线。</summary>
public sealed class MediaBin : Control
{
    public sealed class Item
    {
        public string Path { get; init; } = "";
        public MediaInfo? Info { get; init; }
        public string Name => System.IO.Path.GetFileName(Path);
        public string Meta => Info == null ? "无法读取" : Info.Summary;
    }

    private const int RowHeight = 62;
    private const int HeaderHeight = 34;

    private readonly List<Item> _items = new();
    private int _selected = -1;
    private int _scroll;
    private Point _mouseDown;
    private bool _dragging;
    private int _hover = -1;
    private int _batch;

    public MediaBin()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Panel;
        AllowDrop = true;
        TabStop = true;
        ThumbnailService.ThumbnailReady += OnThumbnailReady;
    }

    private void OnThumbnailReady()
    {
        if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Invalidate));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThumbnailService.ThumbnailReady -= OnThumbnailReady;
        base.Dispose(disposing);
    }

    public event EventHandler<Item>? ItemActivated;
    public event EventHandler? ItemsChanged;
    public event EventHandler<string>? StatusMessage;

    public IReadOnlyList<Item> Items => _items;

    public async Task AddFilesAsync(IEnumerable<string> paths, bool restoring = false)
    {
        var batch = _batch;
        var files = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var added = 0;
        var failed = 0;
        for (var index = 0; index < files.Length; index++)
        {
            var path = files[index];
            if (_items.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            if (!restoring) StatusMessage?.Invoke(this, $"正在导入 {index + 1}/{files.Length}  ·  {Path.GetFileName(path)}");
            var info = await MediaProbe.ProbeAsync(path);
            if (IsDisposed || batch != _batch) return;
            if (info == null || (!info.HasVideo && !info.HasAudio)) { failed++; continue; }
            if (_items.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            _items.Add(new Item { Path = path, Info = info });
            if (_selected < 0) _selected = 0;
            added++;
            Invalidate();
            ItemsChanged?.Invoke(this, EventArgs.Empty);
        }
        if (failed > 0)
            StatusMessage?.Invoke(this, $"已载入 {added} 个素材，{failed} 个无法读取，请检查文件路径与 FFmpeg 设置");
        else if (!restoring)
            StatusMessage?.Invoke(this, added == 0 ? "素材已在库中" : $"已导入 {added} 个素材，双击即可加入时间线");
    }

    public void Clear()
    {
        _batch++;
        _items.Clear();
        _selected = -1;
        _scroll = 0;
        ItemsChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    public Item? SelectedItem => _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;

    protected override void OnPaint(PaintEventArgs e)
    {
        try { PaintCore(e); } catch (Exception ex) { CrashLog.Write(ex, "MediaBin.OnPaint"); e.Graphics.Clear(Theme.Panel); }
    }

    private void PaintCore(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Panel);

        using (var brush = new SolidBrush(Theme.PanelAlt))
            g.FillRectangle(brush, 0, 0, Width, HeaderHeight);
        using (var brush = new SolidBrush(Theme.Text))
            g.DrawString("素材库", Theme.UiBold, brush, 12, 8);
        using (var brush = new SolidBrush(Theme.TextFaint))
            g.DrawString(_items.Count.ToString(), Theme.MonoSmall, brush, Width - 24, 10);

        var viewport = new Rectangle(0, HeaderHeight, Width, Height - HeaderHeight);
        g.SetClip(viewport);

        if (_items.Count == 0)
        {
            using var brush = new SolidBrush(Theme.TextFaint);
            var lines = new[] { "还没有素材", "点上方『导入素材』", "或把文件拖到这里" };
            for (var i = 0; i < lines.Length; i++)
            {
                var size = g.MeasureString(lines[i], Theme.UiSmall);
                g.DrawString(lines[i], Theme.UiSmall, brush, (Width - size.Width) / 2, HeaderHeight + 60 + i * 20);
            }
            return;
        }

        for (var i = 0; i < _items.Count; i++)
        {
            var y = HeaderHeight + i * RowHeight - _scroll;
            if (y + RowHeight < HeaderHeight || y > Height) continue;
            DrawRow(g, _items[i], i, new Rectangle(0, y, Width, RowHeight));
        }

        g.ResetClip();
        using var pen = new Pen(Theme.BorderSoft);
        g.DrawLine(pen, Width - 1, 0, Width - 1, Height);
    }

    private void DrawRow(Graphics g, Item item, int index, Rectangle row)
    {
        if (index == _selected)
        {
            using var brush = new SolidBrush(Color.FromArgb(46, 62, 92));
            g.FillRectangle(brush, row);
        }
        else if (index == _hover)
        {
            using var brush = new SolidBrush(Theme.PanelHover);
            g.FillRectangle(brush, row);
        }

        var thumbRect = new Rectangle(10, row.Y + 7, 84, 48);
        using (var brush = new SolidBrush(Color.FromArgb(18, 19, 23)))
            g.FillRectangle(brush, thumbRect);

        var isVideo = item.Info?.HasVideo == true;
        var thumb = isVideo ? ThumbnailService.TryGet(item.Path, 0.5) : null;
        if (thumb != null)
            g.DrawImage(thumb, thumbRect);
        else
        {
            using var brush = new SolidBrush(Theme.TextFaint);
            var mark = isVideo ? "🎞" : "♪";
            var font = isVideo ? Theme.FilmIcon : Theme.Title;
            var size = g.MeasureString(mark, font);
            g.DrawString(mark, font, brush, thumbRect.X + (thumbRect.Width - size.Width) / 2, thumbRect.Y + (thumbRect.Height - size.Height) / 2);
        }

        if (!isVideo)
        {
            using var brush = new SolidBrush(Theme.AudioClipTop);
            g.FillRectangle(brush, new Rectangle(thumbRect.X, thumbRect.Bottom - 3, thumbRect.Width, 3));
        }

        var textX = 104;
        using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using (var brush = new SolidBrush(Theme.Text))
            g.DrawString(item.Name, Theme.Ui, brush, new RectangleF(textX, row.Y + 8, Width - textX - 10, 18), format);
        using (var brush = new SolidBrush(Theme.TextFaint))
            g.DrawString(item.Meta, Theme.MonoSmall, brush, new RectangleF(textX, row.Y + 28, Width - textX - 10, 16), format);

        var tag = (isVideo ? "视频" : "音频") + "  ·  " + Theme.Timecode(item.Info?.Duration ?? 0);
        using (var brush = new SolidBrush(Theme.TextDim))
            g.DrawString(tag, Theme.UiSmall, brush, textX, row.Y + 42);

        using var pen = new Pen(Color.FromArgb(40, 43, 50));
        g.DrawLine(pen, 0, row.Bottom - 1, Width, row.Bottom - 1);
    }

    private int IndexAt(Point p)
    {
        if (p.Y < HeaderHeight) return -1;
        var index = (p.Y - HeaderHeight + _scroll) / RowHeight;
        return index >= 0 && index < _items.Count ? index : -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        _mouseDown = e.Location;
        _dragging = false;
        var index = IndexAt(e.Location);
        if (index >= 0)
        {
            _selected = index;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = IndexAt(e.Location);
        if (index != _hover)
        {
            _hover = index;
            Invalidate();
        }

        if (e.Button == MouseButtons.Left && !_dragging && _selected >= 0 && _selected < _items.Count)
        {
            var dx = Math.Abs(e.X - _mouseDown.X);
            var dy = Math.Abs(e.Y - _mouseDown.Y);
            if (dx + dy > 8)
            {
                _dragging = true;
                var item = _items[_selected];
                var data = new DataObject(DataFormats.FileDrop, new[] { item.Path });
                DoDragDrop(data, DragDropEffects.Copy);
                _dragging = false;
            }
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var index = IndexAt(e.Location);
        if (index >= 0 && index < _items.Count) ItemActivated?.Invoke(this, _items[index]);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var content = Math.Max(0, _items.Count * RowHeight);
        var view = Height - HeaderHeight;
        var max = Math.Max(0, content - view);
        _scroll = Math.Clamp(_scroll - e.Delta / 2, 0, max);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Enter or Keys.Delete || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter && SelectedItem != null)
        {
            ItemActivated?.Invoke(this, SelectedItem);
            e.Handled = true;
        }
        if (e.KeyCode == Keys.Delete && _selected >= 0 && _selected < _items.Count)
        {
            _items.RemoveAt(_selected);
            _scroll = Math.Min(_scroll, Math.Max(0, _items.Count * RowHeight - Height + HeaderHeight));
            StatusMessage?.Invoke(this, "已从素材库移除，源文件和时间线片段已保留");
            if (_selected >= _items.Count) _selected = _items.Count - 1;
            ItemsChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }

    protected override void OnDragEnter(DragEventArgs drgevent)
    {
        base.OnDragEnter(drgevent);
        if (drgevent.Data?.GetDataPresent(DataFormats.FileDrop) == true) drgevent.Effect = DragDropEffects.Copy;
    }

    protected override void OnDragDrop(DragEventArgs drgevent)
    {
        base.OnDragDrop(drgevent);
        if (drgevent.Data?.GetData(DataFormats.FileDrop) is string[] files)
            _ = AddFilesAsync(files);
    }
}


