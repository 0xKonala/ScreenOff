using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenOff
{
    [DataContract]
    public sealed class AppConfig
    {
        private const string RegistryRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RegistryValueName = "ScreenOff";

        [DataMember]
        public uint HotkeyModifiers { get; set; }

        [DataMember]
        public int HotkeyVirtualKey { get; set; }

        [DataMember]
        public bool KeepAwakeDuringScreenOff { get; set; }

        [DataMember]
        public bool BlockMouseWake { get; set; }

        [DataMember]
        public bool SwallowWakeKey { get; set; }

        [DataMember]
        public bool UseVirtualDisplayMode { get; set; }

        [DataMember]
        public int DelayMs { get; set; }

        [DataMember]
        public bool StartWithWindows { get; set; }

        public AppConfig()
        {
            SetDefaults();
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            SetDefaults();
        }

        public void SetDefaults()
        {
            HotkeyModifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
            HotkeyVirtualKey = (int)Keys.O;
            KeepAwakeDuringScreenOff = true;
            BlockMouseWake = true;
            SwallowWakeKey = true;
            UseVirtualDisplayMode = true;
            DelayMs = 450;
            StartWithWindows = false;
        }

        public AppConfig Clone()
        {
            AppConfig copy = new AppConfig();
            copy.HotkeyModifiers = this.HotkeyModifiers;
            copy.HotkeyVirtualKey = this.HotkeyVirtualKey;
            copy.KeepAwakeDuringScreenOff = this.KeepAwakeDuringScreenOff;
            copy.BlockMouseWake = this.BlockMouseWake;
            copy.SwallowWakeKey = this.SwallowWakeKey;
            copy.UseVirtualDisplayMode = this.UseVirtualDisplayMode;
            copy.DelayMs = this.DelayMs;
            copy.StartWithWindows = this.StartWithWindows;
            copy.Normalize();
            return copy;
        }

        public void Normalize()
        {
            if (DelayMs < 200)
            {
                DelayMs = 200;
            }
            else if (DelayMs > 3000)
            {
                DelayMs = 3000;
            }

            if (HotkeyVirtualKey <= 0 || HotkeyVirtualKey > 255)
            {
                HotkeyModifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                HotkeyVirtualKey = (int)Keys.O;
            }
        }

        public static string GetConfigFilePath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(appData, "ScreenOff"), "config.json");
        }

        public static AppConfig Load()
        {
            AppConfig cfg = LoadFromPath(GetConfigFilePath());
            cfg.SyncReadStartupState();
            return cfg;
        }

        public static AppConfig LoadFromPath(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return new AppConfig();
                }

                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length == 0)
                {
                    return new AppConfig();
                }

                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppConfig));
                    AppConfig loaded = serializer.ReadObject(ms) as AppConfig;
                    if (loaded == null)
                    {
                        return new AppConfig();
                    }
                    loaded.Normalize();
                    return loaded;
                }
            }
            catch
            {
                return new AppConfig();
            }
        }

        public void Save()
        {
            SaveToPath(GetConfigFilePath());
        }

        public void SaveToPath(string path)
        {
            Normalize();
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppConfig));
            using (MemoryStream ms = new MemoryStream())
            {
                serializer.WriteObject(ms, this);
                File.WriteAllBytes(path, ms.ToArray());
            }
        }

        public string FormatHotkey()
        {
            return FormatHotkey(HotkeyModifiers, HotkeyVirtualKey);
        }

        public static string FormatHotkey(uint modifiers, int virtualKey)
        {
            List<string> parts = new List<string>();
            if ((modifiers & NativeMethods.MOD_CONTROL) != 0)
            {
                parts.Add("Ctrl");
            }
            if ((modifiers & NativeMethods.MOD_ALT) != 0)
            {
                parts.Add("Alt");
            }
            if ((modifiers & NativeMethods.MOD_SHIFT) != 0)
            {
                parts.Add("Shift");
            }
            if ((modifiers & NativeMethods.MOD_WIN) != 0)
            {
                parts.Add("Win");
            }

            Keys key = (Keys)virtualKey;
            parts.Add(FormatKeyName(key));
            return string.Join(" + ", parts.ToArray());
        }

        private static string FormatKeyName(Keys key)
        {
            if (key >= Keys.D0 && key <= Keys.D9)
            {
                return ((int)(key - Keys.D0)).ToString();
            }
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9)
            {
                return "Num " + ((int)(key - Keys.NumPad0)).ToString();
            }
            switch (key)
            {
                case Keys.Oemtilde: return "~";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                case Keys.OemOpenBrackets: return "[";
                case Keys.OemCloseBrackets: return "]";
                case Keys.OemPipe: return "\\";
                case Keys.OemSemicolon: return ";";
                case Keys.OemQuotes: return "'";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                case Keys.Space: return "Space";
                case Keys.Return: return "Enter";
                case Keys.Escape: return "Esc";
                default: return key.ToString();
            }
        }

        public void SyncReadStartupState()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryRunKey, false))
                {
                    if (key == null)
                    {
                        return;
                    }
                    object val = key.GetValue(RegistryValueName);
                    StartWithWindows = (val != null && !string.IsNullOrEmpty(val.ToString()));
                }
            }
            catch
            {
            }
        }

        public bool SyncStartupRegistry(string executablePath, out string error)
        {
            error = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryRunKey, true))
                {
                    if (key == null)
                    {
                        error = "无法打开当前用户的启动项注册表。";
                        return false;
                    }

                    if (StartWithWindows)
                    {
                        string quoted = string.Format("\"{0}\"", executablePath);
                        key.SetValue(RegistryValueName, quoted, RegistryValueKind.String);
                    }
                    else
                    {
                        if (key.GetValue(RegistryValueName) != null)
                        {
                            key.DeleteValue(RegistryValueName, false);
                        }
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
