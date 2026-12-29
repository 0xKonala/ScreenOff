using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace ScreenOff
{
    internal sealed class DisplaySnapshot
    {
        public NativeMethods.DISPLAYCONFIG_PATH_INFO[] ActivePaths { get; set; }
        public HashSet<string> AvailableTargetKeys { get; set; }

        public DisplaySnapshot()
        {
            ActivePaths = new NativeMethods.DISPLAYCONFIG_PATH_INFO[0];
            AvailableTargetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static class DisplayTopologyManager
    {
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        public static DisplaySnapshot CaptureSnapshot()
        {
            DisplaySnapshot snapshot = new DisplaySnapshot();

            NativeMethods.DISPLAYCONFIG_PATH_INFO[] activePaths;
            NativeMethods.DISPLAYCONFIG_MODE_INFO[] activeModes;
            if (QueryPaths(NativeMethods.QDC_ONLY_ACTIVE_PATHS, out activePaths, out activeModes))
            {
                snapshot.ActivePaths = activePaths;
            }

            NativeMethods.DISPLAYCONFIG_PATH_INFO[] allPaths;
            NativeMethods.DISPLAYCONFIG_MODE_INFO[] allModes;
            if (QueryPaths(NativeMethods.QDC_ALL_PATHS, out allPaths, out allModes))
            {
                for (int i = 0; i < allPaths.Length; i++)
                {
                    if (allPaths[i].targetInfo.targetAvailable)
                    {
                        snapshot.AvailableTargetKeys.Add(FormatTargetKey(allPaths[i].targetInfo));
                    }
                }
            }

            return snapshot;
        }

        public static bool WaitForVirtualDisplayPath(
            DisplaySnapshot before,
            int timeoutMs,
            out NativeMethods.DISPLAYCONFIG_PATH_INFO vddPath,
            out string error)
        {
            vddPath = new NativeMethods.DISPLAYCONFIG_PATH_INFO();
            error = null;

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow <= deadline)
            {
                NativeMethods.DISPLAYCONFIG_PATH_INFO[] allPaths;
                NativeMethods.DISPLAYCONFIG_MODE_INFO[] allModes;
                if (QueryPaths(NativeMethods.QDC_ALL_PATHS, out allPaths, out allModes))
                {
                    NativeMethods.DISPLAYCONFIG_PATH_INFO best = new NativeMethods.DISPLAYCONFIG_PATH_INFO();
                    bool found = false;

                    for (int i = 0; i < allPaths.Length; i++)
                    {
                        NativeMethods.DISPLAYCONFIG_PATH_INFO p = allPaths[i];
                        if (!p.targetInfo.targetAvailable)
                        {
                            continue;
                        }

                        string key = FormatTargetKey(p.targetInfo);
                        bool isNewTarget = (before != null && !before.AvailableTargetKeys.Contains(key));
                        bool isParsecName = IsParsecTarget(p);

                        if (isNewTarget || isParsecName)
                        {
                            if (!found || p.sourceInfo.id < best.sourceInfo.id)
                            {
                                best = p;
                                found = true;
                            }
                        }
                    }

                    if (found)
                    {
                        vddPath = best;
                        return true;
                    }
                }

                Thread.Sleep(100);
            }

            error = "等待虚拟显示器上线超时，未检测到可用的虚拟显示通道。";
            return false;
        }

        public static bool SwitchToVirtualDisplayOnly(NativeMethods.DISPLAYCONFIG_PATH_INFO vddPath, out string error)
        {
            error = null;

            NativeMethods.DISPLAYCONFIG_PATH_INFO[] singlePath = new NativeMethods.DISPLAYCONFIG_PATH_INFO[1];
            singlePath[0] = vddPath;
            singlePath[0].flags = NativeMethods.DISPLAYCONFIG_PATH_ACTIVE;
            singlePath[0].sourceInfo.modeInfoIdx = NativeMethods.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            singlePath[0].targetInfo.modeInfoIdx = NativeMethods.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;

            int res = NativeMethods.SetDisplayConfig(
                1,
                singlePath,
                0,
                null,
                NativeMethods.SDC_APPLY |
                NativeMethods.SDC_USE_SUPPLIED_DISPLAY_CONFIG |
                NativeMethods.SDC_ALLOW_CHANGES);

            if (res == 0)
            {
                return true;
            }

            int fallbackRes = NativeMethods.SetDisplayConfig(
                0,
                null,
                0,
                null,
                NativeMethods.SDC_APPLY | NativeMethods.SDC_TOPOLOGY_EXTERNAL);

            if (fallbackRes == 0)
            {
                return true;
            }

            error = string.Format("切换到仅虚拟屏显示失败（SetDisplayConfig 错误码: {0} / 备选错误码: {1}）。", res, fallbackRes);
            return false;
        }

        public static bool RestoreSnapshot(DisplaySnapshot snapshot, out string error)
        {
            error = null;

            if (snapshot != null && snapshot.ActivePaths != null && snapshot.ActivePaths.Length > 0)
            {
                NativeMethods.DISPLAYCONFIG_PATH_INFO[] restorePaths =
                    new NativeMethods.DISPLAYCONFIG_PATH_INFO[snapshot.ActivePaths.Length];

                for (int i = 0; i < snapshot.ActivePaths.Length; i++)
                {
                    restorePaths[i] = snapshot.ActivePaths[i];
                    restorePaths[i].flags = NativeMethods.DISPLAYCONFIG_PATH_ACTIVE;
                    restorePaths[i].sourceInfo.modeInfoIdx = NativeMethods.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                    restorePaths[i].targetInfo.modeInfoIdx = NativeMethods.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                }

                int res = NativeMethods.SetDisplayConfig(
                    (uint)restorePaths.Length,
                    restorePaths,
                    0,
                    null,
                    NativeMethods.SDC_APPLY |
                    NativeMethods.SDC_USE_SUPPLIED_DISPLAY_CONFIG |
                    NativeMethods.SDC_ALLOW_CHANGES);

                if (res == 0)
                {
                    return true;
                }
            }

            int fallbackRes = NativeMethods.SetDisplayConfig(
                0,
                null,
                0,
                null,
                NativeMethods.SDC_APPLY | NativeMethods.SDC_TOPOLOGY_INTERNAL);

            if (fallbackRes == 0)
            {
                return true;
            }

            error = string.Format("恢复原生显示器拓扑失败（错误码: {0}）。", fallbackRes);
            return false;
        }

        private static bool QueryPaths(
            uint flags,
            out NativeMethods.DISPLAYCONFIG_PATH_INFO[] paths,
            out NativeMethods.DISPLAYCONFIG_MODE_INFO[] modes)
        {
            paths = new NativeMethods.DISPLAYCONFIG_PATH_INFO[0];
            modes = new NativeMethods.DISPLAYCONFIG_MODE_INFO[0];

            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint pathCount;
                uint modeCount;
                int sizeRes = NativeMethods.GetDisplayConfigBufferSizes(flags, out pathCount, out modeCount);
                if (sizeRes != 0 || pathCount == 0)
                {
                    return false;
                }

                NativeMethods.DISPLAYCONFIG_PATH_INFO[] pArr = new NativeMethods.DISPLAYCONFIG_PATH_INFO[pathCount];
                NativeMethods.DISPLAYCONFIG_MODE_INFO[] mArr = new NativeMethods.DISPLAYCONFIG_MODE_INFO[modeCount];

                int qRes = NativeMethods.QueryDisplayConfig(
                    flags,
                    ref pathCount,
                    pArr,
                    ref modeCount,
                    mArr,
                    IntPtr.Zero);

                if (qRes == 0)
                {
                    if (pathCount < pArr.Length)
                    {
                        NativeMethods.DISPLAYCONFIG_PATH_INFO[] trimmedP = new NativeMethods.DISPLAYCONFIG_PATH_INFO[pathCount];
                        Array.Copy(pArr, trimmedP, (int)pathCount);
                        paths = trimmedP;
                    }
                    else
                    {
                        paths = pArr;
                    }

                    if (modeCount < mArr.Length)
                    {
                        NativeMethods.DISPLAYCONFIG_MODE_INFO[] trimmedM = new NativeMethods.DISPLAYCONFIG_MODE_INFO[modeCount];
                        Array.Copy(mArr, trimmedM, (int)modeCount);
                        modes = trimmedM;
                    }
                    else
                    {
                        modes = mArr;
                    }

                    return true;
                }

                if (qRes != ERROR_INSUFFICIENT_BUFFER)
                {
                    return false;
                }
            }

            return false;
        }

        private static string FormatTargetKey(NativeMethods.DISPLAYCONFIG_PATH_TARGET_INFO target)
        {
            return string.Format("{0}:{1}:{2}", target.adapterId.HighPart, target.adapterId.LowPart, target.id);
        }

        private static bool IsParsecTarget(NativeMethods.DISPLAYCONFIG_PATH_INFO path)
        {
            NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME targetName = new NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME();
            targetName.header.type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            targetName.header.size = (uint)Marshal.SizeOf(typeof(NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME));
            targetName.header.adapterId = path.targetInfo.adapterId;
            targetName.header.id = path.targetInfo.id;

            if (NativeMethods.DisplayConfigGetDeviceInfo(ref targetName) == 0)
            {
                if (ContainsParsecMarker(targetName.monitorFriendlyDeviceName) ||
                    ContainsParsecMarker(targetName.monitorDevicePath))
                {
                    return true;
                }
            }

            NativeMethods.DISPLAYCONFIG_ADAPTER_NAME adapterName = new NativeMethods.DISPLAYCONFIG_ADAPTER_NAME();
            adapterName.header.type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME;
            adapterName.header.size = (uint)Marshal.SizeOf(typeof(NativeMethods.DISPLAYCONFIG_ADAPTER_NAME));
            adapterName.header.adapterId = path.targetInfo.adapterId;

            if (NativeMethods.DisplayConfigGetDeviceInfo(ref adapterName) == 0)
            {
                if (ContainsParsecMarker(adapterName.adapterDevicePath))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsParsecMarker(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            return value.IndexOf("PSCCDD0", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   value.IndexOf("PARSEC", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
