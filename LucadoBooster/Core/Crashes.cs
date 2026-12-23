using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LucadoBooster.Core
{
    /// <summary>A problem Windows wrote down, in words that help.</summary>
    public sealed class Crash
    {
        public string Kind = "";     // game, app, hang, blue, power, gpu, hardware, disk, memory
        public string Title = "", What = "", Try = "", Detail = "", Key = "";
        public bool Pc;              // about the PC and not one program
        public List<DateTime> When = new();
        public DateTime Last => When.Max();
    }

    /// <summary>
    /// Reads the notes Windows keeps about crashes, blue screens, driver restarts and hardware errors, and says what they mean.
    /// It only reads, and nothing leaves the PC.
    /// </summary>
    public static class Crashes
    {
        public static List<Crash> Last { get; private set; }
        public static string Problem { get; private set; } = "";

        public static List<Crash> Read(int days = 30)
        {
            var all = new List<Crash>(); Problem = "";
            string age = $"TimeCreated[timediff(@SystemTime) &lt;= {days * 86400000L}]";
            Each("Application", $"*[System[(EventID=1000 or EventID=1002) and {age}]]", e => FromApp(e));
            Each("System", $"*[System[(EventID=41 or EventID=1001 or EventID=4101 or EventID=153 or EventID=18 or EventID=19 or EventID=20 or EventID=7 or EventID=55 or EventID=2004) and {age}]]", e => FromSystem(e));
            void Each(string log, string query, Func<EventRecord, Crash> make)
            {
                try
                {
                    using var r = new EventLogReader(new EventLogQuery(log, PathType.LogName, query.Replace("&lt;", "<")) { ReverseDirection = true });
                    for (int n = 0; n < 600; n++)
                    {
                        using var e = r.ReadEvent(); if (e == null) break;
                        try { var c = make(e); if (c != null) { c.When.Add(e.TimeCreated ?? DateTime.Now); all.Add(c); } } catch { }
                    }
                }
                catch (Exception x) { Problem = "Windows wouldn't open its records: " + x.Message; }
            }
            // a blue screen also logs "the PC restarted without shutting down". That's one event to the person who sat there.
            var blue = all.Where(c => c.Kind == "blue").Select(c => c.Last).ToList();
            all.RemoveAll(c => c.Kind == "power" && blue.Any(b => Math.Abs((b - c.Last).TotalMinutes) < 10));
            var grouped = all.GroupBy(c => c.Key).Select(g => { var c = g.First(); c.When = g.SelectMany(x => x.When).OrderByDescending(x => x).ToList(); return c; })
                .OrderByDescending(c => c.Pc).ThenByDescending(c => c.Kind is "game" or "hang").ThenByDescending(c => c.When.Count).ThenByDescending(c => c.Last).ToList();
            return Last = grouped;
        }

        private static string P(EventRecord e, int i) => i < e.Properties.Count ? Convert.ToString(e.Properties[i].Value, CultureInfo.InvariantCulture) ?? "" : "";

        private static Crash FromApp(EventRecord e)
        {
            string app = P(e, 0);
            if (e.Id == 1002 && e.ProviderName == "Application Hang")
            {
                string path = P(e, 5), n = Name(app, path, out bool game);
                return new Crash { Kind = game ? "hang" : "app", Key = "hang|" + app.ToLowerInvariant(), Title = $"{n} stopped responding", Detail = app,
                    What = "It froze and Windows closed it, or you did.", Try = game ? "Usually a heavy load, a full drive or an overlay. If it happens at the same spot, let the launcher verify the game's files." : "" };
            }
            if (e.Id != 1000 || e.ProviderName != "Application Error") return null;
            string module = P(e, 3), code = P(e, 6), full = P(e, 10); string name = Name(app, full, out bool isGame);
            var (what, fix) = Explain(module, code, isGame);
            return new Crash { Kind = isGame ? "game" : "app", Key = $"app|{app}|{module}|{code}".ToLowerInvariant(), Title = $"{name} crashed", What = what, Try = fix, Detail = $"{app} · {module} · {Hex(code)}" };
        }

        private static string Name(string app, string path, out bool game)
        {
            var g = Games.Owner(Autopilot.Library, path); game = g != null;
            return g?.Name ?? Path.GetFileNameWithoutExtension(app);
        }

        private static string Hex(string code) => code.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? code : uint.TryParse(code, out uint n) && code.Length > 8 ? "0x" + n.ToString("x8") : "0x" + code;

        /// <summary>The part of the program that broke, and the kind of error, say a lot about where to look.</summary>
        public static (string what, string fix) Explain(string module, string code, bool game)
        {
            string m = module.ToLowerInvariant(), c = Hex(code).ToLowerInvariant();
            bool Has(params string[] any) => any.Any(m.Contains);
            if (Has("nvwgf2", "nvoglv", "nvd3d", "nvgpucomp", "nvlddm", "atidx", "atio6", "amdxc", "amdvlk", "amdxx", "igd10", "igd12", "igxe", "ig9icd", "igc64"))
                return ("It broke inside your graphics driver.", "Update the driver on the Drivers page. If it started right after an update, go back to the version before. Take off any graphics card overclock and try again.");
            if (Has("d3d11", "d3d12", "dxgi", "d3d9", "dxcore", "vulkan-1"))
                return ("It broke while talking to the graphics card.", "Often the driver, an unstable overclock or an overlay. Update the driver first, then turn overlays off one at a time.");
            if (Has("gameoverlayrenderer", "rtsshooks", "discordhook", "discord_hook", "overlay", "nvspcap", "medal", "overwolf", "owclient", "reshade"))
                return ("An overlay inside the program broke it.", "Turn that overlay off for this game: Steam, Discord, RivaTuner, Overwolf and recorders all add one.");
            if (Has("easyanticheat", "battleye", "beclient", "vgk", "vanguard"))
                return ("The anti-cheat stopped it.", "Repair the anti-cheat from the game's folder or launcher and close tools that touch other programs.");
            if (Has("xaudio", "audioses", "x3daudio", "wwise", "fmod", "nahimic", "a-volute"))
                return ("It broke in the sound part.", "Update your audio driver. Nahimic and Sonic Studio are known for this, so try it with them closed.");
            if (Has("xinput", "gameinput", "dinput", "hid"))
                return ("It broke while reading a controller or other gear.", "Unplug everything you don't need and try again, then update that device's software.");
            if (Has("vcruntime", "msvcp", "ucrtbase") && c is "0xc0000135" or "0xc000007b" || c is "0xc0000135" or "0xc000007b" or "0xc0000142")
                return ("A file it needs is missing or the wrong kind.", "Install the newest Visual C++ runtimes from Microsoft (both x64 and x86), then let the launcher verify the game's files.");
            if (c == "0xc0000374") return ("Its memory got mixed up.", "If only this game does it, verify its files. If different games do, take off any memory overclock (XMP or EXPO) and run Windows Memory Diagnostic.");
            if (c is "0xc0000017" or "0xc000012d" || c == "0x0000000e") return ("It ran out of memory.", "Close browsers before you play and let Windows manage the page file size.");
            if (c is "0xc0000006") return ("Windows couldn't read part of it from the drive.", "Check the drive's health on the Storage page, then verify the game's files.");
            if (c is "0xc0000409" or "0xe06d7363" or "0xc0000420" or "0x80000003") return ("It noticed a problem in itself and quit.", game ? "Usually a bug in the game or a damaged file. Verify the game's files and remove mods." : "Usually a bug in the program. Check for an update.");
            if (c == "0xc0000005") return ("It reached for memory that wasn't its own.", game ? "Usually a bug, a mod or a damaged file: verify the game's files and try without mods. If many different games do this, suspect a memory or CPU overclock." : "Usually a bug in the program. Check for an update.");
            return ("Windows didn't say why.", game ? "Verify the game's files in its launcher and update your graphics driver." : "");
        }

        private static readonly Dictionary<uint, (string what, string fix)> Blue = new()
        {
            [0x116] = ("The graphics card stopped answering and Windows couldn't restart it.", "Update the graphics driver, take off any overclock and check the card's temperature and power cables."),
            [0x119] = ("The graphics system ran into an error it couldn't get past.", "Update the graphics driver and take off any overclock."),
            [0x124] = ("The hardware itself reported an error.", "Usually an unstable CPU overclock or undervolt, heat, or not enough power. Set the BIOS to its defaults first."),
            [0x133] = ("A driver held up the whole PC.", "Often a storage, network or USB driver. Update the chipset and network drivers and the drive's firmware."),
            [0x139] = ("Windows found damaged data in its own memory.", "Usually a driver. If it keeps happening, test your memory with Windows Memory Diagnostic."),
            [0x1A] = ("Something went wrong with memory.", "Turn off XMP or EXPO in the BIOS and run Windows Memory Diagnostic."),
            [0x50] = ("A driver or bad memory pointed at something that wasn't there.", "Undo the last thing you installed, then run Windows Memory Diagnostic."),
            [0x0A] = ("A driver used memory it shouldn't have.", "Update drivers, newest installed first. A memory overclock can cause it too."),
            [0xD1] = ("A driver used memory it shouldn't have.", "Often a network driver. Update it on the Drivers page."),
            [0x3B] = ("A driver or part of Windows made a mistake.", "Update your graphics driver and Windows."),
            [0x7E] = ("A driver crashed.", "Undo the last driver or program you installed."), [0x1E] = ("A driver crashed.", "Undo the last driver or program you installed."),
            [0x7A] = ("Windows couldn't read from the drive.", "Check the drive's health on the Storage page and back up what matters."), [0x77] = ("Windows couldn't read from the drive.", "Check the drive's health on the Storage page and back up what matters."),
            [0x9F] = ("A device didn't wake up or go to sleep properly.", "Update chipset, network and USB drivers, and try with other USB gear unplugged."),
            [0xEF] = ("A part of Windows that has to run stopped.", "Check the drive's health on the Storage page, then run “sfc /scannow” as administrator."),
            [0x101] = ("A CPU core stopped answering.", "Take off any CPU overclock or undervolt.")
        };

        private static Crash FromSystem(EventRecord e)
        {
            string from = e.ProviderName ?? "";
            if (e.Id == 1001 && from.Contains("WER-SystemErrorReporting"))
            {
                var m = Regex.Match(P(e, 0), "0x([0-9a-fA-F]+)"); uint code = m.Success ? Convert.ToUInt32(m.Groups[1].Value, 16) : 0;
                var (what, fix) = BlueText(code);
                return new Crash { Kind = "blue", Pc = true, Key = "blue|" + code, Title = "Blue screen", What = what, Try = fix, Detail = $"Stop code 0x{code:X}" };
            }
            if (e.Id == 41 && from.Contains("Kernel-Power"))
            {
                uint code = 0; try { code = uint.Parse(XElement.Parse(e.ToXml()).Descendants().First(x => (string)x.Attribute("Name") == "BugcheckCode").Value); } catch { }
                if (code != 0) { var (what, fix) = BlueText(code); return new Crash { Kind = "blue", Pc = true, Key = "blue|" + code, Title = "Blue screen", What = what, Try = fix, Detail = $"Stop code 0x{code:X}" }; }
                return new Crash { Kind = "power", Pc = true, Key = "power", Title = "The PC went off without shutting down", What = "Windows wasn't shut down first. That's a power cut, holding the power button, or the PC turning itself off.",
                    Try = "If it happens in the middle of a game, look at heat and the power supply: a card that pulls more than the supply can give turns the whole PC off.", Detail = "Kernel-Power 41" };
            }
            if (e.Id == 4101 && from == "Display" || e.Id == 153 && from.StartsWith("nvlddmkm"))
                return new Crash { Kind = "gpu", Pc = true, Key = "gpu", Title = "Your graphics driver stopped and restarted", What = "The picture freezes or goes black for a moment, and the game often closes.", Try = "Update the graphics driver, take off any overclock or undervolt, and check that the card isn't running hot.", Detail = $"{from} {e.Id}" };
            if (from.Contains("WHEA-Logger") && e.Id is 18 or 19 or 20 && from.Contains("WHEA"))
                return new Crash { Kind = "hardware", Pc = true, Key = "whea" + (e.Id == 19 ? "c" : "f"), Title = e.Id == 19 ? "The hardware reported errors it could correct" : "The hardware reported a serious error", What = "The CPU, memory or a slot told Windows something went wrong inside it.", Try = "Set any overclock, undervolt, XMP or EXPO back to default and see if it stops.", Detail = $"WHEA {e.Id}" };
            if (e.Id == 7 && from.Equals("disk", StringComparison.OrdinalIgnoreCase) || e.Id == 153 && from.Equals("disk", StringComparison.OrdinalIgnoreCase))
                return new Crash { Kind = "disk", Pc = true, Key = "disk" + e.Id, Title = e.Id == 7 ? "A drive has bad spots" : "A drive was slow to answer", What = e.Id == 7 ? "Windows tried to read a part of the drive that no longer works." : "Windows had to ask the drive again. Games freeze for a second when that happens.", Try = "Back up what matters, then check the drive's health on the Storage page. A loose cable can cause it too.", Detail = $"{P(e, 0)} · disk {e.Id}" };
            if (e.Id == 55 && from.Contains("Ntfs", StringComparison.OrdinalIgnoreCase))
                return new Crash { Kind = "disk", Pc = true, Key = "ntfs", Title = "A drive's file list is damaged", What = "Files can go missing or refuse to open.", Try = "Back up what matters and run “chkdsk /f” on that drive as administrator.", Detail = "Ntfs 55" };
            if (e.Id == 2004 && from.Contains("Resource-Exhaustion"))
                return new Crash { Kind = "memory", Pc = true, Key = "memory", Title = "Windows ran out of memory", What = "Programs start closing by themselves when this happens.", Try = "Close browsers before you play and let Windows manage the page file size. If it's often, more RAM is the real fix.", Detail = "Resource exhaustion 2004" };
            return null;
        }

        private static (string, string) BlueText(uint code) => Blue.TryGetValue(code, out var b) ? b : ("Windows hit an error it couldn't recover from.", "Update Windows and your drivers, and undo anything you installed just before it started.");
    }
}
