using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenOff
{
    public enum ControllerState
    {
        Idle = 0,
        Arming = 1,
        ScreenOff = 2
    }

    public sealed class OperationErrorEventArgs : EventArgs
    {
        public string Message { get; private set; }

        public OperationErrorEventArgs(string message)
        {
            Message = message;
        }
    }

    public sealed class ScreenOffController : IDisposable
    {
        private const int HotkeyId = 0x534F;
        private const int WM_APP_WAKEUP = 0x8001;
        private const int WM_APP_VDD_READY = 0x8003;
        private const int WM_APP_VDD_FAILED = 0x8004;
        private const int WM_APP_FORCE_CLEANUP = 0x8005;

        private sealed class MessageWindow : NativeWindow
        {
            private readonly ScreenOffController _owner;

            public MessageWindow(ScreenOffController owner)
            {
                _owner = owner;
                CreateParams cp = new CreateParams();
                cp.Caption = "ScreenOffMessageWindow";
                cp.Style = NativeMethods.WS_POPUP;
                cp.ExStyle = NativeMethods.WS_EX_TOOLWINDOW;
                cp.Parent = IntPtr.Zero;
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                if (_owner.HandleWindowMessage(ref m))
                {
                    return;
                }
                base.WndProc(ref m);
            }
        }

        private readonly MessageWindow _msgWindow;
        private readonly PowerGuard _powerGuard;
        private readonly VirtualDisplayManager _vddManager;
        private readonly BlackCurtainForm _curtain;
        private readonly System.Windows.Forms.Timer _armTimer;
        private readonly System.Windows.Forms.Timer _reOffTimer;
        private readonly System.Windows.Forms.Timer _hookCleanupTimer;

        private readonly NativeMethods.LowLevelHookProc _keyboardProc;
        private readonly NativeMethods.LowLevelHookProc _mouseProc;

        private IntPtr _keyboardHook = IntPtr.Zero;
        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _powerNotifyHandle = IntPtr.Zero;
        private bool _hotkeyRegistered;

        private AppConfig _config;
        private ControllerState _state = ControllerState.Idle;
        private bool _wokeByKeyboard;
        private int? _swallowedWakeVk;
        private int _currentDisplayState = 1;
        private bool _waitingForRelease;
        private DateTime _armStartedUtc;
        private DateTime _releaseDetectedUtc;
        private DateTime _enteredScreenOffUtc;
        private DateTime _reOffWindowStartUtc;
        private bool _reOffWindowActive;
        private int _secondInstanceMsgId;

        private bool _virtualModeActive;
        private int _virtualSessionSeq;
        private DisplaySnapshot _savedSnapshot;
        private NativeMethods.DISPLAYCONFIG_PATH_INFO _pendingVddPath;
        private string _pendingVddError;

        private bool _disposed;

        public event EventHandler SecondInstanceSignaled;
        public event EventHandler<EventArgs> StateChanged;
        public event EventHandler VirtualDisplayDriverMissing;
        public event EventHandler<OperationErrorEventArgs> OperationError;

        public ControllerState State
        {
            get { return _state; }
        }

        public ScreenOffController(AppConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException("config");
            }

            _config = config.Clone();
            _powerGuard = new PowerGuard();
            _vddManager = new VirtualDisplayManager();
            _curtain = new BlackCurtainForm();
            _curtain.FallbackWakeRequested += OnCurtainFallbackWakeRequested;

            _keyboardProc = new NativeMethods.LowLevelHookProc(KeyboardHookCallback);
            _mouseProc = new NativeMethods.LowLevelHookProc(MouseHookCallback);

            _armTimer = new System.Windows.Forms.Timer();
            _armTimer.Interval = 50;
            _armTimer.Tick += OnArmTimerTick;

            _reOffTimer = new System.Windows.Forms.Timer();
            _reOffTimer.Interval = 250;
            _reOffTimer.Tick += OnReOffTimerTick;

            _hookCleanupTimer = new System.Windows.Forms.Timer();
            _hookCleanupTimer.Interval = 250;
            _hookCleanupTimer.Tick += OnHookCleanupTimerTick;

            _secondInstanceMsgId = NativeMethods.RegisterWindowMessage("ScreenOff_SecondInstance_Notify_v1");
            _msgWindow = new MessageWindow(this);

            Guid displayGuid = NativeMethods.GUID_CONSOLE_DISPLAY_STATE;
            _powerNotifyHandle = NativeMethods.RegisterPowerSettingNotification(
                _msgWindow.Handle,
                ref displayGuid,
                NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }

        public static int GetSecondInstanceMessageId()
        {
            return NativeMethods.RegisterWindowMessage("ScreenOff_SecondInstance_Notify_v1");
        }

        public bool ApplyConfig(AppConfig config, out string hotkeyError)
        {
            hotkeyError = null;
            if (config == null)
            {
                hotkeyError = "配置不能为空。";
                return false;
            }

            _config = config.Clone();
            UnregisterCurrentHotkey();

            uint mods = _config.HotkeyModifiers | NativeMethods.MOD_NOREPEAT;
            bool ok = NativeMethods.RegisterHotKey(
                _msgWindow.Handle,
                HotkeyId,
                mods,
                (uint)_config.HotkeyVirtualKey);

            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                hotkeyError = string.Format(
                    "快捷键 {0} 注册失败（可能已被其他程序占用，错误码: {1}）。",
                    _config.FormatHotkey(),
                    err);
                return false;
            }

            _hotkeyRegistered = true;
            return true;
        }

        public static bool TestRegisterHotkey(uint modifiers, int virtualKey, out string error)
        {
            error = null;
            NativeWindow testWin = new NativeWindow();
            CreateParams cp = new CreateParams();
            cp.Caption = "ScreenOffHotkeyProbe";
            cp.Style = NativeMethods.WS_POPUP;
            cp.ExStyle = NativeMethods.WS_EX_TOOLWINDOW;
            cp.Parent = IntPtr.Zero;
            testWin.CreateHandle(cp);

            try
            {
                bool ok = NativeMethods.RegisterHotKey(
                    testWin.Handle,
                    0x534E,
                    modifiers | NativeMethods.MOD_NOREPEAT,
                    (uint)virtualKey);
                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    error = string.Format(
                        "快捷键 {0} 已被其他程序或系统占用（错误码: {1}）。",
                        AppConfig.FormatHotkey(modifiers, virtualKey),
                        err);
                    return false;
                }

                NativeMethods.UnregisterHotKey(testWin.Handle, 0x534E);
                return true;
            }
            finally
            {
                testWin.DestroyHandle();
            }
        }

        public void TriggerScreenOff()
        {
            if (_disposed || _state != ControllerState.Idle)
            {
                return;
            }

            _state = ControllerState.Arming;
            _waitingForRelease = true;
            _armStartedUtc = DateTime.UtcNow;
            _armTimer.Start();
            RaiseStateChanged();
        }

        public void ForceCleanup()
        {
            if (_disposed)
            {
                return;
            }
            WakeUpInternal(false);
        }

        private void OnArmTimerTick(object sender, EventArgs e)
        {
            if (_disposed || _state != ControllerState.Arming)
            {
                _armTimer.Stop();
                return;
            }

            DateTime now = DateTime.UtcNow;

            if (_waitingForRelease)
            {
                bool inputsStillDown = AreTriggerInputsDown();
                double elapsedWaitMs = (now - _armStartedUtc).TotalMilliseconds;
                if (inputsStillDown && elapsedWaitMs < 1500.0)
                {
                    return;
                }

                _waitingForRelease = false;
                _releaseDetectedUtc = now;
                return;
            }

            double settleMs = (now - _releaseDetectedUtc).TotalMilliseconds;
            if (settleMs >= _config.DelayMs)
            {
                _armTimer.Stop();
                EnterScreenOff();
            }
        }

        private bool AreTriggerInputsDown()
        {
            if (NativeMethods.IsKeyDownAsync(NativeMethods.VK_LBUTTON) ||
                NativeMethods.IsKeyDownAsync(NativeMethods.VK_RBUTTON) ||
                NativeMethods.IsKeyDownAsync(NativeMethods.VK_MBUTTON) ||
                NativeMethods.IsKeyDownAsync(NativeMethods.VK_CONTROL) ||
                NativeMethods.IsKeyDownAsync(NativeMethods.VK_MENU) ||
                NativeMethods.IsKeyDownAsync(NativeMethods.VK_SHIFT) ||
                NativeMethods.IsKeyDownAsync(NativeMethods.VK_LWIN) ||
                NativeMethods.IsKeyDownAsync(NativeMethods.VK_RWIN))
            {
                return true;
            }

            if (_config.HotkeyVirtualKey > 0 && NativeMethods.IsKeyDownAsync(_config.HotkeyVirtualKey))
            {
                return true;
            }

            return false;
        }

        private void EnterScreenOff()
        {
            if (_disposed || _state != ControllerState.Arming)
            {
                return;
            }

            _hookCleanupTimer.Stop();
            _reOffTimer.Stop();
            _reOffWindowActive = false;

            if (_config.UseVirtualDisplayMode)
            {
                string driverDetail;
                if (!VirtualDisplayManager.IsDriverInstalled(out driverDetail))
                {
                    _state = ControllerState.Idle;
                    RaiseStateChanged();
                    RaiseVirtualDisplayDriverMissing();
                    return;
                }

                _savedSnapshot = DisplayTopologyManager.CaptureSnapshot();
                _virtualModeActive = true;
                int seq = ++_virtualSessionSeq;

                _state = ControllerState.ScreenOff;
                _wokeByKeyboard = false;
                _swallowedWakeVk = null;
                _enteredScreenOffUtc = DateTime.UtcNow;
                RaiseStateChanged();

                InstallKeyboardHook();

                Thread worker = new Thread(delegate()
                {
                    int vddIdx;
                    string err;
                    if (!_vddManager.PlugInDisplay(out vddIdx, out err))
                    {
                        _pendingVddError = err;
                        PostMessageToWindow(WM_APP_VDD_FAILED, (IntPtr)seq, IntPtr.Zero);
                        return;
                    }

                    NativeMethods.DISPLAYCONFIG_PATH_INFO vddPath;
                    if (!DisplayTopologyManager.WaitForVirtualDisplayPath(_savedSnapshot, 4000, out vddPath, out err))
                    {
                        _pendingVddError = err;
                        PostMessageToWindow(WM_APP_VDD_FAILED, (IntPtr)seq, IntPtr.Zero);
                        return;
                    }

                    _pendingVddPath = vddPath;
                    PostMessageToWindow(WM_APP_VDD_READY, (IntPtr)seq, IntPtr.Zero);
                });
                worker.IsBackground = true;
                worker.Name = "ScreenOff_VddSetup";
                worker.Start();
                return;
            }

            _virtualModeActive = false;
            _state = ControllerState.ScreenOff;
            _wokeByKeyboard = false;
            _swallowedWakeVk = null;
            _enteredScreenOffUtc = DateTime.UtcNow;
            RaiseStateChanged();

            if (_config.KeepAwakeDuringScreenOff)
            {
                _powerGuard.Acquire("ScreenOff keeping AI tasks active while display is off", false);
            }

            if (_config.BlockMouseWake)
            {
                _curtain.ShowCurtain();
                InstallMouseHook();
            }

            InstallKeyboardHook();
            SendMonitorPowerOff();
        }

        private void CompleteVirtualDisplayActivation()
        {
            if (_disposed || _state != ControllerState.ScreenOff || !_virtualModeActive)
            {
                return;
            }

            if (_config.KeepAwakeDuringScreenOff)
            {
                _powerGuard.Acquire("ScreenOff virtual display active - preventing S0 sleep for AI tasks", true);
            }

            if (_config.BlockMouseWake)
            {
                InstallMouseHook();
            }

            string switchErr;
            if (!DisplayTopologyManager.SwitchToVirtualDisplayOnly(_pendingVddPath, out switchErr))
            {
                WakeUpInternal(false);
                RaiseOperationError(switchErr);
            }
        }

        private void PostMessageToWindow(int msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (!_disposed && _msgWindow != null && _msgWindow.Handle != IntPtr.Zero)
                {
                    NativeMethods.PostMessage(_msgWindow.Handle, msg, wParam, lParam);
                }
            }
            catch
            {
            }
        }

        private void SendMonitorPowerOff()
        {
            if (_msgWindow != null && _msgWindow.Handle != IntPtr.Zero)
            {
                NativeMethods.PostMessage(
                    _msgWindow.Handle,
                    NativeMethods.WM_SYSCOMMAND,
                    (IntPtr)NativeMethods.SC_MONITORPOWER,
                    (IntPtr)NativeMethods.MONITOR_OFF);
            }
        }

        private void SendMonitorPowerOn()
        {
            if (_msgWindow != null && _msgWindow.Handle != IntPtr.Zero)
            {
                NativeMethods.PostMessage(
                    _msgWindow.Handle,
                    NativeMethods.WM_SYSCOMMAND,
                    (IntPtr)NativeMethods.SC_MONITORPOWER,
                    (IntPtr)NativeMethods.MONITOR_ON);
            }

            NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[1];
            inputs[0].type = NativeMethods.INPUT_MOUSE;
            inputs[0].U.mi.dx = 0;
            inputs[0].U.mi.dy = 0;
            inputs[0].U.mi.mouseData = 0;
            inputs[0].U.mi.dwFlags = NativeMethods.MOUSEEVENTF_MOVE;
            inputs[0].U.mi.time = 0;
            inputs[0].U.mi.dwExtraInfo = UIntPtr.Zero;

            NativeMethods.SendInput(1, inputs, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        private void WakeUpInternal(bool sendWakeSignal)
        {
            _armTimer.Stop();
            _reOffTimer.Stop();
            _reOffWindowActive = false;

            UnhookMouse();
            _curtain.HideCurtain();

            bool wasScreenOff = (_state == ControllerState.ScreenOff);
            bool wasVirtualMode = _virtualModeActive;

            _virtualModeActive = false;
            _virtualSessionSeq++;
            _state = ControllerState.Idle;
            RaiseStateChanged();

            if (_swallowedWakeVk.HasValue)
            {
                _hookCleanupTimer.Stop();
                _hookCleanupTimer.Start();
            }
            else
            {
                UnhookKeyboard();
            }

            if (wasVirtualMode)
            {
                if (_savedSnapshot != null)
                {
                    string restoreErr;
                    DisplayTopologyManager.RestoreSnapshot(_savedSnapshot, out restoreErr);
                    _savedSnapshot = null;
                }
                _vddManager.UnplugDisplay();
            }
            else if (sendWakeSignal && wasScreenOff && _currentDisplayState != 1)
            {
                SendMonitorPowerOn();
            }

            _powerGuard.Release();
        }

        private void InstallKeyboardHook()
        {
            if (_keyboardHook != IntPtr.Zero)
            {
                return;
            }
            IntPtr hMod = NativeMethods.GetModuleHandle(null);
            _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, hMod, 0);
        }

        private void InstallMouseHook()
        {
            if (_mouseHook != IntPtr.Zero)
            {
                return;
            }
            IntPtr hMod = NativeMethods.GetModuleHandle(null);
            _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, hMod, 0);
        }

        private void UnhookKeyboard()
        {
            if (_keyboardHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }
            _swallowedWakeVk = null;
        }

        private void UnhookMouse()
        {
            if (_mouseHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && lParam != IntPtr.Zero)
            {
                int msg = wParam.ToInt32();
                NativeMethods.KBDLLHOOKSTRUCT kbd =
                    (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));

                if ((kbd.flags & NativeMethods.LLKHF_INJECTED) == 0)
                {
                    if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
                    {
                        if (_state == ControllerState.ScreenOff && !_wokeByKeyboard)
                        {
                            bool isCtrlAltDel = (kbd.vkCode == (uint)NativeMethods.VK_DELETE) &&
                                                NativeMethods.IsKeyDownAsync(NativeMethods.VK_CONTROL) &&
                                                NativeMethods.IsKeyDownAsync(NativeMethods.VK_MENU);

                            _wokeByKeyboard = true;
                            PostMessageToWindow(WM_APP_WAKEUP, IntPtr.Zero, IntPtr.Zero);

                            if (!isCtrlAltDel && _config.SwallowWakeKey)
                            {
                                _swallowedWakeVk = (int)kbd.vkCode;
                                return (IntPtr)1;
                            }
                        }
                    }
                    else if (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP)
                    {
                        if (_swallowedWakeVk.HasValue && (int)kbd.vkCode == _swallowedWakeVk.Value)
                        {
                            _swallowedWakeVk = null;
                            return (IntPtr)1;
                        }
                    }
                }
            }

            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _state == ControllerState.ScreenOff && _config.BlockMouseWake)
            {
                return (IntPtr)1;
            }

            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private bool HandleWindowMessage(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                TriggerScreenOff();
                return true;
            }

            if (m.Msg == WM_APP_WAKEUP)
            {
                WakeUpInternal(true);
                return true;
            }

            if (m.Msg == WM_APP_FORCE_CLEANUP)
            {
                WakeUpInternal(false);
                return true;
            }

            if (m.Msg == WM_APP_VDD_READY)
            {
                if (m.WParam.ToInt32() == _virtualSessionSeq &&
                    _state == ControllerState.ScreenOff &&
                    _virtualModeActive)
                {
                    CompleteVirtualDisplayActivation();
                }
                else if (_state == ControllerState.Idle)
                {
                    _vddManager.UnplugDisplay();
                }
                return true;
            }

            if (m.Msg == WM_APP_VDD_FAILED)
            {
                if (m.WParam.ToInt32() == _virtualSessionSeq && _state == ControllerState.ScreenOff)
                {
                    string err = _pendingVddError;
                    WakeUpInternal(false);
                    RaiseOperationError(err);
                }
                else if (_state == ControllerState.Idle)
                {
                    _vddManager.UnplugDisplay();
                }
                return true;
            }

            if (_secondInstanceMsgId != 0 && m.Msg == _secondInstanceMsgId)
            {
                EventHandler handler = SecondInstanceSignaled;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
                return true;
            }

            if (m.Msg == NativeMethods.WM_POWERBROADCAST &&
                m.WParam.ToInt32() == NativeMethods.PBT_POWERSETTINGCHANGE &&
                m.LParam != IntPtr.Zero)
            {
                byte[] guidBytes = new byte[16];
                Marshal.Copy(m.LParam, guidBytes, 0, 16);
                Guid settingGuid = new Guid(guidBytes);
                if (settingGuid == NativeMethods.GUID_CONSOLE_DISPLAY_STATE)
                {
                    int dataLength = Marshal.ReadInt32(m.LParam, 16);
                    if (dataLength >= 4)
                    {
                        int displayState = Marshal.ReadInt32(m.LParam, 20);
                        OnDisplayStateChanged(displayState);
                    }
                }
            }

            return false;
        }

        private void OnDisplayStateChanged(int displayState)
        {
            _currentDisplayState = displayState;

            if (_virtualModeActive)
            {
                return;
            }

            if (_state != ControllerState.ScreenOff || _wokeByKeyboard || !_config.BlockMouseWake)
            {
                return;
            }

            if (displayState != 0)
            {
                double sinceOffMs = (DateTime.UtcNow - _enteredScreenOffUtc).TotalMilliseconds;
                if (sinceOffMs < 300.0)
                {
                    return;
                }

                DateTime now = DateTime.UtcNow;
                if (!_reOffWindowActive)
                {
                    _reOffWindowActive = true;
                    _reOffWindowStartUtc = now;
                    _reOffTimer.Stop();
                    _reOffTimer.Start();
                }
                else
                {
                    double burstMs = (now - _reOffWindowStartUtc).TotalMilliseconds;
                    if (burstMs < 600.0)
                    {
                        _reOffTimer.Stop();
                        _reOffTimer.Start();
                    }
                }
            }
            else
            {
                _reOffWindowActive = false;
                _reOffTimer.Stop();
            }
        }

        private void OnReOffTimerTick(object sender, EventArgs e)
        {
            _reOffTimer.Stop();
            _reOffWindowActive = false;

            if (!_disposed && !_virtualModeActive && _state == ControllerState.ScreenOff && !_wokeByKeyboard && _config.BlockMouseWake)
            {
                SendMonitorPowerOff();
            }
        }

        private void OnHookCleanupTimerTick(object sender, EventArgs e)
        {
            _hookCleanupTimer.Stop();
            if (_state == ControllerState.Idle)
            {
                UnhookKeyboard();
            }
        }

        private void OnCurtainFallbackWakeRequested(object sender, EventArgs e)
        {
            if (_state == ControllerState.ScreenOff)
            {
                _wokeByKeyboard = true;
                WakeUpInternal(true);
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (_disposed)
            {
                return;
            }
            PostMessageToWindow(WM_APP_FORCE_CLEANUP, IntPtr.Zero, IntPtr.Zero);
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (_disposed)
            {
                return;
            }
            if (e.Mode == PowerModes.Suspend)
            {
                PostMessageToWindow(WM_APP_FORCE_CLEANUP, IntPtr.Zero, IntPtr.Zero);
            }
        }

        private void UnregisterCurrentHotkey()
        {
            if (_hotkeyRegistered && _msgWindow != null && _msgWindow.Handle != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(_msgWindow.Handle, HotkeyId);
                _hotkeyRegistered = false;
            }
        }

        private void RaiseStateChanged()
        {
            EventHandler<EventArgs> handler = StateChanged;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void RaiseVirtualDisplayDriverMissing()
        {
            EventHandler handler = VirtualDisplayDriverMissing;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void RaiseOperationError(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            EventHandler<OperationErrorEventArgs> handler = OperationError;
            if (handler != null)
            {
                handler(this, new OperationErrorEventArgs(message));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            try
            {
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            }
            catch
            {
            }

            _armTimer.Stop();
            _reOffTimer.Stop();
            _hookCleanupTimer.Stop();

            UnhookMouse();
            UnhookKeyboard();
            _curtain.HideCurtain();

            if (_virtualModeActive)
            {
                _virtualModeActive = false;
                if (_savedSnapshot != null)
                {
                    string err;
                    DisplayTopologyManager.RestoreSnapshot(_savedSnapshot, out err);
                    _savedSnapshot = null;
                }
            }

            _vddManager.Dispose();
            _powerGuard.Dispose();

            UnregisterCurrentHotkey();

            if (_powerNotifyHandle != IntPtr.Zero)
            {
                NativeMethods.UnregisterPowerSettingNotification(_powerNotifyHandle);
                _powerNotifyHandle = IntPtr.Zero;
            }

            if (_msgWindow != null && _msgWindow.Handle != IntPtr.Zero)
            {
                _msgWindow.DestroyHandle();
            }

            _armTimer.Dispose();
            _reOffTimer.Dispose();
            _hookCleanupTimer.Dispose();
            _curtain.Dispose();
        }
    }
}
