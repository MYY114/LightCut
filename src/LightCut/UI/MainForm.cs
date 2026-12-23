using System.IO;
using System.Security.Cryptography;
using System.Text;
using LightCut.Core;
using LightCut.UI.Dialogs;

namespace LightCut.UI;

public sealed class MainForm : Form
{
    private Project _project = Project.CreateDefault();
    private readonly UndoStack _undo = new();
    private string? _projectPath;
    private bool _dirty;
    private string _lastState = "";
    private string _savedState = "";
    private readonly Button _btnUndo = Small("撤销", 56);
    private readonly Button _btnRedo = Small("重做", 56);
    private readonly ToolTip _tips = new();
    private CancellationTokenSource? _previewCts;

    private readonly Panel _topBar = new() { BackColor = Theme.Panel };
    private readonly Button _btnNew = Theme.CreateButton("新建", false, 66);
    private readonly Button _btnOpen = Theme.CreateButton("打开", false, 66);
    private readonly Button _btnSave = Theme.CreateButton("保存", false, 66);
    private readonly Button _btnImport = Theme.CreateButton("导入素材", false, 86);
    private readonly Label _titleLabel = new() { Font = Theme.Title, ForeColor = Theme.Text, AutoSize = false, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Button _btnExport = Theme.CreateButton("导出视频", true, 96);
    private readonly Button _btnSettings = Theme.CreateButton("设置", false, 66);

    private readonly MediaBin _mediaBin = new();
    private readonly PreviewPanel _preview = new();
    private readonly InspectorPanel _inspector = new();

    private readonly Panel _timelineBar = new() { BackColor = Theme.Panel };
    private readonly Button _btnAddVideo = Small("＋视频轨", 80);
    private readonly Button _btnAddAudio = Small("＋音频轨", 80);
    private readonly Button _btnTidy = Small("整理空轨", 80);
    private readonly Button _btnSplit = Small("分割 S", 68);
    private readonly Button _btnDelete = Small("删除", 56);
    private readonly Button _btnDuplicate = Small("复制", 56);
    private readonly Button _btnZoomOut = Small("－", 30);
    private readonly Button _btnZoomIn = Small("＋", 30);
    private readonly Button _btnFit = Small("适应", 50);
    private readonly CheckBox _chkSnap = new() { Text = "吸附", Font = Theme.UiSmall, ForeColor = Theme.TextDim, BackColor = Color.Transparent, AutoSize = true, Checked = true };
    private readonly Label _durationLabel = new() { Font = Theme.MonoSmall, ForeColor = Theme.TextDim, AutoSize = false, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleRight };

    private readonly TimelineControl _timeline = new();

    private readonly Panel _statusBar = new() { BackColor = Theme.Panel };
    private readonly Label _statusLabel = new() { Text = "就绪", Font = Theme.UiSmall, ForeColor = Theme.TextDim, AutoSize = false, BackColor = Color.Transparent };
    private readonly Label _ffmpegLabel = new() { Font = Theme.UiSmall, ForeColor = Theme.TextDim, AutoSize = false, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleRight };

    private bool _closingConfirmed;

    public MainForm(string? initialProject = null)
    {
        Text = "LightCut 轻剪";
        BackColor = Theme.Bg;
        Width = 1420;
        Height = 880;
        MinimumSize = new Size(1024, 660);
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        KeyPreview = true;

        BuildTopBar();
        BuildTimelineBar();

        Controls.AddRange(new Control[]
        {
            _topBar, _mediaBin, _preview, _inspector, _timelineBar, _timeline, _statusBar
        });
        _topBar.Controls.AddRange(new Control[] { _btnNew, _btnOpen, _btnSave, _btnImport, _btnUndo, _btnRedo, _titleLabel, _btnExport, _btnSettings });
        _timelineBar.Controls.AddRange(new Control[]
        {
            _btnAddVideo, _btnAddAudio, _btnTidy, _btnSplit, _btnDelete, _btnDuplicate,
            _btnZoomOut, _btnZoomIn, _btnFit, _chkSnap, _durationLabel
        });
        _statusBar.Controls.AddRange(new Control[] { _statusLabel, _ffmpegLabel });

        WireEvents();
        BindProject(_project, resetScroll: true);
        RefreshFfmpegStatus();
        UpdateTitle();

        _titleLabel.AutoEllipsis = _statusLabel.AutoEllipsis = true;
        _titleLabel.UseMnemonic = _statusLabel.UseMnemonic = false;
        _tips.SetToolTip(_btnUndo, "撤销  Ctrl + Z");
        _tips.SetToolTip(_btnRedo, "重做  Ctrl + Y");
        _tips.SetToolTip(_btnSave, "保存  Ctrl + S     另存为  Ctrl + Shift + S");
        _tips.SetToolTip(_btnDuplicate, "复制所选片段  Ctrl + D");
        _tips.SetToolTip(_btnFit, "显示整条时间线");
        _tips.SetToolTip(_chkSnap, "拖动时按住 Shift 可临时关闭吸附");
        _tips.SetToolTip(_btnExport, "导出 MP4  Ctrl + E");
        Shown += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(initialProject)) LoadProjectFile(initialProject);
            _timeline.ZoomToFit();
        };
        FormClosed += (_, _) => _tips.Dispose();
    }

    private static Button Small(string text, int width)
    {
        var b = Theme.CreateButton(text, false, width);
        b.Height = 26;
        b.Font = Theme.UiSmall;
        return b;
    }

    private void BuildTopBar()
    {
        foreach (var b in new[] { _btnNew, _btnOpen, _btnSave, _btnImport, _btnExport, _btnSettings })
            b.Height = 30;
    }

    private void BuildTimelineBar()
    {
        _chkSnap.Margin = new Padding(0);
        _chkSnap.Checked = true;
        _chkSnap.CheckedChanged += (_, _) => _timeline.SnapEnabled = _chkSnap.Checked;
    }

    private void WireEvents()
    {
        _btnUndo.Click += (_, _) => Undo();
        _btnRedo.Click += (_, _) => Redo();
        _btnNew.Click += (_, _) => NewProject();
        _btnOpen.Click += (_, _) => OpenProject();
        _btnSave.Click += (_, _) => SaveProject(false);
        _btnImport.Click += (_, _) => ImportMedia();
        _btnExport.Click += (_, _) => ExportProject();
        _btnSettings.Click += (_, _) => ShowSettingsMenu();

        _mediaBin.ItemActivated += (_, item) => AddFromBin(item);
        _mediaBin.StatusMessage += (_, text) => SetStatus(text);
        _mediaBin.ItemsChanged += (_, _) => UpdateTransport();
        _timeline.SelectionChanged += (_, _) =>
        {
            _inspector.SetClip(_timeline.SelectedClip);
            _inspector.SetProject(_project);
            UpdateCommands();
        };
        _timeline.PlayheadChanged += (_, _) =>
        {
            _preview.Position = _timeline.PlayheadTime;
            _ = _preview.ShowFrameAsync(_project);
        };
        _timeline.DragStarted += (_, _) => { _preview.Pause(); CancelPreview("已取消预览生成"); };
        _timeline.Changed += (_, _) => OnProjectEdited();
        _timeline.StatusMessage += (_, text) => SetStatus(text);
        _timeline.ClipActivated += (_, clip) => _timeline.PlayheadTime = clip.TimelineStart;

        _inspector.StatusMessage += (_, text) => SetStatus(text);
        _inspector.Changed += (_, _) => OnProjectEdited(rebindInspector: false);
        _inspector.ProjectSettingsRequested += (_, _) => ShowProjectSettings();

        _preview.PositionChanged += (_, time) =>
        {
            _timeline.FollowPlayback(time);
            if (!_preview.HasMedia) _ = _preview.ShowFrameAsync(_project);
        };
        _preview.AllowDrop = true;
        _preview.DragEnter += (_, e) =>
            e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        _preview.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) _ = _mediaBin.AddFilesAsync(files);
        };
        _preview.RenderRequested += (_, autoplay) => _ = GeneratePreviewAsync(autoplay);
        _preview.ImportRequested += (_, _) => ImportMedia();
        _preview.CancelRequested += (_, _) => CancelPreview("已取消预览生成");

        _btnAddVideo.Click += (_, _) => AddTrack(TrackKind.Video);
        _btnAddAudio.Click += (_, _) => AddTrack(TrackKind.Audio);
        _btnTidy.Click += (_, _) => TidyTracks();
        _btnSplit.Click += (_, _) => _timeline.SplitAtPlayhead();
        _btnDelete.Click += (_, _) => _timeline.DeleteSelected();
        _btnDuplicate.Click += (_, _) => _timeline.DuplicateSelected();
        _btnZoomOut.Click += (_, _) => _timeline.Zoom = _timeline.Zoom / 1.25;
        _btnZoomIn.Click += (_, _) => _timeline.Zoom = _timeline.Zoom * 1.25;
        _btnFit.Click += (_, _) => _timeline.ZoomToFit();

        _timeline.SnapEnabled = true;
    }


    private void UpdateCommands()
    {
        _btnUndo.Enabled = _undo.CanUndo;
        _btnRedo.Enabled = _undo.CanRedo;
        _btnDelete.Enabled = _btnDuplicate.Enabled = _timeline.SelectedClip != null;
        _btnSplit.Enabled = !_project.IsEmpty;
        _btnExport.Enabled = !_project.IsEmpty && _previewCts == null;
    }

    private void UpdateTransport() =>
        _preview.SetTimeline(_project.Duration, _timeline.PlayheadTime, _mediaBin.Items.Count > 0);

    private void ShowSettingsMenu()
    {
        var menu = new ContextMenuStrip
        {
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            ShowImageMargin = false,
            Renderer = new DarkMenuRenderer()
        };
        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
        var saveAs = new ToolStripMenuItem("工程另存为…     Ctrl + Shift + S");
        saveAs.Click += (_, _) => SaveProject(true);
        menu.Items.Add(saveAs);
        var projectItem = new ToolStripMenuItem("项目设置（分辨率 / 帧率）");
        projectItem.Click += (_, _) => ShowProjectSettings();
        var ffmpegItem = new ToolStripMenuItem("FFmpeg 设置");
        ffmpegItem.Click += (_, _) => ShowFfmpegSetup();
        var cacheItem = new ToolStripMenuItem("打开预览缓存目录");
        cacheItem.Click += (_, _) => OpenPreviewCache();
        var aboutItem = new ToolStripMenuItem("关于 LightCut");
        aboutItem.Click += (_, _) => ShowAbout();
        menu.Items.AddRange(new ToolStripItem[] { projectItem, ffmpegItem, new ToolStripSeparator(), cacheItem, aboutItem });
        menu.Show(_btnSettings, new Point(0, _btnSettings.Height));
    }

    private void BindProject(Project project, bool resetScroll)
    {
        CancelPreview();
        _project = project;
        ThumbnailService.Reset();
        _lastState = _savedState = ProjectIO.Serialize(project);
        _timeline.Project = project;
        _timeline.SelectedClipId = null;
        _inspector.SetClip(null);
        _inspector.SetProject(project);
        if (resetScroll) _timeline.ZoomToFit();
        UpdateDurationLabel();
        UpdateTitle();
        _preview.ClearPreview();
        _ = _preview.ShowFrameAsync(_project);
        UpdateCommands();
    }

    private void UpdateTitle()
    {
        var name = _project.Name;
        _titleLabel.Text = _dirty ? $"{name}  •" : name;
        Text = $"LightCut 轻剪 - {(string.IsNullOrEmpty(_projectPath) ? name : Path.GetFileName(_projectPath))}{(_dirty ? " *" : "")}";
        _btnSave.Enabled = true;
    }

    private void UpdateDurationLabel()
    {
        _durationLabel.Text = $"总时长 {Theme.Timecode(_project.Duration)}";
        UpdateTransport();
    }

    private void SetStatus(string text)
    {
        _statusLabel.Text = text;
    }

    private void RefreshFfmpegStatus()
    {
        var available = FFmpegLocator.Instance.IsAvailable;
        _ffmpegLabel.ForeColor = available ? Theme.TextFaint : Theme.Danger;
        _ffmpegLabel.Text = available ? "FFmpeg 已就绪" : "FFmpeg 未就绪 · 点设置";
        if (!available) SetStatus("还没有 FFmpeg，先到『设置 → FFmpeg 设置』下载或指定");
    }

    // 只在改动提交时记录一次，选中、无效命令和拖动中间帧都不占撤销栈。
    private void OnProjectEdited(bool rebindInspector = true, bool fromHistory = false)
    {
        var state = ProjectIO.Serialize(_project);
        if (!fromHistory)
        {
            if (state == _lastState) return;
            _undo.Record(_lastState);
        }
        _lastState = state;
        _dirty = state != _savedState;
        CancelPreview();
        _preview.ClearPreview(_project.IsEmpty ? "" : "时间线已修改，按空格生成新预览", edited: true);
        _timeline.RefreshProject();
        UpdateTitle();
        UpdateDurationLabel();
        _ = _preview.ShowFrameAsync(_project);
        UpdateCommands();
        if (rebindInspector)
        {
            _inspector.SetClip(_timeline.SelectedClip);
            _inspector.SetProject(_project);
        }
    }

    // ---------------- 命令 ----------------

    private void NewProject()
    {
        if (!ConfirmDiscard()) return;
        _projectPath = null;
        _dirty = false;
        _undo.Clear();
        _mediaBin.Clear();
        BindProject(Project.CreateDefault(), true);
        SetStatus("已新建项目");
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty) return true;
        var result = MessageBox.Show(this, "当前项目有未保存的修改，要先保存吗？", "LightCut",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (result == DialogResult.Cancel) return false;
        if (result == DialogResult.Yes) return SaveProject(false);
        return true;
    }

    private void OpenProject()
    {
        if (!ConfirmDiscard()) return;
        using var dialog = new OpenFileDialog
        {
            Filter = "LightCut 项目 (*.lcproj)|*.lcproj|所有文件 (*.*)|*.*",
            Title = "打开项目"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        LoadProjectFile(dialog.FileName);
    }

    private void LoadProjectFile(string fileName)
    {
        try
        {
            var project = ProjectIO.Load(fileName);
            _projectPath = fileName;
            _dirty = false;
            _undo.Clear();
            _mediaBin.Clear();
            BindProject(project, true);

            _ = _mediaBin.AddFilesAsync(project.SourcePaths(), restoring: true);
            SetStatus("已打开 " + Path.GetFileName(fileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "打开失败：" + ex.Message, "LightCut", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool SaveProject(bool saveAs)
    {
        var path = _projectPath;
        if (saveAs || string.IsNullOrEmpty(path))
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "LightCut 项目 (*.lcproj)|*.lcproj",
                FileName = string.IsNullOrEmpty(_project.Name) ? "未命名项目.lcproj" : _project.Name + ".lcproj",
                Title = "保存项目"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            path = dialog.FileName;
        }

        var previousName = _project.Name;
        try
        {
            _project.Name = Path.GetFileNameWithoutExtension(path);
            ProjectIO.Save(_project, path);
            _projectPath = path;
            _lastState = _savedState = ProjectIO.Serialize(_project);
            _dirty = false;
            UpdateTitle();
            SetStatus("已保存 " + Path.GetFileName(path));
            return true;
        }
        catch (Exception ex)
        {
            _project.Name = previousName;
            MessageBox.Show(this, "保存失败：" + ex.Message, "LightCut", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void ImportMedia()
    {
        if (!FFmpegLocator.Instance.IsAvailable)
        {
            ShowFfmpegSetup();
            if (!FFmpegLocator.Instance.IsAvailable) return;
        }
        using var dialog = new OpenFileDialog
        {
            Filter = "媒体文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg|所有文件 (*.*)|*.*",
            Multiselect = true,
            Title = "导入素材"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _ = _mediaBin.AddFilesAsync(dialog.FileNames);
    }

    private void AddFromBin(MediaBin.Item item)
    {
        if (item.Info == null) return;
        _timeline.AddClipToAppropriate(item.Path, item.Info, _timeline.PlayheadTime);
        _timeline.Focus();
        SetStatus("已添加 " + item.Name);
    }

    private void AddTrack(TrackKind kind)
    {
        _project.AddTrack(kind);
        OnProjectEdited();
        SetStatus(kind == TrackKind.Video ? "已添加视频轨" : "已添加音频轨");
    }

    private void TidyTracks()
    {
        var removed = 0;
        foreach (var kind in new[] { TrackKind.Video, TrackKind.Audio })
        {
            var empty = _project.Tracks.Where(t => t.Kind == kind && t.Clips.Count == 0).ToList();
            var keep = 1;
            foreach (var track in empty)
            {
                if (_project.Tracks.Count(t => t.Kind == kind) <= keep) break;
                _project.Tracks.Remove(track);
                removed++;
            }
        }
        if (removed > 0) OnProjectEdited();
        SetStatus(removed > 0 ? $"已清理 {removed} 条空轨" : "没有可清理的空轨");
    }

    private void ShowProjectSettings()
    {
        using var dialog = new ProjectSettingsDialog(_project);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _project.Width = dialog.OutputWidth;
        _project.Height = dialog.OutputHeight;
        _project.Fps = dialog.Fps;
        _project.BackgroundColor = dialog.BackgroundColor;
        OnProjectEdited();
        SetStatus($"输出规格已改为 {_project.Width}×{_project.Height} @ {_project.Fps:0.##}fps");
    }

    private void ShowFfmpegSetup()
    {
        using var dialog = new FfmpegSetupDialog();
        dialog.ShowDialog(this);
        RefreshFfmpegStatus();
        UpdateDurationLabel();
        if (FFmpegLocator.Instance.IsAvailable)
        {
            ThumbnailService.Reset();
            _ = _mediaBin.AddFilesAsync(_project.SourcePaths(), restoring: true);
            _ = _preview.ShowFrameAsync(_project);
        }
    }

    private void ExportProject()
    {
        if (_previewCts != null) { SetStatus("请先等待预览完成或取消生成"); return; }
        _preview.Pause();
        if (_project.IsEmpty)
        {
            MessageBox.Show(this, "时间线是空的，先放几个片段进去。", "LightCut", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!FFmpegLocator.Instance.IsAvailable)
        {
            ShowFfmpegSetup();
            if (!FFmpegLocator.Instance.IsAvailable) return;
        }

        using var dialog = new ExportDialog(_project, _projectPath);
        dialog.ShowDialog(this);
    }

    private string PreviewDirectory
    {
        get
        {
            var dir = Path.Combine(FFmpegLocator.UserDataDir, "previews");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private string ComputeProjectHash()
    {
        var payload = new StringBuilder(_lastState).Append("|preview-v2");
        foreach (var source in _project.Tracks.Where(t => t.Enabled).SelectMany(t => t.Clips)
                     .Where(c => c.Enabled).Select(c => c.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var file = new FileInfo(source);
            if (!file.Exists) throw new FileNotFoundException("找不到素材：" + file.Name);
            payload.Append('|').Append(file.Length).Append(':').Append(file.LastWriteTimeUtc.Ticks);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload.ToString())))[..24];
    }

    private void CancelPreview(string? message = null)
    {
        if (_previewCts == null) return;
        _previewCts.Cancel();
        _previewCts = null;
        _preview.SetBusy(false);
        UpdateCommands();
        if (message == null) return;
        _preview.SetStatus(message);
        SetStatus(message);
    }

    private async Task GeneratePreviewAsync(bool autoplay)
    {
        if (_previewCts != null || _timeline.IsEditing) return;
        if (_project.IsEmpty) { SetStatus("请先把素材放入时间线"); return; }
        if (!FFmpegLocator.Instance.IsAvailable)
        {
            ShowFfmpegSetup();
            if (!FFmpegLocator.Instance.IsAvailable) return;
        }

        using var job = new CancellationTokenSource();
        _previewCts = job;
        _preview.Pause();
        _preview.SetBusy(true);
        _preview.SetStatus("正在准备预览…");
        SetStatus("正在生成预览…");
        UpdateCommands();
        try
        {
            var path = Path.Combine(PreviewDirectory, $"p_{ComputeProjectHash()}.mp4");
            if (File.Exists(path) && new FileInfo(path).Length > 0)
            {
                _preview.LoadPreview(path, _timeline.PlayheadTime, autoplay);
                SetStatus("已加载缓存预览");
                return;
            }
            var progress = new Progress<RenderProgressInfo>(p =>
            {
                if (_previewCts == job && p.Fraction >= 0) _preview.SetStatus($"正在生成预览  {p.Fraction:P0}");
            });
            var result = await RenderEngine.RenderAsync(_project, new RenderOptions
            {
                OutputPath = path, Preview = true, PreviewHeight = 480, Preset = "ultrafast", Crf = 30
            }, progress, job.Token);

            if (job != _previewCts || IsDisposed) return;
            if (!result.Success) throw new IOException(result.Message);
            _preview.LoadPreview(path, _timeline.PlayheadTime, autoplay);
            SetStatus($"预览完成，耗时 {result.Elapsed.TotalSeconds:0.#} 秒");
        }
        catch (Exception ex)
        {
            if (job != _previewCts || IsDisposed) return;
            _preview.SetStatus("预览失败：" + ex.Message, true);
            SetStatus("预览失败：" + ex.Message);
        }
        finally
        {
            if (job == _previewCts && !IsDisposed)
            {
                _previewCts = null;
                _preview.SetBusy(false);
                UpdateCommands();
            }
        }
    }

    private void OpenPreviewCache()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = PreviewDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // 忽略
        }
    }

    private void ShowAbout()
    {
        MessageBox.Show(this,
            $"LightCut 轻剪 {typeof(MainForm).Assembly.GetName().Version?.ToString(3)}\n\n本地运行的轻量化视频剪辑器。\n只做四件事：拼接、裁剪、变速、多轨混音。\n\n渲染引擎：FFmpeg\n界面：.NET 9 + WinForms",
            "关于 LightCut", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void Undo()
    {
        var state = _undo.Undo(ProjectIO.Serialize(_project));
        if (state == null) { SetStatus("没有可撤销的操作"); return; }
        ApplySnapshot(state);
        SetStatus("已撤销");
    }

    private void Redo()
    {
        var state = _undo.Redo(ProjectIO.Serialize(_project));
        if (state == null) { SetStatus("没有可重做的操作"); return; }
        ApplySnapshot(state);
        SetStatus("已重做");
    }

    private void ApplySnapshot(string json)
    {
        var name = _project.Name;
        _project = ProjectIO.Deserialize(json);
        _project.Name = name;
        _timeline.RestoreProject(_project);
        OnProjectEdited(fromHistory: true);
    }

    // ---------------- 布局 ----------------

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutUi();
    }

    private void LayoutUi()
    {
        var w = ClientSize.Width;
        var h = ClientSize.Height;
        const int topHeight = 48;
        const int statusHeight = 24;
        const int leftWidth = 238;
        const int rightWidth = 296;

        var timelineTotal = Math.Clamp((int)(h * 0.38), 240, 460);
        var middleHeight = h - topHeight - statusHeight - timelineTotal;

        _topBar.SetBounds(0, 0, w, topHeight);
        _mediaBin.SetBounds(0, topHeight, leftWidth, middleHeight);
        _inspector.SetBounds(w - rightWidth, topHeight, rightWidth, middleHeight);
        _preview.SetBounds(leftWidth, topHeight, w - leftWidth - rightWidth, middleHeight);

        _timelineBar.SetBounds(0, topHeight + middleHeight, w, 36);
        _timeline.SetBounds(0, topHeight + middleHeight + 36, w, timelineTotal - 36);
        _statusBar.SetBounds(0, h - statusHeight, w, statusHeight);
        _statusLabel.SetBounds(14, 3, w - 300, 18);
        _ffmpegLabel.SetBounds(w - 290, 3, 276, 18);

        var x = 16;
        foreach (var b in new[] { _btnNew, _btnOpen, _btnSave, _btnImport, _btnUndo, _btnRedo })
        {
            b.Location = new Point(x, (topHeight - b.Height) / 2);
            x += b.Width + 8;
        }

        _titleLabel.SetBounds(x + 10, 9, Math.Max(120, w - x - 10 - 260), 30);

        _btnExport.Location = new Point(w - 16 - _btnExport.Width, 9);
        _btnSettings.Location = new Point(_btnExport.Left - 8 - _btnSettings.Width, 9);

        var tx = 12;
        foreach (var b in new[] { _btnAddVideo, _btnAddAudio, _btnTidy, _btnSplit, _btnDelete, _btnDuplicate })
        {
            b.Location = new Point(tx, 5);
            tx += b.Width + 6;
            if (b == _btnTidy) tx += 8;
        }

        _btnFit.Location = new Point(w - 12 - _btnFit.Width, 5);
        _btnZoomIn.Location = new Point(_btnFit.Left - 4 - _btnZoomIn.Width, 5);
        _btnZoomOut.Location = new Point(_btnZoomIn.Left - 4 - _btnZoomOut.Width, 5);
        _chkSnap.Location = new Point(_btnZoomOut.Left - 56, 10);
        _durationLabel.SetBounds(_btnZoomOut.Left - 218, 5, 152, 26);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.BorderSoft);
        var top = _topBar.Bottom;
        e.Graphics.DrawLine(pen, 0, top - 1, ClientSize.Width, top - 1);
        e.Graphics.DrawLine(pen, 0, _timelineBar.Top, ClientSize.Width, _timelineBar.Top);
    }

    // ---------------- 键盘 ----------------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_timeline.IsEditing) return base.ProcessCmdKey(ref msg, keyData);
        if (_inspector.ContainsFocus && (keyData == Keys.Delete || keyData == Keys.Left || keyData == Keys.Right ||
            keyData == Keys.Home || keyData == Keys.End)) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Space)
        {
            _preview.TogglePlay();
            return true;
        }
        if (keyData == Keys.Delete && !_mediaBin.ContainsFocus) return _timeline.DeleteSelected();
        if (keyData == (Keys.Control | Keys.D)) return _timeline.DuplicateSelected();
        if (keyData == (Keys.Control | Keys.Shift | Keys.S)) { SaveProject(true); return true; }
        if (keyData is Keys.Left or Keys.Right or Keys.Home or Keys.End)
        {
            _preview.Pause();
            _timeline.PlayheadTime = keyData switch
            {
                Keys.Home => 0,
                Keys.End => _project.Duration,
                _ => Math.Clamp(_timeline.PlayheadTime + (keyData == Keys.Left ? -1 : 1) / _project.Fps, 0, _project.Duration)
            };
            return true;
        }
        if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
        if (keyData == (Keys.Control | Keys.Y)) { Redo(); return true; }
        if (keyData == (Keys.Control | Keys.S)) { SaveProject(false); return true; }
        if (keyData == (Keys.Control | Keys.O)) { OpenProject(); return true; }
        if (keyData == (Keys.Control | Keys.N)) { NewProject(); return true; }
        if (keyData == (Keys.Control | Keys.E)) { ExportProject(); return true; }
        if (keyData == (Keys.Control | Keys.I)) { ImportMedia(); return true; }
        if (keyData == Keys.S)
        {
            _timeline.SplitAtPlayhead();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_closingConfirmed && !ConfirmDiscard())
        {
            e.Cancel = true;
            return;
        }
        _closingConfirmed = true;
        CancelPreview();
        base.OnFormClosing(e);
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors()) { }

        private sealed class DarkColors : ProfessionalColorTable
        {
            public override Color MenuItemSelected => Theme.PanelHover;
            public override Color MenuItemSelectedGradientBegin => Theme.PanelHover;
            public override Color MenuItemSelectedGradientEnd => Theme.PanelHover;
            public override Color MenuItemBorder => Theme.Accent;
            public override Color MenuBorder => Theme.Border;
            public override Color ToolStripDropDownBackground => Theme.PanelAlt;
            public override Color ImageMarginGradientBegin => Theme.PanelAlt;
            public override Color ImageMarginGradientMiddle => Theme.PanelAlt;
            public override Color ImageMarginGradientEnd => Theme.PanelAlt;
        }
    }
}
