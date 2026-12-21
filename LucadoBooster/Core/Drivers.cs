using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;

namespace LucadoBooster.Core
{
    public sealed class DriverUpdate
    {
        public string Title = "", Class = "", Maker = "", Model = "", Id = "";
        public DateTime Date; public long Bytes;
        public bool Gaming;
        internal object Com; // Windows Update's own object, kept so it can be installed
    }

    public sealed class InstalledDriver
    {
        public string Device = "", Class = "", Version = "", Maker = "";
        public DateTime Date;
        public int AgeDays => Date == DateTime.MinValue ? -1 : (int)(DateTime.Now - Date).TotalDays;
    }

    /// <summary>
    /// Driver updates through Windows Update: the same signed drivers NVIDIA, AMD, Intel, Realtek and device makers publish
    /// there, searched and installed with Windows' own update service (the Windows Update Agent). A restore point is made first.
    /// Graphics, audio, network, controllers and chipset count as gaming drivers and are listed first.
    /// </summary>
    public static class Drivers
    {
        private static readonly string[] GamingClasses = { "Display", "Net", "Media", "AudioEndpoint", "HIDClass", "Keyboard", "Mouse", "XnaComposite", "Bluetooth", "System", "USB", "Monitor" };
        public static List<DriverUpdate> Available { get; private set; }
        public static DateTime LastCheck => Store.State.LastDriverCheck;

        private static dynamic Session()
        {
            var t = Type.GetTypeFromProgID("Microsoft.Update.Session") ?? throw new InvalidOperationException("Windows Update isn't available on this PC.");
            dynamic s = Activator.CreateInstance(t);
            s.ClientApplicationID = "Lucado Booster";
            return s;
        }

        /// <summary>Asks Windows Update which driver updates this PC can take. Takes a few seconds to a minute.</summary>
        public static List<DriverUpdate> Check()
        {
            dynamic searcher = Session().CreateUpdateSearcher();
            searcher.ServerSelection = 2; // Windows Update itself, not a company's update server
            searcher.Online = true;
            dynamic result = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
            var list = new List<DriverUpdate>();
            foreach (dynamic u in result.Updates)
            {
                string cls = "";
                try { cls = (string)u.DriverClass ?? ""; } catch { }
                var d = new DriverUpdate
                {
                    Title = (string)u.Title, Class = cls, Com = u,
                    Maker = Try(() => (string)u.DriverManufacturer), Model = Try(() => (string)u.DriverModel), Id = Try(() => (string)u.Identity.UpdateID),
                    Date = Try(() => (DateTime)u.DriverVerDate, DateTime.MinValue), Bytes = Try(() => Convert.ToInt64(u.MaxDownloadSize), 0L),
                };
                d.Gaming = GamingClasses.Any(c => cls.Equals(c, StringComparison.OrdinalIgnoreCase)) || d.Title.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || d.Title.Contains("AMD", StringComparison.OrdinalIgnoreCase) || d.Title.Contains("Realtek", StringComparison.OrdinalIgnoreCase);
                list.Add(d);
            }
            Available = list.OrderByDescending(x => x.Gaming).ThenBy(x => ClassOrder(x.Class)).ThenBy(x => x.Title).ToList();
            Store.State.LastDriverCheck = DateTime.Now; Store.State.LastDriverCount = Available.Count; Store.Save();
            return Available;
        }

        private static int ClassOrder(string c) => c switch { "Display" => 0, "Media" or "AudioEndpoint" => 1, "Net" => 2, "HIDClass" or "XnaComposite" or "Mouse" or "Keyboard" => 3, "System" => 4, _ => 9 };
        private static T Try<T>(Func<T> f, T fallback = default) { try { return f(); } catch { return fallback; } }
        public static string Friendly(string cls) => cls switch
        {
            "Display" => "Graphics", "Media" or "AudioEndpoint" => "Audio", "Net" => "Network", "HIDClass" or "Mouse" or "Keyboard" => "Mouse, keyboard or controller", "XnaComposite" => "Xbox controller",
            "System" => "Chipset and system", "USB" => "USB", "Bluetooth" => "Bluetooth", "Monitor" => "Monitor", "Firmware" => "Firmware", "" => "Device", _ => cls
        };

        /// <summary>A Windows restore point, so a driver that misbehaves can be rolled back. Windows allows one a day; that's fine.</summary>
        public static string RestorePoint()
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"Checkpoint-Computer -Description 'Before Lucado Booster driver updates' -RestorePointType MODIFY_SETTINGS\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true });
                string err = p.StandardError.ReadToEnd(); p.WaitForExit(120_000);
                return p.ExitCode == 0 ? null : err.Trim();
            }
            catch (Exception e) { return e.Message; }
        }

        /// <summary>Downloads and installs the chosen updates. Needs administrator rights. Returns a sentence about how it went.</summary>
        public static string Install(IEnumerable<DriverUpdate> picks, Action<string> say)
        {
            if (!Native.IsAdmin) return "Installing drivers needs administrator rights. Restart Lucado Booster as administrator.";
            var chosen = picks.Where(p => p.Com != null).ToList();
            if (chosen.Count == 0) return "Nothing to install.";
            if (Store.State.DriverRestorePoint) { say("Making a restore point first…"); string rp = RestorePoint(); if (rp != null) say("Couldn't make a restore point (Windows allows one a day), carrying on."); }
            dynamic session = Session();
            dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl"));
            foreach (var d in chosen) { try { dynamic u = d.Com; if (!(bool)u.EulaAccepted) u.AcceptEula(); } catch { } coll.Add(d.Com); }
            say($"Downloading {chosen.Count} driver{(chosen.Count == 1 ? "" : "s")}…");
            dynamic dl = session.CreateUpdateDownloader(); dl.Updates = coll; dl.Download();
            say("Installing… your screen may flicker while a graphics driver goes in.");
            dynamic inst = session.CreateUpdateInstaller(); inst.Updates = coll;
            dynamic r = inst.Install();
            int ok = 0, failed = 0;
            for (int i = 0; i < chosen.Count; i++) { int code = (int)r.GetUpdateResult(i).ResultCode; if (code == 2 || code == 3) ok++; else failed++; }
            bool reboot = (bool)r.RebootRequired;
            Store.State.Journal.Add(new Change { Kind = "driver", Group = "drivers", Label = $"Installed {ok} driver update(s) from Windows Update", Target = string.Join("; ", chosen.Select(c => c.Title)), Before = "restore point", Reverted = true });
            Store.Save();
            Available = Available?.Where(a => !chosen.Contains(a)).ToList();
            return $"{ok} driver{(ok == 1 ? "" : "s")} installed{(failed > 0 ? $", {failed} didn't take" : "")}.{(reboot ? " Restart your PC to finish." : "")}";
        }

        /// <summary>The drivers that matter for games on this PC, with how old they are.</summary>
        public static List<InstalledDriver> Installed()
        {
            var list = new List<InstalledDriver>();
            try
            {
                using var q = new ManagementObjectSearcher("SELECT DeviceName, DeviceClass, DriverVersion, DriverDate, Manufacturer FROM Win32_PnPSignedDriver WHERE DeviceClass='DISPLAY' OR DeviceClass='MEDIA' OR DeviceClass='NET' OR DeviceClass='HIDCLASS' OR DeviceClass='XNACOMPOSITE' OR DeviceClass='BLUETOOTH'");
                foreach (ManagementObject o in q.Get())
                {
                    string name = o["DeviceName"] as string ?? "";
                    if (name.Length == 0 || name.Contains("WAN Miniport") || name.Contains("Microsoft Kernel Debug") || name.Contains("Virtual") || name.StartsWith("HID-compliant") && !name.Contains("game", StringComparison.OrdinalIgnoreCase)) continue;
                    DateTime date = DateTime.MinValue;
                    try { string ds = o["DriverDate"] as string; if (ds?.Length >= 8) date = DateTime.ParseExact(ds[..8], "yyyyMMdd", null); } catch { }
                    list.Add(new InstalledDriver { Device = name, Class = o["DeviceClass"] as string ?? "", Version = o["DriverVersion"] as string ?? "", Maker = o["Manufacturer"] as string ?? "", Date = date });
                }
            }
            catch { }
            return list.GroupBy(d => d.Device).Select(g => g.First()).OrderBy(d => d.Class == "DISPLAY" ? 0 : d.Class == "MEDIA" ? 1 : d.Class == "NET" ? 2 : 3).ThenBy(d => d.Device).ToList();
        }

        /// <summary>NVIDIA's own numbering (like 566.36) from Windows' driver version (like 32.0.15.6636).</summary>
        public static string NvidiaVersion(string winVersion)
        {
            var p = (winVersion ?? "").Split('.');
            if (p.Length < 4 || p[2].Length < 1) return winVersion;
            string digits = p[2][^1..] + p[3].PadLeft(4, '0');
            return digits.Length >= 5 ? $"{digits[..3]}.{digits[3..]}" : winVersion;
        }

        /// <summary>Which graphics vendor app is installed, for the newest Game Ready / Adrenalin drivers before they reach Windows Update.</summary>
        public static (string name, string path) VendorApp()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var candidates = new[]
            {
                ("NVIDIA App", Path.Combine(pf, "NVIDIA Corporation", "NVIDIA App", "CEF", "NVIDIA App.exe")),
                ("GeForce Experience", Path.Combine(pf, "NVIDIA Corporation", "NVIDIA GeForce Experience", "NVIDIA GeForce Experience.exe")),
                ("AMD Software", Path.Combine(pf, "AMD", "CNext", "CNext", "RadeonSoftware.exe")),
                ("Intel Graphics Software", Path.Combine(pf, "Intel", "Intel Graphics Software", "IntelGraphicsSoftware.exe")),
                ("Intel Arc Control", Path.Combine(pf, "Intel", "Intel Arc Control", "ArcControl.exe")),
            };
            foreach (var (n, p) in candidates) if (File.Exists(p)) return (n, p);
            return (null, null);
        }

        public static string VendorDownloadPage() => Hw.GpuVendor switch
        {
            "NVIDIA" => "https://www.nvidia.com/en-us/software/nvidia-app/",
            "AMD" => "https://www.amd.com/en/support/download/drivers.html",
            "Intel" => "https://www.intel.com/content/www/us/en/support/intel-driver-support-assistant.html",
            _ => "ms-settings:windowsupdate-optionalupdates"
        };
    }
}
