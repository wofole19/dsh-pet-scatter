// Measure the cost of moving all desktop icons with different ListView techniques.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

static class MoveSpeed
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr c, string cls, string w);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr hp, IntPtr a, IntPtr s, uint t, uint p);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr hp, IntPtr a, byte[] b, int s, out IntPtr w);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr hp, IntPtr a, byte[] b, int s, out IntPtr r);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr hp, IntPtr a, IntPtr s, uint t);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static IntPtr lv, hp, mem;
    const uint LVM_SETITEMPOSITION = 0x100F;
    const uint LVM_SETITEMPOSITION32 = 0x1031;
    const uint WM_SETREDRAW = 0x000B;

    static int[] Pos(int i)
    {
        byte[] z = new byte[8]; IntPtr w;
        WriteProcessMemory(hp, mem, z, 8, out w);
        SendMessage(lv, 0x1010, new IntPtr(i), mem);
        byte[] b = new byte[8]; IntPtr r;
        ReadProcessMemory(hp, mem, b, 8, out r);
        return new int[] { BitConverter.ToInt32(b, 0), BitConverter.ToInt32(b, 4) };
    }

    static void Set32(int i, int x, int y)
    {
        byte[] pt = new byte[8]; BitConverter.GetBytes(x).CopyTo(pt, 0); BitConverter.GetBytes(y).CopyTo(pt, 4);
        IntPtr w;
        WriteProcessMemory(hp, mem, pt, 8, out w);
        SendMessage(lv, LVM_SETITEMPOSITION32, new IntPtr(i), mem);
    }

    static void Set16(int i, int x, int y)
    {
        SendMessage(lv, LVM_SETITEMPOSITION, new IntPtr(i), new IntPtr((y << 16) | (x & 0xFFFF)));
    }

    static void Main()
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
        IntPtr prog = FindWindow("Progman", null);
        IntPtr def = FindWindowEx(prog, IntPtr.Zero, "SHELLDLL_DefView", null);
        lv = FindWindowEx(def, IntPtr.Zero, "SysListView32", null);
        if (lv == IntPtr.Zero) { Console.WriteLine("NO_LISTVIEW"); return; }
        uint pid; GetWindowThreadProcessId(lv, out pid);
        hp = OpenProcess(0x1F0FFF, false, pid);
        mem = VirtualAllocEx(hp, IntPtr.Zero, new IntPtr(64), 0x3000, 0x04);
        int count = (int)SendMessage(lv, 0x1004, IntPtr.Zero, IntPtr.Zero).ToInt64();
        int[] ox = new int[count], oy = new int[count];
        for (int i = 0; i < count; i++) { int[] p = Pos(i); ox[i] = p[0]; oy[i] = p[1]; }
        Console.WriteLine("icons=" + count);

        // 1. SETITEMPOSITION32 + WriteProcessMemory, individually
        var sw = Stopwatch.StartNew();
        for (int rep = 0; rep < 10; rep++)
            for (int i = 0; i < count; i++) Set32(i, ox[i] + ((rep & 1) == 0 ? 1 : -1), oy[i]);
        sw.Stop();
        Console.WriteLine("SETITEMPOSITION32  (10 frames, " + count + " icons): " + (sw.ElapsedMilliseconds / 10.0).ToString("F2") + " ms/frame");

        // 2. LVM_SETITEMPOSITION (packed lParam), individually
        sw.Restart();
        for (int rep = 0; rep < 10; rep++)
            for (int i = 0; i < count; i++) Set16(i, ox[i] + ((rep & 1) == 0 ? 1 : -1), oy[i]);
        sw.Stop();
        Console.WriteLine("SETITEMPOSITION    (10 frames, " + count + " icons): " + (sw.ElapsedMilliseconds / 10.0).ToString("F2") + " ms/frame");

        // 3. SETITEMPOSITION32 with WM_SETREDRAW off/on around the burst
        sw.Restart();
        for (int rep = 0; rep < 10; rep++)
        {
            SendMessage(lv, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < count; i++) Set32(i, ox[i] + ((rep & 1) == 0 ? 1 : -1), oy[i]);
            SendMessage(lv, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
        }
        sw.Stop();
        Console.WriteLine("SETITEMPOSITION32 + WM_SETREDRAW (no RedrawWindow): " + (sw.ElapsedMilliseconds / 10.0).ToString("F2") + " ms/frame");

        // 4. SETITEMPOSITION (16-bit) + WM_SETREDRAW
        sw.Restart();
        for (int rep = 0; rep < 10; rep++)
        {
            SendMessage(lv, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < count; i++) Set16(i, ox[i] + ((rep & 1) == 0 ? 1 : -1), oy[i]);
            SendMessage(lv, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
        }
        sw.Stop();
        Console.WriteLine("SETITEMPOSITION    + WM_SETREDRAW: " + (sw.ElapsedMilliseconds / 10.0).ToString("F2") + " ms/frame");

        // restore
        for (int i = 0; i < count; i++) Set16(i, ox[i], oy[i]);
        System.Threading.Thread.Sleep(200);
        int bad = 0;
        for (int i = 0; i < count; i++) { int[] p = Pos(i); if (p[0] != ox[i] || p[1] != oy[i]) bad++; }
        Console.WriteLine("restored mismatches=" + bad);
        VirtualFreeEx(hp, mem, IntPtr.Zero, 0x8000); CloseHandle(hp);
    }
}
