using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ScreenOff
{
    public sealed class BlackCurtainForm : Form
    {
        private Cursor _blankCursor;
        private IntPtr _blankCursorHandle = IntPtr.Zero;

        public event EventHandler FallbackWakeRequested;

        public BlackCurtainForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.Black;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Bounds = SystemInformation.VirtualScreen;

            CreateBlankCursor();
            if (_blankCursor != null)
            {
                Cursor = _blankCursor;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public void ShowCurtain()
        {
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            Bounds = virtualScreen;

            if (!Visible)
            {
                Show();
            }

            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                virtualScreen.X,
                virtualScreen.Y,
                virtualScreen.Width,
                virtualScreen.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }

        public void HideCurtain()
        {
            if (Visible)
            {
                Hide();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            e.Handled = true;
            e.SuppressKeyPress = true;
            EventHandler handler = FallbackWakeRequested;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void CreateBlankCursor()
        {
            try
            {
                using (Bitmap bmp = new Bitmap(1, 1, PixelFormat.Format32bppArgb))
                {
                    bmp.SetPixel(0, 0, Color.Transparent);
                    IntPtr hIcon = bmp.GetHicon();
                    NativeMethods.ICONINFO iconInfo;
                    if (NativeMethods.GetIconInfo(hIcon, out iconInfo))
                    {
                        iconInfo.fIcon = false;
                        iconInfo.xHotspot = 0;
                        iconInfo.yHotspot = 0;
                        IntPtr cursorHandle = NativeMethods.CreateIconIndirect(ref iconInfo);
                        if (iconInfo.hbmMask != IntPtr.Zero)
                        {
                            NativeMethods.DeleteObject(iconInfo.hbmMask);
                        }
                        if (iconInfo.hbmColor != IntPtr.Zero)
                        {
                            NativeMethods.DeleteObject(iconInfo.hbmColor);
                        }
                        NativeMethods.DestroyIcon(hIcon);

                        if (cursorHandle != IntPtr.Zero)
                        {
                            _blankCursorHandle = cursorHandle;
                            _blankCursor = new Cursor(cursorHandle);
                            return;
                        }
                    }
                    else
                    {
                        NativeMethods.DestroyIcon(hIcon);
                    }
                }
            }
            catch
            {
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_blankCursor != null)
                {
                    _blankCursor.Dispose();
                    _blankCursor = null;
                }
            }

            if (_blankCursorHandle != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_blankCursorHandle);
                _blankCursorHandle = IntPtr.Zero;
            }

            base.Dispose(disposing);
        }
    }
}
