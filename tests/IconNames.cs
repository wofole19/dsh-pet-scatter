// Verification helper: prints desktop icon index, display name and position.
using System;
using System.Runtime.InteropServices;
using System.Text;

static class IconNames
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr c, string cls, string w);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr hp, IntPtr a, IntPtr s, uint t, uint p);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr hp, IntPtr a, byte[] b, int s, out IntPtr w);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr hp, IntPtr a, byte[] b, int s, out IntPtr r);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr hp, IntPtr a, IntPtr s, uint t);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct LVITEMW
    {
        public uint mask;
        public int iItem;
        public int iSubItem;
        public uint state;
        public uint stateMask;
        public IntPtr pszText;
        public int cchTextMax;
        public int iImage;
        public IntPtr lParam;
        public int iIndent;
        public int iGroupId;
        public uint cColumns;
        public IntPtr puColumns;
        public IntPtr piColFmt;
        public int iGroup;
    }

    static int Main()
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
        IntPtr prog = FindWindow("Progman", null);
        IntPtr def = FindWindowEx(prog, IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr lv = FindWindowEx(def, IntPtr.Zero, "SysListView32", null);
        if (lv == IntPtr.Zero) { Console.WriteLine("NO_LISTVIEW"); return 1; }
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr hp = OpenProcess(0x1F0FFF, false, pid);
        IntPtr mem = VirtualAllocEx(hp, IntPtr.Zero, new IntPtr(4096), 0x3000, 0x04);
        POINT origin = new POINT(); ClientToScreen(lv, ref origin);
        int count = (int)SendMessage(lv, 0x1004, IntPtr.Zero, IntPtr.Zero).ToInt64();
        int size = Marshal.SizeOf(typeof(LVITEMW));
        IntPtr textRemote = new IntPtr(mem.ToInt64() + 512);
        for (int i = 0; i < count; i++)
        {
            // position
            byte[] zeros = new byte[8]; IntPtr w;
            WriteProcessMemory(hp, mem, zeros, 8, out w);
            SendMessage(lv, 0x1010, new IntPtr(i), mem);
            byte[] posBuf = new byte[8]; IntPtr r;
            ReadProcessMemory(hp, mem, posBuf, 8, out r);
            int px = origin.X + BitConverter.ToInt32(posBuf, 0);
            int py = origin.Y + BitConverter.ToInt32(posBuf, 4);
            // name
            LVITEMW item = new LVITEMW();
            item.mask = 0x0001; // LVIF_TEXT
            item.iItem = i;
            item.iSubItem = 0;
            item.pszText = textRemote;
            item.cchTextMax = 260;
            byte[] structBytes = new byte[size];
            IntPtr ptr = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(item, ptr, false);
            Marshal.Copy(ptr, structBytes, 0, size);
            Marshal.FreeHGlobal(ptr);
            WriteProcessMemory(hp, mem, structBytes, size, out w);
            SendMessage(lv, 0x1073, new IntPtr(i), mem); // LVM_GETITEMTEXTW
            byte[] textBuf = new byte[520]; IntPtr tr;
            ReadProcessMemory(hp, textRemote, textBuf, 520, out tr);
            string name = Encoding.Unicode.GetString(textBuf);
            int nul = name.IndexOf('\0');
            if (nul >= 0) name = name.Substring(0, nul);
            Console.WriteLine(i + "\t" + px + "," + py + "\t" + name);
        }
        VirtualFreeEx(hp, mem, IntPtr.Zero, 0x8000); CloseHandle(hp);
        return 0;
    }
}
