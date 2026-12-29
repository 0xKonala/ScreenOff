using System;
using System.Drawing;
using System.Windows.Forms;

namespace ScreenOff
{
    public sealed class HotkeySettingsForm : Form
    {
        private readonly AppConfig _workingConfig;

        private TextBox _txtHotkey;
        private Button _btnResetHotkey;
        private CheckBox _chkUseVirtualDisplay;
        private CheckBox _chkKeepAwake;
        private CheckBox _chkBlockMouse;
        private CheckBox _chkSwallowWakeKey;
        private CheckBox _chkStartWithWindows;
        private NumericUpDown _numDelayMs;
        private Label _lblVddStatus;
        private Button _btnInstallVdd;
        private Button _btnSave;
        private Button _btnCancel;

        private uint _capturedModifiers;
        private int _capturedVirtualKey;

        public AppConfig ResultConfig
        {
            get { return _workingConfig; }
        }

        public HotkeySettingsForm(AppConfig currentConfig)
        {
            _workingConfig = currentConfig.Clone();
            _capturedModifiers = _workingConfig.HotkeyModifiers;
            _capturedVirtualKey = _workingConfig.HotkeyVirtualKey;

            InitializeComponent();
            LoadConfigToUi();
            RefreshVddStatus();
        }

        private void InitializeComponent()
        {
            Text = "息屏小助手 - 快捷键与设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            ClientSize = new Size(490, 425);

            Label lblHotkey = new Label();
            lblHotkey.Text = "全局息屏快捷键（点击输入框后直接按键）：";
            lblHotkey.AutoSize = true;
            lblHotkey.Location = new Point(20, 18);

            _txtHotkey = new TextBox();
            _txtHotkey.ReadOnly = true;
            _txtHotkey.BackColor = SystemColors.Window;
            _txtHotkey.Location = new Point(20, 44);
            _txtHotkey.Size = new Size(300, 28);
            _txtHotkey.KeyDown += OnHotkeyBoxKeyDown;

            _btnResetHotkey = new Button();
            _btnResetHotkey.Text = "恢复默认 (Ctrl+Alt+O)";
            _btnResetHotkey.Location = new Point(330, 43);
            _btnResetHotkey.Size = new Size(140, 30);
            _btnResetHotkey.Click += OnResetHotkeyClick;

            _chkUseVirtualDisplay = new CheckBox();
            _chkUseVirtualDisplay.Text = "使用虚拟副屏防休眠模式（关闭原生屏、绝不触发 S0 现代待机，推荐）";
            _chkUseVirtualDisplay.AutoSize = true;
            _chkUseVirtualDisplay.Location = new Point(20, 88);

            _chkKeepAwake = new CheckBox();
            _chkKeepAwake.Text = "熄屏期间防休眠保活（保护后台 AI 任务全速运行）";
            _chkKeepAwake.AutoSize = true;
            _chkKeepAwake.Location = new Point(20, 120);

            _chkBlockMouse = new CheckBox();
            _chkBlockMouse.Text = "仅键盘唤醒（熄屏期间屏蔽鼠标/触控板误触）";
            _chkBlockMouse.AutoSize = true;
            _chkBlockMouse.Location = new Point(20, 152);

            _chkSwallowWakeKey = new CheckBox();
            _chkSwallowWakeKey.Text = "吞掉唤醒时的第一个按键（避免误输入到终端）";
            _chkSwallowWakeKey.AutoSize = true;
            _chkSwallowWakeKey.Location = new Point(20, 184);

            _chkStartWithWindows = new CheckBox();
            _chkStartWithWindows.Text = "随 Windows 开机自启动";
            _chkStartWithWindows.AutoSize = true;
            _chkStartWithWindows.Location = new Point(20, 216);

            Label lblDelay = new Label();
            lblDelay.Text = "触发熄屏前稳定延迟（毫秒）：";
            lblDelay.AutoSize = true;
            lblDelay.Location = new Point(20, 256);

            _numDelayMs = new NumericUpDown();
            _numDelayMs.Minimum = 200;
            _numDelayMs.Maximum = 3000;
            _numDelayMs.Increment = 50;
            _numDelayMs.Location = new Point(235, 253);
            _numDelayMs.Size = new Size(90, 28);

            _lblVddStatus = new Label();
            _lblVddStatus.Text = "虚拟显示器驱动状态：检测中...";
            _lblVddStatus.AutoSize = true;
            _lblVddStatus.Location = new Point(20, 298);

            _btnInstallVdd = new Button();
            _btnInstallVdd.Text = "安装/刷新驱动";
            _btnInstallVdd.Location = new Point(350, 292);
            _btnInstallVdd.Size = new Size(120, 30);
            _btnInstallVdd.Click += OnInstallVddClick;

            Label lblHint = new Label();
            lblHint.Text = "提示：左键单击托盘图标也可熄屏；亮屏只需按键盘任意键。";
            lblHint.ForeColor = SystemColors.GrayText;
            lblHint.AutoSize = true;
            lblHint.Location = new Point(20, 338);

            _btnSave = new Button();
            _btnSave.Text = "保存";
            _btnSave.Location = new Point(292, 376);
            _btnSave.Size = new Size(84, 32);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new Button();
            _btnCancel.Text = "取消";
            _btnCancel.DialogResult = DialogResult.Cancel;
            _btnCancel.Location = new Point(386, 376);
            _btnCancel.Size = new Size(84, 32);

            Controls.Add(lblHotkey);
            Controls.Add(_txtHotkey);
            Controls.Add(_btnResetHotkey);
            Controls.Add(_chkUseVirtualDisplay);
            Controls.Add(_chkKeepAwake);
            Controls.Add(_chkBlockMouse);
            Controls.Add(_chkSwallowWakeKey);
            Controls.Add(_chkStartWithWindows);
            Controls.Add(lblDelay);
            Controls.Add(_numDelayMs);
            Controls.Add(_lblVddStatus);
            Controls.Add(_btnInstallVdd);
            Controls.Add(lblHint);
            Controls.Add(_btnSave);
            Controls.Add(_btnCancel);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;
        }

        private void LoadConfigToUi()
        {
            _txtHotkey.Text = AppConfig.FormatHotkey(_capturedModifiers, _capturedVirtualKey);
            _chkUseVirtualDisplay.Checked = _workingConfig.UseVirtualDisplayMode;
            _chkKeepAwake.Checked = _workingConfig.KeepAwakeDuringScreenOff;
            _chkBlockMouse.Checked = _workingConfig.BlockMouseWake;
            _chkSwallowWakeKey.Checked = _workingConfig.SwallowWakeKey;
            _chkStartWithWindows.Checked = _workingConfig.StartWithWindows;
            _numDelayMs.Value = _workingConfig.DelayMs;
        }

        private void RefreshVddStatus()
        {
            string detail;
            bool installed = VirtualDisplayManager.IsDriverInstalled(out detail);
            _lblVddStatus.Text = "虚拟屏驱动：" + detail;
            _lblVddStatus.ForeColor = installed ? Color.DarkGreen : Color.DarkRed;
        }

        private void OnInstallVddClick(object sender, EventArgs e)
        {
            TrayApplicationContext.LaunchVddInstaller(this);
            RefreshVddStatus();
        }

        private void OnHotkeyBoxKeyDown(object sender, KeyEventArgs e)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;

            Keys keyCode = e.KeyCode;
            if (keyCode == Keys.Back && !e.Control && !e.Alt && !e.Shift)
            {
                _capturedModifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                _capturedVirtualKey = (int)Keys.O;
                _txtHotkey.Text = AppConfig.FormatHotkey(_capturedModifiers, _capturedVirtualKey);
                return;
            }

            if (IsModifierKey(keyCode))
            {
                return;
            }

            uint mods = 0;
            if (e.Control)
            {
                mods |= NativeMethods.MOD_CONTROL;
            }
            if (e.Alt)
            {
                mods |= NativeMethods.MOD_ALT;
            }
            if (e.Shift)
            {
                mods |= NativeMethods.MOD_SHIFT;
            }

            bool isFunctionKey = (keyCode >= Keys.F1 && keyCode <= Keys.F12);
            if (mods == 0 && !isFunctionKey)
            {
                MessageBox.Show(
                    this,
                    "为避免平时打字误触，请搭配 Ctrl / Alt / Shift 修饰键，或使用 F1-F12 功能键。",
                    "快捷键无效",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _capturedModifiers = mods;
            _capturedVirtualKey = (int)keyCode;
            _txtHotkey.Text = AppConfig.FormatHotkey(_capturedModifiers, _capturedVirtualKey);
        }

        private static bool IsModifierKey(Keys key)
        {
            return key == Keys.ControlKey ||
                   key == Keys.LControlKey ||
                   key == Keys.RControlKey ||
                   key == Keys.Menu ||
                   key == Keys.LMenu ||
                   key == Keys.RMenu ||
                   key == Keys.ShiftKey ||
                   key == Keys.LShiftKey ||
                   key == Keys.RShiftKey ||
                   key == Keys.LWin ||
                   key == Keys.RWin;
        }

        private void OnResetHotkeyClick(object sender, EventArgs e)
        {
            _capturedModifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
            _capturedVirtualKey = (int)Keys.O;
            _txtHotkey.Text = AppConfig.FormatHotkey(_capturedModifiers, _capturedVirtualKey);
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            string err;
            if (!ScreenOffController.TestRegisterHotkey(_capturedModifiers, _capturedVirtualKey, out err))
            {
                MessageBox.Show(
                    this,
                    err + "\n请更换其他快捷键组合。",
                    "快捷键冲突",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            _workingConfig.HotkeyModifiers = _capturedModifiers;
            _workingConfig.HotkeyVirtualKey = _capturedVirtualKey;
            _workingConfig.UseVirtualDisplayMode = _chkUseVirtualDisplay.Checked;
            _workingConfig.KeepAwakeDuringScreenOff = _chkKeepAwake.Checked;
            _workingConfig.BlockMouseWake = _chkBlockMouse.Checked;
            _workingConfig.SwallowWakeKey = _chkSwallowWakeKey.Checked;
            _workingConfig.StartWithWindows = _chkStartWithWindows.Checked;
            _workingConfig.DelayMs = (int)_numDelayMs.Value;
            _workingConfig.Normalize();

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
