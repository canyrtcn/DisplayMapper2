using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DisplayMapper2.Core.Models;
using DisplayMapper2.Core.Storage;
using DisplayMapper2.Core.SystemServices;
using static DisplayMapper2.Agent.Win32AgentApi;

namespace DisplayMapper2.Agent;

internal sealed class TrayWindow
{
    private const uint TrayIconId = 1;
    private static readonly IntPtr DisplayChangeTimerId = new(101);
    private const uint DisplayChangeDebounceMs = 600;

    private const uint MenuOpenGui = 1001;
    private const uint MenuApplyNow = 1002;
    private const uint MenuTogglePause = 1003;
    private const uint MenuOpenLog = 1004;
    private const uint MenuExit = 1005;
    private const uint MenuProfileBase = 2000;

    private static TrayWindow? s_activeInstance;

    private readonly AgentEngine _engine;
    private readonly ProfileStore _store;
    private readonly AppLogger _logger;
    private readonly bool _forceNoTray;
    private readonly bool _forceTray;
    private bool _trayVisible;

    private IntPtr _hwnd;
    private IntPtr _powerNotifyHandle;
    private IntPtr _trayIconHandle;
    private uint _taskbarCreatedMsg;
    private int _lastConsoleDisplayState = -1;
    private List<DisplayProfile> _menuProfiles = [];

    public TrayWindow(
        AgentEngine engine,
        ProfileStore store,
        AppLogger logger,
        bool enableTray,
        bool forceNoTray = false,
        bool forceTray = false)
    {
        _engine = engine;
        _store = store;
        _logger = logger;
        _forceNoTray = forceNoTray;
        _forceTray = forceTray;
        _trayVisible = enableTray;
    }

    private bool ShouldShowTray() => _forceTray || (!_forceNoTray && _engine.Settings.ShowTrayIcon);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr StaticWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var instance = s_activeInstance;
        if (instance == null)
            return DefWindowProcW(hWnd, msg, wParam, lParam);

        try
        {
            return instance.WndProc(hWnd, msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            instance._logger.Error($"Unhandled exception in WndProc (msg=0x{msg:X4})", ex);
            return DefWindowProcW(hWnd, msg, wParam, lParam);
        }
    }

    public unsafe void RunMessageLoop()
    {
        s_activeInstance = this;
        try
        {
            IntPtr hInstance = GetModuleHandleW(null);
            _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

            delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr> wndProcPtr = &StaticWndProc;

            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = (IntPtr)wndProcPtr,
                hInstance = hInstance,
                lpszClassName = AppPaths.AgentWindowClassName
            };

            RegisterClassExW(ref wc);

            _hwnd = CreateWindowExW(
                0,
                AppPaths.AgentWindowClassName,
                AppPaths.AgentWindowTitle,
                0,
                0, 0, 0, 0,
                IntPtr.Zero,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                _logger.Error($"CreateWindowExW failed with error {Marshal.GetLastWin32Error()}.");
                return;
            }

            // Register for session unlock notifications
            WTSRegisterSessionNotification(_hwnd, NOTIFY_FOR_THIS_SESSION);

            // Register for Modern Standby / Display On notifications
            Guid consoleDisplayGuid = GUID_CONSOLE_DISPLAY_STATE;
            _powerNotifyHandle = RegisterPowerSettingNotification(_hwnd, ref consoleDisplayGuid, 0);

            if (_trayVisible)
            {
                LoadTrayIcon();
                AddOrUpdateTrayIcon(add: true);
            }

            // Trigger immediate logon apply right away (zero artificial delay!)
            if (_engine.Settings.ApplyAtLogon)
            {
                _engine.TriggerApply("Logon");
            }

            while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }

            GC.KeepAlive(this);
        }
        finally
        {
            s_activeInstance = null;
        }
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_trayVisible && _taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
        {
            // Explorer started (or restarted) after our instant logon task — add tray icon now!
            AddOrUpdateTrayIcon(add: true);
            return IntPtr.Zero;
        }

        switch (msg)
        {
            case WM_WTSSESSION_CHANGE:
                if (wParam.ToInt32() == WTS_SESSION_UNLOCK && _engine.Settings.ApplyOnUnlock)
                {
                    _engine.TriggerApply("Unlock");
                }
                return IntPtr.Zero;

            case WM_POWERBROADCAST:
                HandlePowerBroadcast(wParam.ToInt32(), lParam);
                return new IntPtr(1);

            case WM_DISPLAYCHANGE:
                if (_engine.Settings.ApplyOnDisplayChange && !_engine.ShouldIgnoreDisplayChange())
                {
                    // Debounce rapid multi-monitor WM_DISPLAYCHANGE bursts
                    SetTimer(hWnd, DisplayChangeTimerId, DisplayChangeDebounceMs, IntPtr.Zero);
                }
                return IntPtr.Zero;

            case WM_TIMER:
                if (wParam == DisplayChangeTimerId)
                {
                    KillTimer(hWnd, DisplayChangeTimerId);
                    if (!_engine.ShouldIgnoreDisplayChange())
                    {
                        _engine.TriggerApply("DisplayChange");
                    }
                }
                return IntPtr.Zero;

            case AppPaths.WM_APP_RELOAD:
                _engine.ReloadSettings();
                SyncTrayVisibility();
                return IntPtr.Zero;

            case AppPaths.WM_APP_APPLY_NOW:
                _engine.TriggerApply("ManualIPC", force: true);
                return IntPtr.Zero;

            case WM_TRAYICON:
                uint mouseEvent = (uint)(lParam.ToInt64() & 0xFFFF);
                if (mouseEvent == WM_LBUTTONDBLCLK)
                {
                    LaunchGui();
                }
                else if (mouseEvent is WM_RBUTTONUP or WM_CONTEXTMENU)
                {
                    ShowTrayContextMenu(hWnd);
                }
                return IntPtr.Zero;

            case WM_COMMAND:
                uint cmdId = (uint)(wParam.ToInt64() & 0xFFFF);
                HandleMenuCommand(cmdId);
                return IntPtr.Zero;

            case WM_CLOSE:
                DestroyWindow(hWnd);
                return IntPtr.Zero;

            case WM_DESTROY:
                Cleanup(hWnd);
                PostQuitMessage(0);
                return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void HandlePowerBroadcast(int eventType, IntPtr lParam)
    {
        if (!_engine.Settings.ApplyOnWake)
            return;

        if (eventType is PBT_APMRESUMEAUTOMATIC or PBT_APMRESUMESUSPEND)
        {
            _engine.TriggerApply("Wake");
            return;
        }

        if (eventType == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
        {
            var setting = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
            if (setting.PowerSetting == GUID_CONSOLE_DISPLAY_STATE)
            {
                int prev = _lastConsoleDisplayState;
                int curr = setting.Data;
                _lastConsoleDisplayState = curr;

                // Ignore the initial registration callback (prev == -1); trigger only on real Off/Dimmed -> On transition
                if (prev != -1 && prev != 1 && curr == 1)
                {
                    _engine.TriggerApply("DisplayOn");
                }
            }
        }
    }

    private void ShowTrayContextMenu(IntPtr hWnd)
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
            return;

        try
        {
            AppendMenuW(menu, MF_STRING, MenuOpenGui, "Open DisplayMapper2");
            SetMenuDefaultItem(menu, MenuOpenGui, 0);
            AppendMenuW(menu, MF_STRING, MenuApplyNow, "Apply Active Profile Now");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);

            _menuProfiles = _store.LoadAllProfiles();
            if (_menuProfiles.Count > 0)
            {
                IntPtr subMenu = CreatePopupMenu();
                for (int i = 0; i < _menuProfiles.Count && i < 30; i++)
                {
                    var p = _menuProfiles[i];
                    uint flags = MF_STRING;
                    if (string.Equals(p.Id, _engine.Settings.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
                        flags |= MF_CHECKED;
                    AppendMenuW(subMenu, flags, (nuint)(MenuProfileBase + i), p.Name);
                }
                AppendMenuW(menu, MF_POPUP, (nuint)subMenu, "Profiles");
                AppendMenuW(menu, MF_SEPARATOR, 0, null);
            }

            uint pauseFlags = MF_STRING | (_engine.IsPaused ? MF_CHECKED : 0);
            AppendMenuW(menu, pauseFlags, MenuTogglePause, "Pause Auto-Watcher");
            AppendMenuW(menu, MF_STRING, MenuOpenLog, "Open Agent Log");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, MenuExit, "Exit Agent");

            GetCursorPos(out POINT pt);
            SetForegroundWindow(hWnd);
            TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, pt.X, pt.Y, 0, hWnd, IntPtr.Zero);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void HandleMenuCommand(uint cmdId)
    {
        if (cmdId == MenuOpenGui)
        {
            LaunchGui();
        }
        else if (cmdId == MenuApplyNow)
        {
            _engine.TriggerApply("TrayApply", force: true);
        }
        else if (cmdId == MenuTogglePause)
        {
            _engine.IsPaused = !_engine.IsPaused;
            _logger.Info(_engine.IsPaused ? "Watcher paused by user." : "Watcher resumed by user.");
            AddOrUpdateTrayIcon(add: false);
        }
        else if (cmdId == MenuOpenLog)
        {
            OpenLogFile();
        }
        else if (cmdId == MenuExit)
        {
            _logger.Info("Exit requested from tray menu.");
            DestroyWindow(_hwnd);
        }
        else if (cmdId >= MenuProfileBase && cmdId < MenuProfileBase + (uint)_menuProfiles.Count)
        {
            var chosen = _menuProfiles[(int)(cmdId - MenuProfileBase)];
            var settings = _store.LoadSettings();
            settings.ActiveProfileId = chosen.Id;
            _store.SaveSettings(settings);
            _engine.ReloadSettings();
            _engine.TriggerApply($"TrayProfile:{chosen.Name}", specificProfileId: chosen.Id, force: true);
        }
    }

    private void LaunchGui()
    {
        string? guiExe = StartupManager.FindGuiExecutablePath();
        if (string.IsNullOrEmpty(guiExe) || !File.Exists(guiExe))
        {
            _logger.Warn("Could not locate DisplayMapper2.exe to open GUI.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = guiExe,
                WorkingDirectory = Path.GetDirectoryName(guiExe) ?? AppContext.BaseDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to launch GUI", ex);
        }
    }

    private void OpenLogFile()
    {
        try
        {
            if (File.Exists(_logger.LogPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _logger.LogPath,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to open log file", ex);
        }
    }

    private void LoadTrayIcon()
    {
        string? exePath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exePath))
        {
            ExtractIconExW(exePath, 0, out IntPtr large, out IntPtr small, 1);
            if (large != IntPtr.Zero) DestroyIcon(large);
            if (small != IntPtr.Zero)
            {
                _trayIconHandle = small;
                return;
            }
        }

        // Default Windows application icon fallback
        _trayIconHandle = LoadIconW(IntPtr.Zero, new IntPtr(32512));
    }

    private void AddOrUpdateTrayIcon(bool add)
    {
        var nid = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _trayIconHandle
        };

        string tip = _engine.IsPaused
            ? "DisplayMapper2 Agent (Paused)"
            : $"DisplayMapper2 Agent — {_engine.LastStatus}";
        nid.SetTooltip(tip);

        Shell_NotifyIconW(add ? NIM_ADD : NIM_MODIFY, ref nid);
    }

    private void SyncTrayVisibility()
    {
        bool wantTray = ShouldShowTray();
        if (wantTray && !_trayVisible)
        {
            if (_trayIconHandle == IntPtr.Zero)
                LoadTrayIcon();
            _trayVisible = true;
            AddOrUpdateTrayIcon(add: true);
        }
        else if (!wantTray && _trayVisible)
        {
            RemoveTrayIcon();
            _trayVisible = false;
        }
        else if (wantTray && _trayVisible)
        {
            AddOrUpdateTrayIcon(add: false);
        }
    }

    private void RemoveTrayIcon()
    {
        if (!_trayVisible || _hwnd == IntPtr.Zero)
            return;

        var nid = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId
        };
        Shell_NotifyIconW(NIM_DELETE, ref nid);
    }

    private void Cleanup(IntPtr hWnd)
    {
        _engine.CancelPending();
        KillTimer(hWnd, DisplayChangeTimerId);
        RemoveTrayIcon();

        if (_trayIconHandle != IntPtr.Zero)
        {
            DestroyIcon(_trayIconHandle);
            _trayIconHandle = IntPtr.Zero;
        }

        if (_powerNotifyHandle != IntPtr.Zero)
        {
            UnregisterPowerSettingNotification(_powerNotifyHandle);
            _powerNotifyHandle = IntPtr.Zero;
        }

        try { WTSUnRegisterSessionNotification(hWnd); } catch { }
        _logger.Info("Agent stopped cleanly.");
    }
}
