using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace LucadoBooster.Core
{
    public sealed class Junk
    {
        public string Label { get; set; } = "";
        public string Path { get; set; } = "";
        public long Bytes { get; set; }
        public bool Safe { get; set; } = true;   // safe ones are cleaned by the weekly autopilot
        public string Why { get; set; } = "";
    }

    /// <summary>
    /// Finds space that's safe to give back: temp folders and the shader caches games and drivers rebuild on their own.
    /// Everything goes to the Recycle Bin through Windows, so nothing is ever deleted outright, and files in use are skipped.
    /// </summary>
    public static class Cleaner
    {
        private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        public static List<Junk> Find()
        {
            var spots = new List<Junk>
            {
                new() { Label = "Your temp files", Path = System.IO.Path.GetTempPath(), Why = "Leftovers from installers and apps." },
                new() { Label = "DirectX shader cache", Path = System.IO.Path.Combine(Local, "D3DSCache"), Why = "Rebuilt by games the next time they run." },
                new() { Label = "NVIDIA shader cache", Path = System.IO.Path.Combine(Local, "NVIDIA", "DXCache"), Why = "Rebuilt by the driver. Clearing it can fix stutter after a driver update." },
                new() { Label = "NVIDIA OpenGL cache", Path = System.IO.Path.Combine(Local, "NVIDIA", "GLCache"), Why = "Rebuilt by the driver." },
                new() { Label = "AMD shader cache", Path = System.IO.Path.Combine(Local, "AMD", "DxCache"), Why = "Rebuilt by the driver." },
                new() { Label = "AMD Vulkan cache", Path = System.IO.Path.Combine(Local, "AMD", "VkCache"), Why = "Rebuilt by the driver." },
                new() { Label = "Windows crash dumps", Path = System.IO.Path.Combine(Local, "CrashDumps"), Why = "Only useful to developers." },
                new() { Label = "Steam download leftovers", Path = SteamDownloading(), Why = "Pieces of finished or canceled downloads.", Safe = false }
            };
            foreach (var j in spots) j.Bytes = Size(j.Path);
            return spots.Where(j => j.Bytes > 1024 * 1024).ToList();
        }

        /// <summary>Moves what it can to the Recycle Bin. Returns how many bytes were freed.</summary>
        public static long Clean(IEnumerable<Junk> picks)
        {
            long freed = 0;
            foreach (var j in picks)
            {
                if (string.IsNullOrEmpty(j.Path) || !Directory.Exists(j.Path)) continue;
                foreach (string f in SafeFiles(j.Path).ToList())
                {
                    try
                    {
                        if (InUse(f)) continue; // Windows or a driver still has it open; leave it for next time
                        long len = new FileInfo(f).Length;
                        if (Recycle(f)) freed += len;
                    }
                    catch { /* skip it */ }
                }
            }
            return freed;
        }

        private static bool InUse(string path)
        {
            try { using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
            catch { return true; }
        }

        // Windows' own Recycle Bin move, told to stay quiet: no progress bar, no "file in use" boxes, no questions.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShFileOp
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperation(ref ShFileOp op);
        private const uint FoDelete = 3;
        private const ushort FofSilent = 0x4, FofNoConfirmation = 0x10, FofAllowUndo = 0x40, FofNoErrorUi = 0x400, FofNoConfirmMkdir = 0x200;

        private static bool Recycle(string path)
        {
            var op = new ShFileOp { wFunc = FoDelete, pFrom = path + "\0\0", fFlags = FofSilent | FofNoConfirmation | FofAllowUndo | FofNoErrorUi | FofNoConfirmMkdir };
            return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        private static string SteamDownloading()
        {
            string root = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            return string.IsNullOrEmpty(root) ? "" : System.IO.Path.Combine(root.Replace('/', '\\'), "steamapps", "downloading");
        }

        private static IEnumerable<string> SafeFiles(string dir)
        {
            try { return Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint }).Where(f => File.GetLastWriteTime(f) < DateTime.Now.AddHours(-2)); }
            catch { return Array.Empty<string>(); }
        }

        private static long Size(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            long n = 0;
            foreach (string f in SafeFiles(dir)) { try { n += new FileInfo(f).Length; } catch { } }
            return n;
        }

        public static string Pretty(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (double)(1L << 20):0} MB";
    }
}
