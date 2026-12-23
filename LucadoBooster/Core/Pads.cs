using System.Runtime.InteropServices;

namespace LucadoBooster.Core
{
    /// <summary>Reads controllers through XInput, the same way games do.</summary>
    public static class Pads
    {
        [StructLayout(LayoutKind.Sequential)] public struct Pad { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)] private struct Buzz { public ushort Low, High; }
        [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint i, out Pad p);
        [DllImport("xinput1_4.dll")] private static extern uint XInputSetState(uint i, ref Buzz b);

        /// <summary>The first controller that answers, or -1.</summary>
        public static int Find() { try { for (uint i = 0; i < 4; i++) if (XInputGetState(i, out _) == 0) return (int)i; } catch { } return -1; }
        public static bool Read(int i, out Pad p) { p = default; try { return i >= 0 && XInputGetState((uint)i, out p) == 0; } catch { return false; } }
        public static void Rumble(int i, double power) { try { var b = new Buzz { Low = (ushort)(power * 65535), High = (ushort)(power * 65535) }; if (i >= 0) XInputSetState((uint)i, ref b); } catch { } }

        private static readonly (ushort bit, string name)[] Names = { (0x1000, "A"), (0x2000, "B"), (0x4000, "X"), (0x8000, "Y"), (0x100, "LB"), (0x200, "RB"), (0x40, "Left stick"), (0x80, "Right stick"), (1, "Up"), (2, "Down"), (4, "Left"), (8, "Right"), (0x10, "Start"), (0x20, "Back") };
        public static string Held(ushort b) { var l = new System.Collections.Generic.List<string>(); foreach (var (bit, n) in Names) if ((b & bit) != 0) l.Add(n); return string.Join(", ", l); }
    }
}
