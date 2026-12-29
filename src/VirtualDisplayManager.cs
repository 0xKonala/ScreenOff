using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ScreenOff
{
    public sealed class VirtualDisplayManager : IDisposable
    {
        public static readonly Guid VDD_ADAPTER_GUID = new Guid("00b41627-04c4-429e-a26e-0265cf50c8fa");

        private const uint VDD_IOCTL_ADD = 0x0022e004;
        private const uint VDD_IOCTL_REMOVE = 0x0022a008;
        private const uint VDD_IOCTL_UPDATE = 0x0022a00c;
        private const uint VDD_IOCTL_VERSION = 0x0022e010;

        private readonly object _ioLock = new object();
        private IntPtr _deviceHandle = IntPtr.Zero;
        private int _displayIndex = -1;
        private ManualResetEvent _stopHeartbeatEvent;
        private Thread _heartbeatThread;
        private bool _disposed;

        public bool HasActiveDisplay
        {
            get
            {
                lock (_ioLock)
                {
                    return _deviceHandle != IntPtr.Zero && _displayIndex >= 0;
                }
            }
        }

        public static bool IsDriverInstalled(out string detail)
        {
            IntPtr h = OpenVddHandle(out detail);
            if (h == IntPtr.Zero || h == NativeMethods.INVALID_HANDLE_VALUE)
            {
                if (string.IsNullOrEmpty(detail))
                {
                    detail = "未检测到 Parsec 虚拟显示器驱动";
                }
                return false;
            }

            try
            {
                int minorVer;
                int win32Err;
                if (SendIoControl(h, VDD_IOCTL_VERSION, null, out minorVer, out win32Err))
                {
                    detail = string.Format("Parsec VDD 已就绪 (驱动接口版本 0.{0})", minorVer);
                    return true;
                }

                detail = string.Format("Parsec VDD 驱动已安装但无响应（错误码: {0}）", win32Err);
                return true;
            }
            finally
            {
                NativeMethods.CloseHandle(h);
            }
        }

        public bool PlugInDisplay(out int displayIndex, out string error)
        {
            displayIndex = -1;
            error = null;

            if (_disposed)
            {
                error = "虚拟显示管理器已释放。";
                return false;
            }

            UnplugDisplay();

            string openErr;
            IntPtr h = OpenVddHandle(out openErr);
            if (h == IntPtr.Zero || h == NativeMethods.INVALID_HANDLE_VALUE)
            {
                error = string.IsNullOrEmpty(openErr)
                    ? "无法打开 Parsec 虚拟显示器驱动句柄，请确认驱动已安装。"
                    : openErr;
                return false;
            }

            int idx;
            int errCode;
            if (!SendIoControl(h, VDD_IOCTL_ADD, null, out idx, out errCode) || idx < 0)
            {
                NativeMethods.CloseHandle(h);
                error = string.Format("挂载虚拟显示器失败（IOCTL_ADD 错误码: {0}, 返回值: {1}）。", errCode, idx);
                return false;
            }

            int dummy;
            SendIoControl(h, VDD_IOCTL_UPDATE, null, out dummy, out errCode);

            lock (_ioLock)
            {
                _deviceHandle = h;
                _displayIndex = idx;
                _stopHeartbeatEvent = new ManualResetEvent(false);
                _heartbeatThread = new Thread(HeartbeatLoop);
                _heartbeatThread.IsBackground = true;
                _heartbeatThread.Name = "ScreenOff_VddHeartbeat";
                _heartbeatThread.Start();
            }

            displayIndex = idx;
            return true;
        }

        public void UnplugDisplay()
        {
            ManualResetEvent stopEvt;
            Thread hbThread;

            lock (_ioLock)
            {
                stopEvt = _stopHeartbeatEvent;
                hbThread = _heartbeatThread;
                _stopHeartbeatEvent = null;
                _heartbeatThread = null;
            }

            if (stopEvt != null)
            {
                try
                {
                    stopEvt.Set();
                }
                catch
                {
                }
            }

            if (hbThread != null && hbThread.IsAlive)
            {
                try
                {
                    hbThread.Join(600);
                }
                catch
                {
                }
            }

            if (stopEvt != null)
            {
                try
                {
                    stopEvt.Dispose();
                }
                catch
                {
                }
            }

            lock (_ioLock)
            {
                if (_deviceHandle != IntPtr.Zero && _deviceHandle != NativeMethods.INVALID_HANDLE_VALUE)
                {
                    if (_displayIndex >= 0)
                    {
                        byte[] removePayload = new byte[2];
                        removePayload[0] = (byte)((_displayIndex >> 8) & 0xFF);
                        removePayload[1] = (byte)(_displayIndex & 0xFF);

                        int outVal;
                        int errCode;
                        SendIoControl(_deviceHandle, VDD_IOCTL_REMOVE, removePayload, out outVal, out errCode);
                        SendIoControl(_deviceHandle, VDD_IOCTL_UPDATE, null, out outVal, out errCode);
                    }

                    NativeMethods.CloseHandle(_deviceHandle);
                }

                _deviceHandle = IntPtr.Zero;
                _displayIndex = -1;
            }
        }

        private void HeartbeatLoop()
        {
            while (true)
            {
                ManualResetEvent stopEvt;
                lock (_ioLock)
                {
                    stopEvt = _stopHeartbeatEvent;
                    if (stopEvt == null || _deviceHandle == IntPtr.Zero || _displayIndex < 0)
                    {
                        return;
                    }

                    int outVal;
                    int errCode;
                    SendIoControl(_deviceHandle, VDD_IOCTL_UPDATE, null, out outVal, out errCode);
                }

                try
                {
                    if (stopEvt.WaitOne(80))
                    {
                        return;
                    }
                }
                catch
                {
                    return;
                }
            }
        }

        private static IntPtr OpenVddHandle(out string detail)
        {
            detail = null;
            Guid adapterGuid = VDD_ADAPTER_GUID;
            IntPtr devInfo = NativeMethods.SetupDiGetClassDevs(
                ref adapterGuid,
                null,
                IntPtr.Zero,
                NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);

            if (devInfo == IntPtr.Zero || devInfo == NativeMethods.INVALID_HANDLE_VALUE)
            {
                detail = "未检测到 Parsec 虚拟显示器驱动";
                return IntPtr.Zero;
            }

            try
            {
                uint index = 0;
                while (true)
                {
                    NativeMethods.SP_DEVICE_INTERFACE_DATA ifaceData = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
                    ifaceData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVICE_INTERFACE_DATA));

                    if (!NativeMethods.SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref adapterGuid, index, ref ifaceData))
                    {
                        break;
                    }

                    uint requiredSize;
                    NativeMethods.SetupDiGetDeviceInterfaceDetail(
                        devInfo,
                        ref ifaceData,
                        IntPtr.Zero,
                        0,
                        out requiredSize,
                        IntPtr.Zero);

                    if (requiredSize > 4)
                    {
                        IntPtr detailBuf = Marshal.AllocHGlobal((int)requiredSize);
                        try
                        {
                            Marshal.WriteInt32(detailBuf, (IntPtr.Size == 8) ? 8 : 6);
                            uint unusedSize;
                            if (NativeMethods.SetupDiGetDeviceInterfaceDetail(
                                devInfo,
                                ref ifaceData,
                                detailBuf,
                                requiredSize,
                                out unusedSize,
                                IntPtr.Zero))
                            {
                                string devicePath = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                                if (!string.IsNullOrEmpty(devicePath))
                                {
                                    IntPtr handle = NativeMethods.CreateFile(
                                        devicePath,
                                        NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
                                        NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                                        IntPtr.Zero,
                                        NativeMethods.OPEN_EXISTING,
                                        NativeMethods.FILE_ATTRIBUTE_NORMAL |
                                        NativeMethods.FILE_FLAG_NO_BUFFERING |
                                        NativeMethods.FILE_FLAG_OVERLAPPED |
                                        NativeMethods.FILE_FLAG_WRITE_THROUGH,
                                        IntPtr.Zero);

                                    if (handle != IntPtr.Zero && handle != NativeMethods.INVALID_HANDLE_VALUE)
                                    {
                                        return handle;
                                    }

                                    int err = Marshal.GetLastWin32Error();
                                    detail = string.Format("找到 Parsec 驱动但无法打开设备接口（错误码: {0}）", err);
                                }
                            }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(detailBuf);
                        }
                    }

                    index++;
                }

                if (string.IsNullOrEmpty(detail))
                {
                    detail = "未检测到 Parsec 虚拟显示器驱动";
                }
                return IntPtr.Zero;
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(devInfo);
            }
        }

        private static bool SendIoControl(IntPtr handle, uint ioctlCode, byte[] data, out int outValue, out int win32Error)
        {
            outValue = -1;
            win32Error = 0;

            if (handle == IntPtr.Zero || handle == NativeMethods.INVALID_HANDLE_VALUE)
            {
                return false;
            }

            byte[] inBuf = new byte[32];
            if (data != null && data.Length > 0)
            {
                int copyLen = (data.Length < inBuf.Length) ? data.Length : inBuf.Length;
                Array.Copy(data, 0, inBuf, 0, copyLen);
            }

            byte[] outBuf = new byte[4];
            IntPtr hEvent = NativeMethods.CreateEvent(IntPtr.Zero, true, false, null);
            if (hEvent == IntPtr.Zero)
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }

            try
            {
                NativeOverlapped ov = new NativeOverlapped();
                ov.EventHandle = hEvent;

                uint bytesReturned;
                bool ok = NativeMethods.DeviceIoControl(
                    handle,
                    ioctlCode,
                    inBuf,
                    (uint)inBuf.Length,
                    outBuf,
                    (uint)outBuf.Length,
                    out bytesReturned,
                    ref ov);

                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != NativeMethods.ERROR_IO_PENDING)
                    {
                        win32Error = err;
                        return false;
                    }

                    uint waitRes = NativeMethods.WaitForSingleObject(hEvent, 5000);
                    if (waitRes != NativeMethods.WAIT_OBJECT_0)
                    {
                        win32Error = Marshal.GetLastWin32Error();
                        return false;
                    }

                    if (!NativeMethods.GetOverlappedResult(handle, ref ov, out bytesReturned, false))
                    {
                        win32Error = Marshal.GetLastWin32Error();
                        return false;
                    }
                }

                outValue = BitConverter.ToInt32(outBuf, 0);
                return true;
            }
            finally
            {
                NativeMethods.CloseHandle(hEvent);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            UnplugDisplay();
        }
    }
}
