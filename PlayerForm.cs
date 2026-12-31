using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace FloatVideo;

internal sealed class PlayerForm : Form
{
    private const int WmHotkey = 0x0312;
    private const int WmNcHitTest = 0x0084;
    private const int HtClient = 1;
    private const int HtLeft = 10, HtRight = 11, HtTop = 12, HtTopLeft = 13;
    private const int HtTopRight = 14, HtBottom = 15, HtBottomLeft = 16, HtBottomRight = 17;
    private const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModNoRepeat = 0x4000;
    private static readonly string[] Actions = { "toggle", "back", "forward", "volumeDown", "volumeUp", "toggleVisible", "boss", "browse", "openFile", "prev", "next" };
    private static readonly string[] VideoExtensions = { ".mp4", ".webm", ".mkv", ".mov", ".m4v", ".avi", ".wmv", ".flv", ".ts" };
    private static readonly HttpClient ShortLinkClient = new() { Timeout = TimeSpan.FromSeconds(8) };

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr handle, int id);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly string? _initialUrl;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
    private readonly ComboBox _url = new() { DropDownStyle = ComboBoxStyle.DropDown, MaxDropDownItems = 20 };
    private readonly Label _status = new();
    private readonly Button _pin = new();
    private readonly HashSet<int> _registered = new();
    private IntPtr _hotkeyWindow;
    private readonly HashSet<CoreWebView2Frame> _frames = new();
    private string _statusMessage = "貼上連結，按「播放」開始";
    private string _hotkeyStatus = "快捷鍵啟動中";
    private string _mediaKind = "";
    private bool _pageReady;
    private int _volumeValue;
    private int _loadVersion;
    private readonly ComboBox _parts = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, DropDownWidth = 420, AccessibleName = "Bilibili 分 P" };
    private readonly ColumnStyle _partColumn = new(SizeType.Absolute, 0);
    private Uri? _partUrl;
    private string? _partsKey;
    private VideoPart[] _knownParts = Array.Empty<VideoPart>();
    private double _speed = 1;
    private readonly ComboBox _speedBox;
    private readonly NotifyIcon _tray = new();
    private readonly System.Windows.Forms.Timer _hoverTimer = new() { Interval = 50 };
    private readonly System.Windows.Forms.Timer _positionTimer = new() { Interval = 2000 };
    private readonly Button _browseButton = new();
    private readonly Button _hideModeButton = new();
    private bool _browseMode;
    private Rectangle _smallBounds;
    private bool _smallTopMost = true;
    private bool _concealed;          // 隐身隐藏中：窗口已 Hide，但鼠标移回原区域可唤醒
    private Rectangle _wakeBounds;
    private DateTime? _wakeSince;
    private bool _hoverArmed;         // 鼠标进过窗口后才允许“离开隐藏”，防唤起即隐藏
    private DateTime _shownAt = DateTime.UtcNow;
    private DateTime? _outsideSince;
    private bool _pausedByHide;
    private bool _bossMode;
    private bool _dialogOpen;
    private bool _hiding;
    private string _currentMediaKey = "";
    private string[] _localPlaylist = Array.Empty<string>();
    private int _localIndex = -1;
    private bool _prevMouseDown;
    private bool _prevRightDown;
    private TableLayoutPanel _layout = null!;
    private TableLayoutPanel _header = null!;
    private FlowLayoutPanel _toolbar = null!;
    private bool _controlsVisible = true;
    private bool _lastBilibiliEnded;
    private bool _lastBilibiliPaused = true;
    private double _lastBilibiliDuration;
    private DateTime _lastAutoContinueAt = DateTime.MinValue;
    private bool _lastBilibiliWasPaused;
    private double _lastBilibiliPosition;

    private sealed record VideoPart(int Number, string Title, long Cid)
    {
        public override string ToString() => $"P{Number} · {Title}";
    }

    public PlayerForm(string? initialUrl = null)
    {
        _initialUrl = initialUrl;
        _volumeValue = Math.Clamp(_settings.Volume, 0, 100);
        Text = "牛马视界 Workhorse Vision";
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Color.FromArgb(16, 23, 34);
        ForeColor = Color.WhiteSmoke;
        Font = new Font("Microsoft YaHei UI", 9F);
        MinimumSize = new Size(520, 300);
        Size = new Size(Math.Max(520, _settings.Width), Math.Max(300, _settings.Height));
        StartPosition = FormStartPosition.Manual;
        var screen = Screen.PrimaryScreen!.WorkingArea;
        var saved = new Rectangle(_settings.X, _settings.Y, Width, Height);
        Location = _settings.X >= 0 && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(saved))
            ? new Point(_settings.X, _settings.Y)
            : new Point(screen.Right - Width - 30, screen.Top + 30);
        TopMost = _settings.TopMost;
        KeyPreview = true;
        Padding = new Padding(5);

        var layout = _layout = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(20, 28, 40), ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 19));
        Controls.Add(layout);

        var header = _header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 8, Margin = Padding.Empty, Padding = new Padding(8, 5, 6, 5) };
        header.MouseDown += DragWindow;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 68));
        header.ColumnStyles.Add(_partColumn);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
        layout.Controls.Add(header, 0, 0);

        _url.Dock = DockStyle.Fill;
        _url.FlatStyle = FlatStyle.Flat;
        _url.BackColor = Color.FromArgb(28, 37, 52);
        _url.ForeColor = Color.White;
        RefreshHistoryItems();
        _url.Text = _settings.LastUrl;
        _url.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { LoadLink(); e.SuppressKeyPress = true; } };
        _url.SelectionChangeCommitted += (_, _) =>
        {
            if (_url.SelectedItem is HistoryItem item) { _url.Text = item.Url; LoadLink(); }
        };
        header.Controls.Add(_url, 0, 0);
        var playButton = MakeButton("▶ 播放", (_, _) => LoadLink());
        playButton.BackColor = Color.FromArgb(255, 138, 61);
        playButton.ForeColor = Color.White;
        playButton.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        header.Controls.Add(playButton, 1, 0);
        _pin = MakeButton(TopMost ? "◆" : "◇", (_, _) => { TopMost = !TopMost; _pin.Text = TopMost ? "◆" : "◇"; SetStatus(TopMost ? "已固定在最上層" : "已取消置頂"); });
        header.Controls.Add(_pin, 2, 0);
        header.Controls.Add(MakeButton("⚙", (_, _) => OpenHotkeySettings()), 3, 0);
        var speed = _speedBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, AccessibleName = "播放倍速" };
        double[] rates = { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2 };
        foreach (var rate in rates) speed.Items.Add($"{rate:0.##}×");
        speed.SelectedIndex = 3;
        speed.SelectionChangeCommitted += (_, _) =>
        {
            _speed = rates[speed.SelectedIndex];
            if (_mediaKind == "bilibili") _ = ControlBilibili("speed", quiet: true);
            else if (_pageReady) _ = CallJs($"setSpeed({JsonSerializer.Serialize(_speed)})");
        };
        header.Controls.Add(speed, 4, 0);
        _parts.Visible = false;
        _parts.SelectionChangeCommitted += (_, _) => SwitchPart();
        header.Controls.Add(_parts, 5, 0);
        header.Controls.Add(MakeButton("─", (_, _) => _ = HideToTrayAsync()), 6, 0);
        header.Controls.Add(MakeButton("×", (_, _) => Close()), 7, 0);
        var toolTip = new ToolTip();
        toolTip.SetToolTip(playButton, "载入地址并播放（地址栏下拉是历史记录）");
        toolTip.SetToolTip(_pin, "切换置顶");
        toolTip.SetToolTip(header.GetControlFromPosition(3, 0), "设置全局快捷键");

        var toolbar = _toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(4, 3, 4, 3), WrapContents = false };
        Button ToolButton(string text, EventHandler click, int width = 76)
        {
            var b = new Button { Text = text, Width = width, Height = 26 };
            StyleButton(b); b.Dock = DockStyle.None; b.Click += click; toolbar.Controls.Add(b); return b;
        }
        _browseButton.Text = "🎬 选片大窗"; _browseButton.Width = 96; _browseButton.Height = 26;
        StyleButton(_browseButton); _browseButton.Dock = DockStyle.None;
        _browseButton.Click += (_, _) => ToggleBrowseMode();
        toolbar.Controls.Add(_browseButton);
        ToolButton("📂 打开文件", (_, _) => OpenLocalFileDialog(), 96);
        _hideModeButton.Width = 128; _hideModeButton.Height = 26;
        StyleButton(_hideModeButton); _hideModeButton.Dock = DockStyle.None;
        _hideModeButton.Click += (_, _) => CycleHideMode();
        toolbar.Controls.Add(_hideModeButton);
        UpdateHideModeButton();
        layout.Controls.Add(toolbar, 0, 1);

        var videoPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black, Margin = Padding.Empty };
        _web.AllowExternalDrop = false;
        videoPanel.Controls.Add(_web);
        layout.Controls.Add(videoPanel, 0, 2);

        _status.Text = _statusMessage;
        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Color.FromArgb(143, 160, 181);
        _status.AutoEllipsis = true;
        _status.Padding = new Padding(7, 0, 7, 0);
        layout.Controls.Add(_status, 0, 3);

        AllowDrop = true;
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                LoadLocalFile(files[0]);
        };
        InitTray();
        _hoverTimer.Tick += (_, _) => HoverTick();
        _positionTimer.Tick += async (_, _) => { await SaveCurrentPositionAsync(); await CheckAutoContinueAsync(); };
        Shown += async (_, _) => { InstallGlobalHotkeys(); _hoverTimer.Start(); _positionTimer.Start(); await InitializeBrowser(); };
        FormClosing += (_, _) => { RemoveGlobalHotkeys(); _tray.Visible = false; _tray.Dispose(); SaveSettings(); };
        HandleCreated += (_, _) => { if (Visible) InstallGlobalHotkeys(); };
        HandleDestroyed += (_, _) => RemoveGlobalHotkeys();
    }

    private static Button MakeButton(string text, EventHandler click)
    {
        var button = new Button { Text = text };
        StyleButton(button);
        button.Click += click;
        return button;
    }

    private static void StyleButton(Button button)
    {
        button.Dock = DockStyle.Fill;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(52, 65, 84);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(46, 57, 73);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(255, 138, 61);
        button.BackColor = Color.FromArgb(35, 43, 56);
        button.ForeColor = Color.FromArgb(232, 237, 243);
        button.Font = new Font("Microsoft YaHei UI", 9F);
        button.Margin = new Padding(2);
        button.Cursor = Cursors.Hand;
    }

    private void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0x00A1, (IntPtr)2, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            var index = m.WParam.ToInt32() - 100;
            if (index >= 0 && index < Actions.Length) RunAction(Actions[index]);
            return;
        }
        base.WndProc(ref m);
        if (m.Msg != WmNcHitTest || m.Result.ToInt32() != HtClient || WindowState != FormWindowState.Normal) return;
        var p = PointToClient(Cursor.Position);
        const int edge = 7;
        var left = p.X < edge; var right = p.X >= Width - edge;
        var top = p.Y < edge; var bottom = p.Y >= Height - edge;
        m.Result = (IntPtr)(left && top ? HtTopLeft : right && top ? HtTopRight :
            left && bottom ? HtBottomLeft : right && bottom ? HtBottomRight :
            left ? HtLeft : right ? HtRight : top ? HtTop : bottom ? HtBottom : HtClient);
    }

    private void RegisterAllHotkeys()
    {
        UnregisterAllHotkeys();
        _hotkeyWindow = Handle;
        var failures = new List<string>();
        var configured = 0;
        for (var i = 0; i < Actions.Length; i++)
        {
            if (!_settings.Hotkeys.TryGetValue(Actions[i], out var binding) || !binding.IsValid) continue;
            configured++;
            var modifiers = ModNoRepeat | (binding.Ctrl ? ModControl : 0u) |
                (binding.Alt ? ModAlt : 0u) | (binding.Shift ? ModShift : 0u);
            var id = 100 + i;
            if (RegisterHotKey(_hotkeyWindow, id, modifiers, (uint)binding.Key)) _registered.Add(id);
            else failures.Add(binding.ToString());
        }
        _hotkeyStatus = configured == 0 ? "未設定快捷鍵" : $"全域快捷鍵 {_registered.Count}/{configured} 就緒";
        if (failures.Count > 0) SetStatus("無法註冊快捷鍵，請換一組：" + string.Join("、", failures));
        else RefreshStatus();
    }

    private void InstallGlobalHotkeys() => RegisterAllHotkeys();
    private void RemoveGlobalHotkeys() => UnregisterAllHotkeys();

    private void UnregisterAllHotkeys()
    {
        foreach (var id in _registered) UnregisterHotKey(_hotkeyWindow, id);
        _registered.Clear();
        _hotkeyWindow = IntPtr.Zero;
    }

    private void RunAction(string action)
    {
        // 老板键模式下只响应唤起类快捷键，其余全部忽略（FluxBrowser 式保护）
        if (_bossMode && action is not ("boss" or "toggleVisible")) return;
        switch (action)
        {
            case "toggleVisible": ToggleVisible(); return;
            case "boss": ToggleBoss(); return;
            case "browse": if (Visible) ToggleBrowseMode(); else { ShowFromHide(); ToggleBrowseMode(); } return;
            case "openFile": if (!Visible) ShowFromHide(); OpenLocalFileDialog(); return;
            case "prev": PlayLocalOffset(-1); return;
            case "next": PlayLocalOffset(1); return;
        }
        if (_browseMode) { SetStatus("选片大窗中：点进视频后按「播放此页」"); return; }
        _pausedByHide = false;
        if (_mediaKind == "bilibili")
        {
            if (action == "volumeDown") _volumeValue = Math.Max(0, _volumeValue - 5);
            if (action == "volumeUp") _volumeValue = Math.Min(100, _volumeValue + 5);
            _ = ControlBilibili(action);
            return;
        }
        switch (action)
        {
            case "toggle": _ = CallJs("togglePlay()"); break;
            case "back": _ = CallJs("seekRelative(-10)"); SetStatus("倒轉 10 秒"); break;
            case "forward": _ = CallJs("seekRelative(10)"); SetStatus("快轉 10 秒"); break;
            case "volumeDown": _volumeValue = Math.Max(0, _volumeValue - 5); _ = CallJs($"setVolume({_volumeValue})"); SetStatus($"音量 {_volumeValue}%"); break;
            case "volumeUp": _volumeValue = Math.Min(100, _volumeValue + 5); _ = CallJs($"setVolume({_volumeValue})"); SetStatus($"音量 {_volumeValue}%"); break;
        }
    }

    private async Task<bool> ControlBilibili(string action, bool quiet = false)
    {
        var operation = action switch
        {
            "toggle" => "if (v.paused) v.play().catch(() => {}); else v.pause();",
            "back" => "v.currentTime = Math.max(0, v.currentTime - 10);",
            "forward" => "v.currentTime = Math.min(Number.isFinite(v.duration) ? v.duration : Infinity, v.currentTime + 10);",
            "volumeDown" or "volumeUp" => $"v.muted = false; v.volume = {JsonSerializer.Serialize(_volumeValue / 100.0)};",
            "speed" => $"v.playbackRate = {JsonSerializer.Serialize(_speed)};",
            "syncPlayback" => $"v.muted = false; v.volume = {JsonSerializer.Serialize(_volumeValue / 100.0)}; v.playbackRate = {JsonSerializer.Serialize(_speed)};",
            "pauseOnly" => "if (!v.paused) v.pause();",
            "playOnly" => "if (v.paused) v.play().catch(() => {});",
            "position" => "",
            _ => ""
        };
        var script = "(() => { const videos = [...document.querySelectorAll('video')]; " +
            "const v = videos.find(x => x.clientWidth > 0 && x.clientHeight > 0) || videos[0]; " +
            "if (!v) return {found:false}; const wasPaused = v.paused; " + operation +
            " return {found:true, paused:v.paused, wasPaused, position:v.currentTime || 0, duration:Number.isFinite(v.duration) ? v.duration : 0, ended:!!v.ended}; })()";
        var applyToAllFrames = action is "pauseOnly" or "playOnly";
        var anyFound = false;
        var allPaused = true;
        foreach (var frame in _frames.ToArray())
        {
            if (frame.IsDestroyed() != 0) continue;
            try
            {
                using var result = JsonDocument.Parse(await frame.ExecuteScriptAsync(script));
                if (!result.RootElement.TryGetProperty("found", out var found) || !found.GetBoolean()) continue;
                anyFound = true;
                if (result.RootElement.TryGetProperty("paused", out var pausedNow) && !pausedNow.GetBoolean())
                    allPaused = false;
                _lastBilibiliWasPaused = result.RootElement.TryGetProperty("wasPaused", out var wp) && wp.GetBoolean();
                _lastBilibiliPosition = result.RootElement.TryGetProperty("position", out var pos) ? pos.GetDouble() : 0;
                _lastBilibiliDuration = result.RootElement.TryGetProperty("duration", out var dur) ? dur.GetDouble() : 0;
                _lastBilibiliEnded = result.RootElement.TryGetProperty("ended", out var ended) && ended.GetBoolean();
                if (!quiet)
                    SetStatus(action switch
                    {
                        "toggle" => result.RootElement.GetProperty("paused").GetBoolean() ? "已暫停" : "播放中",
                        "back" => "倒轉 10 秒",
                        "forward" => "快轉 10 秒",
                        _ => $"音量 {_volumeValue}%"
                    });
                if (!applyToAllFrames) { _lastBilibiliPaused = allPaused; return true; }
            }
            catch { /* The frame may be navigating or may not contain the video. */ }
        }
        _lastBilibiliPaused = allPaused;
        if (!anyFound && !quiet) SetStatus("Bilibili 影片尚未就緒，請稍候再按快捷鍵");
        return anyFound;
    }

    private async Task SyncBilibiliPlayback(int loadVersion)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            if (_mediaKind != "bilibili" || loadVersion != _loadVersion) return;
            if (await ControlBilibili("syncPlayback", quiet: true)) return;
            await Task.Delay(500);
        }
    }

    // ---------- 托盘 / 隐藏唤醒 / 老板键 ----------
    private void InitTray()
    {
        try
        {
            using var iconStream = typeof(PlayerForm).Assembly
                .GetManifestResourceStream("FloatVideo.Assets.app.ico");
            if (iconStream != null)
            {
                Icon = new Icon(iconStream);
                iconStream.Position = 0;
                _tray.Icon = new Icon(iconStream);
            }
        }
        catch { _tray.Icon = SystemIcons.Application; }
        _tray.Icon ??= SystemIcons.Application;
        _tray.Text = "牛马视界（双击显示/收起）";
        _tray.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("显示 / 收起", null, (_, _) => ToggleVisible());
        menu.Items.Add("播放 / 暂停", null, (_, _) => RunAction("toggle"));
        menu.Items.Add("选片大窗", null, (_, _) => { if (!Visible) ShowFromHide(); if (!_browseMode) ToggleBrowseMode(); });
        menu.Items.Add("打开本地文件", null, (_, _) => { if (!Visible) ShowFromHide(); OpenLocalFileDialog(); });
        menu.Items.Add(new ToolStripSeparator());
        var modeMenu = new ToolStripMenuItem("悬停隐藏方式");
        modeMenu.DropDownItems.Add("隐身（鼠标移回原处唤醒）", null, (_, _) => SetHideMode("stealth"));
        modeMenu.DropDownItems.Add("托盘（快捷键唤醒）", null, (_, _) => SetHideMode("tray"));
        modeMenu.DropDownItems.Add("关闭悬停隐藏", null, (_, _) => SetHideMode("off"));
        menu.Items.Add(modeMenu);
        menu.Items.Add("清空历史记录", null, (_, _) => { _settings.History.Clear(); RefreshHistoryItems(); _settings.Save(); SetStatus("历史记录已清空"); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Close());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ToggleVisible();
    }

    private void UpdateHideModeButton()
    {
        _hideModeButton.Text = _settings.HideMode switch
        {
            "stealth" => "悬停：隐身唤醒",
            "tray" => "悬停：缩进托盘",
            _ => "悬停：已关闭"
        };
    }

    private void SetHideMode(string mode)
    {
        _settings.HideMode = mode;
        _settings.Save();
        UpdateHideModeButton();
        SetStatus(mode switch
        {
            "stealth" => "悬停隐身：鼠标离开暂停隐形，移回原处自动续播",
            "tray" => "悬停托盘：鼠标离开暂停并缩进托盘，快捷键唤起",
            _ => "悬停隐藏已关闭"
        });
    }

    // ---------- 控制界面显示/隐藏（右键切换，播放时仅显示画面） ----------
    private void SetControlsVisible(bool visible)
    {
        _controlsVisible = visible;
        _header.Visible = visible;
        _toolbar.Visible = visible;
        _status.Visible = visible;
        _layout.RowStyles[0].Height = visible ? 42 : 0;
        _layout.RowStyles[1].Height = visible ? 34 : 0;
        _layout.RowStyles[3].Height = visible ? 19 : 0;
        Padding = visible ? new Padding(5) : Padding.Empty;
    }

    private void ToggleControls() => SetControlsVisible(!_controlsVisible);

    private void CycleHideMode() => SetHideMode(_settings.HideMode switch
    {
        "stealth" => "tray",
        "tray" => "off",
        _ => "stealth"
    });

    private async Task<bool> PauseIfPlayingAsync()
    {
        if (_browseMode || _mediaKind == "") return false;
        await SaveCurrentPositionAsync();
        if (_mediaKind == "bilibili")
        {
            var found = await ControlBilibili("pauseOnly", quiet: true);
            return found && !_lastBilibiliWasPaused;
        }
        return await CallJsBool("pauseIfPlaying()");
    }

    private void ResumePlayback()
    {
        if (_browseMode || _mediaKind == "") return;
        if (_mediaKind == "bilibili") _ = ControlBilibili("playOnly", quiet: true);
        else _ = CallJs("resumePlay()");
    }

    private async Task<double> GetPositionAsync()
    {
        if (_mediaKind == "bilibili")
        {
            return await ControlBilibili("position", quiet: true) ? _lastBilibiliPosition : 0;
        }
        return await CallJsDouble("getPosition()");
    }

    private async Task SaveCurrentPositionAsync()
    {
        if (_currentMediaKey == "" || _browseMode) return;
        try
        {
            var position = await GetPositionAsync();
            var item = _settings.History.FirstOrDefault(h =>
                string.Equals(h.Url, _currentMediaKey, StringComparison.OrdinalIgnoreCase));
            if (item != null && position > 0)
            {
                item.PositionSeconds = position;
                _settings.Save();
            }
        }
        catch { /* 位置保存失败不影响播放 */ }
    }

    // 暂停并确认网页播放器真的停了，再隐藏。旧版发完指令立刻 Hide() 不等执行，
    // 窗口一隐形脚本可能还没跑到 video.pause()，声音就继续放。
    private async Task PauseAndVerifyAsync()
    {
        if (_browseMode || _mediaKind == "") return;
        _pausedByHide = true;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var pauseTask = _mediaKind == "bilibili"
                    ? ControlBilibili("pauseOnly", quiet: true)
                    : CallJsBool("pauseOnly()");
                var finished = await Task.WhenAny(pauseTask, Task.Delay(1200));
                if (finished != pauseTask) continue;
                var paused = _mediaKind == "bilibili" ? _lastBilibiliPaused : await pauseTask;
                if (paused) return;
            }
            catch { /* 重试一次 */ }
        }
    }

    private async Task HideWindowAsync(bool stealth)
    {
        if (_hiding || !Visible) return;
        _hiding = true;
        try
        {
            _wakeBounds = Bounds;
            await PauseAndVerifyAsync();
            _concealed = stealth;
            _wakeSince = null;
            _hoverArmed = false;
            _outsideSince = null;
            Hide();
            ShowInTaskbar = false;
            _ = SaveCurrentPositionAsync();
        }
        finally { _hiding = false; }
    }

    private Task HideToTrayAsync() => HideWindowAsync(stealth: false);

    private void ShowFromHide()
    {
        _concealed = false;
        _bossMode = false;
        ShowInTaskbar = true;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        BringToFront();
        Activate();
        _shownAt = DateTime.UtcNow;
        _hoverArmed = Bounds.Contains(Cursor.Position);
        _outsideSince = null;
        _prevMouseDown = true; // 唤起那一下点击不算“点击外部”
        // 鼠标在窗口内就播放，不在就不播放（绝对悬停语义）
        if (_hoverArmed)
        {
            _pausedByHide = false;
            ResumePlayback();
        }
    }

    private void ToggleVisible()
    {
        if (Visible) _ = HideToTrayAsync();
        else ShowFromHide();
    }

    private void ToggleBoss()
    {
        if (_bossMode || !Visible)
        {
            ShowFromHide();
            SetStatus("老板键解除，继续播放");
        }
        else
        {
            _bossMode = true;
            _ = HideWindowAsync(stealth: false);
        }
    }

    // ---------- 鼠标悬停检测（轮询，不依赖 MouseLeave；决策在 HoverLogic，可自动测试） ----------
    private void HoverTick()
    {
        var cursor = Cursor.Position;
        if (_concealed)
        {
            // 隐身唤醒：鼠标回到原窗口区域并停留片刻才显形，防路过误触
            if (_wakeBounds.Contains(cursor))
            {
                _wakeSince ??= DateTime.UtcNow;
                if ((DateTime.UtcNow - _wakeSince.Value).TotalMilliseconds >= 150)
                    ShowFromHide();
            }
            else _wakeSince = null;
            return;
        }
        var inside = Bounds.Contains(cursor);
        if (inside || !_hoverArmed) _outsideSince = null;
        else _outsideSince ??= DateTime.UtcNow;

        var rightDown = (GetAsyncKeyState(0x02) & 0x8000) != 0;
        var rightClicked = rightDown && !_prevRightDown;
        _prevRightDown = rightDown;
        var mouseDown = (GetAsyncKeyState(0x01) & 0x8000) != 0 || rightDown;
        var clicked = mouseDown && !_prevMouseDown;
        _prevMouseDown = mouseDown;

        var action = HoverLogic.Decide(new HoverInput(
            Visible: Visible,
            BrowseMode: _browseMode,
            DialogOpen: _dialogOpen,
            HideModeOff: _settings.HideMode == "off",
            WindowNormal: WindowState == FormWindowState.Normal,
            CursorInside: inside,
            UrlFocused: _url.Focused,
            DropdownOpen: _url.DroppedDown || _parts.DroppedDown || _speedBox.DroppedDown,
            MouseButtonsDown: MouseButtons != MouseButtons.None,
            HoverArmed: _hoverArmed,
            RightClicked: rightClicked,
            Clicked: clicked,
            ElapsedMs: (DateTime.UtcNow - _shownAt).TotalMilliseconds,
            OutsideMs: _outsideSince == null ? 0 : (DateTime.UtcNow - _outsideSince.Value).TotalMilliseconds));

        switch (action)
        {
            case HoverAction.ToggleControls:
                ToggleControls();
                _prevMouseDown = true;
                break;
            case HoverAction.Hide:
                _ = HideWindowAsync(stealth: _settings.HideMode == "stealth");
                break;
            case HoverAction.Inside:
                _hoverArmed = true;
                if (_pausedByHide)
                {
                    _pausedByHide = false;
                    ResumePlayback();
                }
                break;
        }
    }

    // ---------- 历史记录 / 续播 ----------
    private void RefreshHistoryItems()
    {
        var text = _url.Text;
        _url.Items.Clear();
        foreach (var item in _settings.History) _url.Items.Add(item);
        _url.Text = text;
    }

    private double RememberHistory(string url, string title)
    {
        var existing = _settings.History.FirstOrDefault(h =>
            string.Equals(h.Url, url, StringComparison.OrdinalIgnoreCase));
        var position = existing?.PositionSeconds ?? 0;
        if (existing != null) _settings.History.Remove(existing);
        _settings.History.Insert(0, new HistoryItem
        {
            Url = url,
            Title = title,
            PositionSeconds = position,
            LastPlayed = DateTime.Now
        });
        if (_settings.History.Count > 20)
            _settings.History.RemoveRange(20, _settings.History.Count - 20);
        _currentMediaKey = url;
        RefreshHistoryItems();
        _settings.Save();
        return position;
    }

    // ---------- 本地文件 ----------
    private void OpenLocalFileDialog()
    {
        _dialogOpen = true;
        try
        {
            using var dialog = new OpenFileDialog
            {
                Title = "选择本地视频",
                Filter = "视频文件|*.mp4;*.webm;*.mkv;*.mov;*.m4v;*.avi;*.wmv;*.flv;*.ts|所有文件|*.*",
                InitialDirectory = Directory.Exists(_settings.LastFolder) ? _settings.LastFolder : ""
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                LoadLocalFile(dialog.FileName);
        }
        finally { _dialogOpen = false; _shownAt = DateTime.UtcNow; }
    }

    private void LoadLocalFile(string path)
    {
        path = path.Trim().Trim('"');
        if (!File.Exists(path)) { SetStatus("本地文件不存在：" + path); return; }
        if (!_pageReady) { SetStatus("播放元件仍在启动，请稍候再打开文件"); return; }
        if (_browseMode) ExitBrowseMode(restoreBounds: true);
        var folder = Path.GetDirectoryName(path) ?? "";
        _settings.LastFolder = folder;
        try
        {
            _localPlaylist = Directory.GetFiles(folder)
                .Where(f => VideoExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .OrderBy(f => NaturalKey(Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch { _localPlaylist = new[] { path }; }
        _localIndex = Array.FindIndex(_localPlaylist,
            f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        if (_localIndex < 0) { _localPlaylist = new[] { path }; _localIndex = 0; }

        _loadVersion++;
        _partUrl = null;
        _parts.Visible = false;
        _partColumn.Width = 0;
        _mediaKind = "direct";
        _frames.Clear();
        _url.Text = path;
        _settings.LastUrl = path;
        var startAt = RememberHistory(path, Path.GetFileName(path));
        // 用虚拟主机映射把本地文件夹暴露给 WebView2，绕开 file:// 子资源限制
        _web.CoreWebView2.SetVirtualHostNameToFolderMapping(
            "localmedia.floatvideo", folder, CoreWebView2HostResourceAccessKind.Allow);
        var mediaUrl = "https://localmedia.floatvideo/" + Uri.EscapeDataString(Path.GetFileName(path));
        var ext = Path.GetExtension(path).ToLowerInvariant();
        SetStatus(ext is ".mkv" or ".avi" or ".wmv" or ".flv"
            ? $"正在载入 {Path.GetFileName(path)}（{ext} 可能不受浏览器内核支持，黑屏请转 MP4/WebM）"
            : $"正在载入 {Path.GetFileName(path)}（同文件夹 {_localPlaylist.Length} 个视频）");
        SetControlsVisible(false);
        _ = CallJs($"loadMedia({JsonSerializer.Serialize(new { kind = "direct", url = mediaUrl, id = "", bvid = "", aid = "", episodeId = "", page = 1, cid = 0L, volume = _volumeValue, speed = _speed, startAt })})");
    }

    private static string NaturalKey(string name) =>
        Regex.Replace(name, @"\d+", m => m.Value.PadLeft(10, '0'));

    private void PlayLocalOffset(int offset)
    {
        if (_localPlaylist.Length == 0) { SetStatus("还没有打开本地文件，先点「打开文件」"); return; }
        var next = _localIndex + offset;
        if (next < 0) { SetStatus("已经是同文件夹第一个视频"); return; }
        if (next >= _localPlaylist.Length) { SetStatus("已经是同文件夹最后一个视频"); return; }
        if (!Visible) ShowFromHide();
        LoadLocalFile(_localPlaylist[next]);
    }

    // ---------- 选片大窗（game-pip 式 browse ↔ 小窗） ----------
    private void ToggleBrowseMode()
    {
        if (_browseMode) CaptureBrowsePage();
        else EnterBrowseMode();
    }

    private void EnterBrowseMode()
    {
        if (!_pageReady) { SetStatus("播放元件仍在启动，请稍候"); return; }
        _ = PauseIfPlayingAsync();
        _smallBounds = Bounds;
        _smallTopMost = TopMost;
        _browseMode = true;
        SetControlsVisible(true);
        _browseButton.Text = "播放此页";
        TopMost = false;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var width = Math.Min(1180, area.Width - 40);
        var height = Math.Min(780, area.Height - 40);
        Bounds = new Rectangle(area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2, width, height);
        var target = _settings.LastBrowseUrl;
        if (!Uri.TryCreate(target, UriKind.Absolute, out _)) target = "https://www.bilibili.com/";
        _url.Text = target;
        _web.CoreWebView2.Navigate(target);
        SetStatus("选片大窗：登录、搜索、点进视频后按「播放此页」缩回悬浮小窗");
        Activate();
    }

    private void ExitBrowseMode(bool restoreBounds)
    {
        _browseMode = false;
        _browseButton.Text = "🎬 选片大窗";
        if (restoreBounds && _smallBounds.Width > 0)
        {
            Bounds = _smallBounds;
            TopMost = _smallTopMost;
            _pin.Text = TopMost ? "◆" : "◇";
        }
        _shownAt = DateTime.UtcNow;
        _hoverArmed = Bounds.Contains(Cursor.Position);
    }

    private void CaptureBrowsePage()
    {
        var current = _web.CoreWebView2?.Source ?? "";
        if (!IsPlayablePage(current))
        {
            SetStatus("当前页还不是视频页：先点进一个 B站/YouTube 视频，或在地址栏输入视频链接");
            return;
        }
        _settings.LastBrowseUrl = current;
        ExitBrowseMode(restoreBounds: true);
        _url.Text = current;
        LoadLink();
    }

    private static bool IsPlayablePage(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        if (host == "bilibili.com" || host.EndsWith(".bilibili.com", StringComparison.Ordinal))
            return Regex.IsMatch(uri.AbsolutePath, @"^/(video/(BV[A-Za-z0-9]{10}|av\d+)|bangumi/play/ep\d+)", RegexOptions.IgnoreCase);
        if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com")
            return uri.AbsolutePath == "/watch" || Regex.IsMatch(uri.AbsolutePath, @"^/(shorts|embed|live)/");
        if (host == "youtu.be") return uri.AbsolutePath.Trim('/').Length > 0;
        return VideoExtensions.Contains(Path.GetExtension(uri.AbsolutePath), StringComparer.OrdinalIgnoreCase);
    }

    private void OpenHotkeySettings()
    {
        using var dialog = new HotkeyForm(_settings.Hotkeys);
        _dialogOpen = true;
        var wasTopMost = TopMost;
        RemoveGlobalHotkeys();
        try
        {
            TopMost = false;
            dialog.TopMost = wasTopMost;
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _settings.Hotkeys = dialog.Bindings;
                _settings.Save();
            }
        }
        finally
        {
            _dialogOpen = false;
            _shownAt = DateTime.UtcNow;
            TopMost = wasTopMost;
            InstallGlobalHotkeys();
            Activate();
        }
    }

    private async Task InitializeBrowser()
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FloatVideo", "WebView2");
            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
            var environment = await CoreWebView2Environment.CreateAsync(null, folder, options);
            await _web.EnsureCoreWebView2Async(environment);
            _web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _web.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (_browseMode && Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? _))
                    _web.CoreWebView2.Navigate(e.Uri);
            };
            _web.CoreWebView2.NavigationStarting += (_, e) =>
            {
                if (_browseMode) return;
                if (!e.Uri.StartsWith("https://floatvideo.local/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            _web.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                if (!_browseMode) return;
                var source = _web.CoreWebView2.Source;
                if (!string.IsNullOrEmpty(source) && source != "about:blank")
                {
                    _url.Text = source;
                    _settings.LastBrowseUrl = source;
                    SetStatus(IsPlayablePage(source)
                        ? "已进入视频页，按「播放此页」缩回悬浮小窗播放"
                        : "选片大窗：点进视频后按「播放此页」");
                }
            };
            _web.CoreWebView2.WebMessageReceived += (_, e) => HandleWebMessage(e.WebMessageAsJson);
            _web.CoreWebView2.FrameCreated += (_, e) => TrackFrame(e.Frame);
            const string playerUrl = "https://floatvideo.local/player.html";
            _web.CoreWebView2.AddWebResourceRequestedFilter(playerUrl, CoreWebView2WebResourceContext.Document);
            _web.CoreWebView2.WebResourceRequested += (_, e) =>
            {
                var html = typeof(PlayerForm).Assembly.GetManifestResourceStream("FloatVideo.Assets.player.html")
                    ?? throw new InvalidOperationException("找不到內建播放器頁面");
                e.Response = environment.CreateWebResourceResponse(html, 200, "OK", "Content-Type: text/html; charset=utf-8");
            };
            _web.CoreWebView2.Navigate(playerUrl);
        }
        catch (Exception ex) { SetStatus("播放元件啟動失敗：" + ex.Message); }
    }

    private void TrackFrame(CoreWebView2Frame frame)
    {
        _frames.Add(frame);
        frame.FrameCreated += (_, e) => TrackFrame(e.Frame);
        frame.Destroyed += (_, _) => _frames.Remove(frame);
    }

    private void LoadLink() => _ = LoadLinkAsync();

    private async Task LoadLinkAsync()
    {
        var rawInput = _url.Text.Trim().Trim('"');
        if (_browseMode)
        {
            var target = rawInput;
            if (!target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                target = "https://" + target;
            if (Uri.TryCreate(target, UriKind.Absolute, out _))
            {
                _settings.LastBrowseUrl = target;
                _web.CoreWebView2?.Navigate(target);
            }
            else SetStatus("地址无效");
            return;
        }
        if (File.Exists(rawInput)) { LoadLocalFile(rawInput); return; }
        var loadVersion = ++_loadVersion;
        _partUrl = null;
        _parts.Visible = false;
        _partColumn.Width = 0;
        var input = _url.Text.Trim();
        if (!Uri.TryCreate(input, UriKind.Absolute, out _) || input.EndsWith(']') || input.EndsWith('】'))
        {
            var sharedLink = Regex.Match(input, @"https?://[^\s<>\[\]（）()【】「」『』]+", RegexOptions.IgnoreCase);
            if (sharedLink.Success) input = sharedLink.Value.TrimEnd('.', ',', '，', '。', ';', '；', '!', '！', '?', '？');
        }
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            SetStatus("請輸入 http 或 https 影片網址");
            return;
        }
        if (_url.Text != input) _url.Text = input;
        string kind = "direct", id = "", bvid = "", aid = "", episodeId = "";
        var page = 1;
        long cid = 0;
        var host = uri.Host.ToLowerInvariant();
        var wasShortLink = host == "b23.tv";
        if (host == "b23.tv")
        {
            SetStatus("正在解析 Bilibili 短網址…");
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.UserAgent.ParseAdd("Mozilla/5.0");
                using var response = await ShortLinkClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                uri = response.RequestMessage?.RequestUri ?? uri;
                host = uri.Host.ToLowerInvariant();
                if (loadVersion != _loadVersion) return;
            }
            catch (Exception ex) { SetStatus("Bilibili 短網址解析失敗：" + ex.Message); return; }
        }
        if (wasShortLink && host != "bilibili.com" && !host.EndsWith(".bilibili.com", StringComparison.Ordinal))
        {
            SetStatus("短網址沒有導向 Bilibili 影片頁");
            return;
        }
        if (host == "bilibili.com" || host.EndsWith(".bilibili.com", StringComparison.Ordinal))
        {
            kind = "bilibili";
            var video = Regex.Match(uri.AbsolutePath, @"^/video/(BV[A-Za-z0-9]{10}|av\d+)", RegexOptions.IgnoreCase);
            var episode = Regex.Match(uri.AbsolutePath, @"^/bangumi/play/ep(\d+)", RegexOptions.IgnoreCase);
            if (video.Success)
            {
                var value = video.Groups[1].Value;
                if (value.StartsWith("BV", StringComparison.OrdinalIgnoreCase)) bvid = value;
                else aid = value[2..];
            }
            else if (episode.Success) episodeId = episode.Groups[1].Value;
            else if (host == "player.bilibili.com" && uri.AbsolutePath == "/player.html")
            {
                bvid = GetQueryValue(uri, "bvid");
                aid = GetQueryValue(uri, "aid");
                episodeId = GetQueryValue(uri, "episodeId");
            }
            if (bvid == "" && aid == "" && episodeId == "")
            {
                SetStatus("請使用 Bilibili 影片頁、番劇單集或官方播放器網址");
                return;
            }
            if (bvid != "" && !Regex.IsMatch(bvid, @"^BV[A-Za-z0-9]{10}$", RegexOptions.IgnoreCase) ||
                aid != "" && !Regex.IsMatch(aid, @"^\d+$") ||
                episodeId != "" && !Regex.IsMatch(episodeId, @"^\d+$"))
            {
                SetStatus("無法辨識這個 Bilibili 影片網址");
                return;
            }
            if (int.TryParse(GetQueryValue(uri, "p"), out var requestedPage) && requestedPage > 0 && requestedPage <= 10000)
                page = requestedPage;
            if (episodeId == "" && (bvid != "" || aid != ""))
            {
                var parts = await GetVideoPartsAsync(bvid, aid, loadVersion);
                if (loadVersion != _loadVersion || IsDisposed) return;
                if (parts.Length > 0)
                {
                    var selected = parts.FirstOrDefault(part => part.Number == page) ?? parts[0];
                    page = selected.Number;
                    cid = selected.Cid;
                    if (parts.Length > 1)
                    {
                        _partUrl = uri;
                        _parts.Items.Clear();
                        _parts.Items.AddRange(parts);
                        _parts.SelectedItem = selected;
                        _partColumn.Width = 105;
                        _parts.Visible = true;
                    }
                }
            }
        }
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtu.be")
        {
            kind = "youtube";
            if (host == "youtu.be") id = uri.AbsolutePath.Trim('/').Split('/')[0];
            else if (uri.AbsolutePath == "/watch")
                id = uri.Query.TrimStart('?').Split('&').Select(x => x.Split('=', 2)).FirstOrDefault(x => x.Length == 2 && x[0] == "v")?.ElementAt(1) ?? "";
            else
            {
                var segments = uri.AbsolutePath.Trim('/').Split('/');
                if (segments.Length >= 2 && (segments[0] == "shorts" || segments[0] == "embed" || segments[0] == "live")) id = segments[1];
            }
            id = Uri.UnescapeDataString(id);
            if (!Regex.IsMatch(id, "^[A-Za-z0-9_-]{11}$")) { SetStatus("無法辨識這個 YouTube 影片網址"); return; }
        }
        _settings.LastUrl = input;
        _localPlaylist = Array.Empty<string>();
        _localIndex = -1;
        var startAt = RememberHistory(input, kind switch
        {
            "bilibili" => "Bilibili " + (bvid != "" ? bvid : aid != "" ? "av" + aid : "ep" + episodeId) + (page > 1 ? $" P{page}" : ""),
            "youtube" => "YouTube " + id,
            _ => input
        });
        _settings.Save();
        _mediaKind = kind;
        _frames.Clear();
        SetStatus("正在載入影片…");
        SetControlsVisible(false);
        _ = CallJs($"loadMedia({JsonSerializer.Serialize(new { kind, url = input, id, bvid, aid, episodeId, page, cid, volume = _volumeValue, speed = _speed, startAt })})");
    }

    private async Task<VideoPart[]> GetVideoPartsAsync(string bvid, string aid, int loadVersion)
    {
        var key = bvid != "" ? $"bvid={bvid}" : $"aid={aid}";
        if (_partsKey == key) return _knownParts;
        SetStatus("正在讀取 Bilibili 分 P…");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.bilibili.com/x/player/pagelist?{key}");
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36");
            using var response = await ShortLinkClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            if (root.GetProperty("code").GetInt32() != 0) return Array.Empty<VideoPart>();
            var parts = root.GetProperty("data").EnumerateArray()
                .Select(part => new VideoPart(part.GetProperty("page").GetInt32(),
                    part.GetProperty("part").GetString() ?? "", part.GetProperty("cid").GetInt64()))
                .OrderBy(part => part.Number).ToArray();
            if (loadVersion == _loadVersion && parts.Length > 0)
            {
                _partsKey = key;
                _knownParts = parts;
            }
            return parts;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return Array.Empty<VideoPart>();
        }
    }

    // 自动续播：B站多P播完自动下一P（本地文件播完自动下一个已有 ended 事件处理）
    private async Task CheckAutoContinueAsync()
    {
        if (_mediaKind != "bilibili" || _browseMode || !Visible || _concealed) return;
        if (_parts.Items.Count < 2 || _parts.SelectedIndex < 0
            || _parts.SelectedIndex >= _parts.Items.Count - 1) return;
        if ((DateTime.UtcNow - _lastAutoContinueAt).TotalSeconds < 10) return;
        if (!await ControlBilibili("position", quiet: true)) return;
        var finished = _lastBilibiliEnded
            || (_lastBilibiliDuration > 0 && _lastBilibiliPosition >= _lastBilibiliDuration - 1);
        if (!finished) return;
        _lastAutoContinueAt = DateTime.UtcNow;
        _parts.SelectedIndex++;
        SetStatus($"自动续播下一P：{_parts.SelectedItem}");
        SwitchPart();
    }

    private void SwitchPart()
    {
        if (_partUrl is null || _parts.SelectedItem is not VideoPart part) return;
        var query = _partUrl.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(value => !Uri.UnescapeDataString(value.Split('=', 2)[0]).Equals("p", StringComparison.OrdinalIgnoreCase));
        var next = new UriBuilder(_partUrl) { Query = string.Join("&", query.Append($"p={part.Number}")) };
        _url.Text = next.Uri.AbsoluteUri;
        LoadLink();
    }

    private static string GetQueryValue(Uri uri, string name) => uri.Query.TrimStart('?').Split('&')
        .Select(part => part.Split('=', 2))
        .Where(part => part.Length == 2 && part[0].Equals(name, StringComparison.OrdinalIgnoreCase))
        .Select(part => Uri.UnescapeDataString(part[1]))
        .FirstOrDefault() ?? "";

    private async Task CallJs(string script)
    {
        if (!_pageReady) { SetStatus("播放元件仍在啟動，請稍候"); return; }
        try { await _web.ExecuteScriptAsync(script); }
        catch (Exception ex) { SetStatus("控制播放失敗：" + ex.Message); }
    }

    private async Task<bool> CallJsBool(string script)
    {
        if (!_pageReady) return false;
        try
        {
            var result = await _web.ExecuteScriptAsync(script);
            return result == "true";
        }
        catch { return false; }
    }

    private async Task<double> CallJsDouble(string script)
    {
        if (!_pageReady) return 0;
        try
        {
            var result = await _web.ExecuteScriptAsync(script);
            return double.TryParse(result, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : 0;
        }
        catch { return 0; }
    }

    private void HandleWebMessage(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var data = document.RootElement;
            var type = data.GetProperty("type").GetString();
            if (type == "ready")
            {
                _pageReady = true;
                SetStatus("已就緒，貼上連結後按播放");
                if (!string.IsNullOrWhiteSpace(_initialUrl)) { _url.Text = _initialUrl; LoadLink(); }
                return;
            }
            if (type == "ended")
            {
                var item = _settings.History.FirstOrDefault(h =>
                    string.Equals(h.Url, _currentMediaKey, StringComparison.OrdinalIgnoreCase));
                if (item != null) { item.PositionSeconds = 0; _settings.Save(); }
                if (_localPlaylist.Length > 0 && _localIndex + 1 < _localPlaylist.Length)
                    PlayLocalOffset(1);
                return;
            }
            if (type == "toggleControls") { if (!_browseMode) ToggleControls(); return; }
            if (type == "error") { SetStatus(data.GetProperty("message").GetString() ?? "播放失败"); return; }
            if (type == "status")
            {
                var message = data.GetProperty("message").GetString() ?? "";
                SetStatus(message);
                if (_mediaKind == "bilibili" && message.StartsWith("Bilibili 播放器已開啟", StringComparison.Ordinal))
                    _ = SyncBilibiliPlayback(_loadVersion);
            }
        }
        catch { /* Ignore incomplete messages from a page being replaced. */ }
    }

    private void SetStatus(string message) { _statusMessage = message; RefreshStatus(); }
    private void RefreshStatus() => _status.Text = $"{_statusMessage}  ·  {_hotkeyStatus}";

    private void SaveSettings()
    {
        if (_browseMode && _smallBounds.Width > 0)
        {
            _settings.X = _smallBounds.X; _settings.Y = _smallBounds.Y;
            _settings.Width = _smallBounds.Width; _settings.Height = _smallBounds.Height;
            _settings.TopMost = _smallTopMost;
        }
        else if (WindowState == FormWindowState.Normal && Visible)
        {
            _settings.X = Left; _settings.Y = Top;
            _settings.Width = Width; _settings.Height = Height;
            _settings.TopMost = TopMost;
        }
        else if (_concealed || !Visible)
        {
            _settings.X = _wakeBounds.X; _settings.Y = _wakeBounds.Y;
            if (_wakeBounds.Width > 0) { _settings.Width = _wakeBounds.Width; _settings.Height = _wakeBounds.Height; }
        }
        if (!_browseMode) _settings.LastUrl = _url.Text.Trim();
        _settings.Volume = _volumeValue;
        _settings.Save();
    }
}
