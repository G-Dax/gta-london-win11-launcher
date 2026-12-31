using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Grand Theft Auto: London Launcher")]
[assembly: AssemblyDescription("Windows 10/11 Launcher, Importer & Compatibility Manager for GTA: London 1969, London 1961, and GTA (1997)")]
[assembly: AssemblyProduct("GTA London Launcher")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

namespace GTALondonLauncher
{
    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern bool SetProcessDPIAware();
    }

    internal class LauncherConfig
    {
        public int WrapperMode;         // 0=cnc-ddraw (Recommended), 1=DDrawCompat, 2=Windows Native
        public int DisplayMode;         // 0=Fullscreen 4:3, 1=Borderless 4:3, 2=Windowed, 3=Fullscreen Stretched
        public int RendererMode;        // 0=auto, 1=opengl, 2=direct3d9, 3=gdi
        public bool VsSync;             // false = lowest input lag
        public bool SingleCoreAffinity; // false = recommended for GTA 1 / London
        public int Language;            // 0=English, 1=French, 2=German, 3=Italian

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
                bool hasWrapperKey = false;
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
                        hasWrapperKey = true;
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
                        cfg.SingleCoreAffinity = boolVal;
                    }
                    else if (k == "Language" && int.TryParse(v, out intVal) && intVal >= 0 && intVal <= 3)
                    {
                        cfg.Language = intVal;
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
                sb.AppendLine("# GTA London Launcher Settings (v1.2)");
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

    internal static class GameImporter
    {
        private static readonly string[] KnownExes = new string[] { "gta_uk.exe", "gta_61.exe", "gtawin.exe" };
        private static readonly string[] ProtectedNames = new string[] { "ddraw.dll", "ddraw.ini", "winmm.dll", "winmm.ini", "cnc-ddraw config.exe" };

        private static bool IsKnownGameExe(string fileName)
        {
            for (int i = 0; i < KnownExes.Length; i++)
            {
                if (string.Equals(fileName, KnownExes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsProtectedWrapperFile(string relDestPath)
        {
            string lower = relDestPath.Replace('/', '\\').ToLowerInvariant();
            if (lower.StartsWith(@"gtawin\music\") || lower.StartsWith(@"gtawin\shaders\"))
            {
                return true;
            }
            if (lower.StartsWith(@"gtawin\"))
            {
                string fileName = Path.GetFileName(lower);
                for (int i = 0; i < ProtectedNames.Length; i++)
                {
                    if (string.Equals(fileName, ProtectedNames[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static string EnsureSafeTargetPath(string rootDir, string relativePath)
        {
            string fullRoot = Path.GetFullPath(rootDir);
            if (!fullRoot.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                fullRoot += Path.DirectorySeparatorChar;
            }
            string cleaned = relativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            string candidate = Path.GetFullPath(Path.Combine(fullRoot, cleaned));
            if (!candidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Blocked unsafe path outside target directory: " + relativePath);
            }
            return candidate;
        }

        public static int ImportFromZip(string zipPath, string destBaseDir, Action<int, int, string> onProgress)
        {
            if (!File.Exists(zipPath))
            {
                throw new FileNotFoundException("ZIP archive not found.", zipPath);
            }

            string destDataDir = Path.Combine(destBaseDir, "Data");
            Directory.CreateDirectory(destDataDir);

            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                // Detect layout inside archive
                string dataPrefix = null;   // e.g. "ArchiveRoot/Game Files/Data/"
                string parentPrefix = null; // e.g. "ArchiveRoot/" where "gtawin/" lives directly under it
                string flatPrefix = null;   // e.g. "ArchiveRoot/" where gta_uk.exe lives directly

                for (int i = 0; i < archive.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = archive.Entries[i];
                    if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                    {
                        continue;
                    }
                    string norm = entry.FullName.Replace('\\', '/');
                    string fileName = Path.GetFileName(norm);
                    if (!IsKnownGameExe(fileName))
                    {
                        continue;
                    }

                    string lower = norm.ToLowerInvariant();
                    int idxDataGtawin = lower.IndexOf("/data/gtawin/");
                    if (idxDataGtawin >= 0)
                    {
                        dataPrefix = norm.Substring(0, idxDataGtawin + "/data/".Length);
                        break;
                    }
                    if (lower.StartsWith("data/gtawin/"))
                    {
                        dataPrefix = norm.Substring(0, "data/".Length);
                        break;
                    }

                    int idxGtawin = lower.IndexOf("/gtawin/");
                    if (idxGtawin >= 0 && parentPrefix == null)
                    {
                        parentPrefix = norm.Substring(0, idxGtawin + 1);
                    }
                    else if (lower.StartsWith("gtawin/") && parentPrefix == null)
                    {
                        parentPrefix = "";
                    }
                    else if (flatPrefix == null)
                    {
                        int lastSlash = norm.LastIndexOf('/');
                        flatPrefix = lastSlash >= 0 ? norm.Substring(0, lastSlash + 1) : "";
                    }
                }

                if (dataPrefix == null && parentPrefix == null && flatPrefix == null)
                {
                    throw new InvalidOperationException(
                        "No GTA / GTA London Windows executables (gta_uk.exe, GTA_61.exe, or gtawin.exe) were found inside this ZIP archive.");
                }

                List<KeyValuePair<ZipArchiveEntry, string>> plan = new List<KeyValuePair<ZipArchiveEntry, string>>();
                for (int i = 0; i < archive.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = archive.Entries[i];
                    if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                    {
                        continue;
                    }
                    string norm = entry.FullName.Replace('\\', '/');
                    string relInData = null;

                    if (dataPrefix != null)
                    {
                        if (norm.StartsWith(dataPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            relInData = norm.Substring(dataPrefix.Length);
                        }
                    }
                    else if (parentPrefix != null)
                    {
                        if (norm.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            relInData = norm.Substring(parentPrefix.Length);
                        }
                    }
                    else if (flatPrefix != null)
                    {
                        if (norm.StartsWith(flatPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            string tail = norm.Substring(flatPrefix.Length);
                            string tailLower = tail.ToLowerInvariant();
                            if (tailLower.StartsWith("gtadata/") || tailLower.StartsWith("gtawin/") || tailLower.StartsWith("gtados/"))
                            {
                                relInData = tail;
                            }
                            else
                            {
                                relInData = "gtawin/" + tail;
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(relInData))
                    {
                        continue;
                    }
                    if (IsProtectedWrapperFile(relInData))
                    {
                        continue;
                    }
                    plan.Add(new KeyValuePair<ZipArchiveEntry, string>(entry, relInData));
                }

                int total = plan.Count;
                for (int i = 0; i < total; i++)
                {
                    ZipArchiveEntry entry = plan[i].Key;
                    string relInData = plan[i].Value;
                    string targetPath = EnsureSafeTargetPath(destDataDir, relInData);
                    string dir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    entry.ExtractToFile(targetPath, true);
                    if (onProgress != null && (i % 8 == 0 || i == total - 1))
                    {
                        onProgress(i + 1, total, "Extracting " + (i + 1) + " / " + total + " files...");
                    }
                }
                return total;
            }
        }

        public static int ImportFromFolder(string sourceDir, string destBaseDir, Action<int, int, string> onProgress)
        {
            if (!Directory.Exists(sourceDir))
            {
                throw new DirectoryNotFoundException("Selected folder does not exist.");
            }

            string destDataDir = Path.GetFullPath(Path.Combine(destBaseDir, "Data"));
            string fullSrc = Path.GetFullPath(sourceDir);
            string destPrefix = destDataDir.EndsWith(Path.DirectorySeparatorChar.ToString()) ? destDataDir : destDataDir + Path.DirectorySeparatorChar;
            if (string.Equals(fullSrc, destDataDir, StringComparison.OrdinalIgnoreCase) ||
                fullSrc.StartsWith(destPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Selected folder is already inside the launcher's Data folder.");
            }

            string[] allFiles = Directory.GetFiles(fullSrc, "*", SearchOption.AllDirectories);
            string dataRoot = null;
            string flatExeDir = null;

            for (int i = 0; i < allFiles.Length; i++)
            {
                string f = allFiles[i];
                string fileName = Path.GetFileName(f);
                if (!IsKnownGameExe(fileName))
                {
                    continue;
                }
                string parentDir = Path.GetDirectoryName(f);
                string parentName = Path.GetFileName(parentDir);
                if (string.Equals(parentName, "gtawin", StringComparison.OrdinalIgnoreCase))
                {
                    dataRoot = Path.GetDirectoryName(parentDir);
                    break;
                }
                if (flatExeDir == null)
                {
                    flatExeDir = parentDir;
                }
            }

            if (dataRoot == null && flatExeDir == null)
            {
                throw new InvalidOperationException(
                    "No GTA / GTA London Windows executables (gta_uk.exe, GTA_61.exe, or gtawin.exe) were found inside the selected folder.");
            }

            Directory.CreateDirectory(destDataDir);
            List<KeyValuePair<string, string>> plan = new List<KeyValuePair<string, string>>();

            if (dataRoot != null)
            {
                string rootWithSep = dataRoot.EndsWith(Path.DirectorySeparatorChar.ToString()) ? dataRoot : dataRoot + Path.DirectorySeparatorChar;
                string[] srcFiles = Directory.GetFiles(dataRoot, "*", SearchOption.AllDirectories);
                for (int i = 0; i < srcFiles.Length; i++)
                {
                    string rel = srcFiles[i].Substring(rootWithSep.Length);
                    if (!IsProtectedWrapperFile(rel))
                    {
                        plan.Add(new KeyValuePair<string, string>(srcFiles[i], rel));
                    }
                }
            }
            else
            {
                string rootWithSep = flatExeDir.EndsWith(Path.DirectorySeparatorChar.ToString()) ? flatExeDir : flatExeDir + Path.DirectorySeparatorChar;
                string[] srcFiles = Directory.GetFiles(flatExeDir, "*", SearchOption.AllDirectories);
                for (int i = 0; i < srcFiles.Length; i++)
                {
                    string rel = srcFiles[i].Substring(rootWithSep.Length);
                    string lower = rel.Replace('/', '\\').ToLowerInvariant();
                    string mapped = (lower.StartsWith(@"gtadata\") || lower.StartsWith(@"gtawin\") || lower.StartsWith(@"gtados\"))
                        ? rel
                        : Path.Combine("gtawin", rel);
                    if (!IsProtectedWrapperFile(mapped))
                    {
                        plan.Add(new KeyValuePair<string, string>(srcFiles[i], mapped));
                    }
                }
            }

            int total = plan.Count;
            for (int i = 0; i < total; i++)
            {
                string srcPath = plan[i].Key;
                string targetPath = EnsureSafeTargetPath(destDataDir, plan[i].Value);
                string dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.Copy(srcPath, targetPath, true);
                if (onProgress != null && (i % 8 == 0 || i == total - 1))
                {
                    onProgress(i + 1, total, "Copying " + (i + 1) + " / " + total + " files...");
                }
            }
            return total;
        }

        public static void DownloadAllWrappers(string destBaseDir, Action<int, int, string> onProgress)
        {
            // Enable TLS 1.2 (3072) for GitHub HTTPS downloads on .NET Framework 4.x
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;

            string wrapRoot = Path.Combine(destBaseDir, "Wrappers");
            string dlDir = Path.Combine(wrapRoot, "_downloads");
            Directory.CreateDirectory(dlDir);

            string[,] packages = new string[,]
            {
                { "cnc-ddraw",   "https://github.com/FunkyFr3sh/cnc-ddraw/releases/download/v7.1.0.0/cnc-ddraw.zip",                 "cnc-ddraw.zip" },
                { "DDrawCompat", "https://github.com/narzoul/DDrawCompat/releases/download/v0.7.2/DDrawCompat-v0.7.2.zip",            "DDrawCompat-v0.7.2.zip" },
                { "ogg-winmm",   "https://github.com/ayuanx/ogg-winmm/releases/download/v2025.01.16/ogg-winmm_binary.zip",            "ogg-winmm_binary.zip" }
            };

            try
            {
                int count = packages.GetLength(0);
                for (int i = 0; i < count; i++)
                {
                    string name = packages[i, 0];
                    string url = packages[i, 1];
                    string zipName = packages[i, 2];
                    string zipPath = Path.Combine(dlDir, zipName);
                    string outDir = Path.Combine(wrapRoot, name);

                    if (onProgress != null)
                    {
                        onProgress(i * 2, count * 2, "Downloading " + name + " from GitHub...");
                    }

                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "GTALondonWin11Launcher/1.2");
                        wc.DownloadFile(url, zipPath);
                    }

                    if (onProgress != null)
                    {
                        onProgress(i * 2 + 1, count * 2, "Extracting " + name + "...");
                    }

                    if (Directory.Exists(outDir))
                    {
                        Directory.Delete(outDir, true);
                    }
                    Directory.CreateDirectory(outDir);

                    using (ZipArchive archive = ZipFile.OpenRead(zipPath))
                    {
                        for (int j = 0; j < archive.Entries.Count; j++)
                        {
                            ZipArchiveEntry entry = archive.Entries[j];
                            if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                            {
                                continue;
                            }
                            string targetPath = EnsureSafeTargetPath(outDir, entry.FullName);
                            string dir = Path.GetDirectoryName(targetPath);
                            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                            {
                                Directory.CreateDirectory(dir);
                            }
                            entry.ExtractToFile(targetPath, true);
                        }
                    }
                }

                if (onProgress != null)
                {
                    onProgress(count * 2, count * 2, "All wrappers installed into Wrappers\\.");
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(dlDir))
                    {
                        Directory.Delete(dlDir, true);
                    }
                }
                catch
                {
                }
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
            0x000000cb, 0x000000cd, 0x000000c8, 0x000000d0, 0x00000039,
            0x0000001c, 0x0000001d, 0x0000002d, 0x0000002c, 0x0000000f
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

        public static bool AreWrappersInstalled(string baseDir)
        {
            return File.Exists(Path.Combine(baseDir, "Wrappers", "cnc-ddraw", "ddraw.dll"));
        }

        public static bool AreGameFilesPresent(string gtawinDir)
        {
            return File.Exists(Path.Combine(gtawinDir, "gta_uk.exe"))
                || File.Exists(Path.Combine(gtawinDir, "GTA_61.exe"))
                || File.Exists(Path.Combine(gtawinDir, "gtawin.exe"));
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
            if (!Directory.Exists(gtawinDir))
            {
                return "Import your GTA game files first (Data\\gtawin not found yet)";
            }

            string wrappersDir = Path.Combine(baseDir, "Wrappers");
            string dstDdraw = Path.Combine(gtawinDir, "ddraw.dll");
            string dstIni = Path.Combine(gtawinDir, "ddraw.ini");
            string dstCfgExe = Path.Combine(gtawinDir, "cnc-ddraw config.exe");

            if (cfg.WrapperMode == 0)
            {
                string cncDir = Path.Combine(wrappersDir, "cnc-ddraw");
                string srcDll = Path.Combine(cncDir, "ddraw.dll");
                string srcIni = Path.Combine(cncDir, "ddraw.ini");
                string srcCfg = Path.Combine(cncDir, "cnc-ddraw config.exe");

                if (!File.Exists(srcDll))
                {
                    return "Wrappers not downloaded yet — click 'Download Wrappers'";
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
                string ddcDll = Path.Combine(wrappersDir, "DDrawCompat", "ddraw.dll");
                if (!File.Exists(ddcDll))
                {
                    return "DDrawCompat not downloaded yet — click 'Download Wrappers'";
                }
                CopyFileIfDifferent(ddcDll, dstDdraw);
                ApplyCompatLayers(gtawinDir, false);
                return "DDrawCompat active (native DirectDraw hook)";
            }
            else
            {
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
                    if (trimmed.StartsWith("fullscreen=")) { output.Add("fullscreen=" + (fullscreen ? "true" : "false")); continue; }
                    if (trimmed.StartsWith("windowed=")) { output.Add("windowed=" + (windowed ? "true" : "false")); continue; }
                    if (trimmed.StartsWith("maintas=")) { output.Add("maintas=" + (maintas ? "true" : "false")); continue; }
                    if (trimmed.StartsWith("renderer=")) { output.Add("renderer=" + renderer); continue; }
                    if (trimmed.StartsWith("vsync=")) { output.Add("vsync=" + (cfg.VsSync ? "true" : "false")); continue; }
                    if (trimmed.StartsWith("singlecpu=")) { output.Add("singlecpu=" + (cfg.SingleCoreAffinity ? "true" : "false")); continue; }
                    if (trimmed.StartsWith("no_compat_warning=")) { output.Add("no_compat_warning=true"); continue; }
                }
                else if (section == "[gta_uk]" || section == "[gta_61]" || section == "[grand theft auto]" || section == "[gtawin]")
                {
                    if (trimmed.StartsWith("singlecpu=")) { output.Add("singlecpu=" + (cfg.SingleCoreAffinity ? "true" : "false")); continue; }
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
            if (!Directory.Exists(gtawinDir))
            {
                return 0;
            }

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

        private Panel _cardsHost;
        private Button _btnImportZip;
        private Button _btnImportFolder;
        private Button _btnDownloadWrappers;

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
        private ProgressBar _progressBar;
        private Button _btnAdminSetup;
        private Button _btnCncConfig;

        private bool _loadingUi;
        private bool _busy;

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
        private static readonly Color AccentAmber = Color.FromArgb(182, 114, 24);
        private static readonly Color AccentNeutral = Color.FromArgb(46, 52, 64);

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
            Text = "Grand Theft Auto: London — Windows 11 Launcher v1.2";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = BgDark;
            ForeColor = TextPrimary;
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            ClientSize = new Size(760, 774);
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

            // Dynamic Game Cards Host
            _cardsHost = new Panel();
            _cardsHost.Location = new Point(24, 122);
            _cardsHost.Size = new Size(712, 256);
            _cardsHost.BackColor = BgDark;
            Controls.Add(_cardsHost);
            RebuildGameCards();

            // 1-Click Quick Setup Bar (Import Game Files & Download Wrappers)
            Panel quickSetup = new Panel();
            quickSetup.Location = new Point(24, 386);
            quickSetup.Size = new Size(712, 46);
            quickSetup.BackColor = CardBg;
            quickSetup.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(BorderSubtle))
                {
                    e.Graphics.DrawRectangle(p, 0, 0, quickSetup.Width - 1, quickSetup.Height - 1);
                }
            };

            Label lblQuick = new Label();
            lblQuick.UseMnemonic = false;
            lblQuick.Text = "GAME SETUP:";
            lblQuick.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            lblQuick.ForeColor = GoldAccent;
            lblQuick.AutoSize = true;
            lblQuick.Location = new Point(14, 15);
            quickSetup.Controls.Add(lblQuick);

            _btnImportZip = CreateFlatButton("Import Game .zip ...", 116, 8, 188, 30, AccentNeutral);
            _btnImportZip.Click += OnImportZipClick;
            quickSetup.Controls.Add(_btnImportZip);

            _btnImportFolder = CreateFlatButton("Import Game Folder ...", 312, 8, 188, 30, AccentNeutral);
            _btnImportFolder.Click += OnImportFolderClick;
            quickSetup.Controls.Add(_btnImportFolder);

            _btnDownloadWrappers = CreateFlatButton("Download Wrappers", 508, 8, 190, 30, AccentNeutral);
            _btnDownloadWrappers.Click += OnDownloadWrappersClick;
            quickSetup.Controls.Add(_btnDownloadWrappers);

            Controls.Add(quickSetup);

            // Performance, Graphics & Audio Panel
            int panelTop = 442;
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

            _btnCncConfig = CreateFlatButton("cnc-ddraw Config", 214, 198, 136, 28, AccentNeutral);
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

            _btnAdminSetup = CreateFlatButton("Sync System Registry / DirectPlay (Admin)", 382, 182, 314, 28, AccentNeutral);
            _btnAdminSetup.Click += OnAdminSetupClick;
            setupPanel.Controls.Add(_btnAdminSetup);

            Button btnOpenFolder = CreateFlatButton("Open Game Folder", 382, 216, 152, 28, AccentNeutral);
            btnOpenFolder.Click += delegate(object s, EventArgs e)
            {
                try { Process.Start("explorer.exe", _baseDir); } catch { }
            };
            setupPanel.Controls.Add(btnOpenFolder);

            Button btnResetControls = CreateFlatButton("Reset Controls", 544, 216, 152, 28, AccentNeutral);
            btnResetControls.Click += OnResetControlsClick;
            setupPanel.Controls.Add(btnResetControls);

            Controls.Add(setupPanel);

            // Footer Tips, Status & Progress Bar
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
            _lblFooterStatus.Text = "Ready.";
            _lblFooterStatus.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);
            _lblFooterStatus.ForeColor = TextMuted;
            _lblFooterStatus.AutoSize = true;
            _lblFooterStatus.Location = new Point(24, panelTop + 292);
            Controls.Add(_lblFooterStatus);

            _progressBar = new ProgressBar();
            _progressBar.Location = new Point(24, panelTop + 314);
            _progressBar.Size = new Size(712, 10);
            _progressBar.Style = ProgressBarStyle.Continuous;
            _progressBar.Visible = false;
            Controls.Add(_progressBar);

            _loadingUi = false;
        }

        private void RebuildGameCards()
        {
            _cardsHost.SuspendLayout();
            _cardsHost.Controls.Clear();
            int y = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                Panel card = CreateGameCard(_entries[i], y);
                _cardsHost.Controls.Add(card);
                y += 66;
            }
            _cardsHost.ResumeLayout(true);
        }

        private Panel CreateGameCard(GameEntry entry, int top)
        {
            string exePath = Path.Combine(_gtawinDir, entry.ExeName);
            bool exists = File.Exists(exePath);

            Panel card = new Panel();
            card.Location = new Point(0, top);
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
            else
            {
                pb.Image = CreateLondonBadgeBitmap(48, "97", GoldAccent, Color.FromArgb(52, 58, 72), GoldAccent);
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
            lblDesc.Text = exists ? entry.Subtitle : ("Not imported yet — click 'Import Game .zip' or 'Import Game Folder' below");
            lblDesc.Font = new Font("Segoe UI", 8.75F, FontStyle.Regular);
            lblDesc.ForeColor = exists ? TextMuted : StatusWarn;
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

        private void SetBusy(bool busy, string statusText)
        {
            _busy = busy;
            _btnImportZip.Enabled = !busy;
            _btnImportFolder.Enabled = !busy;
            _btnDownloadWrappers.Enabled = !busy;
            _cardsHost.Enabled = !busy;
            _progressBar.Visible = busy;
            if (busy)
            {
                _progressBar.Minimum = 0;
                _progressBar.Maximum = 100;
                _progressBar.Value = 0;
            }
            if (!string.IsNullOrEmpty(statusText))
            {
                _lblFooterStatus.Text = statusText;
                _lblFooterStatus.ForeColor = busy ? GoldAccent : StatusOk;
            }
        }

        private void ReportProgressUi(int current, int total, string message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<int, int, string>(ReportProgressUi), current, total, message);
                return;
            }
            if (total > 0)
            {
                int pct = (int)Math.Min(100, Math.Max(0, (current * 100L) / total));
                _progressBar.Value = pct;
            }
            _lblFooterStatus.Text = message;
            _lblFooterStatus.ForeColor = GoldAccent;
        }

        private void OnImportZipClick(object sender, EventArgs e)
        {
            if (_busy) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "Select your GTA / GTA: London ZIP Archive";
                ofd.Filter = "ZIP Archives (*.zip)|*.zip|All Files (*.*)|*.*";
                ofd.CheckFileExists = true;
                if (ofd.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                string zipPath = ofd.FileName;
                RunBackgroundTask(
                    "Importing game files from ZIP...",
                    delegate()
                    {
                        int count = GameImporter.ImportFromZip(zipPath, _baseDir, ReportProgressUi);
                        return "Imported " + count + " game files into Data\\.";
                    });
            }
        }

        private void OnImportFolderClick(object sender, EventArgs e)
        {
            if (_busy) return;
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "Select your existing GTA / GTA: London game folder (containing Data\\, gtawin\\, or gta_uk.exe)";
                fbd.ShowNewFolderButton = false;
                if (fbd.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                string srcFolder = fbd.SelectedPath;
                RunBackgroundTask(
                    "Copying game files from folder...",
                    delegate()
                    {
                        int count = GameImporter.ImportFromFolder(srcFolder, _baseDir, ReportProgressUi);
                        return "Imported " + count + " game files into Data\\.";
                    });
            }
        }

        private void OnDownloadWrappersClick(object sender, EventArgs e)
        {
            if (_busy) return;
            RunBackgroundTask(
                "Downloading cnc-ddraw, DDrawCompat & ogg-winmm from GitHub...",
                delegate()
                {
                    GameImporter.DownloadAllWrappers(_baseDir, ReportProgressUi);
                    return "Downloaded and configured cnc-ddraw, DDrawCompat & ogg-winmm.";
                });
        }

        private void RunBackgroundTask(string startMsg, Func<string> work)
        {
            SetBusy(true, startMsg);
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                string resultMsg = null;
                Exception error = null;
                try
                {
                    resultMsg = work();
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                BeginInvoke(new MethodInvoker(delegate()
                {
                    SetBusy(false, null);
                    if (error != null)
                    {
                        _lblFooterStatus.Text = "Setup error: " + error.Message;
                        _lblFooterStatus.ForeColor = StatusErr;
                        MessageBox.Show(error.Message, "GTA London Launcher — Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        RebuildGameCards();
                        ApplyInitialSetup();
                        RefreshStatuses();
                        _lblFooterStatus.Text = resultMsg;
                        _lblFooterStatus.ForeColor = StatusOk;
                    }
                }));
            });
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
                _lblFooterStatus.ForeColor = GameSetup.AreGameFilesPresent(_gtawinDir) && GameSetup.AreWrappersInstalled(_baseDir) ? StatusOk : StatusWarn;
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
                MessageBox.Show("cnc-ddraw config.exe not found yet. Click 'Download Wrappers' first.", "GTA London Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            bool gamesPresent = GameSetup.AreGameFilesPresent(_gtawinDir);
            bool wrappersPresent = GameSetup.AreWrappersInstalled(_baseDir);

            // Highlight whichever setup button is still needed!
            _btnImportZip.BackColor = gamesPresent ? AccentNeutral : AccentAmber;
            _btnImportFolder.BackColor = gamesPresent ? AccentNeutral : Color.FromArgb(42, 82, 148);
            _btnDownloadWrappers.BackColor = wrappersPresent ? AccentNeutral : AccentAmber;
            _btnDownloadWrappers.Text = wrappersPresent ? "Re-download Wrappers" : "Download Wrappers (Fix Lag)";

            bool cncActive = (_config.WrapperMode == 0);
            _cmbDisplay.Enabled = cncActive;
            _cmbRenderer.Enabled = cncActive;
            _chkVsync.Enabled = cncActive;
            _btnCncConfig.Enabled = cncActive && File.Exists(Path.Combine(_gtawinDir, "cnc-ddraw config.exe"));

            bool ddrawPresent = File.Exists(Path.Combine(_gtawinDir, "ddraw.dll"));
            if (!gamesPresent)
            {
                _lblWrapperStatus.Text = "[!] Step 1: Import your GTA .zip or game folder";
                _lblWrapperStatus.ForeColor = StatusWarn;
            }
            else if (!wrappersPresent && _config.WrapperMode != 2)
            {
                _lblWrapperStatus.Text = "[!] Step 2: Click 'Download Wrappers' to fix lag";
                _lblWrapperStatus.ForeColor = StatusWarn;
            }
            else if (_config.WrapperMode == 0 && ddrawPresent)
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
                _btnAdminSetup.BackColor = AccentNeutral;
            }
            else
            {
                _lblDirectPlayStatus.Text = "[!] DirectPlay not enabled yet (needed by GTA)";
                _lblDirectPlayStatus.ForeColor = StatusWarn;
                _btnAdminSetup.Text = "Enable DirectPlay & System Registry (Admin)";
                _btnAdminSetup.BackColor = AccentAmber;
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
            if (_busy) return;
            string exePath = Path.Combine(_gtawinDir, entry.ExeName);
            if (!File.Exists(exePath))
            {
                MessageBox.Show("Executable not found:\n" + exePath + "\n\nUse 'Import Game .zip' or 'Import Game Folder' first.", "GTA London Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            string testImportZip = null;
            string testOutDir = null;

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
                else if (string.Equals(a, "--test-import-zip", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    testImportZip = args[i + 1];
                    i++;
                }
                else if (string.Equals(a, "--out-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    testOutDir = args[i + 1];
                    i++;
                }
            }

            if (!string.IsNullOrEmpty(testImportZip) && !string.IsNullOrEmpty(testOutDir))
            {
                int count = GameImporter.ImportFromZip(testImportZip, testOutDir, null);
                if (!string.IsNullOrEmpty(reportPath))
                {
                    string checkGtawin = Path.Combine(testOutDir, "Data", "gtawin");
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("ImportedCount=" + count);
                    sb.AppendLine("London1969=" + File.Exists(Path.Combine(checkGtawin, "gta_uk.exe")));
                    sb.AppendLine("London1961=" + File.Exists(Path.Combine(checkGtawin, "GTA_61.exe")));
                    sb.AppendLine("Gta1997=" + File.Exists(Path.Combine(checkGtawin, "gtawin.exe")));
                    sb.AppendLine("Settings=" + File.Exists(Path.Combine(checkGtawin, "SETTINGS.EXE")));
                    File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
                }
                return 0;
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
                    sb.AppendLine("GamesPresent=" + GameSetup.AreGameFilesPresent(gtawinDir));
                    sb.AppendLine("WrappersPresent=" + GameSetup.AreWrappersInstalled(baseDir));
                    sb.AppendLine("DirectPlayEnabled=" + GameSetup.IsDirectPlayEnabled());
                    sb.AppendLine("MusicOggCount=" + oggTracks);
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
