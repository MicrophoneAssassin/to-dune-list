using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Velopack;
using Velopack.Sources;
using WinForms = System.Windows.Forms;

namespace ToDuneList;

public partial class MainWindow : Window
{
    private const string RepoUrl = "https://github.com/MicrophoneAssassin/to-dune-list";
    private const int HotkeyId = 1;

    private enum Mode { Edit, Pinned }

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly ObservableCollection<ItemVM> _open = new();
    private readonly ObservableCollection<ItemVM> _done = new();
    private readonly Dictionary<string, ItemVM> _items = new();
    private readonly DispatcherTimer _notesTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly SemaphoreSlim _notesLock = new(1, 1);

    private IListBackend? _sync;
    private JsonObject _tree = new();
    private IntPtr _hwnd;
    private IntPtr _prevForeground;
    private Mode _mode = Mode.Edit;
    /// <summary>The notes as the server last had them: what both people's edits are measured against.</summary>
    private string _notesBase = "";
    private bool _quitting, _notesDirty, _applyingRemote, _capturingHotkey, _hotkeyOk;
    private string _tab = "list";
    private List<(string Id, JsonNode Data)> _lastDeleted = new();
    private WinForms.NotifyIcon? _tray;
    private WinForms.ToolStripMenuItem? _updateItem;
    private UpdateManager? _updates;
    private UpdateInfo? _pendingUpdate;
    private string _statusBase = "";

    public MainWindow(EventWaitHandle showSignal)
    {
        InitializeComponent();
        OpenList.ItemsSource = _open;
        DoneList.ItemsSource = _done;

        Width = _settings.Width; Height = _settings.Height;
        var work = SystemParameters.WorkArea;
        Left = _settings.Left ?? work.Right - Width - 24;
        Top = _settings.Top ?? work.Top + 24;
        if (Left > SystemParameters.VirtualScreenWidth - 80 || Top > SystemParameters.VirtualScreenHeight - 80 || Left < SystemParameters.VirtualScreenLeft - Width + 80)
        { Left = work.Right - Width - 24; Top = work.Top + 24; }

        _notesTimer.Tick += (_, _) => { _notesTimer.Stop(); _ = SaveNotesAsync(); };
        _undoTimer.Tick += (_, _) => { _undoTimer.Stop(); UndoBtn.Visibility = Visibility.Collapsed; SetStatus(null); };

        ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => Dispatcher.BeginInvoke(() => EnterEdit()), null, -1, false);

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Deactivated += (_, _) => { if (_mode == Mode.Edit && _sync != null && !_capturingHotkey && SetupPanel.Visibility != Visibility.Visible) EnterPinned(restoreFocus: false); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !_capturingHotkey && _sync != null) { EnterPinned(restoreFocus: true); e.Handled = true; } };
        Closing += (_, e) => { if (!_quitting) { e.Cancel = true; HideOverlay(); } };
    }

    // ------------------------------------------------------------ startup

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        Native.SetExStyle(_hwnd, Native.GetExStyle(_hwnd) | Native.WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(_hwnd).AddHook(WndProc);
        RegisterHotkey();
        SetupTray();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        OpacitySlider.Value = _settings.PinnedOpacity;
        ApplyScale(Math.Clamp(_settings.UiScale, 0.75, 2), resizeWindow: false); // saved size already includes it
        ScaleSlider.Value = _settings.UiScale;
        ShowTab(_settings.Tab);
        if (!string.IsNullOrWhiteSpace(_settings.ListUrl) && ListBackends.LooksValid(_settings.ListUrl))
        {
            Connect(_settings.ListUrl!);
            EnterPinned(restoreFocus: false);
        }
        else
        {
            ShowSetup();
            EnterEdit();
        }
        ShowPinnedViewChoice();
        GameOnlyBox.IsChecked = _settings.OnlyWhileGameRuns;
        _gameTimer.Tick += async (_, _) => await CheckGameAsync();
        _gameTimer.Start();
        _ = CheckGameAsync(startup: true);
        _ = CheckForUpdatesAsync();
    }

    // ------------------------------------------------------------ show only while the game runs

    private readonly DispatcherTimer _gameTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool? _gameRunning;
    private bool _checkingGame;

    /// <summary>
    /// True if Dune: Awakening is running (DuneSandbox.exe, DuneSandbox-Win64-Shipping.exe, DuneSandbox_BE.exe).
    /// Only reads names from Windows' process list; never opens or touches the game's process.
    /// </summary>
    private static bool IsGameRunning()
    {
        var all = System.Diagnostics.Process.GetProcesses();
        try { return all.Any(p => p.ProcessName.StartsWith("DuneSandbox", StringComparison.OrdinalIgnoreCase)); }
        finally { foreach (var p in all) p.Dispose(); }
    }

    /// <summary>Shows the overlay (pinned) when the game starts and hides it when the game closes.</summary>
    private async Task CheckGameAsync(bool startup = false)
    {
        if (!_settings.OnlyWhileGameRuns || _checkingGame) { if (!_settings.OnlyWhileGameRuns) _gameRunning = null; return; }
        _checkingGame = true;
        try
        {
            bool running = await Task.Run(IsGameRunning);
            if (!_settings.OnlyWhileGameRuns) return;
            bool changed = _gameRunning != running;
            _gameRunning = running;
            if (startup) { if (!running && IsVisible && _mode == Mode.Pinned) Hide(); return; }
            if (!changed) return;
            if (running && !IsVisible && _sync != null) { Show(); EnterPinned(restoreFocus: false); }
            else if (!running && IsVisible) HideOverlay();
        }
        catch { /* couldn't list processes this time; try again on the next tick */ }
        finally { _checkingGame = false; }
    }

    private async void GameOnlyRow_Click(object sender, MouseButtonEventArgs e)
    {
        _settings.OnlyWhileGameRuns = !_settings.OnlyWhileGameRuns;
        _settings.Save();
        GameOnlyBox.IsChecked = _settings.OnlyWhileGameRuns;
        // Don't hide the window out from under Settings: just note whether the game is running now,
        // so the overlay hides when it closes and comes back when it starts.
        _gameRunning = _settings.OnlyWhileGameRuns ? await Task.Run(IsGameRunning) : null;
        if (_settings.OnlyWhileGameRuns)
            SetStatus(_gameRunning == true ? "Will hide when the game closes." : "Will show when the game starts.");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            if (!IsVisible || _mode == Mode.Pinned) EnterEdit();
            else EnterPinned(restoreFocus: true);
        }
        else if (msg == Native.WM_HOTKEY && wParam.ToInt32() == QuickAddId)
        {
            handled = true;
            OpenQuickAdd();
        }
        return IntPtr.Zero;
    }

    // ------------------------------------------------------------ overlay modes

    private void EnterEdit()
    {
        if (!IsVisible) Show();
        var fg = Native.GetForegroundWindow();
        if (fg != _hwnd && fg != IntPtr.Zero) _prevForeground = fg;
        _mode = Mode.Edit;
        Native.SetExStyle(_hwnd, (Native.GetExStyle(_hwnd) | Native.WS_EX_TOOLWINDOW) & ~(Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE));
        Slate.Background = (Brush)FindResource("Panel");
        Slate.BorderBrush = (Brush)FindResource("Line");
        ClearDoneBtn.Visibility = Visibility.Visible;
        Header.Visibility = Visibility.Visible;
        Header.BorderBrush = (Brush)FindResource("Line");
        ResizeMode = ResizeMode.CanResizeWithGrip;
        Slate.VerticalAlignment = VerticalAlignment.Stretch;
        UpdateAddBar();
        RefreshPinnedView();
        Native.ForceForeground(_hwnd);
        Activate();
        FocusInput();
        SetStatus(null);
    }

    /// <summary>Puts the caret in the right box once it has been laid out (focusing a just-shown box fails).</summary>
    private void FocusInput() => Dispatcher.BeginInvoke(() =>
    {
        if (_mode != Mode.Edit) return;
        if (SetupPanel.Visibility == Visibility.Visible) JoinBox.Focus();
        else if (_tab == "notes") NotesBox.Focus();
        else AddBox.Focus();
    }, DispatcherPriority.Input);

    private void EnterPinned(bool restoreFocus)
    {
        if (_sync == null) return; // nothing to pin until a list is connected
        foreach (var vm in _items.Values) vm.Editing = false;
        // Close subtask boxes after focus has left them, so a half-typed subtask is saved first (SubBox_LostFocus).
        Dispatcher.BeginInvoke(() => { foreach (var vm in _items.Values) vm.AddingSub = false; }, DispatcherPriority.Background);
        if (_notesDirty) { _notesTimer.Stop(); _ = SaveNotesAsync(); }
        _mode = Mode.Pinned;
        SettingsPanel.Visibility = Visibility.Collapsed;
        Header.Visibility = Visibility.Collapsed; // pinned: just the list
        UpdateAddBar();
        Header.BorderBrush = Brushes.Transparent;
        Slate.BorderBrush = Brushes.Transparent;
        ClearDoneBtn.Visibility = Visibility.Collapsed;
        ApplyPinnedBackground();
        ResizeMode = ResizeMode.NoResize;
        // Pinned, the panel shrinks to fit what it shows; the rest of the window is invisible and click-through.
        Slate.VerticalAlignment = VerticalAlignment.Top;
        RefreshPinnedView();
        Native.SetExStyle(_hwnd, Native.GetExStyle(_hwnd) | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
        if (restoreFocus && _prevForeground != IntPtr.Zero && Native.IsWindow(_prevForeground))
            Native.SetForegroundWindow(_prevForeground);
        SaveWindowPlacement();
        SetStatus(null);
    }

    /// <summary>When pinned only the panel's background fades, so the text stays sharp over the game.</summary>
    private void ApplyPinnedBackground()
    {
        var c = ((SolidColorBrush)FindResource("Panel")).Color;
        Slate.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * _settings.PinnedOpacity), c.R, c.G, c.B));
    }

    private void HideOverlay()
    {
        if (_mode == Mode.Edit) EnterPinned(restoreFocus: true);
        SaveWindowPlacement();
        Hide();
    }

    private void UpdateAddBar()
    {
        bool editingList = _mode == Mode.Edit && _sync != null && SetupPanel.Visibility != Visibility.Visible;
        AddBar.Visibility = editingList && _tab == "list" ? Visibility.Visible : Visibility.Collapsed;
        ResyncBtn.Visibility = editingList ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveWindowPlacement()
    {
        _settings.Left = Left; _settings.Top = Top; _settings.Width = ActualWidth > 0 ? ActualWidth : Width; _settings.Height = ActualHeight > 0 ? ActualHeight : Height;
        _settings.Save();
    }

    // ------------------------------------------------------------ hotkey

    private static readonly HashSet<Key> BareKeysAllowed = new()
    {
        Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12,
        Key.F13, Key.F14, Key.F15, Key.F16, Key.F17, Key.F18, Key.F19, Key.F20, Key.F21, Key.F22, Key.F23, Key.F24,
        Key.Pause, Key.Scroll, Key.Insert, Key.Home, Key.End, Key.PageUp, Key.PageDown,
        Key.Oem5, Key.OemBackslash, // backslash (US/UK) and the extra \ key on ISO keyboards
    };

    private static string HotkeyLabel(Key key, ModifierKeys mods)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key switch
        {
            Key.Oem5 or Key.OemBackslash => "\\",
            Key.Scroll => "Scroll Lock", Key.PageUp => "Page Up", Key.PageDown => "Page Down",
            _ => key.ToString(),
        });
        return string.Join("+", parts);
    }

    private const int QuickAddId = 2;
    private int _capturingId; // which hotkey button is waiting for a key (0 = none)
    private bool _quickAddOk;

    private (Key key, ModifierKeys mods) CurrentHotkey(int id = HotkeyId)
    {
        if (id == QuickAddId)
        {
            if (string.IsNullOrEmpty(_settings.QuickAddKey) || !Enum.TryParse<Key>(_settings.QuickAddKey, out var qk)) return (Key.None, ModifierKeys.None);
            return (qk, Enum.TryParse<ModifierKeys>(_settings.QuickAddModifiers, out var qm) ? qm : ModifierKeys.None);
        }
        var key = Enum.TryParse<Key>(_settings.HotkeyKey, out var k) ? k : Key.Oem5;
        var mods = Enum.TryParse<ModifierKeys>(_settings.HotkeyModifiers, out var m) ? m : ModifierKeys.None;
        return (key, mods);
    }

    private bool TryRegister(int id, Key key, ModifierKeys mods)
    {
        Native.UnregisterHotKey(_hwnd, id);
        if (key == Key.None) return false;
        uint flags = Native.MOD_NOREPEAT;
        if (mods.HasFlag(ModifierKeys.Alt)) flags |= Native.MOD_ALT;
        if (mods.HasFlag(ModifierKeys.Control)) flags |= Native.MOD_CONTROL;
        if (mods.HasFlag(ModifierKeys.Shift)) flags |= Native.MOD_SHIFT;
        if (mods.HasFlag(ModifierKeys.Windows)) flags |= Native.MOD_WIN;
        return Native.RegisterHotKey(_hwnd, id, flags, (uint)KeyInterop.VirtualKeyFromKey(key));
    }

    private void RegisterHotkey()
    {
        var (key, mods) = CurrentHotkey(HotkeyId);
        _hotkeyOk = TryRegister(HotkeyId, key, mods);
        HotkeyBtn.Content = HotkeyLabel(key, mods);
        if (!_hotkeyOk) SetStatus($"{HotkeyLabel(key, mods)} is taken by another app. Pick a new hotkey in Settings.");

        var (qk, qm) = CurrentHotkey(QuickAddId);
        _quickAddOk = qk != Key.None && TryRegister(QuickAddId, qk, qm);
        QuickAddBtn.Content = qk == Key.None ? "Off" : HotkeyLabel(qk, qm);
        if (qk != Key.None && !_quickAddOk) QuickAddHint.Text = $"{HotkeyLabel(qk, qm)} is taken by another app. Pick another.";
    }

    private int IdOf(object sender) => sender == QuickAddBtn ? QuickAddId : HotkeyId;
    private Button HotkeyButton(int id) => id == QuickAddId ? QuickAddBtn : HotkeyBtn;
    private TextBlock HotkeyHintFor(int id) => id == QuickAddId ? QuickAddHint : HotkeyHint;
    private static string DefaultHint(int id) => id == QuickAddId ? "Click, then press a key. Del turns it off." : "Click, then press a key";
    private static string HotkeyName(int id) => id == QuickAddId ? "quick-add" : "show / hide";

    private void HotkeyBtn_Click(object sender, RoutedEventArgs e)
    {
        int id = IdOf(sender);
        _capturingId = id; _capturingHotkey = true;
        Native.UnregisterHotKey(_hwnd, id); // so pressing the current key reaches us
        HotkeyButton(id).Content = "Press a key…";
        HotkeyHintFor(id).Text = "Esc to cancel";
        HotkeyButton(id).Focus();
    }

    private void EndCapture(int id, string? hint = null)
    {
        _capturingId = 0; _capturingHotkey = false;
        RegisterHotkey();
        HotkeyHintFor(id).Text = hint ?? DefaultHint(id);
    }

    private void HotkeyBtn_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        int id = IdOf(sender);
        if (_capturingId == id) EndCapture(id);
    }

    private void HotkeyBtn_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        int id = IdOf(sender);
        if (_capturingId != id) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return; // wait for the real key
        var mods = Keyboard.Modifiers;
        if (key == Key.Escape) { EndCapture(id); return; }

        if (id == QuickAddId && mods == ModifierKeys.None && key is Key.Delete or Key.Back)
        {
            _settings.QuickAddKey = ""; _settings.QuickAddModifiers = "None"; _settings.Save();
            EndCapture(id, "Quick add is off. Click to set a key.");
            return;
        }
        if (mods == ModifierKeys.None && !BareKeysAllowed.Contains(key))
        {
            EndCapture(id, $"{HotkeyLabel(key, mods)} alone would block typing it in game. Use \\, an F-key, or add Ctrl, Shift or Alt.");
            return;
        }
        int other = id == QuickAddId ? HotkeyId : QuickAddId;
        if (CurrentHotkey(other) == (key, mods))
        {
            EndCapture(id, $"That's already the {HotkeyName(other)} hotkey.");
            return;
        }
        if (TryRegister(id, key, mods))
        {
            if (id == QuickAddId) { _settings.QuickAddKey = key.ToString(); _settings.QuickAddModifiers = mods.ToString(); }
            else { _settings.HotkeyKey = key.ToString(); _settings.HotkeyModifiers = mods.ToString(); _settings.HotkeyChosen = true; }
            _settings.Save();
            EndCapture(id, "Saved");
        }
        else EndCapture(id, $"{HotkeyLabel(key, mods)} is taken by another app. Try another.");
    }

    // ------------------------------------------------------------ tray

    private void SetupTray()
    {
        System.Drawing.Icon icon;
        try
        {
            using var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
            icon = new System.Drawing.Icon(s, new System.Drawing.Size(32, 32));
        }
        catch { icon = System.Drawing.SystemIcons.Application; }

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Edit list", null, (_, _) => Dispatcher.BeginInvoke(() => EnterEdit()));
        menu.Items.Add("Pin over game", null, (_, _) => Dispatcher.BeginInvoke(() => EnterPinned(true)));
        menu.Items.Add("Show / hide", null, (_, _) => Dispatcher.BeginInvoke(ToggleVisible));
        menu.Items.Add("Move to top right", null, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            var w = SystemParameters.WorkArea; Left = w.Right - ActualWidth - 24; Top = w.Top + 24; SaveWindowPlacement();
        }));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        _updateItem = new WinForms.ToolStripMenuItem("Restart to update", null, (_, _) => Dispatcher.BeginInvoke(RestartToUpdate)) { Visible = false };
        menu.Items.Add(_updateItem);
        menu.Items.Add("Quit", null, (_, _) => Dispatcher.BeginInvoke(Quit));

        _tray = new WinForms.NotifyIcon { Icon = icon, Text = "To-Dune List", ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) Dispatcher.BeginInvoke(ToggleVisible); };
    }

    private void ToggleVisible()
    {
        if (IsVisible) HideOverlay();
        else EnterEdit();
    }

    private void Quit()
    {
        _quitting = true;
        SaveWindowPlacement();
        if (_notesDirty && _sync != null)
        {
            // Off the UI thread: waiting here on a save that needs the UI thread would just time out.
            var sync = _sync;
            var notes = new JsonObject { ["text"] = NotesBox.Text, ["by"] = Me(), ["at"] = Now() };
            try { Task.Run(() => sync.PutAsync("notes", notes)).Wait(5000); } catch { }
        }
        if (_pendingUpdate != null && _updates != null)
        {
            try { _updates.WaitExitThenApplyUpdates(_pendingUpdate.TargetFullRelease, silent: true, restart: false); } catch { }
        }
        Native.UnregisterHotKey(_hwnd, HotkeyId);
        Native.UnregisterHotKey(_hwnd, QuickAddId);
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        _sync?.Dispose();
        Application.Current.Shutdown();
    }

    // ------------------------------------------------------------ updates

    private bool _checkingUpdates;

    /// <summary>Runs at launch (quietly) and from the Check for updates button (reports every outcome).</summary>
    private async Task CheckForUpdatesAsync(bool manual = false)
    {
        if (_checkingUpdates) return;
        try { _updates ??= new UpdateManager(new GithubSource(RepoUrl, null, false)); }
        catch { VersionText.Text = "To-Dune List"; UpdateStatus.Text = "Updates aren't available for this copy."; CheckUpdatesBtn.IsEnabled = false; return; }

        if (!_updates.IsInstalled)
        {
            VersionText.Text = "Development build";
            UpdateStatus.Text = "Updates only work in an installed copy.";
            CheckUpdatesBtn.IsEnabled = false;
            return;
        }
        VersionText.Text = $"To-Dune List {_updates.CurrentVersion}";
        if (_pendingUpdate != null) { ShowUpdateReady(); return; }

        _checkingUpdates = true;
        CheckUpdatesBtn.IsEnabled = false;
        if (manual) UpdateStatus.Text = "Checking…";
        try
        {
            var info = await _updates.CheckForUpdatesAsync();
            if (info == null)
            {
                UpdateStatus.Text = $"Up to date (checked {DateTime.Now:t}).";
                return;
            }
            UpdateStatus.Text = $"Downloading {info.TargetFullRelease.Version}…";
            await _updates.DownloadUpdatesAsync(info);
            _pendingUpdate = info;
            ShowUpdateReady();
        }
        catch
        {
            // Offline, GitHub unreachable, or no releases yet.
            UpdateStatus.Text = manual ? "Couldn't reach GitHub. Check your connection and try again." : "";
        }
        finally
        {
            _checkingUpdates = false;
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private void ShowUpdateReady()
    {
        if (_pendingUpdate == null) return;
        UpdateStatus.Text = $"Version {_pendingUpdate.TargetFullRelease.Version} is ready. It installs when you quit, or restart now.";
        RestartUpdateBtn.Visibility = Visibility.Visible;
        if (_updateItem != null) _updateItem.Visible = true;
    }

    private void CheckUpdates_Click(object sender, RoutedEventArgs e) => _ = CheckForUpdatesAsync(manual: true);
    private void RestartUpdate_Click(object sender, RoutedEventArgs e) => RestartToUpdate();

    private void RestartToUpdate()
    {
        if (_pendingUpdate == null || _updates == null) return;
        _quitting = true;
        SaveWindowPlacement();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        _updates.ApplyUpdatesAndRestart(_pendingUpdate.TargetFullRelease);
    }

    // ------------------------------------------------------------ sync

    private void Connect(string url)
    {
        _sync?.Dispose();
        _items.Clear(); _open.Clear(); _done.Clear(); _tree = new JsonObject();
        _applyingRemote = true; NotesBox.Text = ""; _applyingRemote = false; _notesDirty = false; _notesBase = "";
        _settings.ListUrl = ListBackends.Normalize(url);
        _settings.Save();
        ShowListLink();
        _sync = ListBackends.Create(_settings.ListUrl);
        _sync.Changed += tree => Dispatcher.BeginInvoke(() => ApplySnapshot(tree));
        _sync.StateChanged += (state, msg) => Dispatcher.BeginInvoke(() => OnSyncState(state, msg));
        _sync.Start();
        SetupPanel.Visibility = Visibility.Collapsed;
        ShowTab(_tab);
        RefreshEmpty();
    }

    private void OnSyncState(SyncState state, string? message)
    {
        _statusBase = state switch
        {
            SyncState.Connecting => "Connecting…",
            SyncState.Live => _hotkeyOk ? $"{_sync?.LiveLabel ?? "Synced"} · {HotkeyBtn.Content} to edit" : _sync?.LiveLabel ?? "Synced",
            SyncState.Offline => "Offline. Retrying…",
            SyncState.Denied => message ?? "The database refused this list.",
            _ => "",
        };
        if (UndoBtn.Visibility != Visibility.Visible) StatusText.Text = _statusBase;
    }

    private void SetStatus(string? text) => StatusText.Text = text ?? _statusBase;

    private void Resync_Click(object sender, RoutedEventArgs e)
    {
        if (_sync == null) return;
        // Typed-but-unsaved notes go first, so the fresh copy doesn't overwrite them.
        if (_notesDirty) { _notesTimer.Stop(); _ = SaveNotesAsync(); }
        _sync.Resync();
        SetStatus("Resyncing…");
    }

    private void ApplySnapshot(JsonObject tree)
    {
        _tree = tree;
        var seen = new HashSet<string>();
        if (tree["items"] is JsonObject items)
        {
            foreach (var (id, node) in items)
            {
                if (node is not JsonObject o || o["text"] is not JsonValue tv || !tv.TryGetValue<string>(out var text)) continue;
                seen.Add(id);
                if (!_items.TryGetValue(id, out var vm)) _items[id] = vm = new ItemVM(id);
                vm.Text = text;
                vm.Done = o["done"] is JsonValue dv && dv.TryGetValue<bool>(out var d) && d;
                vm.By = Str(o["by"]);
                vm.DoneBy = Str(o["doneBy"]);
                vm.At = o["at"] is JsonValue av && av.TryGetValue<double>(out var at) ? at : 0;
            }
        }
        foreach (var gone in _items.Keys.Where(k => !seen.Contains(k)).ToList()) _items.Remove(gone);

        RebuildSections();
        RefreshEmpty();

        ReceiveNotes(Str(tree["notes"]?["text"]));
    }

    /// <summary>Lays out the Open and Done sections from _items: by position (at), subtasks right under their parent.</summary>
    private void RebuildSections()
    {
        // Subtasks sit right under their parent and move with it; one whose parent is gone shows as a normal item.
        var kidsOf = _items.Values.Where(v => v.ParentId is string p && _items.ContainsKey(p))
            .GroupBy(v => v.ParentId!)
            .ToDictionary(g => g.Key, g => g.OrderBy(v => v.At).ThenBy(v => v.Id).ToList());
        List<ItemVM> Section(bool done)
        {
            var rows = new List<ItemVM>();
            foreach (var top in _items.Values.Where(v => v.Done == done && !(v.ParentId is string p && _items.ContainsKey(p)))
                                              .OrderBy(v => v.At).ThenBy(v => v.Id))
            {
                top.IsSub = false;
                rows.Add(top);
                if (kidsOf.TryGetValue(top.Id, out var kids))
                {
                    foreach (var k in kids) { k.IsSub = true; rows.Add(k); }
                    top.Progress = $"{kids.Count(k => k.Done)}/{kids.Count} done";
                }
                else top.Progress = "";
            }
            return rows;
        }
        Reconcile(_open, Section(done: false));
        Reconcile(_done, Section(done: true));
    }

    /// <summary>While pinned, leaves out what the chosen view hides (done items, or all but the next 3).</summary>
    private void RefreshPinnedView()
    {
        string view = _mode == Mode.Pinned ? _settings.PinnedView : "all";
        bool hideDone = view is "hideDone" or "next3";
        int shown = 0, more = 0;
        bool parentShown = true;
        foreach (var vm in _open)
        {
            if (!vm.IsSub)
            {
                parentShown = view != "next3" || shown < 3;
                if (parentShown) shown++; else more++;
                vm.Hidden = !parentShown;
            }
            else vm.Hidden = !parentShown || (hideDone && vm.Done);
        }
        bool anyDone = _done.Count > 0;
        DoneList.Visibility = hideDone ? Visibility.Collapsed : Visibility.Visible;
        if (hideDone) DoneHeader.Visibility = Visibility.Collapsed;
        else DoneHeader.Visibility = anyDone ? Visibility.Visible : Visibility.Collapsed;
        MoreText.Text = $"+{more} more";
        MoreText.Visibility = more > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PinnedView_Click(object sender, RoutedEventArgs e)
    {
        _settings.PinnedView = sender == ViewNext3Btn ? "next3" : sender == ViewHideDoneBtn ? "hideDone" : "all";
        _settings.Save();
        ShowPinnedViewChoice();
        RefreshPinnedView();
    }

    private void ShowPinnedViewChoice()
    {
        ViewAllBtn.Tag = _settings.PinnedView is not ("hideDone" or "next3") ? "on" : null;
        ViewHideDoneBtn.Tag = _settings.PinnedView == "hideDone" ? "on" : null;
        ViewNext3Btn.Tag = _settings.PinnedView == "next3" ? "on" : null;
    }

    private static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    /// <summary>Makes the collection match the wanted order while keeping existing rows (so an open edit box survives).</summary>
    private static void Reconcile(ObservableCollection<ItemVM> coll, List<ItemVM> want)
    {
        var wantSet = want.ToHashSet();
        for (int i = coll.Count - 1; i >= 0; i--) if (!wantSet.Contains(coll[i])) coll.RemoveAt(i);
        for (int i = 0; i < want.Count; i++)
        {
            if (i < coll.Count && ReferenceEquals(coll[i], want[i])) continue;
            int at = coll.IndexOf(want[i]);
            if (at >= 0) coll.Move(at, i); else coll.Insert(i, want[i]);
        }
    }

    private void RefreshEmpty()
    {
        EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int doneCount = _done.Count(v => !v.IsSub);
        DoneHeader.Visibility = doneCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        DoneTitle.Text = $"Done ({doneCount})";
        RefreshPinnedView();
    }

    private async Task Write(Func<IListBackend, Task> op)
    {
        if (_sync == null) return;
        try { await op(_sync); }
        catch (UnauthorizedAccessException ex) { SetStatus(ex.Message); }
        catch (System.IO.IOException ex) { SetStatus(ex.Message); }
        catch { SetStatus("Couldn't save. Check your connection and try again."); }
    }

    private static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private string Me() => string.IsNullOrWhiteSpace(_settings.Name) ? "someone" : _settings.Name.Trim();

    // ------------------------------------------------------------ list actions

    private void AddBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { AddCurrent(); e.Handled = true; } }
    private void Add_Click(object sender, RoutedEventArgs e) => AddCurrent();

    private void AddCurrent()
    {
        var text = AddBox.Text.Trim();
        if (text.Length == 0) return;
        AddBox.Text = "";
        AddItem(text);
        AddBox.Focus();
    }

    private void AddItem(string text)
    {
        var item = new JsonObject { ["text"] = text, ["done"] = false, ["by"] = Me(), ["at"] = Now() };
        _ = Write(s => s.PutAsync("items/" + SyncClient.NewId(), item));
    }

    // ---- quick add: a small box from anywhere, then straight back to the game

    private QuickAddWindow? _quickAdd;

    private void OpenQuickAdd()
    {
        if (_sync == null) { EnterEdit(); return; } // no list yet: show setup instead
        if (_mode == Mode.Edit && IsVisible && IsActive) { ShowTab("list"); AddBox.Focus(); return; } // already editing
        if (_quickAdd == null)
        {
            _quickAdd = new QuickAddWindow();
            _quickAdd.Submitted += text => { AddItem(text); SetStatus($"Added “{Shorten(text)}”"); };
        }
        double scale = UiScaleTransform.ScaleX;
        double width = Math.Max(ActualWidth > 0 ? ActualWidth : _settings.Width, 260 * scale);
        _quickAdd.Open(Left, Top, width, scale);
    }

    private void Check_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ItemVM vm) return;
        bool done = !vm.Done;
        vm.Done = done; // instant feedback; the stream confirms it
        var patch = done
            ? new JsonObject { ["done"] = true, ["doneBy"] = Me(), ["doneAt"] = Now() }
            : new JsonObject { ["done"] = false, ["doneBy"] = null, ["doneAt"] = null };
        _ = Write(s => s.PatchAsync("items/" + vm.Id, patch));
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ItemVM vm) return;
        var withKids = WithSubtasks(new[] { vm });
        DeleteItems(withKids, withKids.Count > 1 ? $"Deleted “{Shorten(vm.Text)}” and {withKids.Count - 1} subtask{(withKids.Count == 2 ? "" : "s")}" : $"Deleted “{Shorten(vm.Text)}”");
    }

    private void ClearDone_Click(object sender, RoutedEventArgs e)
    {
        // Everything in the Done section, subtasks included.
        int count = _done.Count(v => !v.IsSub);
        DeleteItems(WithSubtasks(_done.ToList()), $"Cleared {count} done");
    }

    /// <summary>The items plus all their subtasks, each once.</summary>
    private List<ItemVM> WithSubtasks(IEnumerable<ItemVM> items)
    {
        var list = new List<ItemVM>();
        var seen = new HashSet<string>();
        foreach (var v in items)
        {
            if (seen.Add(v.Id)) list.Add(v);
            foreach (var k in _items.Values.Where(k => k.ParentId == v.Id).OrderBy(k => k.At))
                if (seen.Add(k.Id)) list.Add(k);
        }
        return list;
    }

    // ---- subtasks

    private void AddSub_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ItemVM vm) return;
        foreach (var other in _items.Values) other.AddingSub = false;
        vm.AddingSub = true;
    }

    private void SubBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox tb && tb.IsVisible)
        {
            tb.Text = "";
            tb.Dispatcher.BeginInvoke(() => tb.Focus(), DispatcherPriority.Input);
        }
    }

    private void SubBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb || tb.DataContext is not ItemVM parent) return;
        if (e.Key == Key.Enter) { AddSubtask(parent, tb.Text); tb.Text = ""; e.Handled = true; }
        else if (e.Key == Key.Escape) { parent.AddingSub = false; e.Handled = true; FocusInput(); }
    }

    private void SubBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox tb || tb.DataContext is not ItemVM parent || !parent.AddingSub) return;
        AddSubtask(parent, tb.Text);
        parent.AddingSub = false;
    }

    private void AddSubtask(ItemVM parent, string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        var item = new JsonObject { ["text"] = text, ["done"] = false, ["by"] = Me(), ["at"] = Now() };
        _ = Write(s => s.PutAsync("items/" + parent.Id + ItemVM.SubSeparator + SyncClient.NewId(), item));
    }

    private void DeleteItems(IList<ItemVM> list, string message)
    {
        _lastDeleted = list.Select(v => (v.Id, _tree["items"]?[v.Id]?.DeepClone() ?? new JsonObject { ["text"] = v.Text, ["done"] = v.Done, ["by"] = v.By, ["at"] = v.At })).ToList();
        _ = Write(async s => { foreach (var v in list) await s.DeleteAsync("items/" + v.Id); });
        StatusText.Text = message;
        UndoBtn.Visibility = Visibility.Visible;
        _undoTimer.Stop(); _undoTimer.Start();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        var back = _lastDeleted; _lastDeleted = new();
        UndoBtn.Visibility = Visibility.Collapsed; _undoTimer.Stop(); SetStatus(null);
        _ = Write(async s => { foreach (var (id, data) in back) await s.PutAsync("items/" + id, data); });
    }

    private static string Shorten(string s) => s.Length <= 32 ? s : s[..31] + "…";

    private void Item_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ItemVM vm) return;
        if (e.ClickCount == 2) { CancelDrag(); vm.Editing = true; e.Handled = true; return; }
        // Might be the start of a drag; it only becomes one once the mouse moves a little.
        if (_mode == Mode.Edit && !vm.Done && _open.Contains(vm)) { _dragItem = vm; _dragStart = e.GetPosition(DropArea); }
    }

    // ---- drag to reorder (open items only; subtasks move among their siblings)

    private ItemVM? _dragItem;
    private Point _dragStart;
    private bool _dragging;
    private (ItemVM? Before, ItemVM? After)? _dropSlot;

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_dragItem == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { CancelDrag(); return; }
        var pos = e.GetPosition(DropArea);
        if (!_dragging)
        {
            if (Math.Abs(pos.Y - _dragStart.Y) < 6 && Math.Abs(pos.X - _dragStart.X) < 6) return;
            _dragging = true;
            _dragItem.Dragging = true;
            Mouse.Capture(DropArea, CaptureMode.SubTree);
            Mouse.OverrideCursor = Cursors.SizeNS;
        }
        UpdateDropSlot(pos.Y);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (_dragging && _dragItem != null && _dropSlot is var (before, after)) { e.Handled = true; MoveItem(_dragItem, before, after); }
        CancelDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging && Mouse.Captured == null) CancelDrag();
    }

    private void CancelDrag()
    {
        if (_dragItem != null) _dragItem.Dragging = false;
        bool wasDragging = _dragging;
        _dragItem = null; _dragging = false; _dropSlot = null;
        DropLine.Visibility = Visibility.Collapsed;
        Mouse.OverrideCursor = null;
        if (wasDragging && Mouse.Captured == DropArea) DropArea.ReleaseMouseCapture();
    }

    /// <summary>The rows the dragged item can be placed between: other top-level items, or its own siblings.</summary>
    private List<ItemVM> DropPeers(ItemVM dragged) => dragged.IsSub
        ? _open.Where(v => v != dragged && v.IsSub && v.ParentId == dragged.ParentId).ToList()
        : _open.Where(v => v != dragged && !v.IsSub).ToList();

    private (double Top, double Bottom)? RowBounds(ItemVM vm)
    {
        if (OpenList.ItemContainerGenerator.ContainerFromItem(vm) is not FrameworkElement c || !c.IsVisible || c.ActualHeight <= 0) return null;
        double top = c.TranslatePoint(new Point(0, 0), DropArea).Y;
        return (top, top + c.ActualHeight);
    }

    /// <summary>Bottom of an item's block: the item plus its subtasks.</summary>
    private double? BlockBottom(ItemVM vm)
    {
        double? bottom = RowBounds(vm)?.Bottom;
        if (!vm.IsSub)
            foreach (var k in _open.Where(k => k.IsSub && k.ParentId == vm.Id))
                if (RowBounds(k) is var (_, b)) bottom = Math.Max(bottom ?? b, b);
        return bottom;
    }

    private void UpdateDropSlot(double mouseY)
    {
        if (_dragItem == null) return;
        var peers = DropPeers(_dragItem);
        if (peers.Count == 0) { _dropSlot = null; DropLine.Visibility = Visibility.Collapsed; return; }

        // Candidate gaps: above each peer, and below the last one.
        var slots = new List<(double Y, ItemVM? Before, ItemVM? After)>();
        for (int i = 0; i < peers.Count; i++)
            if (RowBounds(peers[i]) is var (top, _)) slots.Add((top, i > 0 ? peers[i - 1] : null, peers[i]));
        if (BlockBottom(peers[^1]) is double end) slots.Add((end, peers[^1], null));
        if (slots.Count == 0) return;

        var best = slots.OrderBy(sl => Math.Abs(sl.Y - mouseY)).First();
        _dropSlot = (best.Before, best.After);
        double indent = _dragItem.IsSub ? 34 : 4;
        Canvas.SetLeft(DropLine, indent);
        Canvas.SetTop(DropLine, best.Y - 1.5);
        DropLine.Width = Math.Max(20, DropArea.ActualWidth - indent - 4);
        DropLine.Visibility = Visibility.Visible;
    }

    /// <summary>Moves an item between two neighbours by giving it a position (at) between theirs.</summary>
    private void MoveItem(ItemVM item, ItemVM? before, ItemVM? after)
    {
        var peers = DropPeers(item);
        double newAt;
        if (before == null && after == null) return;
        else if (before == null) newAt = after!.At - 1000;
        else if (after == null) newAt = before.At + 1000;
        else if (after.At - before.At > 0.02) newAt = (before.At + after.At) / 2;
        else
        {
            // No room between them (a Google Sheet keeps about 15 digits): space this group out again.
            int index = after == null ? peers.Count : peers.IndexOf(after);
            peers.Insert(index, item);
            double start = peers[0].At;
            var changes = new List<(ItemVM Vm, double At)>();
            for (int i = 0; i < peers.Count; i++) changes.Add((peers[i], start + i * 1000));
            foreach (var (vm, at) in changes) vm.At = at;
            RebuildSections();
            _ = Write(async s => { foreach (var (vm, at) in changes) await s.PatchAsync("items/" + vm.Id, new JsonObject { ["at"] = at }); });
            return;
        }
        if (Math.Abs(newAt - item.At) < 1e-9) return;
        item.At = newAt;
        RebuildSections();
        _ = Write(s => s.PatchAsync("items/" + item.Id, new JsonObject { ["at"] = newAt }));
    }

    private void Edit_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox tb && tb.IsVisible && tb.DataContext is ItemVM vm)
        {
            tb.Text = vm.Text;
            tb.Dispatcher.BeginInvoke(() => { tb.Focus(); tb.SelectAll(); }, DispatcherPriority.Input);
        }
    }

    private void Edit_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb || tb.DataContext is not ItemVM vm) return;
        if (e.Key == Key.Enter) { CommitEdit(tb, vm); e.Handled = true; }
        else if (e.Key == Key.Escape) { vm.Editing = false; e.Handled = true; }
    }

    private void Edit_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox tb && tb.DataContext is ItemVM vm && vm.Editing) CommitEdit(tb, vm);
    }

    private void CommitEdit(TextBox tb, ItemVM vm)
    {
        var text = tb.Text.Trim();
        vm.Editing = false;
        if (text.Length == 0 || text == vm.Text) return;
        vm.Text = text;
        _ = Write(s => s.PatchAsync("items/" + vm.Id, new JsonObject { ["text"] = text }));
    }

    // ------------------------------------------------------------ notes

    private void NotesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_applyingRemote) return;
        _notesDirty = true;
        _notesTimer.Stop(); _notesTimer.Start();
    }

    private void NotesBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_notesDirty) { _notesTimer.Stop(); _ = SaveNotesAsync(); }
    }

    /// <summary>Notes arrived from the server: fold them into what's in the box, keeping anything typed here.</summary>
    private void ReceiveNotes(string remote)
    {
        if (remote == _notesBase) return;
        var local = NotesBox.Text;
        int caret = NotesBox.CaretIndex;
        var merged = NotesMerge.Merge(_notesBase, local, remote, ref caret);
        _notesBase = remote;
        if (merged != local)
        {
            double scroll = NotesBox.VerticalOffset;
            _applyingRemote = true;
            NotesBox.Text = merged;
            NotesBox.CaretIndex = Math.Clamp(caret, 0, merged.Length);
            _applyingRemote = false;
            NotesBox.ScrollToVerticalOffset(scroll);
        }
        _notesDirty = merged != remote;
        if (_notesDirty) { _notesTimer.Stop(); _notesTimer.Start(); }
    }

    private async Task SaveNotesAsync()
    {
        var sync = _sync;
        if (sync == null) return;
        await _notesLock.WaitAsync();
        bool failed = false;
        try
        {
            // Pick up whatever the others saved since we last heard, so this save doesn't wipe it.
            try
            {
                var server = await sync.GetAsync("notes");
                if (sync != _sync) return;
                ReceiveNotes(Str(server?["text"]));
            }
            catch { /* can't check: save anyway, the merge on their side still keeps their text */ }
            if (!_notesDirty || sync != _sync) return;

            var text = NotesBox.Text;
            var before = _notesBase;
            _notesBase = text; // so the echo of our own save isn't treated as someone else's edit
            try
            {
                await sync.PutAsync("notes", new JsonObject { ["text"] = text, ["by"] = Me(), ["at"] = Now() });
                if (NotesBox.Text == text) _notesDirty = false;
            }
            catch (Exception ex)
            {
                if (_notesBase == text) _notesBase = before;
                failed = true;
                SetStatus(ex is UnauthorizedAccessException ? ex.Message : "Couldn't save notes. Retrying…");
            }
        }
        finally { _notesLock.Release(); }

        if (failed)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            if (_notesDirty && sync == _sync) { _notesTimer.Stop(); _ = SaveNotesAsync(); }
        }
    }

    // ------------------------------------------------------------ header, tabs, settings

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode == Mode.Edit && e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
            SaveWindowPlacement();
        }
    }

    private void TabList_Click(object sender, RoutedEventArgs e) => ShowTab("list");
    private void TabNotes_Click(object sender, RoutedEventArgs e) => ShowTab("notes");

    private void ShowTab(string tab)
    {
        _tab = tab == "notes" ? "notes" : "list";
        TabList.Tag = _tab == "list" ? "on" : null;
        TabNotes.Tag = _tab == "notes" ? "on" : null;
        ListView.Visibility = _tab == "list" ? Visibility.Visible : Visibility.Collapsed;
        NotesBox.Visibility = _tab == "notes" ? Visibility.Visible : Visibility.Collapsed;
        UpdateAddBar();
        if (_settings.Tab != _tab) { _settings.Tab = _tab; _settings.Save(); }
        if (_mode == Mode.Edit && IsLoaded) FocusInput();
    }

    private void Gear_Click(object sender, RoutedEventArgs e)
    {
        bool open = SettingsPanel.Visibility != Visibility.Visible;
        SettingsPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            NameBox.Text = _settings.Name;
            ShowListLink();
            var (k, m) = CurrentHotkey();
            HotkeyBtn.Content = HotkeyLabel(k, m);
            ShowPinnedViewChoice();
            GameOnlyBox.IsChecked = _settings.OnlyWhileGameRuns;
        }
    }

    private void NameBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length > 0 && name != _settings.Name) { _settings.Name = name; _settings.Save(); }
    }

    private const double BaseMinWidth = 210, BaseMinHeight = 220;

    private bool _draggingScale;

    private void ScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        // While dragging, only the label follows; resizing now would move the slider out from under the mouse.
        if (_draggingScale) { ScaleText.Text = $"{Math.Round(e.NewValue * 100)}%"; return; }
        ApplyScale(Math.Round(e.NewValue, 2), resizeWindow: true);
        _settings.Save();
    }

    private void ScaleSlider_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) => _draggingScale = true;

    private void ScaleSlider_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        _draggingScale = false;
        ApplyScale(Math.Round(ScaleSlider.Value, 2), resizeWindow: true);
        _settings.Save();
    }

    /// <summary>Scales everything inside the window; optionally grows or shrinks the window to match.</summary>
    private void ApplyScale(double scale, bool resizeWindow)
    {
        double old = UiScaleTransform.ScaleX;
        UiScaleTransform.ScaleX = UiScaleTransform.ScaleY = scale;
        _settings.UiScale = scale;
        ScaleText.Text = $"{Math.Round(scale * 100)}%";
        MinWidth = BaseMinWidth * scale;
        MinHeight = BaseMinHeight * scale;
        if (resizeWindow && old > 0 && Math.Abs(old - scale) > 0.001)
        {
            var area = SystemParameters.WorkArea;
            Width = Math.Min(Math.Max(ActualWidth / old * scale, MinWidth), area.Width);
            Height = Math.Min(Math.Max(ActualHeight / old * scale, MinHeight), area.Height);
            // Keep it on screen when it grows.
            if (Left + Width > area.Right) Left = Math.Max(area.Left, area.Right - Width);
            if (Top + Height > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
            SaveWindowPlacement();
        }
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _settings.PinnedOpacity = Math.Round(e.NewValue, 2);
        if (_mode == Mode.Pinned) ApplyPinnedBackground();
        if (IsLoaded) _settings.Save();
    }

    /// <summary>Settings shows the share link, or for a list on this PC, where its file is.</summary>
    private void ShowListLink()
    {
        bool local = LocalBackend.IsLocal(_settings.ListUrl);
        LinkLabel.Text = local ? "Saved in a file on this PC. Only you see it." : "List link (share it to play together)";
        LinkBox.Text = local ? LocalBackend.FilePath : _settings.ListUrl ?? "";
        LinkBtn.Content = local ? "Show" : "Copy";
        LinkBox.ToolTip = local ? LocalBackend.FilePath : null;
        // A long path is most useful from its end ("…\list.json").
        Dispatcher.BeginInvoke(() => LinkBox.ScrollToHorizontalOffset(local ? double.MaxValue : 0), DispatcherPriority.ContextIdle);
    }

    private void CopyLink_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_settings.ListUrl)) return;
        if (LocalBackend.IsLocal(_settings.ListUrl))
        {
            var file = LocalBackend.FilePath;
            try
            {
                if (System.IO.File.Exists(file)) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"");
                else System.Diagnostics.Process.Start("explorer.exe", $"\"{AppSettings.Folder}\"");
            }
            catch { SetStatus("Couldn't open File Explorer."); }
            return;
        }
        try { Clipboard.SetText(_settings.ListUrl); SetStatus("Link copied. Send it to your friend."); } catch { }
    }

    private void Pin_Click(object sender, RoutedEventArgs e) => EnterPinned(restoreFocus: true);
    private void Hide_Click(object sender, RoutedEventArgs e) => HideOverlay();
    private void Quit_Click(object sender, RoutedEventArgs e) => Quit();

    // ------------------------------------------------------------ setup

    private void ShowSetup()
    {
        SetupPanel.Visibility = Visibility.Visible;
        SetupBack.Visibility = _sync != null ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        SetupError.Text = "";
        UpdateAddBar();
    }

    private void SwitchList_Click(object sender, RoutedEventArgs e) { ShowSetup(); JoinBox.Focus(); }

    private void SetupBack_Click(object sender, RoutedEventArgs e)
    {
        SetupPanel.Visibility = Visibility.Collapsed;
        UpdateAddBar();
    }

    private void Join_Click(object sender, RoutedEventArgs e)
    {
        var url = ListBackends.Normalize(JoinBox.Text);
        if (!ListBackends.LooksValid(url))
        {
            SetupError.Text =
                url.Contains("docs.google.com") ? "That's the Sheet itself. Paste the Web app URL from Apps Script's Deploy step instead (script.google.com/…/exec)."
                : url.Contains("script.google.com") && url.EndsWith("/dev") ? "That's the test link (/dev). Use Deploy → New deployment, then copy the Web app URL ending in /exec."
                : url.Contains("script.google.com") ? "That Apps Script link isn't a web app link. Copy the Web app URL from the Deploy step; it ends in /exec."
                : "That doesn't look like a list link. Use a Firebase link containing /lists/, or a Google Sheet web app link ending in /exec.";
            return;
        }
        JoinBox.Text = "";
        Connect(url);
        SetStatus("Joined. Connecting…");
    }

    private void UseLocal_Click(object sender, RoutedEventArgs e)
    {
        Connect(LocalBackend.Link);
        SetStatus("Your list is saved on this PC.");
    }

    private void CopyScript_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using var s = typeof(MainWindow).Assembly.GetManifestResourceStream("Code.gs")!;
            using var r = new System.IO.StreamReader(s);
            Clipboard.SetText(r.ReadToEnd());
            SetupError.Text = "";
            SetStatus("Setup script copied. Paste it into Apps Script, replacing what's there.");
        }
        catch { SetupError.Text = "Couldn't copy the script. It's also in the repo as google-sheet/Code.gs."; }
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var db = SyncClient.Normalize(DbBox.Text);
        if (!Uri.TryCreate(db, UriKind.Absolute, out var u) || u.Scheme != "https"
            || !(u.Host.EndsWith(".firebaseio.com") || u.Host.EndsWith(".firebasedatabase.app")))
        {
            SetupError.Text = "Paste the Realtime Database URL from your Firebase console. It ends in firebaseio.com or firebasedatabase.app.";
            return;
        }
        const string alphabet = "abcdefghijkmnpqrstuvwxyz23456789";
        var code = new string(RandomNumberGenerator.GetItems<char>(alphabet, 24));
        DbBox.Text = "";
        Connect($"https://{u.Host}/lists/{code}");
        SettingsPanel.Visibility = Visibility.Visible;
        NameBox.Text = _settings.Name;
        SetStatus("List created. Copy its link below and send it to your friend.");
    }
}
