using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace LucadoBooster.Core
{
    public enum Risk { Safe, Moderate, Advanced }
    public enum Impact { Low, Medium, High }

    /// <summary>One switch in the tweak catalogue. It knows whether it's on, how to turn it on, and how to put things back.</summary>
    public sealed class Tweak
    {
        public string Id = "", Name = "", Category = "", Why = "";
        public Risk Risk; public Impact Impact;
        public bool Admin, Restart;
        public Func<bool> Fits = () => true;              // hidden when it doesn't apply to this PC (an AMD setting on an NVIDIA card)
        public Func<bool> IsOn = () => false;
        public Action Apply = () => { };
        public Action Off;                                // used when there's nothing in the journal to put back (it was already on)
        public bool Locked => Admin && !Native.IsAdmin;
        // checking can mean running powercfg or fsutil, so the answer is kept for a few seconds and dropped after any change
        private bool _on; private DateTime _at = DateTime.MinValue;
        public static long Generation;
        private long _gen = -1;
        public bool Applied
        {
            get
            {
                if (_gen == Generation && DateTime.Now - _at < TimeSpan.FromSeconds(20)) return _on;
                try { _on = IsOn(); } catch { _on = false; }
                _at = DateTime.Now; _gen = Generation; return _on;
            }
        }
    }

    /// <summary>
    /// The catalogue. Every change is a documented Windows setting (registry, powercfg or fsutil), the old value is written to
    /// the journal before anything changes, and Revert puts that exact value back.
    /// </summary>
    public static class Tweaks
    {
        public static readonly string[] Categories = { "Power and clocks", "Latency and scheduling", "GPU and display", "Network", "Storage", "Input", "Windows shell", "Privacy" };

        // ---------- registry helpers that journal what they replace ----------
        private static RegistryKey Hive(string h) => h == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;

        public static object Read(string hive, string path, string name)
        {
            try { using var k = Hive(hive).OpenSubKey(path); return k?.GetValue(name); } catch { return null; }
        }

        public static void Write(string group, string label, string hive, string path, string name, object value, RegistryValueKind kind = RegistryValueKind.DWord)
        {
            using var k = Hive(hive).CreateSubKey(path, true);
            object old = k.GetValue(name);
            string before = old == null ? "none" : (k.GetValueKind(name) == RegistryValueKind.String ? "sz:" : k.GetValueKind(name) == RegistryValueKind.QWord ? "qw:" : "dw:") + Convert.ToString(old);
            Store.State.Journal.Add(new Change { Kind = "reg", Group = group, Target = $"{hive}\\{path}|{name}", Before = before, After = Convert.ToString(value), Label = label });
            Store.Save();
            k.SetValue(name, value, kind);
        }

        public static void RestoreReg(Change c)
        {
            int bar = c.Target.LastIndexOf('|'), slash = c.Target.IndexOf('\\');
            string hive = c.Target[..slash], path = c.Target[(slash + 1)..bar], name = c.Target[(bar + 1)..];
            using var k = Hive(hive).CreateSubKey(path, true);
            if (c.Before == "none") k.DeleteValue(name, false);
            else if (c.Before.StartsWith("sz:")) k.SetValue(name, c.Before[3..], RegistryValueKind.String);
            else if (c.Before.StartsWith("qw:")) k.SetValue(name, long.Parse(c.Before[3..]), RegistryValueKind.QWord);
            else k.SetValue(name, unchecked((int)long.Parse(c.Before[3..])), RegistryValueKind.DWord);
        }

        private static bool Is(string hive, string path, string name, object want)
        {
            object v = Read(hive, path, name);
            if (v == null) return false;
            return want is string s ? string.Equals(Convert.ToString(v), s, StringComparison.OrdinalIgnoreCase) : Convert.ToInt64(v) == Convert.ToInt64(want) || unchecked((uint)Convert.ToInt32(v)) == Convert.ToUInt32(want);
        }

        /// <summary>A tweak that's only registry values: on when every value matches, applied by writing them all.</summary>
        private static Tweak Reg(string id, string name, string cat, Risk risk, Impact impact, string why, params (string hive, string path, string value, object data)[] vals)
        {
            var t = new Tweak { Id = id, Name = name, Category = cat, Risk = risk, Impact = impact, Why = why, Admin = vals.Any(v => v.hive == "HKLM") };
            t.IsOn = () => vals.All(v => Is(v.hive, v.path, v.value, v.data));
            t.Apply = () => { foreach (var v in vals) Write(id, name, v.hive, v.path, v.value, v.data is string ? v.data : unchecked((int)Convert.ToUInt32(v.data)), v.data is string ? RegistryValueKind.String : RegistryValueKind.DWord); };
            return t;
        }

        // ---------- power settings in the active plan (powercfg), journalled as commands ----------
        private const string Sub = "54533251-82be-4824-96c1-47b60b740d00"; // processor power management
        private static int? PowerValue(string sub, string setting)
        {
            string o = Native.PowerCfg($"/query scheme_current {sub} {setting}");
            // The words around the numbers are translated in other languages, but the last two are always "plugged in" and then "on battery"
            var m = System.Text.RegularExpressions.Regex.Matches(o, @":\s*0x([0-9a-fA-F]{8})");
            return m.Count >= 2 ? unchecked((int)Convert.ToUInt32(m[^2].Groups[1].Value, 16)) : null;
        }
        private static Tweak Power(string id, string name, string cat, Risk risk, Impact impact, string why, string sub, string setting, int value)
        {
            return new Tweak
            {
                Id = id, Name = name, Category = cat, Risk = risk, Impact = impact, Why = why, Admin = true,
                IsOn = () => PowerValue(sub, setting) == value,
                Apply = () =>
                {
                    int? old = PowerValue(sub, setting);
                    Store.State.Journal.Add(new Change { Kind = "cmd", Group = id, Label = name, Target = $"powercfg /setacvalueindex scheme_current {sub} {setting} {value}", Before = old.HasValue ? $"/setacvalueindex scheme_current {sub} {setting} {old}" : "" });
                    Store.Save();
                    Native.PowerCfg($"/setacvalueindex scheme_current {sub} {setting} {value}");
                    Native.PowerCfg("/setactive scheme_current");
                }
            };
        }

        private static string Fsutil(string args)
        {
            try { using var p = Process.Start(new ProcessStartInfo("fsutil", args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true }); string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000); return o; } catch { return ""; }
        }

        [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, int[] vparam, uint winIni);
        [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr vparam, uint winIni);

        private static List<Tweak> _all;
        public static List<Tweak> All => _all ??= Build();

        private static List<Tweak> Build()
        {
            const string P = "Power and clocks", L = "Latency and scheduling", G = "GPU and display", N = "Network", S = "Storage", I = "Input", W = "Windows shell", V = "Privacy";
            const string GameTask = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", Profile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
            var list = new List<Tweak>
            {
                // ---- power and clocks ----
                new Tweak { Id = "plan-high", Name = "High performance power plan", Category = P, Risk = Risk.Safe, Impact = Impact.High,
                    Why = "Windows' Balanced plan lets the CPU drop its clock between frames and takes a moment to ramp back up. High performance keeps it ready. Autopilot already does this while you play; this makes it the everyday plan.",
                    IsOn = () => { string a = Native.PowerCfg("/getactivescheme"); return a.Contains(Booster.High, StringComparison.OrdinalIgnoreCase) || a.Contains(Booster.Ultimate, StringComparison.OrdinalIgnoreCase); },
                    Apply = () => { string a = System.Text.RegularExpressions.Regex.Match(Native.PowerCfg("/getactivescheme"), "[0-9a-fA-F-]{36}").Value; Store.State.Journal.Add(new Change { Kind = "powerplan", Group = "plan-high", Target = "active", Before = a, After = Booster.High, Label = "High performance power plan" }); Store.Save(); Native.PowerCfg("/setactive " + Booster.High); } },
                new Tweak { Id = "plan-ultimate", Name = "Add the Ultimate Performance plan", Category = P, Risk = Risk.Safe, Impact = Impact.Medium, Admin = true,
                    Why = "Windows hides a plan built for workstations that removes the last few power-saving delays. This adds it to your list (it doesn't switch to it) so the power mode slider and autopilot can use it.",
                    IsOn = () => Native.PowerCfg("/list").Contains(Booster.Ultimate, StringComparison.OrdinalIgnoreCase),
                    Apply = () => { Store.State.Journal.Add(new Change { Kind = "planadd", Group = "plan-ultimate", Target = Booster.Ultimate, Before = "not there", After = "added", Label = "Ultimate Performance plan added" }); Store.Save(); Native.PowerCfg($"/duplicatescheme {Booster.Ultimate} {Booster.Ultimate}"); } },
                Power("cores-unpark", "Unpark every CPU core", P, Risk.Moderate, Impact.Medium, "Windows parks cores it thinks are idle and wakes them when work shows up. Games spread work in short bursts, so the wake-up shows as hitches.", Sub, "0cc5b647-c1df-4637-891a-dec35c318583", 100),
                Power("cpu-min", "Keep the CPU at full speed", P, Risk.Moderate, Impact.Medium, "Sets the lowest processor state to 100%, so the clock never drops between frames. Uses more power and heat at idle.", Sub, "893dee8e-2bef-41e0-89c6-b55d0929964c", 100),
                Power("cpu-max", "Let the CPU reach its top speed", P, Risk.Safe, Impact.High, "Some plans and laptop tools cap the processor at 99% or lower, which quietly turns boost off. This puts the cap back at 100%.", Sub, "bc5038f7-23e0-4960-96da-33abaf5935ec", 100),
                Power("pcie-aspm", "Turn off PCIe link power saving", P, Risk.Moderate, Impact.Low, "Lets the graphics card and NVMe drive's link stay at full speed instead of napping between requests.", "501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0),
                Power("usb-awake", "Keep USB devices awake", P, Risk.Safe, Impact.Low, "Stops Windows from suspending USB ports, which can make a mouse, headset or controller drop out for a moment.", "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0),
                Power("disk-awake", "Never spin down the disk mid-session", P, Risk.Safe, Impact.Low, "A hard drive that went to sleep takes seconds to spin up, and a game loading from it freezes while it does.", "0012ee47-9041-4b5d-9b77-535fba8b1442", "6738e2c4-e8a5-4a42-b16a-e040e769756e", 0),
                Reg("throttle-off", "Stop Windows throttling background apps", P, Risk.Moderate, Impact.Low, "Power throttling slows apps Windows thinks you aren't using. Voice chat, overlays and capture tools can get caught in it while you play.",
                    ("HKLM", @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1)),

                // ---- latency and scheduling ----
                Reg("mmcss-games", "Give games priority over background work", L, Risk.Moderate, Impact.High, "Windows' multimedia scheduler has a Games profile. This gives it GPU priority 8, priority 6 and the High scheduling category so game threads win over background tasks.",
                    ("HKLM", GameTask, "GPU Priority", 8), ("HKLM", GameTask, "Priority", 6), ("HKLM", GameTask, "Scheduling Category", "High"), ("HKLM", GameTask, "SFIO Priority", "High")),
                Reg("responsiveness", "Reserve less CPU for background audio and video", L, Risk.Moderate, Impact.Medium, "By default Windows holds back 20% of the CPU for background multimedia. 10% is the lowest it allows and leaves more for the game.",
                    ("HKLM", Profile, "SystemResponsiveness", 10)),
                Reg("net-throttle", "Remove the 10 packets per millisecond network cap", L, Risk.Moderate, Impact.Medium, "Windows slows network traffic while media plays so audio doesn't stutter. On a gaming PC it just adds delay.",
                    ("HKLM", Profile, "NetworkThrottlingIndex", 0xffffffff)),
                Reg("quantum", "Short, fixed time slices for the game in front", L, Risk.Advanced, Impact.Medium, "Win32PrioritySeparation 0x26: short, fixed CPU slices with a boost for the focused window. Many competitive players use it; it can make heavy background work slower.",
                    ("HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x26)),
                Reg("gamemode", "Make sure Game Mode is on", L, Risk.Safe, Impact.Medium, "Game Mode tells Windows Update and background maintenance to wait while you play.",
                    ("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1), ("HKCU", @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1)),
                Reg("dvr-off", "Turn off background game recording", L, Risk.Safe, Impact.Medium, "Xbox Game Bar can keep recording the last few minutes in the background, which costs GPU and disk time every frame. OBS or your GPU's own recorder is unaffected.",
                    ("HKCU", @"System\GameConfigStore", "GameDVR_Enabled", 0), ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0)),
                Reg("hags", "Hardware-accelerated GPU scheduling", L, Risk.Moderate, Impact.Medium, "Lets the graphics card manage its own memory queue, which lowers latency on recent cards and is needed for DLSS frame generation.",
                    ("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)),

                // ---- GPU and display ----
                Reg("mpo-off", "Turn off multiplane overlay", G, Risk.Advanced, Impact.Low, "Multiplane overlay causes flicker and stutter on some driver and monitor mixes, especially with two screens. Only worth it if you see those.",
                    ("HKLM", @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5)),
                Reg("fse", "Give games real exclusive fullscreen", G, Risk.Moderate, Impact.Medium, "Windows runs fullscreen games in a borderless mode by default. Real exclusive fullscreen skips the desktop compositor, which some older and competitive games prefer.",
                    ("HKCU", @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2), ("HKCU", @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 1), ("HKCU", @"System\GameConfigStore", "GameDVR_FSEBehavior", 2), ("HKCU", @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 1)),
                Reg("windowed-opt", "Optimizations for windowed games", G, Risk.Safe, Impact.Medium, "Lets older DirectX games in a window or borderless use the newer flip model, which lowers latency and allows variable refresh.",
                    ("HKCU", @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "SwapEffectUpgradeEnable=1;")),
                new Tweak { Id = "refresh-max", Name = "Run the screen at its fastest refresh rate", Category = G, Risk = Risk.Safe, Impact = Impact.High,
                    Why = "Monitors often come out of the box at 60 Hz even when they can do 144 or more. Every game is capped by this.",
                    Fits = () => Hw.RefreshMax > 0, IsOn = () => Hw.RefreshNow >= Hw.RefreshMax, Apply = () => Hw.SetMaxRefresh(), Off = () => { } },
                Reg("amd-ulps", "Keep AMD's second GPU awake (ULPS off)", G, Risk.Moderate, Impact.Low, "Ultra Low Power State puts idle AMD GPUs to sleep and can cause stutter when they wake. An AMD driver setting.",
                    ("HKLM", AmdKey(), "EnableUlps", 0)),

                // ---- network ----
                new Tweak { Id = "nagle", Name = "Send small packets right away (Nagle off)", Category = N, Risk = Risk.Moderate, Impact = Impact.Medium, Admin = true,
                    Why = "Windows can hold small packets for a moment to bundle them. Turning that off on your network adapters sends inputs and position updates immediately.",
                    IsOn = () => Interfaces().Any() && Interfaces().All(p => Is("HKLM", p, "TcpAckFrequency", 1) && Is("HKLM", p, "TCPNoDelay", 1)),
                    Apply = () => { foreach (string p in Interfaces()) { Write("nagle", "Nagle off", "HKLM", p, "TcpAckFrequency", 1); Write("nagle", "Nagle off", "HKLM", p, "TCPNoDelay", 1); } } },

                // ---- storage ----
                new Tweak { Id = "trim", Name = "Keep TRIM enabled", Category = S, Risk = Risk.Safe, Impact = Impact.Medium, Admin = true,
                    Why = "TRIM lets SSDs clean up deleted space ahead of time. Without it they slow down as they fill.",
                    IsOn = () => Fsutil("behavior query DisableDeleteNotify").Contains("= 0"), Apply = () => { Store.State.Journal.Add(new Change { Kind = "cmd", Group = "trim", Label = "TRIM on", Target = "fsutil behavior set DisableDeleteNotify 0", Before = "" }); Store.Save(); Fsutil("behavior set DisableDeleteNotify 0"); } },
                new Tweak { Id = "lastaccess", Name = "Stop writing last-access times", Category = S, Risk = Risk.Safe, Impact = Impact.Low, Admin = true,
                    Why = "Windows can record every time a file is opened, which is one extra write per file a game reads.",
                    IsOn = () => Fsutil("behavior query disablelastaccess").Contains("= 1") || Fsutil("behavior query disablelastaccess").Contains("= 3"),
                    Apply = () => { Store.State.Journal.Add(new Change { Kind = "fsutil", Group = "lastaccess", Label = "Last-access times off", Target = "behavior set disablelastaccess 1", Before = "behavior set disablelastaccess 2" }); Store.Save(); Fsutil("behavior set disablelastaccess 1"); } },

                // ---- input ----
                new Tweak { Id = "mouse-accel", Name = "Turn off mouse acceleration", Category = I, Risk = Risk.Safe, Impact = Impact.High,
                    Why = "\"Enhance pointer precision\" changes how far the cursor moves based on how fast you move. Off means the same hand movement always lands in the same place.",
                    IsOn = () => Is("HKCU", @"Control Panel\Mouse", "MouseSpeed", "0"),
                    Apply = () => { Write("mouse-accel", "Mouse acceleration off", "HKCU", @"Control Panel\Mouse", "MouseSpeed", "0", RegistryValueKind.String); Write("mouse-accel", "Mouse acceleration off", "HKCU", @"Control Panel\Mouse", "MouseThreshold1", "0", RegistryValueKind.String); Write("mouse-accel", "Mouse acceleration off", "HKCU", @"Control Panel\Mouse", "MouseThreshold2", "0", RegistryValueKind.String); SystemParametersInfo(0x0004, 0, new[] { 0, 0, 0 }, 3); } },
                Reg("sticky", "No Sticky Keys pop-up when you tap Shift", I, Risk.Safe, Impact.Medium, "Pressing Shift five times opens the Sticky Keys box and drops you out of the game.",
                    ("HKCU", @"Control Panel\Accessibility\StickyKeys", "Flags", "506"), ("HKCU", @"Control Panel\Accessibility\ToggleKeys", "Flags", "58"), ("HKCU", @"Control Panel\Accessibility\Keyboard Response", "Flags", "122")),
                Reg("key-repeat", "Fastest keyboard repeat", I, Risk.Safe, Impact.Low, "Shortest delay before a held key repeats, and the fastest repeat rate.",
                    ("HKCU", @"Control Panel\Keyboard", "KeyboardDelay", "0"), ("HKCU", @"Control Panel\Keyboard", "KeyboardSpeed", "31")),

                // ---- Windows shell ----
                Reg("transparency", "Turn off window transparency", W, Risk.Safe, Impact.Low, "The see-through taskbar and Start menu cost a little GPU time all the time.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0)),
                Reg("menu-delay", "Menus appear without the fade delay", W, Risk.Safe, Impact.Low, "Windows waits 400 ms before opening a submenu. This makes it instant.",
                    ("HKCU", @"Control Panel\Desktop", "MenuShowDelay", "0")),
                Reg("animations", "Turn off window animations", W, Risk.Safe, Impact.Low, "Minimize and maximize animations off. Alt-tabbing out of a game feels snappier.",
                    ("HKCU", @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0")),
                Reg("startup-delay", "No startup delay for your apps", W, Risk.Safe, Impact.Low, "Windows waits about 10 seconds after sign-in before starting your startup apps. This starts them right away.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0)),
                Reg("bg-apps", "Stop Store apps running in the background", W, Risk.Safe, Impact.Medium, "Store apps you aren't using can keep running to fetch updates and notifications.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1)),
                Reg("tips", "No tips, suggestions and ads in Windows", W, Risk.Safe, Impact.Low, "Turns off suggested apps, tips toasts and Start menu ads, which are background downloads and pop-ups.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", 0), ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0), ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0)),

                Reg("faststart-off", "Shut down fully (Fast Startup off)", W, Risk.Moderate, Impact.Low, "Fast Startup saves part of Windows to disk instead of closing it, so glitches and old driver states can survive a shutdown. Off means every start is a clean one, a few seconds slower.",
                    ("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0)),
                Reg("edge-background", "Don't let Edge run when it's closed", W, Risk.Safe, Impact.Medium, "Edge preloads itself at sign-in and keeps running in the background after you close it.",
                    ("HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0), ("HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0)),
                Reg("chrome-background", "Don't let Chrome run when it's closed", W, Risk.Safe, Impact.Low, "Chrome can keep extensions and apps running after the last window closes.",
                    ("HKLM", @"SOFTWARE\Policies\Google\Chrome", "BackgroundModeEnabled", 0)),
                Reg("widgets-off", "Turn off the Widgets board", W, Risk.Safe, Impact.Low, "The news and weather board on the taskbar runs its own background processes, even if you never open it.",
                    ("HKLM", @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0)),
                Reg("web-search", "No web results in Start search", W, Risk.Safe, Impact.Low, "Start searches your PC only, so results show up faster and what you type isn't sent to Bing.",
                    ("HKCU", @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)),
                Reg("end-task", "End task on the taskbar's right-click menu", W, Risk.Safe, Impact.Low, "Close a frozen game from the taskbar without opening Task Manager. Windows 11.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask", 1)),
                Reg("shutdown-hang", "Don't wait long for frozen programs at shutdown", W, Risk.Moderate, Impact.Low, "Windows gives a program that isn't answering 5 seconds before it offers to end it. This makes it 2. Save your work before shutting down either way.",
                    ("HKCU", @"Control Panel\Desktop", "HungAppTimeout", "2000")),
                Reg("gamebar-button", "Stop the controller button opening Game Bar", I, Risk.Safe, Impact.Low, "Pressing the Xbox or PlayStation button in a game opens the Windows Game Bar on top of it. Steam's own use of the button isn't affected.",
                    ("HKCU", @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0)),
                Reg("winkey-snap", "No Snap pop-up when you drag a window", W, Risk.Safe, Impact.Low, "Turns off the layout box that appears at the top of the screen when you move a window. Windows 11.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableSnapBar", 0)),
                Reg("delivery-opt", "Don't upload Windows updates to other PCs", N, Risk.Safe, Impact.Medium, "Windows can send updates it downloaded to strangers' PCs, which uses your upload. Off means it only downloads from Microsoft.",
                    ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0)),

                // ---- privacy ----
                Reg("recall-off", "Turn off Recall screenshots", V, Risk.Safe, Impact.Low, "On Copilot+ PCs, Recall takes pictures of your screen every few seconds. This tells Windows never to.",
                    ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1)),
                Reg("tailored", "No ads based on your diagnostic data", V, Risk.Safe, Impact.Low, "Stops Microsoft using the data it collects to tailor tips and ads.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0)),
                Reg("feedback", "Never ask for feedback", V, Risk.Safe, Impact.Low, "Stops the pop-ups asking how you like Windows.",
                    ("HKCU", @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)),
                Reg("track-apps", "Don't track which apps you open", V, Risk.Safe, Impact.Low, "Windows counts app launches to sort Start and search results.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs", 0)),
                Reg("ad-id", "Turn off the advertising ID", V, Risk.Safe, Impact.Low, "Stops apps from using a shared ID to track you for ads.",
                    ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0)),
                Reg("telemetry", "Send Microsoft as little usage data as allowed", V, Risk.Safe, Impact.Low, "Lowers Windows' diagnostic data to the minimum your edition allows, which means less background uploading.",
                    ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0)),
                Reg("activity", "Don't keep an activity history", V, Risk.Safe, Impact.Low, "Windows records the apps and files you open for its timeline. This stops it.",
                    ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0)),
            };
            var amd = list.First(t => t.Id == "amd-ulps"); amd.Fits = () => Hw.GpuVendor == "AMD" && AmdKey() != "";
            list.First(t => t.Id == "hags").Restart = true; list.First(t => t.Id == "quantum").Restart = true; list.First(t => t.Id == "net-throttle").Restart = true;
            list.First(t => t.Id == "mpo-off").Restart = true; list.First(t => t.Id == "amd-ulps").Restart = true; list.First(t => t.Id == "nagle").Restart = true;
            list.First(t => t.Id == "faststart-off").Restart = true;
            bool eleven = Environment.OSVersion.Version.Build >= 22000;
            foreach (string id in new[] { "widgets-off", "end-task", "winkey-snap" }) list.First(t => t.Id == id).Fits = () => eleven;
            list.First(t => t.Id == "recall-off").Fits = () => Environment.OSVersion.Version.Build >= 26100;
            list.First(t => t.Id == "chrome-background").Fits = () => Process.GetProcessesByName("chrome").Length > 0 || System.IO.File.Exists(Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\Google\Chrome\Application\chrome.exe"));
            return list;
        }

        private static string AmdKey()
        {
            try
            {
                const string cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using var k = Registry.LocalMachine.OpenSubKey(cls);
                foreach (string s in k?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    if (s.Length != 4) continue;
                    using var d = k.OpenSubKey(s);
                    if ((d?.GetValue("ProviderName") as string ?? "").Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase)) return cls + "\\" + s;
                }
            }
            catch { }
            return "";
        }

        private static IEnumerable<string> Interfaces()
        {
            const string root = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
            using var k = Registry.LocalMachine.OpenSubKey(root);
            foreach (string s in k?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var i = k.OpenSubKey(s);
                if (i?.GetValue("DhcpIPAddress") is string ip && ip != "0.0.0.0" || i?.GetValue("IPAddress") is string[] a && a.Any(x => x != "0.0.0.0")) yield return root + "\\" + s;
            }
        }

        /// <summary>Applies a tweak. Returns null on success or a sentence about why it couldn't.</summary>
        public static string ApplyOne(Tweak t)
        {
            if (t.Locked) return "Needs administrator rights. Restart Lucado Booster as administrator to change it.";
            try { t.Apply(); } catch (Exception e) { return e.Message; }
            finally { Tweak.Generation++; }
            return t.Applied || t.Restart ? null : "Windows didn't take this one on this PC. Some laptops and virtual machines don't offer the setting.";
        }

        /// <summary>Puts back everything one tweak changed, newest first.</summary>
        public static string RevertOne(Tweak t)
        {
            try
            {
                var mine = Store.State.Journal.Where(c => c.Group == t.Id && !c.Reverted).Reverse().ToList();
                if (mine.Count == 0) { if (t.Off != null) { t.Off(); return null; } return "This was already on before Lucado Booster touched it, so there's nothing to put back."; }
                foreach (var c in mine) { Undo(c); c.Reverted = true; }
                Store.Save();
                return null;
            }
            catch (Exception e) { return e.Message; }
            finally { Tweak.Generation++; }
        }

        /// <summary>Undoes one journal line of any kind.</summary>
        public static void Undo(Change c)
        {
            Tweak.Generation++;
            switch (c.Kind)
            {
                case "reg": RestoreReg(c); break;
                case "powerplan": if (!string.IsNullOrEmpty(c.Before)) Native.PowerCfg("/setactive " + c.Before); break;
                case "cmd": if (c.Target.StartsWith("powercfg") && !string.IsNullOrEmpty(c.Before)) { Native.PowerCfg(c.Before); Native.PowerCfg("/setactive scheme_current"); } break;
                case "planadd":
                    // Windows won't delete the plan that's in use, so step back to High performance first
                    if (Native.PowerCfg("/getactivescheme").Contains(c.Target, StringComparison.OrdinalIgnoreCase)) Native.PowerCfg("/setactive " + Booster.High);
                    Native.PowerCfg("/delete " + c.Target); break;
                case "gpupref": Booster.RestoreGpu(c); break;
                case "service": Services.Start(c.Target); break;
                case "timer": Native.HoldFastTimer(false); break;
                case "fsutil": if (!string.IsNullOrEmpty(c.Before)) Fsutil(c.Before); break;
            }
        }

        // ---------- bundles ----------
        public sealed class Bundle { public string Name = "", Blurb = ""; public Func<Tweak, bool> Pick; }
        public static readonly Bundle[] Bundles =
        {
            new() { Name = "Safe start", Blurb = "Only the gentle ones: nothing that needs a restart and nothing with sharp edges.", Pick = t => t.Risk == Risk.Safe && !t.Restart },
            new() { Name = "Laptop", Blurb = "For battery, integrated graphics and 16 GB or less. Skips anything that keeps the CPU awake.", Pick = t => t.Risk == Risk.Safe && !new[] { "cpu-min", "cores-unpark", "pcie-aspm", "plan-high", "throttle-off" }.Contains(t.Id) },
            new() { Name = "Competitive", Blurb = "Latency first: scheduling, input, timers and the screen at full speed.", Pick = t => t.Risk != Risk.Advanced && (t.Category == "Latency and scheduling" || t.Category == "Input" || t.Category == "Network" || t.Id is "refresh-max" or "plan-high" or "cpu-max" or "cores-unpark" or "fse") },
            new() { Name = "Stream and capture", Blurb = "Room for OBS's encoder: no Windows recorder, games prioritized, nothing throttling your capture apps.", Pick = t => t.Id is "dvr-off" or "mmcss-games" or "responsiveness" or "throttle-off" or "gamemode" or "hags" or "plan-high" or "bg-apps" or "refresh-max" },
            new() { Name = "Everything that fits", Blurb = "Every switch this PC can take except the advanced ones.", Pick = t => t.Risk != Risk.Advanced },
        };

        public static List<Tweak> Open(Bundle b) => All.Where(t => t.Fits() && b.Pick(t) && !t.Applied && !t.Locked).ToList();
    }
}
