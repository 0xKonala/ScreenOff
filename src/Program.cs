using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ScreenOff
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = @"Local\ScreenOffTrayApp_SingleInstance_v1";

        [STAThread]
        private static int Main(string[] args)
        {
            NativeMethods.EnablePerMonitorDpiAwareness();

            if (args != null && args.Length > 0 &&
                string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                string reportPath = (args.Length > 1) ? args[1] : null;
                return RunSelfTest(reportPath);
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    int msgId = ScreenOffController.GetSecondInstanceMessageId();
                    if (msgId != 0)
                    {
                        NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, msgId, IntPtr.Zero, IntPtr.Zero);
                    }
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                TrayApplicationContext context = new TrayApplicationContext();

                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    context.CleanupAndExit();
                };

                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    context.CleanupAndExit();
                };

                Application.Run(context);
            }

            return 0;
        }

        private static int RunSelfTest(string reportPath)
        {
            StringBuilder sb = new StringBuilder();
            bool allPassed = true;

            // 1. x64 INPUT struct size check
            try
            {
                int inputSize = Marshal.SizeOf(typeof(NativeMethods.INPUT));
                bool ok = (IntPtr.Size == 8) ? (inputSize == 40) : (inputSize == 28);
                AppendCheck(sb, "1. INPUT Struct Size", ok, string.Format("IntPtr.Size={0}, Marshal.SizeOf(INPUT)={1}", IntPtr.Size, inputSize));
                if (!ok) allPassed = false;
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "1. INPUT Struct Size", false, ex.Message);
                allPassed = false;
            }

            // 2. AppConfig JSON round-trip check
            string tempCfg = Path.Combine(Path.GetTempPath(), "screenoff_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                AppConfig src = new AppConfig();
                src.HotkeyModifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT;
                src.HotkeyVirtualKey = (int)Keys.F11;
                src.DelayMs = 600;
                src.BlockMouseWake = true;
                src.KeepAwakeDuringScreenOff = true;
                src.SaveToPath(tempCfg);

                AppConfig loaded = AppConfig.LoadFromPath(tempCfg);
                bool ok = loaded.HotkeyModifiers == src.HotkeyModifiers &&
                          loaded.HotkeyVirtualKey == src.HotkeyVirtualKey &&
                          loaded.DelayMs == 600 &&
                          loaded.FormatHotkey() == "Ctrl + Shift + F11";
                AppendCheck(sb, "2. AppConfig Round-Trip", ok, "Formatted=" + loaded.FormatHotkey());
                if (!ok) allPassed = false;
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "2. AppConfig Round-Trip", false, ex.Message);
                allPassed = false;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempCfg)) File.Delete(tempCfg);
                }
                catch
                {
                }
            }

            // 3. PowerGuard Acquire & Release check
            try
            {
                using (PowerGuard guard = new PowerGuard())
                {
                    bool acquired = guard.Acquire("ScreenOff self-test");
                    bool activeWhileHeld = guard.IsActive;
                    bool hasHandle = guard.HasPowerRequestHandle;
                    guard.Release();
                    bool inactiveAfterRelease = !guard.IsActive;
                    bool ok = acquired && activeWhileHeld && hasHandle && inactiveAfterRelease;
                    AppendCheck(
                        sb,
                        "3. PowerGuard S0 Keep-Awake",
                        ok,
                        string.Format("acquired={0}, active={1}, powerReqHandle={2}, released={3}", acquired, activeWhileHeld, hasHandle, inactiveAfterRelease));
                    if (!ok) allPassed = false;
                }
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "3. PowerGuard S0 Keep-Awake", false, ex.Message);
                allPassed = false;
            }

            // 4. RegisterHotKey & UnregisterHotKey check
            try
            {
                string err1;
                bool ok = ScreenOffController.TestRegisterHotkey(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, (int)Keys.F12, out err1);
                string detail = ok ? "Ctrl + Alt + F12 registered & unregistered" : err1;
                if (!ok)
                {
                    string err2;
                    ok = ScreenOffController.TestRegisterHotkey(
                        NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT,
                        (int)Keys.F12,
                        out err2);
                    detail = ok ? "Fallback Ctrl + Alt + Shift + F12 registered & unregistered" : (err1 + " | " + err2);
                }
                AppendCheck(sb, "4. RegisterHotKey Probe", ok, detail);
                if (!ok) allPassed = false;
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "4. RegisterHotKey Probe", false, ex.Message);
                allPassed = false;
            }

            // 5. WH_KEYBOARD_LL and WH_MOUSE_LL hooks check
            try
            {
                NativeMethods.LowLevelHookProc dummyKb = delegate(int nCode, IntPtr wParam, IntPtr lParam)
                {
                    return NativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                };
                NativeMethods.LowLevelHookProc dummyMouse = delegate(int nCode, IntPtr wParam, IntPtr lParam)
                {
                    return NativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                };

                IntPtr hMod = NativeMethods.GetModuleHandle(null);
                IntPtr kbHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, dummyKb, hMod, 0);
                IntPtr msHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, dummyMouse, hMod, 0);

                bool kbOk = kbHook != IntPtr.Zero;
                bool msOk = msHook != IntPtr.Zero;

                if (kbOk) NativeMethods.UnhookWindowsHookEx(kbHook);
                if (msOk) NativeMethods.UnhookWindowsHookEx(msHook);

                GC.KeepAlive(dummyKb);
                GC.KeepAlive(dummyMouse);

                bool ok = kbOk && msOk;
                AppendCheck(sb, "5. Low-Level Hooks (KB & Mouse)", ok, string.Format("kbHook={0}, msHook={1}", kbOk, msOk));
                if (!ok) allPassed = false;
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "5. Low-Level Hooks (KB & Mouse)", false, ex.Message);
                allPassed = false;
            }

            // 6. RegisterPowerSettingNotification check
            NativeWindow pwrWin = null;
            IntPtr pwrNotify = IntPtr.Zero;
            try
            {
                pwrWin = new NativeWindow();
                CreateParams cp = new CreateParams();
                cp.Caption = "ScreenOffPowerTest";
                cp.Style = NativeMethods.WS_POPUP;
                cp.ExStyle = NativeMethods.WS_EX_TOOLWINDOW;
                cp.Parent = IntPtr.Zero;
                pwrWin.CreateHandle(cp);

                Guid guid = NativeMethods.GUID_CONSOLE_DISPLAY_STATE;
                pwrNotify = NativeMethods.RegisterPowerSettingNotification(
                    pwrWin.Handle,
                    ref guid,
                    NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);

                bool ok = pwrNotify != IntPtr.Zero;
                AppendCheck(sb, "6. PowerSettingNotification", ok, "handle=" + pwrNotify);
                if (!ok) allPassed = false;
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "6. PowerSettingNotification", false, ex.Message);
                allPassed = false;
            }
            finally
            {
                if (pwrNotify != IntPtr.Zero) NativeMethods.UnregisterPowerSettingNotification(pwrNotify);
                if (pwrWin != null && pwrWin.Handle != IntPtr.Zero) pwrWin.DestroyHandle();
            }

            // 7. BlackCurtainForm initialization check
            try
            {
                using (BlackCurtainForm curtain = new BlackCurtainForm())
                {
                    bool ok = curtain.Bounds == SystemInformation.VirtualScreen &&
                              !curtain.ShowInTaskbar &&
                              curtain.TopMost;
                    AppendCheck(
                        sb,
                        "7. BlackCurtainForm Init",
                        ok,
                        string.Format("VirtualScreen={0}, TopMost={1}", curtain.Bounds, curtain.TopMost));
                    if (!ok) allPassed = false;
                }
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "7. BlackCurtainForm Init", false, ex.Message);
                allPassed = false;
            }

            // 8. DISPLAYCONFIG_MODE_INFO size & CaptureSnapshot check
            try
            {
                int modeSize = Marshal.SizeOf(typeof(NativeMethods.DISPLAYCONFIG_MODE_INFO));
                DisplaySnapshot snap = DisplayTopologyManager.CaptureSnapshot();
                int activeCount = (snap != null && snap.ActivePaths != null) ? snap.ActivePaths.Length : 0;
                bool ok = (modeSize == 64) && (activeCount >= 1);
                AppendCheck(
                    sb,
                    "8. CCD DisplaySnapshot",
                    ok,
                    string.Format("MODE_INFO_Size={0}, ActivePaths={1}, AvailableTargets={2}",
                        modeSize,
                        activeCount,
                        snap != null ? snap.AvailableTargetKeys.Count : 0));
                if (!ok) allPassed = false;
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "8. CCD DisplaySnapshot", false, ex.Message);
                allPassed = false;
            }

            // 9. PowerGuard DisplayRequired mode check
            try
            {
                using (PowerGuard guard = new PowerGuard())
                {
                    bool acquired = guard.Acquire("ScreenOff display-required self-test", true);
                    bool activeWhileHeld = guard.IsActive;
                    bool hasHandle = guard.HasPowerRequestHandle;
                    guard.Release();
                    bool inactiveAfterRelease = !guard.IsActive;
                    bool ok = acquired && activeWhileHeld && hasHandle && inactiveAfterRelease;
                    AppendCheck(
                        sb,
                        "9. PowerGuard DisplayRequired",
                        ok,
                        string.Format("acquired={0}, active={1}, powerReqHandle={2}, released={3}",
                            acquired, activeWhileHeld, hasHandle, inactiveAfterRelease));
                    if (!ok) allPassed = false;
                }
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "9. PowerGuard DisplayRequired", false, ex.Message);
                allPassed = false;
            }

            // 10. VirtualDisplayManager driver probe check
            try
            {
                string driverDetail;
                bool installed = VirtualDisplayManager.IsDriverInstalled(out driverDetail);
                AppendCheck(
                    sb,
                    "10. VirtualDisplay Probe",
                    true,
                    string.Format("installed={0}, detail={1}", installed, driverDetail));
            }
            catch (Exception ex)
            {
                AppendCheck(sb, "10. VirtualDisplay Probe", false, ex.Message);
                allPassed = false;
            }

            sb.AppendLine("OVERALL: " + (allPassed ? "PASS" : "FAIL"));

            if (!string.IsNullOrEmpty(reportPath))
            {
                string dir = Path.GetDirectoryName(reportPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
            }

            return allPassed ? 0 : 1;
        }

        private static void AppendCheck(StringBuilder sb, string name, bool ok, string detail)
        {
            sb.AppendLine(string.Format("[{0}] {1} :: {2}", ok ? "PASS" : "FAIL", name, detail));
        }
    }
}
