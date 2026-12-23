using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;

namespace LucadoBooster.Core
{
    /// <summary>What each physical drive says about its own health. Windows only shares wear, heat and errors with administrators.</summary>
    public static class DriveHealth
    {
        public sealed class Item { public string Name = "", Type = "", Health = ""; public long Size; public int Wear = -1, Temp = -1, Hours = -1; public long BadReads = -1; public bool Bad; }
        public static List<Item> Last { get; private set; }

        public static List<Item> Read()
        {
            var all = new List<Item>();
            try
            {
                using var q = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT * FROM MSFT_PhysicalDisk");
                foreach (ManagementObject d in q.Get())
                    using (d)
                    {
                        long N(ManagementBaseObject o, string k) { try { return o[k] == null ? -1 : Convert.ToInt64(o[k]); } catch { return -1; } }
                        long bus = N(d, "BusType"), media = N(d, "MediaType"), state = N(d, "HealthStatus");
                        var i = new Item { Name = (d["FriendlyName"] as string ?? "Drive").Trim(), Size = Math.Max(0, N(d, "Size")), Type = bus == 17 ? "NVMe SSD" : media == 4 ? "SSD" : media == 3 ? "Hard drive" : bus == 7 ? "USB" : "Drive", Health = state switch { 0 => "Healthy", 1 => "Warning", 2 => "Failing", _ => "Unknown" }, Bad = state is 1 or 2 };
                        if (Native.IsAdmin)
                            try
                            {
                                foreach (ManagementObject c in d.GetRelated("MSFT_StorageReliabilityCounter"))
                                    using (c) { i.Wear = (int)N(c, "Wear"); i.Temp = (int)N(c, "Temperature"); i.Hours = (int)N(c, "PowerOnHours"); i.BadReads = N(c, "ReadErrorsUncorrected"); }
                            }
                            catch { /* some USB cases and RAID cards keep this to themselves */ }
                        if (i.Wear >= 90 || i.BadReads > 0) i.Bad = true;
                        all.Add(i);
                    }
            }
            catch { }
            return Last = all;
        }
    }
}
