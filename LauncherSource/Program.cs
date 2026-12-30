using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Grand Theft Auto: London Launcher")]
[assembly: AssemblyDescription("Windows 10/11 Launcher & Compatibility Manager for GTA: London 1969, London 1961, and GTA (1997)")]
[assembly: AssemblyProduct("GTA London Launcher")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace GTALondonLauncher
{
    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern bool SetProcessDPIAware();
    }

    internal class LauncherConfig
    {
        public int WrapperMode;   // 0=cnc-ddraw (Recommended), 1=DDrawCompat, 2=Windows Native
        public int DisplayMode;   // 0=Fullscreen 4:3, 1=Borderless 4:3, 2=Windowed, 3=Fullscreen Stretched
        public int RendererMode;  // 0=auto, 1=opengl, 2=direct3d9, 3=gdi
        public bool VsSync;       // false = lowest input lag
        public bool SingleCoreAffinity; // false = recommended for GTA 1 / London
        public int Language;      // 0=English, 1=French, 2=German, 3=Italian

        public LauncherConfig()
        {
            WrapperMode = 0;
            DisplayMode = 0;
            RendererMode = 0;
            VsSync = false;
            SingleCoreAffinity = false;
            Language = 0;
        }

        public static LauncherConfig Load(string iniPath)
        {
            LauncherConfig cfg = new LauncherConfig();
            if (!File.Exists(iniPath))
            {
                return cfg;
            }
            try
            {
                string[] lines = File.ReadAllLines(iniPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                    {
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    int intVal;
                    bool boolVal;
                    if (k == "WrapperMode" && int.TryParse(v, out intVal) && intVal >= 0 && intVal <= 2)
                    {
                        cfg.WrapperMode = intVal;
                    }
                    else if (k == "DisplayMode" && int.TryParse(v, out intVal) && intVal >= 0 && intVal <= 3)
                    {
                        cfg.DisplayMode = intVal;
                    }
                    else if (k == "RendererMode" && int.TryParse(v, out intVal) && intVal >= 0 && intVal <= 3)
                    {
                        cfg.RendererMode = intVal;
                    }
                    else if (k == "VsSync" && bool.TryParse(v, out boolVal))
                    {
                        cfg.VsSync = boolVal;
                    }
                    else if (k == "SingleCoreAffinity" && bool.TryParse(v, out boolVal))
                    {
                        // Migrate cleanly: ignore old v1.0 ini that lacked WrapperMode.
                        cfg.SingleCoreAffinity = boolVal;
                    }
                    else if (k == "Language" && int.TryParse(v, out intVal) && intVal >= 0 && intVal <= 3)
                    {
                        cfg.Language = intVal;
                    }
                }
                // If upgrading from v1.0 settings file (no WrapperMode key present), reset affinity to optimal false.
                bool hasWrapperKey = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Trim().StartsWith("WrapperMode="))
                    {
                        hasWrapperKey = true;
                        break;
                    }
                }
                if (!hasWrapperKey)
                {
                    cfg.WrapperMode = 0;
                    cfg.SingleCoreAffinity = false;
                }
            }
            catch
            {
            }
            return cfg;
        }

        public void Save(string iniPath)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# GTA London Launcher Settings (v1.1)");
                sb.AppendLine("WrapperMode=" + WrapperMode);
                sb.AppendLine("DisplayMode=" + DisplayMode);
                sb.AppendLine("RendererMode=" + RendererMode);
                sb.AppendLine("VsSync=" + VsSync);
                sb.AppendLine("SingleCoreAffinity=" + SingleCoreAffinity);
                sb.AppendLine("Language=" + Language);
                File.WriteAllText(iniPath, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
            }
        }
    }

    internal static class GameSetup
    {
        private const string VirtualStoreBase = @"Software\Classes\VirtualStore\MACHINE\SOFTWARE\WOW6432Node\DMA Design\Grand Theft Auto";
        private const string HklmWow64Base = @"SOFTWARE\WOW6432Node\DMA Design\Grand Theft Auto";
        private const string HklmNativeBase = @"SOFTWARE\DMA Design\Grand Theft Auto";
        private const string AppCompatLayersPath = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

        private static readonly int[] DefaultControls = new int[]
        {
            0x000000cb, // Control 0: Left
            0x000000cd, // Control 1: Right
            0x000000c8, // Control 2: Up
            0x000000d0, // Control 3: Down
            0x00000039, // Control 4: Space (Handbrake/Jump)
            0x0000001c, // Control 5: Enter (Enter/Exit Vehicle)
            0x0000001d, // Control 6: Left Ctrl (Fire)
            0x0000002d, // Control 7: X (Next Weapon)
            0x0000002c, // Control 8: Z (Previous Weapon)
            0x0000000f  // Control 9: Tab (Special / Horn)
        };

        public static bool IsAdministrator()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(id);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsDirectPlayEnabled()
        {
            try
            {
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string wow64Path = Path.Combine(winDir, "SysWOW64", "dplayx.dll");
                string sys32Path = Path.Combine(winDir, "System32", "dplayx.dll");
                string target = File.Exists(wow64Path) ? wow64Path : sys32Path;
                if (!File.Exists(target))
                {
                    return false;
                }
                FileInfo fi = new FileInfo(target);
                return fi.Length > 32768;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsSystemRegistryConfigured()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(Environment.Is64BitOperatingSystem ? HklmWow64Base : HklmNativeBase, false))
                {
                    return key != null && key.GetValue("Installed") != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsVirtualStoreRegistryConfigured()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(VirtualStoreBase, false))
                {
                    return key != null && key.GetValue("Installed") != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static int ReadSavedLanguage(int fallback)
        {
            int val;
            if (TryReadLanguage(Registry.CurrentUser, VirtualStoreBase, out val))
            {
                return val;
            }
            if (TryReadLanguage(Registry.LocalMachine, Environment.Is64BitOperatingSystem ? HklmWow64Base : HklmNativeBase, out val))
            {
                return val;
            }
            return fallback;
        }

        private static bool TryReadLanguage(RegistryKey root, string subKey, out int language)
        {
            language = 0;
            try
            {
                using (RegistryKey key = root.OpenSubKey(subKey, false))
                {
                    if (key != null)
                    {
                        object obj = key.GetValue("Language");
                        if (obj is int)
                        {
                            int v = (int)obj;
                            if (v >= 0 && v <= 3)
                            {
                                language = v;
                                return true;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        public static void EnsureRegistryDefaults(int language, bool forceResetControls, bool writeHklmIfAdmin)
        {
            WriteGameRegistryTree(Registry.CurrentUser, VirtualStoreBase, language, forceResetControls);

            if (writeHklmIfAdmin && IsAdministrator())
            {
                string hklmPath = Environment.Is64BitOperatingSystem ? HklmWow64Base : HklmNativeBase;
                WriteGameRegistryTree(Registry.LocalMachine, hklmPath, language, forceResetControls);
            }
        }

        public static void UpdateLanguageOnly(int language)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(VirtualStoreBase))
                {
                    if (key != null)
                    {
                        key.SetValue("Language", language, RegistryValueKind.DWord);
                    }
                }
            }
            catch
            {
            }

            if (IsAdministrator())
            {
                try
                {
                    string hklmPath = Environment.Is64BitOperatingSystem ? HklmWow64Base : HklmNativeBase;
                    using (RegistryKey key = Registry.LocalMachine.CreateSubKey(hklmPath))
                    {
                        if (key != null)
                        {
                            key.SetValue("Language", language, RegistryValueKind.DWord);
                        }
                    }
                }
                catch
                {
                }
            }
        }

        private static void WriteGameRegistryTree(RegistryKey root, string basePath, int language, bool forceResetControls)
        {
            using (RegistryKey baseKey = root.CreateSubKey(basePath))
            {
                if (baseKey == null)
                {
                    return;
                }
                if (baseKey.GetValue("Path") == null)
                {
                    baseKey.SetValue("Path", ".", RegistryValueKind.String);
                }
                if (baseKey.GetValue("Installed") == null)
                {
                    baseKey.SetValue("Installed", 1, RegistryValueKind.DWord);
                }
                if (baseKey.GetValue("Language") == null || forceResetControls)
                {
                    baseKey.SetValue("Language", language, RegistryValueKind.DWord);
                }
            }

            using (RegistryKey verKey = root.CreateSubKey(basePath + @"\1.00.000"))
            {
            }

            using (RegistryKey ctrlKey = root.CreateSubKey(basePath + @"\Controls"))
            {
                if (ctrlKey == null)
                {
                    return;
                }
                for (int i = 0; i < DefaultControls.Length; i++)
                {
                    string name = "Control " + i;
                    if (forceResetControls || ctrlKey.GetValue(name) == null)
                    {
                        ctrlKey.SetValue(name, DefaultControls[i], RegistryValueKind.DWord);
                    }
                }
            }
        }

        public static string GetRendererName(int rendererMode)
        {
            if (rendererMode == 1) return "opengl";
            if (rendererMode == 2) return "direct3d9";
            if (rendererMode == 3) return "gdi";
            return "auto";
        }

        public static string ApplyGraphicsWrapper(string baseDir, string gtawinDir, LauncherConfig cfg)
        {
            string wrappersDir = Path.Combine(baseDir, "Wrappers");
            string dstDdraw = Path.Combine(gtawinDir, "ddraw.dll");
            string dstIni = Path.Combine(gtawinDir, "ddraw.ini");
            string dstCfgExe = Path.Combine(gtawinDir, "cnc-ddraw config.exe");

            if (cfg.WrapperMode == 0)
            {
                // cnc-ddraw
                string cncDir = Path.Combine(wrappersDir, "cnc-ddraw");
                string srcDll = Path.Combine(cncDir, "ddraw.dll");
                string srcIni = Path.Combine(cncDir, "ddraw.ini");
                string srcCfg = Path.Combine(cncDir, "cnc-ddraw config.exe");

                if (!File.Exists(srcDll))
                {
                    return "cnc-ddraw missing in Wrappers\\cnc-ddraw";
                }

                CopyFileIfDifferent(srcDll, dstDdraw);
                if (!File.Exists(dstIni) && File.Exists(srcIni))
                {
                    File.Copy(srcIni, dstIni, true);
                }
                if (File.Exists(srcCfg) && !File.Exists(dstCfgExe))
                {
                    File.Copy(srcCfg, dstCfgExe, true);
                }
                string srcShaders = Path.Combine(cncDir, "Shaders");
                string dstShaders = Path.Combine(gtawinDir, "Shaders");
                if (Directory.Exists(srcShaders) && !Directory.Exists(dstShaders))
                {
                    CopyDirectoryRecursive(srcShaders, dstShaders);
                }

                UpdateCncDdrawIni(dstIni, cfg);
                ApplyCompatLayers(gtawinDir, false);
                return "cnc-ddraw active (" + GetRendererName(cfg.RendererMode) + ", smooth GPU mode)";
            }
            else if (cfg.WrapperMode == 1)
            {
                // DDrawCompat
                string ddcDll = Path.Combine(wrappersDir, "DDrawCompat", "ddraw.dll");
                if (!File.Exists(ddcDll))
                {
                    return "DDrawCompat missing in Wrappers\\DDrawCompat";
                }
                CopyFileIfDifferent(ddcDll, dstDdraw);
                ApplyCompatLayers(gtawinDir, false);
                return "DDrawCompat active (native DirectDraw hook)";
            }
            else
            {
                // Windows Native (remove wrapper ddraw.dll)
                if (File.Exists(dstDdraw))
                {
                    try { File.Delete(dstDdraw); } catch { }
                }
                ApplyCompatLayers(gtawinDir, true);
                return "Windows Native DirectDraw (legacy shims)";
            }
        }

        private static void CopyDirectoryRecursive(string srcDir, string dstDir)
        {
            Directory.CreateDirectory(dstDir);
            string[] files = Directory.GetFiles(srcDir);
            for (int i = 0; i < files.Length; i++)
            {
                string destFile = Path.Combine(dstDir, Path.GetFileName(files[i]));
                File.Copy(files[i], destFile, true);
            }
            string[] dirs = Directory.GetDirectories(srcDir);
            for (int i = 0; i < dirs.Length; i++)
            {
                string destSub = Path.Combine(dstDir, Path.GetFileName(dirs[i]));
                CopyDirectoryRecursive(dirs[i], destSub);
            }
        }

        private static void CopyFileIfDifferent(string src, string dst)
        {
            if (File.Exists(dst))
            {
                FileInfo sfi = new FileInfo(src);
                FileInfo dfi = new FileInfo(dst);
                if (sfi.Length == dfi.Length && sfi.LastWriteTimeUtc == dfi.LastWriteTimeUtc)
                {
                    return;
                }
            }
            File.Copy(src, dst, true);
        }

        private static void UpdateCncDdrawIni(string iniPath, LauncherConfig cfg)
        {
            if (!File.Exists(iniPath))
            {
                return;
            }

            bool fullscreen = (cfg.DisplayMode == 0 || cfg.DisplayMode == 1 || cfg.DisplayMode == 3);
            bool windowed = (cfg.DisplayMode == 1 || cfg.DisplayMode == 2);
            bool maintas = (cfg.DisplayMode != 3);
            string renderer = GetRendererName(cfg.RendererMode);

            string[] lines = File.ReadAllLines(iniPath);
            List<string> output = new List<string>(lines.Length + 6);
            string section = "";
            bool hasGtawinSection = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();
                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    section = trimmed.ToLowerInvariant();
                    if (section == "[gtawin]")
                    {
                        hasGtawinSection = true;
                    }
                    output.Add(line);
                    continue;
                }

                if (section == "[ddraw]")
                {
                    if (trimmed.StartsWith("fullscreen="))
                    {
                        output.Add("fullscreen=" + (fullscreen ? "true" : "false"));
                        continue;
                    }
                    if (trimmed.StartsWith("windowed="))
                    {
                        output.Add("windowed=" + (windowed ? "true" : "false"));
                        continue;
                    }
                    if (trimmed.StartsWith("maintas="))
                    {
                        output.Add("maintas=" + (maintas ? "true" : "false"));
                        continue;
                    }
                    if (trimmed.StartsWith("renderer="))
                    {
                        output.Add("renderer=" + renderer);
                        continue;
                    }
                    if (trimmed.StartsWith("vsync="))
                    {
                        output.Add("vsync=" + (cfg.VsSync ? "true" : "false"));
                        continue;
                    }
                    if (trimmed.StartsWith("singlecpu="))
                    {
                        output.Add("singlecpu=" + (cfg.SingleCoreAffinity ? "true" : "false"));
                        continue;
                    }
                    if (trimmed.StartsWith("no_compat_warning="))
                    {
                        output.Add("no_compat_warning=true");
                        continue;
                    }
                }
                else if (section == "[gta_uk]" || section == "[gta_61]" || section == "[grand theft auto]" || section == "[gtawin]")
                {
                    if (trimmed.StartsWith("singlecpu="))
                    {
                        output.Add("singlecpu=" + (cfg.SingleCoreAffinity ? "true" : "false"));
                        continue;
                    }
                }

                output.Add(line);
            }

            if (!hasGtawinSection)
            {
                output.Add("");
                output.Add("; Grand Theft Auto (gtawin.exe)");
                output.Add("[gtawin]");
                output.Add("singlecpu=" + (cfg.SingleCoreAffinity ? "true" : "false"));
            }

            File.WriteAllLines(iniPath, output.ToArray(), Encoding.ASCII);
        }

        public static void ApplyCompatLayers(string gtawinDir, bool enableLegacyShims)
        {
            string[] gameExes = new string[] { "gta_uk.exe", "GTA_61.exe", "gtawin.exe" };

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AppCompatLayersPath))
            {
                if (key == null)
                {
                    return;
                }
                for (int i = 0; i < gameExes.Length; i++)
                {
                    string fullPath = Path.GetFullPath(Path.Combine(gtawinDir, gameExes[i]));
                    if (enableLegacyShims)
                    {
                        key.SetValue(fullPath, "~ DWM8And16BitMitigation 16BITCOLOR HIGHDPIAWARE DISABLEDXMAXIMIZEDWINDOWEDMODE", RegistryValueKind.String);
                    }
                    else
                    {
                        // Clear conflicting shims so cnc-ddraw / DDrawCompat can hook DirectDraw cleanly at full speed.
                        if (key.GetValue(fullPath) != null)
                        {
                            key.DeleteValue(fullPath, false);
                        }
                    }
                }

                string settingsPath = Path.GetFullPath(Path.Combine(gtawinDir, "SETTINGS.EXE"));
                key.SetValue(settingsPath, "~ HIGHDPIAWARE", RegistryValueKind.String);
            }
        }

        public static int SyncMusicWrapper(string baseDir, string gtawinDir)
        {
            string musicDir = Path.Combine(gtawinDir, "Music");
            if (!Directory.Exists(musicDir))
            {
                try { Directory.CreateDirectory(musicDir); } catch { }
            }

            int oggCount = 0;
            try
            {
                string[] files = Directory.GetFiles(musicDir, "*.ogg");
                oggCount = files.Length;
            }
            catch
            {
            }

            string dstWinmm = Path.Combine(gtawinDir, "winmm.dll");
            string dstWinmmIni = Path.Combine(gtawinDir, "winmm.ini");
            string srcDir = Path.Combine(baseDir, "Wrappers", "ogg-winmm");
            string srcWinmm = Path.Combine(srcDir, "winmm.dll");
            string srcWinmmIni = Path.Combine(srcDir, "winmm.ini");

            if (oggCount > 0 && File.Exists(srcWinmm))
            {
                try
                {
                    CopyFileIfDifferent(srcWinmm, dstWinmm);
                    if (File.Exists(srcWinmmIni) && !File.Exists(dstWinmmIni))
                    {
                        File.Copy(srcWinmmIni, dstWinmmIni, true);
                    }
                }
                catch
                {
                }
            }
            else
            {
                // Keep winmm.dll out of gtawin when no .ogg tracks exist so native Windows audio is untouched.
                if (File.Exists(dstWinmm))
                {
                    try { File.Delete(dstWinmm); } catch { }
                }
            }

            return oggCount;
        }

        public static int RunElevatedAdminSetup(int language)
        {
            if (!IsAdministrator())
            {
                return 5;
            }

            EnsureRegistryDefaults(language, false, true);

            if (!IsDirectPlayEnabled())
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "dism.exe");
                psi.Arguments = "/Online /Enable-Feature /FeatureName:DirectPlay /All /NoRestart";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = false;
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit();
                        return p.ExitCode;
                    }
                }
            }

            return 0;
        }
    }

    internal class GameEntry
    {
        public string Title;
        public string Subtitle;
        public string ExeName;
        public Color AccentColor;
        public bool IsGame;

        public GameEntry(string title, string subtitle, string exeName, Color accentColor, bool isGame)
        {
            Title = title;
            Subtitle = subtitle;
            ExeName = exeName;
            AccentColor = accentColor;
            IsGame = isGame;
        }
    }

    internal class LauncherForm : Form
    {
        private readonly string _baseDir;
        private readonly string _gtawinDir;
        private readonly string _iniPath;
        private readonly LauncherConfig _config;
        private readonly List<GameEntry> _entries;

        private ComboBox _cmbWrapper;
        private ComboBox _cmbDisplay;
        private ComboBox _cmbRenderer;
        private ComboBox _cmbLanguage;
        private CheckBox _chkVsync;
        private CheckBox _chkSingleCore;

        private Label _lblWrapperStatus;
        private Label _lblDirectPlayStatus;
        private Label _lblMusicStatus;
        private Label _lblFooterStatus;
        private Button _btnAdminSetup;
        private Button _btnCncConfig;
        private bool _loadingUi;

        // Palette
        private static readonly Color BgDark = Color.FromArgb(20, 22, 27);
        private static readonly Color CardBg = Color.FromArgb(30, 34, 42);
        private static readonly Color CardHover = Color.FromArgb(40, 46, 58);
        private static readonly Color BorderSubtle = Color.FromArgb(52, 58, 72);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(164, 172, 188);
        private static readonly Color GoldAccent = Color.FromArgb(224, 182, 68);
        private static readonly Color UkRed = Color.FromArgb(200, 35, 51);
        private static readonly Color UkBlue = Color.FromArgb(38, 92, 178);
        private static readonly Color StatusOk = Color.FromArgb(88, 206, 132);
        private static readonly Color StatusWarn = Color.FromArgb(240, 180, 60);
        private static readonly Color StatusErr = Color.FromArgb(232, 92, 92);

        public LauncherForm(string baseDir)
        {
            _baseDir = baseDir;
            _gtawinDir = Path.Combine(_baseDir, "Data", "gtawin");
            _iniPath = Path.Combine(_baseDir, "launcher_settings.ini");
            _config = LauncherConfig.Load(_iniPath);
            _config.Language = GameSetup.ReadSavedLanguage(_config.Language);

            _entries = new List<GameEntry>();
            _entries.Add(new GameEntry(
                "Grand Theft Auto: London 1969",
                "Mission Pack #1  •  1960s Swinging London  (gta_uk.exe)",
                "gta_uk.exe",
                UkRed,
                true));
            _entries.Add(new GameEntry(
                "Grand Theft Auto: London 1961",
                "Mission Pack #2  •  Prequel + Manchester  (GTA_61.exe)",
                "GTA_61.exe",
                UkBlue,
                true));
            _entries.Add(new GameEntry(
                "Grand Theft Auto (1997)",
                "Original Classic  •  Liberty City, San Andreas, Vice City  (gtawin.exe)",
                "gtawin.exe",
                GoldAccent,
                true));
            _entries.Add(new GameEntry(
                "Game Settings & Controls",
                "Configure keyboard bindings, sound & display options  (SETTINGS.EXE)",
                "SETTINGS.EXE",
                Color.FromArgb(110, 124, 148),
                false));

            SuspendLayout();
            InitializeWindow();
            BuildLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
            ApplyInitialSetup();
            RefreshStatuses();
        }

        private void InitializeWindow()
        {
            Text = "Grand Theft Auto: London — Windows 11 Launcher";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = BgDark;
            ForeColor = TextPrimary;
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            ClientSize = new Size(760, 720);
            DoubleBuffered = true;

            try
            {
                Icon selfIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (selfIcon != null)
                {
                    Icon = selfIcon;
                }
            }
            catch
            {
            }
        }

        private void BuildLayout()
        {
            _loadingUi = true;

            // Header Banner
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 86;
            header.BackColor = Color.FromArgb(24, 27, 34);
            header.Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                int w = header.Width;
                using (SolidBrush brBlue = new SolidBrush(UkBlue))
                using (SolidBrush brRed = new SolidBrush(UkRed))
                using (SolidBrush brGold = new SolidBrush(GoldAccent))
                using (Pen borderPen = new Pen(BorderSubtle))
                {
                    g.FillRectangle(brBlue, 0, 0, w / 3, 4);
                    g.FillRectangle(brRed, w / 3, 0, w / 3, 4);
                    g.FillRectangle(brGold, (w / 3) * 2, 0, w - (w / 3) * 2, 4);
                    g.DrawLine(borderPen, 0, header.Height - 1, w, header.Height - 1);
                }
            };

            PictureBox headerIcon = new PictureBox();
            headerIcon.Location = new Point(22, 22);
            headerIcon.Size = new Size(44, 44);
            headerIcon.SizeMode = PictureBoxSizeMode.Zoom;
            headerIcon.BackColor = Color.Transparent;
            headerIcon.Image = CreateLondonBadgeBitmap(64, "69", UkRed, UkBlue, GoldAccent);
            header.Controls.Add(headerIcon);

            Label lblTitle = new Label();
            lblTitle.UseMnemonic = false;
            lblTitle.Text = "GRAND THEFT AUTO: LONDON";
            lblTitle.Font = new Font("Segoe UI", 16.5F, FontStyle.Bold);
            lblTitle.ForeColor = TextPrimary;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(78, 16);
            header.Controls.Add(lblTitle);

            Label lblSub = new Label();
            lblSub.UseMnemonic = false;
            lblSub.Text = "1969  •  1961  •  Classic GTA (1997)  —  Windows 11 Smooth Renderer Launcher";
            lblSub.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            lblSub.ForeColor = GoldAccent;
            lblSub.AutoSize = true;
            lblSub.Location = new Point(80, 48);
            header.Controls.Add(lblSub);

            Controls.Add(header);

            // Launch Section Label
            Label lblLaunchHeader = new Label();
            lblLaunchHeader.UseMnemonic = false;
            lblLaunchHeader.Text = "SELECT GAME OR TOOL TO LAUNCH";
            lblLaunchHeader.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            lblLaunchHeader.ForeColor = TextMuted;
            lblLaunchHeader.AutoSize = true;
            lblLaunchHeader.Location = new Point(24, 100);
            Controls.Add(lblLaunchHeader);

            // Game Cards
            int y = 122;
            for (int i = 0; i < _entries.Count; i++)
            {
                Panel card = CreateGameCard(_entries[i], y);
                Controls.Add(card);
                y += 66;
            }

            // Performance, Graphics & Audio Panel
            int panelTop = y + 8;
            Panel setupPanel = new Panel();
            setupPanel.Location = new Point(24, panelTop);
            setupPanel.Size = new Size(712, 260);
            setupPanel.BackColor = CardBg;
            setupPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(BorderSubtle))
                {
                    e.Graphics.DrawRectangle(p, 0, 0, setupPanel.Width - 1, setupPanel.Height - 1);
                }
            };

            Label lblSetupTitle = new Label();
            lblSetupTitle.UseMnemonic = false;
            lblSetupTitle.Text = "GRAPHICS ACCELERATION & PERFORMANCE (FIXES WINDOWS 11 LAG)";
            lblSetupTitle.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            lblSetupTitle.ForeColor = GoldAccent;
            lblSetupTitle.AutoSize = true;
            lblSetupTitle.Location = new Point(16, 12);
            setupPanel.Controls.Add(lblSetupTitle);

            // Left Column: DirectDraw Wrapper & Display Options
            Label lblWrap = new Label();
            lblWrap.UseMnemonic = false;
            lblWrap.Text = "DirectDraw Wrapper:";
            lblWrap.ForeColor = TextMuted;
            lblWrap.AutoSize = true;
            lblWrap.Location = new Point(16, 38);
            setupPanel.Controls.Add(lblWrap);

            _cmbWrapper = new ComboBox();
            _cmbWrapper.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbWrapper.Location = new Point(16, 58);
            _cmbWrapper.Size = new Size(334, 26);
            _cmbWrapper.Items.Add("cnc-ddraw (Recommended — GPU, Zero Lag)");
            _cmbWrapper.Items.Add("DDrawCompat (Alternative — Native Hook)");
            _cmbWrapper.Items.Add("Windows Native (Legacy Shims)");
            _cmbWrapper.SelectedIndex = _config.WrapperMode;
            _cmbWrapper.SelectedIndexChanged += OnOptionChanged;
            setupPanel.Controls.Add(_cmbWrapper);

            Label lblDisp = new Label();
            lblDisp.UseMnemonic = false;
            lblDisp.Text = "Display Mode (cnc-ddraw):";
            lblDisp.ForeColor = TextMuted;
            lblDisp.AutoSize = true;
            lblDisp.Location = new Point(16, 90);
            setupPanel.Controls.Add(lblDisp);

            _cmbDisplay = new ComboBox();
            _cmbDisplay.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbDisplay.Location = new Point(16, 110);
            _cmbDisplay.Size = new Size(204, 26);
            _cmbDisplay.Items.Add("Fullscreen (4:3 Ratio)");
            _cmbDisplay.Items.Add("Borderless Fullscreen (4:3)");
            _cmbDisplay.Items.Add("Windowed (Resizable)");
            _cmbDisplay.Items.Add("Fullscreen Stretched");
            _cmbDisplay.SelectedIndex = _config.DisplayMode;
            _cmbDisplay.SelectedIndexChanged += OnOptionChanged;
            setupPanel.Controls.Add(_cmbDisplay);

            Label lblRend = new Label();
            lblRend.UseMnemonic = false;
            lblRend.Text = "Backend:";
            lblRend.ForeColor = TextMuted;
            lblRend.AutoSize = true;
            lblRend.Location = new Point(228, 90);
            setupPanel.Controls.Add(lblRend);

            _cmbRenderer = new ComboBox();
            _cmbRenderer.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbRenderer.Location = new Point(228, 110);
            _cmbRenderer.Size = new Size(122, 26);
            _cmbRenderer.Items.Add("Auto (GPU)");
            _cmbRenderer.Items.Add("OpenGL");
            _cmbRenderer.Items.Add("Direct3D 9");
            _cmbRenderer.Items.Add("GDI");
            _cmbRenderer.SelectedIndex = _config.RendererMode;
            _cmbRenderer.SelectedIndexChanged += OnOptionChanged;
            setupPanel.Controls.Add(_cmbRenderer);

            _chkVsync = CreateCheckBox("Enable VSync (reduces tearing, slight latency)", 16, 144, _config.VsSync);
            _chkSingleCore = CreateCheckBox("Force Single CPU Core (keep OFF for GTA London)", 16, 170, _config.SingleCoreAffinity);
            setupPanel.Controls.Add(_chkVsync);
            setupPanel.Controls.Add(_chkSingleCore);

            // Language + cnc-ddraw Config
            Label lblLang = new Label();
            lblLang.UseMnemonic = false;
            lblLang.Text = "Language:";
            lblLang.ForeColor = TextMuted;
            lblLang.AutoSize = true;
            lblLang.Location = new Point(16, 204);
            setupPanel.Controls.Add(lblLang);

            _cmbLanguage = new ComboBox();
            _cmbLanguage.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbLanguage.Location = new Point(88, 200);
            _cmbLanguage.Size = new Size(116, 24);
            _cmbLanguage.Items.Add("English");
            _cmbLanguage.Items.Add("French");
            _cmbLanguage.Items.Add("German");
            _cmbLanguage.Items.Add("Italian");
            _cmbLanguage.SelectedIndex = _config.Language;
            _cmbLanguage.SelectedIndexChanged += OnLanguageChanged;
            setupPanel.Controls.Add(_cmbLanguage);

            _btnCncConfig = CreateFlatButton("cnc-ddraw Config", 214, 198, 136, 28, Color.FromArgb(46, 52, 64));
            _btnCncConfig.Click += OnOpenCncConfigClick;
            setupPanel.Controls.Add(_btnCncConfig);

            // Right Column: Live Status + Music & Tools
            Panel divider = new Panel();
            divider.Location = new Point(366, 36);
            divider.Size = new Size(1, 208);
            divider.BackColor = BorderSubtle;
            setupPanel.Controls.Add(divider);

            Label lblEnvHeader = new Label();
            lblEnvHeader.UseMnemonic = false;
            lblEnvHeader.Text = "SYSTEM & AUDIO STATUS";
            lblEnvHeader.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            lblEnvHeader.ForeColor = TextMuted;
            lblEnvHeader.AutoSize = true;
            lblEnvHeader.Location = new Point(382, 36);
            setupPanel.Controls.Add(lblEnvHeader);

            _lblWrapperStatus = new Label();
            _lblWrapperStatus.UseMnemonic = false;
            _lblWrapperStatus.AutoSize = true;
            _lblWrapperStatus.Location = new Point(382, 60);
            setupPanel.Controls.Add(_lblWrapperStatus);

            _lblDirectPlayStatus = new Label();
            _lblDirectPlayStatus.UseMnemonic = false;
            _lblDirectPlayStatus.AutoSize = true;
            _lblDirectPlayStatus.Location = new Point(382, 82);
            setupPanel.Controls.Add(_lblDirectPlayStatus);

            _lblMusicStatus = new Label();
            _lblMusicStatus.UseMnemonic = false;
            _lblMusicStatus.AutoSize = true;
            _lblMusicStatus.MaximumSize = new Size(316, 40);
            _lblMusicStatus.Location = new Point(382, 104);
            setupPanel.Controls.Add(_lblMusicStatus);

            Button btnMusicFolder = CreateFlatButton("Open Music Folder (Add Track02.ogg+)", 382, 146, 314, 30, Color.FromArgb(42, 82, 148));
            btnMusicFolder.Click += OnOpenMusicFolderClick;
            setupPanel.Controls.Add(btnMusicFolder);

            _btnAdminSetup = CreateFlatButton("Sync System Registry / DirectPlay (Admin)", 382, 182, 314, 28, Color.FromArgb(46, 52, 64));
            _btnAdminSetup.Click += OnAdminSetupClick;
            setupPanel.Controls.Add(_btnAdminSetup);

            Button btnOpenFolder = CreateFlatButton("Open Game Folder", 382, 216, 152, 28, Color.FromArgb(46, 52, 64));
            btnOpenFolder.Click += delegate(object s, EventArgs e)
            {
                try { Process.Start("explorer.exe", _baseDir); } catch { }
            };
            setupPanel.Controls.Add(btnOpenFolder);

            Button btnResetControls = CreateFlatButton("Reset Controls", 544, 216, 152, 28, Color.FromArgb(46, 52, 64));
            btnResetControls.Click += OnResetControlsClick;
            setupPanel.Controls.Add(btnResetControls);

            Controls.Add(setupPanel);

            // Footer Tips & Status Bar
            Label lblTips = new Label();
            lblTips.UseMnemonic = false;
            lblTips.Text = "Hotkeys:   Alt+Enter = Windowed / Fullscreen   •   F8 = Frame Limiter   •   F11 = In-Game Resolution";
            lblTips.Font = new Font("Segoe UI", 8.75F, FontStyle.Regular);
            lblTips.ForeColor = GoldAccent;
            lblTips.AutoSize = true;
            lblTips.Location = new Point(24, panelTop + 268);
            Controls.Add(lblTips);

            _lblFooterStatus = new Label();
            _lblFooterStatus.UseMnemonic = false;
            _lblFooterStatus.Text = "Ready — cnc-ddraw GPU renderer active (conflicting Windows shims cleared).";
            _lblFooterStatus.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);
            _lblFooterStatus.ForeColor = TextMuted;
            _lblFooterStatus.AutoSize = true;
            _lblFooterStatus.Location = new Point(24, panelTop + 292);
            Controls.Add(_lblFooterStatus);

            _loadingUi = false;
        }

        private Panel CreateGameCard(GameEntry entry, int top)
        {
            string exePath = Path.Combine(_gtawinDir, entry.ExeName);
            bool exists = File.Exists(exePath);

            Panel card = new Panel();
            card.Location = new Point(24, top);
            card.Size = new Size(712, 58);
            card.BackColor = CardBg;
            card.Cursor = exists ? Cursors.Hand : Cursors.Default;

            card.Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                using (SolidBrush stripe = new SolidBrush(exists ? entry.AccentColor : Color.FromArgb(90, 90, 96)))
                using (Pen border = new Pen(BorderSubtle))
                {
                    g.FillRectangle(stripe, 0, 0, 5, card.Height);
                    g.DrawRectangle(border, 0, 0, card.Width - 1, card.Height - 1);
                }
            };

            PictureBox pb = new PictureBox();
            pb.Location = new Point(16, 13);
            pb.Size = new Size(32, 32);
            pb.SizeMode = PictureBoxSizeMode.Zoom;
            pb.BackColor = Color.Transparent;
            if (string.Equals(entry.ExeName, "gta_uk.exe", StringComparison.OrdinalIgnoreCase))
            {
                pb.Image = CreateLondonBadgeBitmap(48, "69", UkRed, UkBlue, GoldAccent);
            }
            else if (string.Equals(entry.ExeName, "GTA_61.exe", StringComparison.OrdinalIgnoreCase))
            {
                pb.Image = CreateLondonBadgeBitmap(48, "61", UkBlue, UkRed, GoldAccent);
            }
            else if (exists)
            {
                try
                {
                    Icon ic = Icon.ExtractAssociatedIcon(exePath);
                    if (ic != null)
                    {
                        pb.Image = ic.ToBitmap();
                    }
                }
                catch
                {
                }
            }
            card.Controls.Add(pb);

            Label lblName = new Label();
            lblName.UseMnemonic = false;
            lblName.Text = entry.Title;
            lblName.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            lblName.ForeColor = exists ? TextPrimary : TextMuted;
            lblName.AutoSize = true;
            lblName.Location = new Point(60, 9);
            lblName.BackColor = Color.Transparent;
            card.Controls.Add(lblName);

            Label lblDesc = new Label();
            lblDesc.UseMnemonic = false;
            lblDesc.Text = exists ? entry.Subtitle : ("Missing file: Data\\gtawin\\" + entry.ExeName);
            lblDesc.Font = new Font("Segoe UI", 8.75F, FontStyle.Regular);
            lblDesc.ForeColor = exists ? TextMuted : StatusErr;
            lblDesc.AutoSize = true;
            lblDesc.Location = new Point(60, 32);
            lblDesc.BackColor = Color.Transparent;
            card.Controls.Add(lblDesc);

            Button btnLaunch = CreateFlatButton(entry.IsGame ? "PLAY" : "OPEN", 596, 13, 100, 32, exists ? entry.AccentColor : Color.FromArgb(64, 68, 76));
            btnLaunch.Enabled = exists;
            btnLaunch.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnLaunch.Click += delegate(object s, EventArgs e)
            {
                LaunchEntry(entry);
            };
            card.Controls.Add(btnLaunch);

            if (exists)
            {
                EventHandler enterHandler = delegate(object s, EventArgs e) { card.BackColor = CardHover; };
                EventHandler leaveHandler = delegate(object s, EventArgs e)
                {
                    if (!card.ClientRectangle.Contains(card.PointToClient(Cursor.Position)))
                    {
                        card.BackColor = CardBg;
                    }
                };
                EventHandler clickHandler = delegate(object s, EventArgs e) { LaunchEntry(entry); };

                card.MouseEnter += enterHandler;
                card.MouseLeave += leaveHandler;
                card.Click += clickHandler;
                pb.MouseEnter += enterHandler;
                pb.MouseLeave += leaveHandler;
                pb.Click += clickHandler;
                lblName.MouseEnter += enterHandler;
                lblName.MouseLeave += leaveHandler;
                lblName.Click += clickHandler;
                lblDesc.MouseEnter += enterHandler;
                lblDesc.MouseLeave += leaveHandler;
                lblDesc.Click += clickHandler;
                btnLaunch.MouseEnter += enterHandler;
                btnLaunch.MouseLeave += leaveHandler;
            }

            return card;
        }

        private static Bitmap CreateLondonBadgeBitmap(int size, string yearText, Color primary, Color secondary, Color gold)
        {
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                int pad = Math.Max(1, size / 24);
                Rectangle rect = new Rectangle(pad, pad, size - pad * 2, size - pad * 2);

                using (SolidBrush bg = new SolidBrush(secondary))
                using (Pen diagWhite = new Pen(Color.FromArgb(215, 242, 244, 248), Math.Max(2f, size * 0.14f)))
                using (Pen diagRed = new Pen(primary, Math.Max(1.5f, size * 0.08f)))
                using (Pen crossWhite = new Pen(Color.FromArgb(230, 242, 244, 248), Math.Max(3f, size * 0.22f)))
                using (Pen crossRed = new Pen(primary, Math.Max(2f, size * 0.13f)))
                using (SolidBrush darkShade = new SolidBrush(Color.FromArgb(145, 16, 18, 24)))
                using (Pen goldBorder = new Pen(gold, Math.Max(2f, size * 0.06f)))
                {
                    g.FillRectangle(bg, rect);
                    g.DrawLine(diagWhite, rect.Left, rect.Top, rect.Right, rect.Bottom);
                    g.DrawLine(diagWhite, rect.Right, rect.Top, rect.Left, rect.Bottom);
                    g.DrawLine(diagRed, rect.Left, rect.Top, rect.Right, rect.Bottom);
                    g.DrawLine(diagRed, rect.Right, rect.Top, rect.Left, rect.Bottom);
                    int cx = rect.Left + rect.Width / 2;
                    int cy = rect.Top + rect.Height / 2;
                    g.DrawLine(crossWhite, rect.Left, cy, rect.Right, cy);
                    g.DrawLine(crossWhite, cx, rect.Top, cx, rect.Bottom);
                    g.DrawLine(crossRed, rect.Left, cy, rect.Right, cy);
                    g.DrawLine(crossRed, cx, rect.Top, cx, rect.Bottom);
                    g.FillRectangle(darkShade, rect);
                    g.DrawRectangle(goldBorder, rect.Left + 1, rect.Top + 1, rect.Width - 2, rect.Height - 2);
                }

                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;

                using (Font topFont = new Font("Segoe UI", size * 0.20f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (Font yrFont = new Font("Segoe UI", size * 0.38f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush brGold = new SolidBrush(gold))
                using (SolidBrush brWhite = new SolidBrush(Color.White))
                {
                    g.DrawString("GTA", topFont, brGold, new RectangleF(0, size * 0.14f, size, size * 0.26f), sf);
                    g.DrawString("'" + yearText, yrFont, brWhite, new RectangleF(0, size * 0.40f, size, size * 0.46f), sf);
                }
            }
            return bmp;
        }

        private CheckBox CreateCheckBox(string text, int x, int y, bool isChecked)
        {
            CheckBox cb = new CheckBox();
            cb.UseMnemonic = false;
            cb.Text = text;
            cb.Location = new Point(x, y);
            cb.AutoSize = true;
            cb.ForeColor = TextPrimary;
            cb.Checked = isChecked;
            cb.CheckedChanged += OnOptionChanged;
            return cb;
        }

        private Button CreateFlatButton(string text, int x, int y, int width, int height, Color bg)
        {
            Button btn = new Button();
            btn.UseMnemonic = false;
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.BackColor = bg;
            btn.ForeColor = Color.White;
            btn.Cursor = Cursors.Hand;
            btn.Font = new Font("Segoe UI", 8.75F, FontStyle.Bold);
            return btn;
        }

        private void ApplyInitialSetup()
        {
            try
            {
                GameSetup.EnsureRegistryDefaults(_config.Language, false, true);
                string wrapMsg = GameSetup.ApplyGraphicsWrapper(_baseDir, _gtawinDir, _config);
                GameSetup.SyncMusicWrapper(_baseDir, _gtawinDir);
                _config.Save(_iniPath);
                _lblFooterStatus.Text = "Ready — " + wrapMsg + ".";
                _lblFooterStatus.ForeColor = StatusOk;
            }
            catch (Exception ex)
            {
                _lblFooterStatus.Text = "Setup warning: " + ex.Message;
                _lblFooterStatus.ForeColor = StatusWarn;
            }
        }

        private void OnOptionChanged(object sender, EventArgs e)
        {
            if (_loadingUi)
            {
                return;
            }
            _config.WrapperMode = _cmbWrapper.SelectedIndex;
            _config.DisplayMode = _cmbDisplay.SelectedIndex;
            _config.RendererMode = _cmbRenderer.SelectedIndex;
            _config.VsSync = _chkVsync.Checked;
            _config.SingleCoreAffinity = _chkSingleCore.Checked;
            _config.Save(_iniPath);

            try
            {
                string msg = GameSetup.ApplyGraphicsWrapper(_baseDir, _gtawinDir, _config);
                RefreshStatuses();
                _lblFooterStatus.Text = "Applied: " + msg + ".";
                _lblFooterStatus.ForeColor = StatusOk;
            }
            catch (Exception ex)
            {
                _lblFooterStatus.Text = "Could not apply graphics wrapper: " + ex.Message;
                _lblFooterStatus.ForeColor = StatusWarn;
            }
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            if (_loadingUi)
            {
                return;
            }
            _config.Language = _cmbLanguage.SelectedIndex;
            _config.Save(_iniPath);
            GameSetup.UpdateLanguageOnly(_config.Language);
            _lblFooterStatus.Text = "Game language set to " + _cmbLanguage.SelectedItem.ToString() + ".";
            _lblFooterStatus.ForeColor = StatusOk;
        }

        private void OnOpenCncConfigClick(object sender, EventArgs e)
        {
            string cfgExe = Path.Combine(_gtawinDir, "cnc-ddraw config.exe");
            if (!File.Exists(cfgExe))
            {
                MessageBox.Show("cnc-ddraw config.exe not found in Data\\gtawin.", "GTA London Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = cfgExe;
                psi.WorkingDirectory = _gtawinDir;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open cnc-ddraw config: " + ex.Message, "GTA London Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnOpenMusicFolderClick(object sender, EventArgs e)
        {
            string musicDir = Path.Combine(_gtawinDir, "Music");
            if (!Directory.Exists(musicDir))
            {
                try { Directory.CreateDirectory(musicDir); } catch { }
            }
            try
            {
                Process.Start("explorer.exe", musicDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open Music folder: " + ex.Message, "GTA London Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnResetControlsClick(object sender, EventArgs e)
        {
            DialogResult res = MessageBox.Show(
                "Reset Grand Theft Auto controls and default registry entries back to original defaults?",
                "Reset Controls",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (res == DialogResult.Yes)
            {
                GameSetup.EnsureRegistryDefaults(_config.Language, true, true);
                RefreshStatuses();
                _lblFooterStatus.Text = "Controls and registry defaults restored.";
                _lblFooterStatus.ForeColor = StatusOk;
            }
        }

        private void OnAdminSetupClick(object sender, EventArgs e)
        {
            RunElevatedSetupPrompt();
        }

        private bool RunElevatedSetupPrompt()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                psi.Arguments = "--admin-setup --lang " + _config.Language;
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit();
                        RefreshStatuses();
                        if (p.ExitCode == 0)
                        {
                            _lblFooterStatus.Text = "System registry & DirectPlay setup completed.";
                            _lblFooterStatus.ForeColor = StatusOk;
                            return true;
                        }
                        _lblFooterStatus.Text = "Admin setup finished with exit code " + p.ExitCode + ".";
                        _lblFooterStatus.ForeColor = StatusWarn;
                    }
                }
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                {
                    _lblFooterStatus.Text = "Administrator setup cancelled.";
                    _lblFooterStatus.ForeColor = TextMuted;
                }
                else
                {
                    MessageBox.Show("Could not start elevated setup: " + ex.Message, "GTA London Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error running elevated setup: " + ex.Message, "GTA London Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return false;
        }

        private void RefreshStatuses()
        {
            bool cncActive = (_config.WrapperMode == 0);
            _cmbDisplay.Enabled = cncActive;
            _cmbRenderer.Enabled = cncActive;
            _chkVsync.Enabled = cncActive;
            _btnCncConfig.Enabled = cncActive && File.Exists(Path.Combine(_gtawinDir, "cnc-ddraw config.exe"));

            bool ddrawPresent = File.Exists(Path.Combine(_gtawinDir, "ddraw.dll"));
            if (_config.WrapperMode == 0 && ddrawPresent)
            {
                _lblWrapperStatus.Text = "[OK] Graphics: cnc-ddraw GPU active (zero lag)";
                _lblWrapperStatus.ForeColor = StatusOk;
            }
            else if (_config.WrapperMode == 1 && ddrawPresent)
            {
                _lblWrapperStatus.Text = "[OK] Graphics: DDrawCompat active";
                _lblWrapperStatus.ForeColor = StatusOk;
            }
            else
            {
                _lblWrapperStatus.Text = "[!] Graphics: Windows Native (may lag on Win11)";
                _lblWrapperStatus.ForeColor = StatusWarn;
            }

            bool dpOk = GameSetup.IsDirectPlayEnabled();
            bool sysReg = GameSetup.IsSystemRegistryConfigured();
            if (dpOk)
            {
                _lblDirectPlayStatus.Text = sysReg
                    ? "[OK] DirectPlay & System Registry enabled"
                    : "[OK] DirectPlay enabled • Registry auto-configured";
                _lblDirectPlayStatus.ForeColor = StatusOk;
                _btnAdminSetup.Text = sysReg ? "Re-sync System Registry (Admin)" : "Sync System Registry (Admin)";
                _btnAdminSetup.BackColor = Color.FromArgb(46, 52, 64);
            }
            else
            {
                _lblDirectPlayStatus.Text = "[!] DirectPlay not enabled yet (needed by GTA)";
                _lblDirectPlayStatus.ForeColor = StatusWarn;
                _btnAdminSetup.Text = "Enable DirectPlay & System Registry (Admin)";
                _btnAdminSetup.BackColor = Color.FromArgb(182, 114, 24);
            }

            int oggCount = GameSetup.SyncMusicWrapper(_baseDir, _gtawinDir);
            if (oggCount > 0)
            {
                _lblMusicStatus.Text = "[OK] CD Music active: " + oggCount + " .ogg tracks ready (ogg-winmm)";
                _lblMusicStatus.ForeColor = StatusOk;
            }
            else
            {
                _lblMusicStatus.Text = "[!] Music missing in Win_RIP (SFX & voices OK).\nAdd Track02.ogg+ to Music\\ to enable radio music.";
                _lblMusicStatus.ForeColor = StatusWarn;
            }
        }

        private void LaunchEntry(GameEntry entry)
        {
            string exePath = Path.Combine(_gtawinDir, entry.ExeName);
            if (!File.Exists(exePath))
            {
                MessageBox.Show("Executable not found:\n" + exePath, "GTA London Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (entry.IsGame && !GameSetup.IsDirectPlayEnabled())
            {
                DialogResult ans = MessageBox.Show(
                    "Windows DirectPlay (Legacy Component) is not enabled yet.\n\n" +
                    "Click YES to enable DirectPlay now (recommended, opens UAC prompt).\n" +
                    "Click NO to launch anyway.\n" +
                    "Click CANCEL to go back.",
                    "DirectPlay Required",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Information);

                if (ans == DialogResult.Cancel)
                {
                    return;
                }
                if (ans == DialogResult.Yes)
                {
                    RunElevatedSetupPrompt();
                }
            }

            try
            {
                GameSetup.EnsureRegistryDefaults(_config.Language, false, true);
                GameSetup.ApplyGraphicsWrapper(_baseDir, _gtawinDir, _config);
                GameSetup.SyncMusicWrapper(_baseDir, _gtawinDir);
                RefreshStatuses();

                Process launched = null;
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = exePath;
                    psi.WorkingDirectory = _gtawinDir;
                    psi.UseShellExecute = false;
                    launched = Process.Start(psi);
                }
                catch (Win32Exception ex)
                {
                    if (ex.NativeErrorCode == 740)
                    {
                        ProcessStartInfo psiShell = new ProcessStartInfo();
                        psiShell.FileName = exePath;
                        psiShell.WorkingDirectory = _gtawinDir;
                        psiShell.UseShellExecute = true;
                        launched = Process.Start(psiShell);
                    }
                    else
                    {
                        throw;
                    }
                }

                if (launched != null && entry.IsGame && _config.SingleCoreAffinity)
                {
                    try
                    {
                        launched.ProcessorAffinity = new IntPtr(1);
                    }
                    catch
                    {
                    }
                }

                _lblFooterStatus.Text = "Launched " + entry.Title + " (" + entry.ExeName + ").";
                _lblFooterStatus.ForeColor = StatusOk;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Failed to launch " + entry.Title + ":\n" + ex.Message, "Launch Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _lblFooterStatus.Text = "Launch failed: " + ex.Message;
                _lblFooterStatus.ForeColor = StatusErr;
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string gtawinDir = Path.Combine(baseDir, "Data", "gtawin");
            string iniPath = Path.Combine(baseDir, "launcher_settings.ini");

            bool setupOnly = false;
            bool adminSetup = false;
            int langOverride = -1;
            string reportPath = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--setup-only", StringComparison.OrdinalIgnoreCase))
                {
                    setupOnly = true;
                }
                else if (string.Equals(a, "--admin-setup", StringComparison.OrdinalIgnoreCase))
                {
                    adminSetup = true;
                }
                else if (string.Equals(a, "--lang", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    int parsed;
                    if (int.TryParse(args[i + 1], out parsed) && parsed >= 0 && parsed <= 3)
                    {
                        langOverride = parsed;
                    }
                    i++;
                }
                else if (string.Equals(a, "--report", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    reportPath = args[i + 1];
                    i++;
                }
            }

            if (adminSetup)
            {
                LauncherConfig cfg = LauncherConfig.Load(iniPath);
                int lang = langOverride >= 0 ? langOverride : GameSetup.ReadSavedLanguage(cfg.Language);
                return GameSetup.RunElevatedAdminSetup(lang);
            }

            if (setupOnly)
            {
                LauncherConfig cfg = LauncherConfig.Load(iniPath);
                if (langOverride >= 0)
                {
                    cfg.Language = langOverride;
                }
                GameSetup.EnsureRegistryDefaults(cfg.Language, false, true);
                string wrapStatus = GameSetup.ApplyGraphicsWrapper(baseDir, gtawinDir, cfg);
                int oggTracks = GameSetup.SyncMusicWrapper(baseDir, gtawinDir);
                cfg.Save(iniPath);

                if (!string.IsNullOrEmpty(reportPath))
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("BaseDir=" + baseDir);
                    sb.AppendLine("WrapperStatus=" + wrapStatus);
                    sb.AppendLine("DdrawDllExists=" + File.Exists(Path.Combine(gtawinDir, "ddraw.dll")));
                    sb.AppendLine("DdrawIniExists=" + File.Exists(Path.Combine(gtawinDir, "ddraw.ini")));
                    sb.AppendLine("SingleCoreAffinity=" + cfg.SingleCoreAffinity);
                    sb.AppendLine("DirectPlayEnabled=" + GameSetup.IsDirectPlayEnabled());
                    sb.AppendLine("MusicOggCount=" + oggTracks);
                    sb.AppendLine("WinmmProxyActive=" + File.Exists(Path.Combine(gtawinDir, "winmm.dll")));
                    File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
                }
                return 0;
            }

            try
            {
                NativeMethods.SetProcessDPIAware();
            }
            catch
            {
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new LauncherForm(baseDir));
            return 0;
        }
    }
}
