using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ScreenOff
{
    public sealed class TrayApplicationContext : ApplicationContext
    {
        private readonly AppConfig _config;
        private readonly ScreenOffController _controller;
        private readonly NotifyIcon _notifyIcon;
        private readonly Icon _trayIcon;

        private readonly ToolStripMenuItem _menuScreenOff;
        private readonly ToolStripMenuItem _menuVirtualDisplay;
        private readonly ToolStripMenuItem _menuKeepAwake;
        private readonly ToolStripMenuItem _menuBlockMouse;
        private readonly ToolStripMenuItem _menuVddSetup;
        private readonly ToolStripMenuItem _menuSettings;
        private readonly ToolStripMenuItem _menuAutostart;
        private readonly ToolStripMenuItem _menuExit;

        private bool _disposed;

        public TrayApplicationContext()
        {
            _config = AppConfig.Load();
            _controller = new ScreenOffController(_config);
            _controller.SecondInstanceSignaled += OnSecondInstanceSignaled;
            _controller.VirtualDisplayDriverMissing += OnVirtualDisplayDriverMissing;
            _controller.OperationError += OnOperationError;

            _trayIcon = LoadTrayIcon();

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Opening += OnMenuOpening;

            _menuScreenOff = new ToolStripMenuItem();
            _menuScreenOff.Font = new Font(menu.Font, FontStyle.Bold);
            _menuScreenOff.Click += OnScreenOffClick;

            _menuVirtualDisplay = new ToolStripMenuItem("虚拟副屏模式（不休眠、推荐）");
            _menuVirtualDisplay.CheckOnClick = false;
            _menuVirtualDisplay.Click += OnToggleVirtualDisplayClick;

            _menuKeepAwake = new ToolStripMenuItem("防休眠保活（保护 AI 运行）");
            _menuKeepAwake.CheckOnClick = false;
            _menuKeepAwake.Click += OnToggleKeepAwakeClick;

            _menuBlockMouse = new ToolStripMenuItem("仅键盘唤醒（屏蔽鼠标误触）");
            _menuBlockMouse.CheckOnClick = false;
            _menuBlockMouse.Click += OnToggleBlockMouseClick;

            _menuVddSetup = new ToolStripMenuItem("安装/检查虚拟显示器驱动...");
            _menuVddSetup.Click += OnInstallVddClick;

            _menuSettings = new ToolStripMenuItem("快捷键与设置...");
            _menuSettings.Click += OnOpenSettingsClick;

            _menuAutostart = new ToolStripMenuItem("开机自启动");
            _menuAutostart.CheckOnClick = false;
            _menuAutostart.Click += OnToggleAutostartClick;

            _menuExit = new ToolStripMenuItem("退出");
            _menuExit.Click += OnExitClick;

            menu.Items.Add(_menuScreenOff);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_menuVirtualDisplay);
            menu.Items.Add(_menuKeepAwake);
            menu.Items.Add(_menuBlockMouse);
            menu.Items.Add(_menuVddSetup);
            menu.Items.Add(_menuSettings);
            menu.Items.Add(_menuAutostart);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_menuExit);

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = _trayIcon;
            _notifyIcon.ContextMenuStrip = menu;
            _notifyIcon.MouseClick += OnTrayMouseClick;
            _notifyIcon.Visible = true;

            RefreshUiState();

            string hotkeyError;
            if (!_controller.ApplyConfig(_config, out hotkeyError))
            {
                _notifyIcon.ShowBalloonTip(
                    4000,
                    "息屏小助手 - 快捷键冲突",
                    hotkeyError + " 您仍可左键单击托盘图标熄屏，或右键修改快捷键。",
                    ToolTipIcon.Warning);
            }
            else
            {
                string driverDetail;
                bool hasVdd = VirtualDisplayManager.IsDriverInstalled(out driverDetail);
                string tipMsg = hasVdd
                    ? string.Format("单击托盘图标或按 {0} 即可熄屏（虚拟副屏不休眠模式已就绪）。", _config.FormatHotkey())
                    : string.Format("单击托盘图标或按 {0} 即可熄屏；首次使用虚拟副屏模式需一键安装驱动。", _config.FormatHotkey());

                _notifyIcon.ShowBalloonTip(3000, "息屏小助手已启动", tipMsg, ToolTipIcon.Info);
            }
        }

        public static void LaunchVddInstaller(IWin32Window owner)
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            string scriptPath = Path.Combine(exeDir, "install-vdd.ps1");

            if (!File.Exists(scriptPath))
            {
                MessageBox.Show(
                    owner,
                    string.Format("未找到驱动安装脚本：\n{0}", scriptPath),
                    "息屏小助手",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = string.Format("-NoProfile -ExecutionPolicy Bypass -File \"{0}\"", scriptPath);
                psi.UseShellExecute = true;

                using (Process proc = Process.Start(psi))
                {
                    if (proc != null)
                    {
                        proc.WaitForExit();
                    }
                }

                string detail;
                if (VirtualDisplayManager.IsDriverInstalled(out detail))
                {
                    MessageBox.Show(
                        owner,
                        detail + "\n现在可以随时单击托盘图标或按快捷键熄屏，后台 AI 任务将全速运行不休眠。",
                        "虚拟显示器驱动已就绪",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    owner,
                    "启动虚拟显示器驱动安装脚本失败：" + ex.Message,
                    "息屏小助手",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private static Icon LoadTrayIcon()
        {
            try
            {
                Icon extracted = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (extracted != null)
                {
                    return extracted;
                }
            }
            catch
            {
            }

            return SystemIcons.Application;
        }

        private void RefreshUiState()
        {
            string hotkey = _config.FormatHotkey();
            _menuScreenOff.Text = string.Format("立即熄屏 ({0})", hotkey);
            _menuVirtualDisplay.Checked = _config.UseVirtualDisplayMode;
            _menuKeepAwake.Checked = _config.KeepAwakeDuringScreenOff;
            _menuBlockMouse.Checked = _config.BlockMouseWake;
            _menuAutostart.Checked = _config.StartWithWindows;

            string tip = string.Format("息屏小助手 - 单击或按 {0} 熄屏", hotkey);
            if (tip.Length > 63)
            {
                tip = tip.Substring(0, 63);
            }
            _notifyIcon.Text = tip;
        }

        private void OnMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            string detail;
            bool installed = VirtualDisplayManager.IsDriverInstalled(out detail);
            _menuVddSetup.Text = installed ? "虚拟显示器驱动：已就绪" : "一键安装虚拟显示器驱动...";
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _controller.TriggerScreenOff();
            }
        }

        private void OnScreenOffClick(object sender, EventArgs e)
        {
            _controller.TriggerScreenOff();
        }

        private void OnToggleVirtualDisplayClick(object sender, EventArgs e)
        {
            _config.UseVirtualDisplayMode = !_config.UseVirtualDisplayMode;
            ApplyAndSaveConfig();
        }

        private void OnToggleKeepAwakeClick(object sender, EventArgs e)
        {
            _config.KeepAwakeDuringScreenOff = !_config.KeepAwakeDuringScreenOff;
            ApplyAndSaveConfig();
        }

        private void OnToggleBlockMouseClick(object sender, EventArgs e)
        {
            _config.BlockMouseWake = !_config.BlockMouseWake;
            ApplyAndSaveConfig();
        }

        private void OnInstallVddClick(object sender, EventArgs e)
        {
            LaunchVddInstaller(null);
            RefreshUiState();
        }

        private void OnToggleAutostartClick(object sender, EventArgs e)
        {
            _config.StartWithWindows = !_config.StartWithWindows;
            string regError;
            if (!_config.SyncStartupRegistry(Application.ExecutablePath, out regError))
            {
                _config.StartWithWindows = !_config.StartWithWindows;
                MessageBox.Show(
                    "设置开机自启动失败：" + regError,
                    "息屏小助手",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            _config.Save();
            RefreshUiState();
        }

        private void OnOpenSettingsClick(object sender, EventArgs e)
        {
            using (HotkeySettingsForm form = new HotkeySettingsForm(_config))
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    AppConfig updated = form.ResultConfig;
                    _config.HotkeyModifiers = updated.HotkeyModifiers;
                    _config.HotkeyVirtualKey = updated.HotkeyVirtualKey;
                    _config.UseVirtualDisplayMode = updated.UseVirtualDisplayMode;
                    _config.KeepAwakeDuringScreenOff = updated.KeepAwakeDuringScreenOff;
                    _config.BlockMouseWake = updated.BlockMouseWake;
                    _config.SwallowWakeKey = updated.SwallowWakeKey;
                    _config.DelayMs = updated.DelayMs;
                    _config.StartWithWindows = updated.StartWithWindows;

                    string regError;
                    if (!_config.SyncStartupRegistry(Application.ExecutablePath, out regError))
                    {
                        MessageBox.Show(
                            "保存开机自启动选项失败：" + regError,
                            "息屏小助手",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }

                    ApplyAndSaveConfig();
                }
            }
        }

        private void ApplyAndSaveConfig()
        {
            _config.Save();
            string hotkeyError;
            if (!_controller.ApplyConfig(_config, out hotkeyError))
            {
                _notifyIcon.ShowBalloonTip(3500, "快捷键冲突", hotkeyError, ToolTipIcon.Warning);
            }
            RefreshUiState();
        }

        private void OnVirtualDisplayDriverMissing(object sender, EventArgs e)
        {
            DialogResult ans = MessageBox.Show(
                "尚未检测到 Parsec 虚拟显示器驱动。\n\n" +
                "在 Windows 11 现代待机笔记本上，需要通过虚拟副屏切换来关闭原生显示器，才能确保系统不进入休眠、AI 任务全速运行。\n\n" +
                "是否立即一键安装微软 WHQL 认证的官方 Parsec 虚拟显示器驱动？（约 500 KB，仅需几秒）",
                "息屏小助手 - 首次使用准备",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);

            if (ans == DialogResult.Yes)
            {
                LaunchVddInstaller(null);
            }
        }

        private void OnOperationError(object sender, OperationErrorEventArgs e)
        {
            _notifyIcon.ShowBalloonTip(4000, "息屏操作提示", e.Message, ToolTipIcon.Warning);
        }

        private void OnSecondInstanceSignaled(object sender, EventArgs e)
        {
            _notifyIcon.ShowBalloonTip(
                2500,
                "息屏小助手正在运行",
                string.Format("程序已在右下角托盘运行，单击图标或按 {0} 即可熄屏。", _config.FormatHotkey()),
                ToolTipIcon.Info);
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            CleanupAndExit();
        }

        public void CleanupAndExit()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            _controller.Dispose();
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            if (_trayIcon != null && _trayIcon != SystemIcons.Application)
            {
                _trayIcon.Dispose();
            }
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _controller.Dispose();
                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                }
                if (_trayIcon != null && _trayIcon != SystemIcons.Application)
                {
                    _trayIcon.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
