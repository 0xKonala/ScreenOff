using System;

namespace ScreenOff
{
    public sealed class PowerGuard : IDisposable
    {
        private IntPtr _requestHandle = IntPtr.Zero;
        private bool _executionSet;
        private bool _systemSet;
        private bool _displaySet;
        private bool _threadStateSet;
        private bool _disposed;

        public bool IsActive
        {
            get
            {
                return _requestHandle != IntPtr.Zero || _threadStateSet;
            }
        }

        public bool HasPowerRequestHandle
        {
            get
            {
                return _requestHandle != IntPtr.Zero;
            }
        }

        public bool Acquire(string reason)
        {
            return Acquire(reason, false);
        }

        public bool Acquire(string reason, bool keepDisplayActive)
        {
            if (_disposed)
            {
                return false;
            }

            if (IsActive)
            {
                return true;
            }

            bool anySucceeded = false;

            try
            {
                NativeMethods.REASON_CONTEXT ctx = new NativeMethods.REASON_CONTEXT();
                ctx.Version = NativeMethods.POWER_REQUEST_CONTEXT_VERSION;
                ctx.Flags = NativeMethods.POWER_REQUEST_CONTEXT_SIMPLE_STRING;
                ctx.SimpleReasonString = string.IsNullOrEmpty(reason)
                    ? "ScreenOff keeping background AI tasks running while display is off"
                    : reason;

                IntPtr handle = NativeMethods.PowerCreateRequest(ref ctx);
                if (handle != IntPtr.Zero && handle != new IntPtr(-1))
                {
                    _requestHandle = handle;

                    if (NativeMethods.PowerSetRequest(_requestHandle, NativeMethods.PowerRequestType.PowerRequestExecutionRequired))
                    {
                        _executionSet = true;
                        anySucceeded = true;
                    }

                    if (NativeMethods.PowerSetRequest(_requestHandle, NativeMethods.PowerRequestType.PowerRequestSystemRequired))
                    {
                        _systemSet = true;
                        anySucceeded = true;
                    }

                    if (keepDisplayActive &&
                        NativeMethods.PowerSetRequest(_requestHandle, NativeMethods.PowerRequestType.PowerRequestDisplayRequired))
                    {
                        _displaySet = true;
                        anySucceeded = true;
                    }

                    if (!_executionSet && !_systemSet && !_displaySet)
                    {
                        NativeMethods.CloseHandle(_requestHandle);
                        _requestHandle = IntPtr.Zero;
                    }
                }
            }
            catch
            {
                SafeReleaseHandleOnly();
            }

            try
            {
                uint flags = NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED;
                if (keepDisplayActive)
                {
                    flags |= NativeMethods.ES_DISPLAY_REQUIRED;
                }

                uint prev = NativeMethods.SetThreadExecutionState(flags);
                if (prev != 0)
                {
                    _threadStateSet = true;
                    anySucceeded = true;
                }
            }
            catch
            {
            }

            return anySucceeded;
        }

        public void Release()
        {
            SafeReleaseHandleOnly();

            if (_threadStateSet)
            {
                try
                {
                    NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
                }
                catch
                {
                }
                _threadStateSet = false;
            }
        }

        private void SafeReleaseHandleOnly()
        {
            if (_requestHandle != IntPtr.Zero)
            {
                try
                {
                    if (_displaySet)
                    {
                        NativeMethods.PowerClearRequest(_requestHandle, NativeMethods.PowerRequestType.PowerRequestDisplayRequired);
                        _displaySet = false;
                    }
                    if (_executionSet)
                    {
                        NativeMethods.PowerClearRequest(_requestHandle, NativeMethods.PowerRequestType.PowerRequestExecutionRequired);
                        _executionSet = false;
                    }
                    if (_systemSet)
                    {
                        NativeMethods.PowerClearRequest(_requestHandle, NativeMethods.PowerRequestType.PowerRequestSystemRequired);
                        _systemSet = false;
                    }
                    NativeMethods.CloseHandle(_requestHandle);
                }
                catch
                {
                }
                _requestHandle = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            Release();
        }
    }
}
