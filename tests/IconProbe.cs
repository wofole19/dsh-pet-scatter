// Verification helper: prints the real desktop icon layout + view flags.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

static class IconProbe
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr c, string cls, string w);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr hp, IntPtr a, IntPtr s, uint t, uint p);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr hp, IntPtr a, IntPtr s, uint t);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr hp, IntPtr a, byte[] b, int s, out IntPtr w);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr hp, IntPtr a, byte[] b, int s, out IntPtr r);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    struct RECT { public int L, T, R, B; }
    struct POINT { public int X, Y; }

    static IntPtr FindListView()
    {
        IntPtr prog = FindWindow("Progman", null);
        IntPtr def = prog != IntPtr.Zero ? FindWindowEx(prog, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
        if (def == IntPtr.Zero)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                var sb = new StringBuilder(64); GetClassName(h, sb, sb.Capacity);
                if (sb.ToString() == "WorkerW")
                {
                    IntPtr d = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (d != IntPtr.Zero) { found = d; return false; }
                }
                return true;
            }, IntPtr.Zero);
            def = found;
        }
        return def == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(def, IntPtr.Zero, "SysListView32", null);
    }

    static int Main(string[] args)
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
        IntPtr lv = FindListView();
        if (lv == IntPtr.Zero) { Console.WriteLine("NO_LISTVIEW"); return 1; }
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr hp = OpenProcess(0x1F0FFF, false, pid);
        IntPtr mem = VirtualAllocEx(hp, IntPtr.Zero, new IntPtr(16), 0x3000, 0x04);
        RECT rc; GetClientRect(lv, out rc);
        POINT origin = new POINT(); ClientToScreen(lv, ref origin);
        int count = (int)SendMessage(lv, 0x1004, IntPtr.Zero, IntPtr.Zero).ToInt64();
        int ex = (int)SendMessage(lv, 0x1037, IntPtr.Zero, IntPtr.Zero).ToInt64();
        int style = GetWindowLong(lv, -16);
        long spacing = (long)SendMessage(lv, 0x1033, IntPtr.Zero, IntPtr.Zero).ToInt64();
        Console.WriteLine("count=" + count);
        Console.WriteLine("snap=" + ((ex & 0x00080000) != 0));
        Console.WriteLine("autoarrange=" + ((style & 0x100) != 0));
        Console.WriteLine("exstyle=0x" + ex.ToString("X8"));
        Console.WriteLine("style=0x" + style.ToString("X8"));
        Console.WriteLine("spacing=" + (spacing & 0xFFFF) + "x" + (spacing >> 16));
        Console.WriteLine("client=" + origin.X + "," + origin.Y + "," + rc.R + "," + rc.B);
        for (int i = 0; i < count; i++)
        {
            byte[] zeros = new byte[8]; IntPtr w;
            WriteProcessMemory(hp, mem, zeros, 8, out w);
            SendMessage(lv, 0x1010, new IntPtr(i), mem);
            byte[] buf = new byte[8]; IntPtr r;
            ReadProcessMemory(hp, mem, buf, 8, out r);
            Console.WriteLine("icon=" + i + "," + (origin.X + BitConverter.ToInt32(buf, 0)) + "," + (origin.Y + BitConverter.ToInt32(buf, 4)));
        }
        VirtualFreeEx(hp, mem, IntPtr.Zero, 0x8000); CloseHandle(hp);
        return 0;
    }
}
