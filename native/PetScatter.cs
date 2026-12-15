// dsh-pet-scatter native helper
// Moves the real Windows desktop icons (Explorer SysListView32) with a tiny
// physics simulation driven by the desktop pet's live bounding box (UDP).
// Because these are the real desktop items, double-click still launches the app.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace DshPetScatter
{
    internal static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        public static extern bool ClientToScreen(IntPtr hWnd, ref POINT pt);

        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int index, int value);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT pt);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr VirtualAllocEx(IntPtr hp, IntPtr addr, IntPtr size, uint allocType, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool VirtualFreeEx(IntPtr hp, IntPtr addr, IntPtr size, uint freeType);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteProcessMemory(IntPtr hp, IntPtr addr, byte[] buf, int size, out IntPtr written);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(IntPtr hp, IntPtr addr, byte[] buf, int size, out IntPtr read);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);

        public struct RECT { public int Left, Top, Right, Bottom; }
        public struct POINT { public int X, Y; }
    }

    internal sealed class IconState
    {
        public int Index;
        public double X, Y;       // top-left, screen pixels (physical)
        public double OX, OY;     // original top-left
        public double VX, VY;
        public double LastSentX = double.NaN, LastSentY = double.NaN;
        public bool Eaten;        // swallowed: hidden under the pet until it farts
        public string EatenBy = "";
    }

    internal sealed class PetState
    {
        public string Id = "";
        public double Left, Top, Right, Bottom;
        public double CX, CY;
        public double VX, VY;
        public long LastSeen;
        public long LastMoved;
        public bool HasVelocity;
    }

    internal sealed class Command
    {
        public string Kind;
        public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
    }

    internal sealed class Engine
    {
        const uint LVM_GETITEMCOUNT = 0x1004;
        // LVM_GETITEMPOSITION is LVM_FIRST + 16. 0x100E (LVM_FIRST + 14) is
        // LVM_GETITEMRECT and yields the visual bounds, which are offset from
        // the item position by the icon padding.
        const uint LVM_GETITEMPOSITION = 0x1010;
        const uint LVM_SETITEMPOSITION32 = 0x1031;
        const uint LVM_GETITEMSPACING = 0x1033;
        const uint LVM_SETEXTENDEDLISTVIEWSTYLE = 0x1036;
        const uint LVM_GETEXTENDEDLISTVIEWSTYLE = 0x1037;
        const uint LVM_GETITEMTEXTW = 0x1073;
        const uint WM_SETREDRAW = 0x000B;
        const int LVS_EX_SNAPTOGRID = 0x00080000;
        const int LVS_AUTOARRANGE = 0x00000100;
        const int GWL_STYLE = -16;
        const int GWL_EXSTYLE = -20;
        const int VK_LBUTTON = 0x01;
        const int SCATTER_CONTROL_PORT = 47832;
        const uint PROCESS_ALL_ACCESS = 0x1F0FFF;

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

        readonly object gate = new object();
        readonly object iconLock = new object();
        readonly object petLock = new object();
        readonly Queue<Command> commands = new Queue<Command>();
        readonly Dictionary<string, PetState> pets = new Dictionary<string, PetState>();
        readonly Random rng = new Random();
        readonly string statePath;
        readonly int udpPort;

        IntPtr lv, hp, mem;
        int originX, originY, clientW, clientH;
        int spacingX = 115, spacingY = 147;
        bool origExtSnap, origAutoArrange;
        bool hadSnapFlag, hadAutoArrangeFlag;
        bool active, running, pausedForDrag, dirty;
        volatile bool stopping;
        volatile int movedCount, petCount;
        volatile bool lastMouseDown;
        volatile int fps;
        volatile int stepMs;
        volatile int sendMs;
        long fpsFrames, fpsWindowStart;
        bool hasDragCandidate;
        int dragCandidateIndex = -1;
        int dragStartX, dragStartY;
        string dragCandidateName = "";
        volatile int eatenCount;
        long fartAtMs;
        static readonly string[] EatAnimations = { "大口吃零食", "吃白饭", "吃Token", "吃西瓜", "吃冰淇淋融化" };
        string lastError = "";
        List<IconState> icons = new List<IconState>();
        Thread physicsThread;
        Thread udpThread;
        UdpClient udp;
        JavaScriptSerializer serializer = new JavaScriptSerializer();

        public Engine(string statePath, int udpPort)
        {
            this.statePath = statePath;
            this.udpPort = udpPort;
        }

        public bool Active { get { return active; } }
        public int IconCount { get { lock (iconLock) { return icons.Count; } } }
        public int MovedCount { get { return movedCount; } }
        public int PetCount { get { return petCount; } }
        public string LastError { get { return lastError ?? ""; } }
        public bool RestoredLeftover { get; private set; }
        public string ReadyJson()
        {
            return "{\"type\":\"ready\",\"ok\":" + JsonBool(lv != IntPtr.Zero) +
                   ",\"active\":" + JsonBool(active) +
                   ",\"iconCount\":" + IconCount +
                   ",\"spacingX\":" + spacingX +
                   ",\"spacingY\":" + spacingY +
                   ",\"restoredLeftover\":" + JsonBool(RestoredLeftover) +
                   ",\"error\":\"" + JsonEscape(lastError) + "\"}";
        }

        static string JsonBool(bool v) { return v ? "true" : "false"; }

        public static string JsonEscape(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public string StatusJson()
        {
            var sb = new StringBuilder(256);
            sb.Append("{\"type\":\"status\",\"ok\":true");
            sb.Append(",\"active\":").Append(JsonBool(active));
            sb.Append(",\"iconCount\":").Append(IconCount);
            sb.Append(",\"movedCount\":").Append(movedCount);
            sb.Append(",\"petCount\":").Append(petCount);
            sb.Append(",\"eatenCount\":").Append(eatenCount);
            sb.Append(",\"spacingX\":").Append(spacingX);
            sb.Append(",\"spacingY\":").Append(spacingY);
            sb.Append(",\"fps\":").Append(fps);
            sb.Append(",\"stepMs\":").Append(stepMs);
            sb.Append(",\"sendMs\":").Append(sendMs);
            sb.Append(",\"error\":\"").Append(JsonEscape(lastError)).Append("\"}");
            return sb.ToString();
        }

        // ---------- desktop icon access ----------

        static IntPtr FindDesktopListView()
        {
            IntPtr progman = Native.FindWindow("Progman", null);
            IntPtr def = progman != IntPtr.Zero ? Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
            if (def == IntPtr.Zero)
            {
                IntPtr foundDef = IntPtr.Zero;
                Native.EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    StringBuilder sb = new StringBuilder(64);
                    Native.GetClassName(h, sb, sb.Capacity);
                    if (sb.ToString() == "WorkerW")
                    {
                        IntPtr d = Native.FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                        if (d != IntPtr.Zero) { foundDef = d; return false; }
                    }
                    return true;
                }, IntPtr.Zero);
                def = foundDef;
            }
            if (def == IntPtr.Zero) return IntPtr.Zero;
            return Native.FindWindowEx(def, IntPtr.Zero, "SysListView32", null);
        }

        bool Acquire()
        {
            ReleaseHandles();
            IntPtr h = FindDesktopListView();
            if (h == IntPtr.Zero) { lastError = "desktop-listview-not-found"; return false; }
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (pid == 0) { lastError = "desktop-process-not-found"; return false; }
            IntPtr proc = Native.OpenProcess(PROCESS_ALL_ACCESS, false, pid);
            if (proc == IntPtr.Zero) { lastError = "open-process-failed:" + Marshal.GetLastWin32Error(); return false; }
            IntPtr remote = Native.VirtualAllocEx(proc, IntPtr.Zero, new IntPtr(4096), 0x3000, 0x04);
            if (remote == IntPtr.Zero)
            {
                Native.CloseHandle(proc);
                lastError = "virtualalloc-failed:" + Marshal.GetLastWin32Error();
                return false;
            }
            lv = h; hp = proc; mem = remote;
            Native.RECT rc;
            Native.GetClientRect(lv, out rc);
            Native.POINT pt = new Native.POINT();
            Native.ClientToScreen(lv, ref pt);
            originX = pt.X; originY = pt.Y;
            clientW = rc.Right - rc.Left; clientH = rc.Bottom - rc.Top;
            long spacing = (long)Native.SendMessage(lv, LVM_GETITEMSPACING, IntPtr.Zero, IntPtr.Zero).ToInt64();
            int sw = (int)(spacing & 0xFFFF);
            int sh = (int)((spacing >> 16) & 0xFFFF);
            if (sw > 20 && sw < 600) spacingX = sw;
            if (sh > 20 && sh < 800) spacingY = sh;
            lastError = "";
            return true;
        }

        void ReleaseHandles()
        {
            if (mem != IntPtr.Zero && hp != IntPtr.Zero)
            {
                try { Native.VirtualFreeEx(hp, mem, IntPtr.Zero, 0x8000); } catch { }
            }
            if (hp != IntPtr.Zero) { try { Native.CloseHandle(hp); } catch { } }
            lv = IntPtr.Zero; hp = IntPtr.Zero; mem = IntPtr.Zero;
        }

        int ItemCount()
        {
            if (lv == IntPtr.Zero || !Native.IsWindow(lv)) return 0;
            return (int)Native.SendMessage(lv, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt64();
        }

        bool GetItemClientPos(int index, out int x, out int y)
        {
            x = 0; y = 0;
            if (hp == IntPtr.Zero || mem == IntPtr.Zero) return false;
            byte[] zeros = new byte[8];
            IntPtr written;
            if (!Native.WriteProcessMemory(hp, mem, zeros, 8, out written)) return false;
            Native.SendMessage(lv, LVM_GETITEMPOSITION, new IntPtr(index), mem);
            byte[] buf = new byte[8];
            IntPtr read;
            if (!Native.ReadProcessMemory(hp, mem, buf, 8, out read)) return false;
            x = BitConverter.ToInt32(buf, 0);
            y = BitConverter.ToInt32(buf, 4);
            return true;
        }

        void SetItemClientPos(int index, int x, int y)
        {
            if (hp == IntPtr.Zero || mem == IntPtr.Zero) return;
            byte[] pt = new byte[8];
            BitConverter.GetBytes(x).CopyTo(pt, 0);
            BitConverter.GetBytes(y).CopyTo(pt, 4);
            IntPtr written;
            if (!Native.WriteProcessMemory(hp, mem, pt, 8, out written)) return;
            Native.SendMessage(lv, LVM_SETITEMPOSITION32, new IntPtr(index), mem);
        }

        string GetItemName(int index)
        {
            if (hp == IntPtr.Zero || mem == IntPtr.Zero || lv == IntPtr.Zero) return "";
            try
            {
                IntPtr textPtr = new IntPtr(mem.ToInt64() + 512);
                LVITEMW item = new LVITEMW();
                item.mask = 0x0001; // LVIF_TEXT
                item.iItem = index;
                item.iSubItem = 0;
                item.pszText = textPtr;
                item.cchTextMax = 260;
                int size = Marshal.SizeOf(typeof(LVITEMW));
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(item, ptr, false);
                    byte[] bytes = new byte[size];
                    Marshal.Copy(ptr, bytes, 0, size);
                    IntPtr written;
                    if (!Native.WriteProcessMemory(hp, mem, bytes, size, out written)) return "";
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
                Native.SendMessage(lv, LVM_GETITEMTEXTW, new IntPtr(index), mem);
                byte[] buf = new byte[520];
                IntPtr read;
                if (!Native.ReadProcessMemory(hp, textPtr, buf, 520, out read)) return "";
                string name = Encoding.Unicode.GetString(buf);
                int nul = name.IndexOf('\0');
                if (nul >= 0) name = name.Substring(0, nul);
                return name.Trim();
            }
            catch
            {
                return "";
            }
        }

        static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (text.Length <= max) return text;
            return text.Substring(0, Math.Max(1, max - 1)) + "…";
        }

        string PickEatAnimation()
        {
            return EatAnimations[rng.Next(EatAnimations.Length)];
        }

        static string Fmt(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        void SendPetCommand(string json)
        {
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(json);
                using (UdpClient sender = new UdpClient())
                {
                    sender.Send(data, data.Length, "127.0.0.1", SCATTER_CONTROL_PORT);
                }
            }
            catch
            {
                /* the pet helper may be closed */
            }
        }

        void ResetPetBelly()
        {
            SendPetCommand("{\"t\":\"scatter\",\"action\":\"reset\"}");
        }

        void DebugLog(string message)
        {
            try
            {
                string logPath = statePath + ".log";
                if (File.Exists(logPath) && new FileInfo(logPath).Length > 200000) File.Delete(logPath);
                File.AppendAllText(logPath,
                    "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + message + Environment.NewLine);
            }
            catch { }
        }

        void CancelEaten()
        {
            lock (iconLock)
            {
                foreach (var ic in icons)
                {
                    ic.Eaten = false;
                    ic.EatenBy = "";
                }
                eatenCount = 0;
                fartAtMs = 0;
            }
            hasDragCandidate = false;
            dragCandidateIndex = -1;
            dragCandidateName = "";
        }

        PetState FindPetAt(int x, int y, int expand)
        {
            long now = TickMs();
            PetState best = null;
            double bestD = double.MaxValue;
            lock (petLock)
            {
                foreach (var p in pets.Values)
                {
                    if (now - p.LastSeen > 1500) continue;
                    if (x < p.Left - expand || x > p.Right + expand || y < p.Top - expand || y > p.Bottom + expand) continue;
                    double cx = (p.Left + p.Right) / 2.0, cy = (p.Top + p.Bottom) / 2.0;
                    double d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = new PetState
                        {
                            Id = p.Id, Left = p.Left, Top = p.Top, Right = p.Right, Bottom = p.Bottom, LastSeen = p.LastSeen
                        };
                    }
                }
            }
            return best;
        }

        int GetListViewExStyle()
        {
            return (int)Native.SendMessage(lv, LVM_GETEXTENDEDLISTVIEWSTYLE, IntPtr.Zero, IntPtr.Zero).ToInt64();
        }

        void SuppressAutoArrange()
        {
            if (lv == IntPtr.Zero) return;
            Native.SendMessage(lv, LVM_SETEXTENDEDLISTVIEWSTYLE, new IntPtr(LVS_EX_SNAPTOGRID), IntPtr.Zero);
            int style = Native.GetWindowLong(lv, GWL_STYLE);
            if ((style & LVS_AUTOARRANGE) != 0)
                Native.SetWindowLong(lv, GWL_STYLE, style & ~LVS_AUTOARRANGE);
        }

        void RestoreViewFlags()
        {
            if (lv == IntPtr.Zero) return;
            if (hadSnapFlag)
                Native.SendMessage(lv, LVM_SETEXTENDEDLISTVIEWSTYLE, new IntPtr(LVS_EX_SNAPTOGRID), new IntPtr(LVS_EX_SNAPTOGRID));
            if (hadAutoArrangeFlag)
            {
                int style = Native.GetWindowLong(lv, GWL_STYLE);
                Native.SetWindowLong(lv, GWL_STYLE, style | LVS_AUTOARRANGE);
            }
        }

        void ReadIconsKeepOriginals(bool keepOriginals)
        {
            int count = ItemCount();
            var list = new List<IconState>(count);
            for (int i = 0; i < count; i++)
            {
                int cx, cy;
                if (!GetItemClientPos(i, out cx, out cy)) continue;
                double sx = originX + cx, sy = originY + cy;
                var ic = new IconState { Index = i, X = sx, Y = sy };
                IconState old = null;
                if (keepOriginals)
                {
                    for (int k = 0; k < icons.Count; k++)
                    {
                        if (icons[k].Index == i) { old = icons[k]; break; }
                    }
                }
                if (old != null)
                {
                    ic.OX = old.OX; ic.OY = old.OY;
                    ic.Eaten = old.Eaten; ic.EatenBy = old.EatenBy;
                }
                else
                {
                    ic.OX = sx; ic.OY = sy;
                }
                list.Add(ic);
            }
            lock (iconLock) { icons = list; }
            dirty = true;
        }

        void ApplyNoSnap()
        {
            if (lv == IntPtr.Zero) return;
            if (!Native.IsWindow(lv)) return;
            Native.SendMessage(lv, LVM_SETEXTENDEDLISTVIEWSTYLE, new IntPtr(LVS_EX_SNAPTOGRID), IntPtr.Zero);
            int style = Native.GetWindowLong(lv, GWL_STYLE);
            if ((style & LVS_AUTOARRANGE) != 0)
                Native.SetWindowLong(lv, GWL_STYLE, style & ~LVS_AUTOARRANGE);
        }

        void Enable()
        {
            if (active) { return; }
            if (lv == IntPtr.Zero || !Native.IsWindow(lv))
            {
                if (!Acquire()) return;
            }
            // Capture the user's original arrangement and view flags now.
            ReadIconsKeepOriginals(false);
            int ex = GetListViewExStyle();
            int style = Native.GetWindowLong(lv, GWL_STYLE);
            origExtSnap = (ex & LVS_EX_SNAPTOGRID) != 0;
            origAutoArrange = (style & LVS_AUTOARRANGE) != 0;
            hadSnapFlag = origExtSnap;
            hadAutoArrangeFlag = origAutoArrange;
            active = true;
            pausedForDrag = false;
            dirty = false;
            ApplyNoSnap();
            CancelEaten();
            ResetPetBelly();
            SaveState();
            lastError = "";
        }

        void RestorePositions(bool toOriginals)
        {
            lock (iconLock)
            {
                Native.SendMessage(lv, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                try
                {
                    foreach (var ic in icons)
                    {
                        double tx = toOriginals ? ic.OX : ic.X;
                        double ty = toOriginals ? ic.OY : ic.Y;
                        int cx = (int)Math.Round(tx - originX);
                        int cy = (int)Math.Round(ty - originY);
                        SetItemClientPos(ic.Index, cx, cy);
                        ic.X = tx; ic.Y = ty;
                        ic.VX = 0; ic.VY = 0;
                        ic.LastSentX = double.NaN; ic.LastSentY = double.NaN;
                    }
                }
                finally { Native.SendMessage(lv, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero); }
            }
            movedCount = 0;
        }

        void Disable()
        {
            if (!active) { DeleteState(); ResetPetBelly(); return; }
            RestorePositions(true);
            CancelEaten();
            ResetPetBelly();
            RestoreViewFlags();
            active = false;
            pausedForDrag = false;
            DeleteState();
            movedCount = 0;
        }

        void Restore()
        {
            if (!active) { return; }
            RestorePositions(true);
            CancelEaten();
            ResetPetBelly();
            movedCount = 0;
        }

        void ResyncAfterDrag()
        {
            // Adopt the positions the user sees now as the simulation truth,
            // but keep the recorded original positions for "restore".
            lock (iconLock)
            {
                int count = ItemCount();
                if (count == icons.Count)
                {
                    foreach (var ic in icons)
                    {
                        if (ic.Eaten) continue;
                        int cx, cy;
                        if (!GetItemClientPos(ic.Index, out cx, out cy)) continue;
                        ic.X = originX + cx; ic.Y = originY + cy;
                        ic.VX = 0; ic.VY = 0;
                        ic.LastSentX = double.NaN; ic.LastSentY = double.NaN;
                    }
                }
            }
            if (countChanged()) ReadIconsKeepOriginals(true);
        }

        /// <summary>
        /// A drag started. Remember the desktop icon under the cursor, but only
        /// when the press really landed on the desktop ListView (not on DSH, an
        /// app window, or the pet itself).
        /// </summary>
        void BeginDragProbe()
        {
            hasDragCandidate = false;
            dragCandidateIndex = -1;
            dragCandidateName = "";
            Native.POINT cur;
            if (!Native.GetCursorPos(out cur)) return;
            PetState pressPet = FindPetAt(cur.X, cur.Y, 0);
            // Pressing the pet (or a bubble/menu belonging to it) is not feeding.
            if (pressPet != null)
            {
                DebugLog("mouse-down on pet " + pressPet.Id + " at " + cur.X + "," + cur.Y);
                return;
            }
            if (lv == IntPtr.Zero || !Native.IsWindow(lv)) return;
            IntPtr top = Native.WindowFromPoint(cur);
            if (top != lv)
            {
                DebugLog("mouse-down at " + cur.X + "," + cur.Y + " top=" + top + " (not desktop listview)");
                return;
            }
            IconState best = null;
            double bestD = double.MaxValue;
            double leftOff = spacingX * 0.183, topOff = 3.0;
            double w = spacingX - 1.0, h = spacingY * 0.70;
            lock (iconLock)
            {
                foreach (var ic in icons)
                {
                    if (ic.Eaten) continue;
                    double left = ic.X - leftOff, topY = ic.Y + topOff;
                    if (cur.X < left || cur.X > left + w || cur.Y < topY || cur.Y > topY + h) continue;
                    double cx = left + w / 2.0, cy = topY + h / 2.0;
                    double d = (cur.X - cx) * (cur.X - cx) + (cur.Y - cy) * (cur.Y - cy);
                    if (d < bestD) { bestD = d; best = ic; }
                }
            }
            if (best == null)
            {
                DebugLog("mouse-down at " + cur.X + "," + cur.Y + " no icon under cursor");
                return;
            }
            hasDragCandidate = true;
            dragCandidateIndex = best.Index;
            dragStartX = cur.X;
            dragStartY = cur.Y;
            dragCandidateName = GetItemName(best.Index);
            DebugLog("drag-start icon=" + best.Index + " name='" + dragCandidateName + "' at " + cur.X + "," + cur.Y);
        }

        /// <summary>
        /// Mouse released: resync the icon positions and, if the user dragged a
        /// desktop icon onto the pet in this gesture, swallow that icon. Icons
        /// knocked around by the pet never take this path, so they are never eaten.
        /// </summary>
        void EndDragProbeAndResync(long now)
        {
            bool hadCandidate = hasDragCandidate;
            int cand = dragCandidateIndex;
            int sx = dragStartX, sy = dragStartY;
            string candName = dragCandidateName;
            hasDragCandidate = false;
            dragCandidateIndex = -1;
            dragCandidateName = "";

            PetState droppedPet = null;
            if (hadCandidate)
            {
                Native.POINT up;
                if (Native.GetCursorPos(out up))
                {
                    int dx = Math.Abs(up.X - sx), dy = Math.Abs(up.Y - sy);
                    if (Math.Max(dx, dy) >= 16)
                    {
                        droppedPet = FindPetAt(up.X, up.Y, 18);
                    }
                    DebugLog("drag-end at " + up.X + "," + up.Y + " distance=" + Math.Max(dx, dy) +
                             " candidate=" + cand + " droppedPet=" + (droppedPet != null ? droppedPet.Id : "none"));
                }
            }
            ResyncAfterDrag();
            if (droppedPet == null || cand < 0) return;
            IconState eat = null;
            lock (iconLock)
            {
                foreach (var ic in icons)
                {
                    if (ic.Index == cand && !ic.Eaten) { eat = ic; break; }
                }
            }
            if (eat == null) return;
            if (string.IsNullOrEmpty(candName)) candName = GetItemName(cand);
            double pcx = (droppedPet.Left + droppedPet.Right) / 2.0;
            double pcy = (droppedPet.Top + droppedPet.Bottom) / 2.0;
            eat.Eaten = true;
            eat.EatenBy = droppedPet.Id ?? "";
            eat.VX = 0; eat.VY = 0;
            eat.X = pcx - spacingX * 0.315;
            eat.Y = pcy - spacingY * 0.37;
            eat.LastSentX = double.NaN; eat.LastSentY = double.NaN;
            eatenCount++;
            int level = Math.Min(eatenCount, 4);
            double sxScale = 1.0 + level * 0.16;
            double syScale = 1.0 + level * 0.10;
            string text = candName.Length > 0 ? "吃掉 " + Shorten(candName, 12) + "！" : "吃掉！";
            string json = "{\"t\":\"scatter\",\"action\":\"eat\",\"pet\":\"" + JsonEscape(droppedPet.Id ?? "") +
                "\",\"text\":\"" + JsonEscape(text) + "\",\"sx\":" + Fmt(sxScale) +
                ",\"sy\":" + Fmt(syScale) + ",\"anim\":\"" + JsonEscape(PickEatAnimation()) + "\",\"duration\":1800}";
            SendPetCommand(json);
            fartAtMs = now + 1800;
            DebugLog("EAT icon=" + eat.Index + " name='" + candName + "' pet=" + droppedPet.Id + " count=" + eatenCount);
        }

        /// <summary>
        /// Digestion finished: let the pet fart/bounce away and spit the eaten
        /// icons out so the whole lot flies around the desktop.
        /// </summary>
        void MaybeFart(long now)
        {
            if (eatenCount <= 0 || fartAtMs <= 0 || now < fartAtMs) return;
            List<PetState> live = new List<PetState>();
            long tick = TickMs();
            lock (petLock)
            {
                foreach (var p in pets.Values)
                {
                    if (tick - p.LastSeen > 1500) continue;
                    live.Add(new PetState { Id = p.Id, Left = p.Left, Top = p.Top, Right = p.Right, Bottom = p.Bottom });
                }
            }
            string ownerId = "";
            lock (iconLock)
            {
                foreach (var ic in icons) if (ic.Eaten) { ownerId = ic.EatenBy ?? ""; break; }
            }
            PetState owner = null;
            for (int i = 0; i < live.Count; i++) if (live[i].Id == ownerId) { owner = live[i]; break; }
            if (owner == null && live.Count > 0) owner = live[0];
            double pcx = owner != null ? (owner.Left + owner.Right) / 2.0 : double.NaN;
            double pcy = owner != null ? (owner.Top + owner.Bottom) / 2.0 : double.NaN;
            lock (iconLock)
            {
                foreach (var ic in icons)
                {
                    if (!ic.Eaten) continue;
                    ic.Eaten = false; ic.EatenBy = "";
                    double baseX = double.IsNaN(pcx) ? ic.X + spacingX * 0.315 : pcx;
                    double baseY = double.IsNaN(pcy) ? ic.Y + spacingY * 0.37 : pcy;
                    double ang = rng.NextDouble() * Math.PI * 2.0;
                    double speed = 1100 + rng.NextDouble() * 900;
                    ic.X = baseX - spacingX * 0.315 + (rng.NextDouble() - 0.5) * 40;
                    ic.Y = baseY - spacingY * 0.37 + (rng.NextDouble() - 0.5) * 40;
                    ic.VX = Math.Cos(ang) * speed;
                    ic.VY = Math.Sin(ang) * speed;
                    ic.LastSentX = double.NaN; ic.LastSentY = double.NaN;
                }
            }
            if (owner != null)
            {
                double angle = 25 + rng.NextDouble() * 130;
                double power = 2.2 + rng.NextDouble() * 0.8;
                string json = "{\"t\":\"scatter\",\"action\":\"fart\",\"pet\":\"" + JsonEscape(owner.Id ?? "") +
                    "\",\"text\":\"噗——放气啦！\",\"angle\":" + Fmt(angle) + ",\"power\":" + Fmt(power) + ",\"duration\":1500}";
                SendPetCommand(json);
            }
            DebugLog("FART owner=" + (owner != null ? owner.Id : "none") + " eaten=" + eatenCount);
            eatenCount = 0;
            fartAtMs = 0;
        }

        bool countChanged() { return ItemCount() != icons.Count; }

        // ---------- crash recovery state ----------

        void SaveState()
        {
            try
            {
                if (string.IsNullOrEmpty(statePath)) return;
                string dir = Path.GetDirectoryName(statePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                sb.AppendLine("dsh-pet-scatter-v1");
                sb.AppendLine("active=1");
                sb.AppendLine("snap=" + (hadSnapFlag ? "1" : "0"));
                sb.AppendLine("auto=" + (hadAutoArrangeFlag ? "1" : "0"));
                sb.AppendLine("spacing=" + spacingX + "," + spacingY);
                lock (iconLock)
                {
                    foreach (var ic in icons)
                    {
                        sb.Append("icon=").Append(ic.Index).Append(',')
                          .Append(Math.Round(ic.OX, 1).ToString(CultureInfo.InvariantCulture)).Append(',')
                          .Append(Math.Round(ic.OY, 1).ToString(CultureInfo.InvariantCulture)).AppendLine();
                    }
                }
                string tmp = statePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(statePath)) File.Delete(statePath);
                File.Move(tmp, statePath);
            }
            catch (Exception e)
            {
                lastError = "save-state-failed:" + e.Message;
            }
        }

        void DeleteState()
        {
            try { if (!string.IsNullOrEmpty(statePath) && File.Exists(statePath)) File.Delete(statePath); }
            catch { }
        }

        void RestoreLeftoverIfAny()
        {
            try
            {
                if (string.IsNullOrEmpty(statePath) || !File.Exists(statePath)) return;
                string[] lines = File.ReadAllLines(statePath);
                if (lines.Length == 0 || lines[0].Trim() != "dsh-pet-scatter-v1") return;
                bool wasActive = false, snap = false, auto = false;
                var saved = new List<IconState>();
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.StartsWith("active=")) wasActive = line == "active=1";
                    else if (line.StartsWith("snap=")) snap = line == "snap=1";
                    else if (line.StartsWith("auto=")) auto = line == "auto=1";
                    else if (line.StartsWith("icon="))
                    {
                        string[] parts = line.Substring(5).Split(',');
                        int idx; double x, y;
                        if (parts.Length == 3 && int.TryParse(parts[0], out idx) &&
                            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                            saved.Add(new IconState { Index = idx, X = x, Y = y, OX = x, OY = y });
                    }
                }
                if (wasActive && saved.Count > 0)
                {
                    if (lv == IntPtr.Zero && !Acquire()) return;
                    int count = ItemCount();
                    foreach (var ic in saved)
                    {
                        if (ic.Index < count) SetItemClientPos(ic.Index, (int)Math.Round(ic.X - originX), (int)Math.Round(ic.Y - originY));
                    }
                    hadSnapFlag = snap; hadAutoArrangeFlag = auto;
                    RestoreViewFlags();
                    RestoredLeftover = true;
                }
                DeleteState();
            }
            catch (Exception e)
            {
                lastError = "restore-leftover-failed:" + e.Message;
            }
        }

        // ---------- pet data via UDP ----------

        public void Start()
        {
            running = true;
            udpThread = new Thread(UdpLoop) { IsBackground = true, Name = "pet-udp" };
            udpThread.Start();
            if (Acquire())
            {
                RestoreLeftoverIfAny();
            }
            else
            {
                lastError = lastError.Length > 0 ? lastError : "desktop-listview-not-found";
            }
            ResetPetBelly();
            physicsThread = new Thread(PhysicsLoop) { IsBackground = true, Name = "icon-physics", Priority = ThreadPriority.AboveNormal };
            physicsThread.Start();
        }

        public void Stop()
        {
            // Always restore before the worker stops: never leave the desktop scattered.
            try { EnqueueAndWait("disable", 1500); } catch { }
            stopping = true;
            try { if (udp != null) udp.Close(); } catch { }
            if (physicsThread != null) physicsThread.Join(1000);
            ReleaseHandles();
            running = false;
        }

        void UdpLoop()
        {
            while (!stopping)
            {
                if (udp == null)
                {
                    // A previous helper instance may still be releasing the port
                    // during a fast plugin toggle: keep retrying instead of
                    // silently running without pet positions.
                    try
                    {
                        UdpClient socket = new UdpClient();
                        socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                        socket.Client.Bind(new IPEndPoint(IPAddress.Loopback, udpPort));
                        udp = socket;
                        if (lastError != null && lastError.StartsWith("udp-bind-failed"))
                            lastError = "";
                    }
                    catch (Exception e)
                    {
                        lastError = "udp-bind-failed:" + e.Message;
                        Thread.Sleep(200);
                        continue;
                    }
                }
                try
                {
                    IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = udp.Receive(ref ep);
                    if (data == null || data.Length == 0 || data.Length > 65535) continue;
                    HandlePetPacket(Encoding.UTF8.GetString(data));
                }
                catch (SocketException) { if (stopping) break; Thread.Sleep(30); }
                catch (ObjectDisposedException) { if (stopping) break; udp = null; }
                catch { /* ignore malformed packets */ }
            }
        }

        void HandlePetPacket(string text)
        {
            try
            {
                var root = serializer.DeserializeObject(text) as Dictionary<string, object>;
                if (root == null) return;
                object petsObj;
                if (!root.TryGetValue("pets", out petsObj)) return;
                var map = petsObj as Dictionary<string, object>;
                if (map == null) return;
                long now = TickMs();
                lock (petLock)
                {
                    foreach (var kv in map)
                    {
                        var d = kv.Value as Dictionary<string, object>;
                        if (d == null) continue;
                        double l, t, r, b;
                        object hitObj;
                        var hit = d.TryGetValue("hit", out hitObj) ? hitObj as Dictionary<string, object> : null;
                        if (hit != null)
                        {
                            if (!ReadD(hit, "l", out l) || !ReadD(hit, "t", out t) || !ReadD(hit, "r", out r) || !ReadD(hit, "b", out b)) continue;
                        }
                        else
                        {
                            double x, y, size, bottomPad;
                            if (!ReadD(d, "x", out x) || !ReadD(d, "y", out y) || !ReadD(d, "size", out size) || !ReadD(d, "bottomPad", out bottomPad)) continue;
                            double h = size * 9.0 / 16.0;
                            l = x + 200.0 / 640.0 * size;
                            t = y + bottomPad + 50.0 / 360.0 * h;
                            r = x + 440.0 / 640.0 * size;
                            b = y + bottomPad + 335.0 / 360.0 * h;
                        }
                        if (r - l < 4 || b - t < 4) continue;
                        double cx = (l + r) / 2.0, cy = (t + b) / 2.0;
                        PetState p;
                        if (!pets.TryGetValue(kv.Key, out p))
                        {
                            p = new PetState { Id = kv.Key, LastSeen = now, LastMoved = now, CX = cx, CY = cy };
                        }
                        else
                        {
                            long dtMs = now - p.LastSeen;
                            if (dtMs >= 5 && dtMs <= 400)
                            {
                                double ndt = dtMs / 1000.0;
                                double rvx = (cx - p.CX) / ndt;
                                double rvy = (cy - p.CY) / ndt;
                                // A teleport (reload / drag reset) must not become a huge impulse.
                                if (Math.Abs(rvx) < 6000 && Math.Abs(rvy) < 6000)
                                {
                                    if (p.HasVelocity)
                                    {
                                        p.VX = p.VX * 0.6 + rvx * 0.4;
                                        p.VY = p.VY * 0.6 + rvy * 0.4;
                                    }
                                    else { p.VX = rvx; p.VY = rvy; p.HasVelocity = true; }
                                    p.LastMoved = now;
                                    p.CX = cx; p.CY = cy;
                                }
                                else { p.CX = cx; p.CY = cy; p.VX = 0; p.VY = 0; p.HasVelocity = false; }
                            }
                            else if (dtMs > 400)
                            {
                                p.VX = 0; p.VY = 0; p.HasVelocity = false; p.CX = cx; p.CY = cy;
                            }
                        }
                        p.Id = kv.Key;
                        p.Left = l; p.Top = t; p.Right = r; p.Bottom = b; p.LastSeen = now;
                        pets[kv.Key] = p;
                    }
                }
            }
            catch { /* ignore malformed packets */ }
        }

        static bool ReadD(Dictionary<string, object> d, string key, out double value)
        {
            value = 0;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return false;
            try
            {
                value = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                return !double.IsNaN(value) && !double.IsInfinity(value);
            }
            catch { return false; }
        }

        static long TickMs() { return (long)(Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000.0)); }

        // ---------- physics ----------

        void PhysicsLoop()
        {
            var sw = Stopwatch.StartNew();
            long last = sw.ElapsedMilliseconds;
            long lastStructCheck = 0;
            long loopStart = sw.ElapsedMilliseconds;
            while (!stopping)
            {
                DrainCommands();
                long now = sw.ElapsedMilliseconds;
                double dt = (now - last) / 1000.0;
                last = now;
                if (dt <= 0) dt = 0.001;
                if (dt > 0.05) dt = 0.05;
                long frameStart = sw.ElapsedMilliseconds;
                try { Step(dt, now); } catch (Exception e) { lastError = "step-failed:" + e.Message; }
                stepMs = (int)(sw.ElapsedMilliseconds - frameStart);
                if (now - lastStructCheck > 600)
                {
                    lastStructCheck = now;
                    try { PeriodicCheck(); } catch (Exception e) { lastError = "check-failed:" + e.Message; }
                }
                fpsFrames++;
                long tnow = sw.ElapsedMilliseconds;
                if (tnow - fpsWindowStart >= 1000)
                {
                    fps = (int)(fpsFrames * 1000 / Math.Max(1, tnow - fpsWindowStart));
                    fpsFrames = 0;
                    fpsWindowStart = tnow;
                }
                // Aim for ~60 fps, compensating for the work done in this frame.
                long spent = sw.ElapsedMilliseconds - loopStart;
                int wait = 16 - (int)spent;
                if (wait > 1) Thread.Sleep(wait - 1);
                loopStart = sw.ElapsedMilliseconds;
            }
        }

        void PeriodicCheck()
        {
            if (!active) { petCount = CountLivePets(); return; }
            if (lv == IntPtr.Zero || !Native.IsWindow(lv))
            {
                // Explorer restarted: reattach and keep the same intent.
                if (!Acquire())
                {
                    active = false;
                    return;
                }
                ReadIconsKeepOriginals(true);
                ApplyNoSnap();
                dirty = true;
            }
            else
            {
                // Explorer re-applies snap-to-grid on F5/refresh; keep it off while active.
                ApplyNoSnap();
                if (countChanged())
                {
                    ReadIconsKeepOriginals(true);
                    SaveState();
                }
            }
        }

        void Step(double dt, long now)
        {
            petCount = CountLivePets();
            if (!active) return;

            bool mouseDown = (Native.GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
            if (mouseDown)
            {
                // The user is interacting with an icon (or anything else): freeze
                // the simulation so dragging/selection behaves normally.
                if (!pausedForDrag)
                {
                    pausedForDrag = true;
                    lastMouseDown = true;
                    BeginDragProbe();
                }
                return;
            }
            if (pausedForDrag)
            {
                pausedForDrag = false;
                lastMouseDown = false;
                EndDragProbeAndResync(now);
            }

            if (lv == IntPtr.Zero || !Native.IsWindow(lv)) return;
            MaybeFart(now);

            // Snapshot pets (short lock).
            List<PetState> petList = new List<PetState>();
            double centerX = originX + clientW / 2.0, centerY = originY + clientH / 2.0;
            lock (petLock)
            {
                foreach (var p in pets.Values)
                {
                    if (now - p.LastSeen > 1500) continue;
                    if (now - p.LastMoved > 100)
                    {
                        p.VX *= 0.8; p.VY *= 0.8;
                        if (now - p.LastMoved > 320) { p.VX = 0; p.VY = 0; }
                    }
                    petList.Add(new PetState
                    {
                        Id = p.Id, Left = p.Left, Top = p.Top, Right = p.Right, Bottom = p.Bottom,
                        VX = p.VX, VY = p.VY, LastSeen = p.LastSeen, LastMoved = p.LastMoved
                    });
                }
            }

            // LVM_GETITEMPOSITION is the item origin; the visible icon+label
            // rectangle sits slightly left of it and below it. 0.315 / 0.37
            // put the collision circle over the visible icon.
            double iconOffsetX = spacingX * 0.315;
            double iconOffsetY = spacingY * 0.37;
            double iconR = Math.Min(spacingX, spacingY) * 0.36;
            // Visible item rectangle relative to LVM_GETITEMPOSITION:
            // left = x - 0.183*spacingX, top = y + 3, size ~ (spacingX-1) x 0.70*spacingY.
            double visLeft = spacingX * 0.183;
            double visTop = 3.0;
            double visW = spacingX - 1.0;
            double visH = spacingY * 0.70;
            double minPosX = originX + visLeft;
            double maxPosX = originX + clientW - (visW - visLeft);
            double minPosY = originY - visTop;
            double maxPosY = originY + clientH - (visTop + visH);
            long sendStart = Stopwatch.GetTimestamp();

            int moved = 0;
            List<IconState> list;
            lock (iconLock)
            {
                list = icons;
                for (int i = 0; i < list.Count; i++)
                {
                    IconState ic = list[i];
                    if (ic.Eaten)
                    {
                        // Swallowed icons stay hidden under the pet while it digests.
                        PetState owner = null;
                        for (int pi = 0; pi < petList.Count; pi++)
                        {
                            if (petList[pi].Id == ic.EatenBy) { owner = petList[pi]; break; }
                        }
                        if (owner != null)
                        {
                            ic.X = (owner.Left + owner.Right) / 2.0 - iconOffsetX;
                            ic.Y = (owner.Top + owner.Bottom) / 2.0 - iconOffsetY;
                        }
                        continue;
                    }
                    double cx = ic.X + iconOffsetX;
                    double cy = ic.Y + iconOffsetY;

                    for (int pi = 0; pi < petList.Count; pi++)
                    {
                        PetState p = petList[pi];
                        double px = Math.Max(p.Left, Math.Min(cx, p.Right));
                        double py = Math.Max(p.Top, Math.Min(cy, p.Bottom));
                        double dx = cx - px, dy = cy - py;
                        double d2 = dx * dx + dy * dy;
                        bool inside = dx == 0 && dy == 0 && cx >= p.Left && cx <= p.Right && cy >= p.Top && cy <= p.Bottom;
                        if (!inside && d2 > iconR * iconR) continue;

                        double nx, ny;
                        if (inside)
                        {
                            // Nearest edge of the pet body.
                            double dl = cx - p.Left, dr = p.Right - cx, dt2 = cy - p.Top, db = p.Bottom - cy;
                            double mn = Math.Min(Math.Min(dl, dr), Math.Min(dt2, db));
                            if (mn == dl) { nx = -1; ny = 0; cx = p.Left - iconR; }
                            else if (mn == dr) { nx = 1; ny = 0; cx = p.Right + iconR; }
                            else if (mn == dt2) { nx = 0; ny = -1; cy = p.Top - iconR; }
                            else { nx = 0; ny = 1; cy = p.Bottom + iconR; }
                        }
                        else
                        {
                            double d = Math.Sqrt(Math.Max(d2, 0.000001));
                            nx = dx / d; ny = dy / d;
                            cx = px + nx * iconR;
                            cy = py + ny * iconR;
                        }
                        // outward normal = from pet toward the icon
                        double petNormalSpeed = p.VX * nx + p.VY * ny;
                        double strength = Math.Max(680.0, Math.Abs(petNormalSpeed) * 1.1 + 360.0);
                        double tx = -ny, ty = nx;
                        double jitter = (rng.NextDouble() - 0.5) * 220.0;
                        ic.VX = ic.VX * 0.35 + nx * strength + p.VX * 0.45 + tx * jitter;
                        ic.VY = ic.VY * 0.35 + ny * strength + p.VY * 0.45 + ty * jitter;
                        double sp = Math.Sqrt(ic.VX * ic.VX + ic.VY * ic.VY);
                        if (sp > 2200.0) { ic.VX *= 2200.0 / sp; ic.VY *= 2200.0 / sp; }
                        ic.X = cx - iconOffsetX;
                        ic.Y = cy - iconOffsetY;
                        break;
                    }

                    // Integrate motion.
                    if (ic.VX != 0 || ic.VY != 0)
                    {
                        ic.X += ic.VX * dt;
                        ic.Y += ic.VY * dt;
                        // Keep the visible icon rectangle inside the desktop item area.
                        if (ic.X < minPosX) { ic.X = minPosX; ic.VX = Math.Abs(ic.VX) * 0.45; }
                        else if (ic.X > maxPosX) { ic.X = maxPosX; ic.VX = -Math.Abs(ic.VX) * 0.45; }
                        if (ic.Y < minPosY) { ic.Y = minPosY; ic.VY = Math.Abs(ic.VY) * 0.45; }
                        else if (ic.Y > maxPosY) { ic.Y = maxPosY; ic.VY = -Math.Abs(ic.VY) * 0.45; }
                        double damp = Math.Pow(0.08, dt);
                        ic.VX *= damp; ic.VY *= damp;
                        if (Math.Abs(ic.VX) < 4.0) ic.VX = 0;
                        if (Math.Abs(ic.VY) < 4.0) ic.VY = 0;
                    }
                }

                // Icon-icon collisions (equal mass, soft bounce).
                for (int a = 0; a < list.Count; a++)
                {
                    IconState ia = list[a];
                    for (int b = a + 1; b < list.Count; b++)
                    {
                        IconState ib = list[b];
                        if (ia.Eaten || ib.Eaten) continue;
                        double ax = ia.X + iconOffsetX, ay = ia.Y + iconOffsetY;
                        double bx = ib.X + iconOffsetX, by = ib.Y + iconOffsetY;
                        double dx = bx - ax, dy = by - ay;
                        double d2 = dx * dx + dy * dy;
                        double minDist = iconR * 2.0;
                        if (d2 >= minDist * minDist || d2 < 0.0001) continue;
                        double d = Math.Sqrt(d2);
                        double nx = dx / d, ny = dy / d;
                        double overlap = minDist - d;
                        ia.X -= nx * overlap * 0.5; ia.Y -= ny * overlap * 0.5;
                        ib.X += nx * overlap * 0.5; ib.Y += ny * overlap * 0.5;
                        double rvx = ib.VX - ia.VX, rvy = ib.VY - ia.VY;
                        double vn = rvx * nx + rvy * ny;
                        if (vn < 0)
                        {
                            double j = -(1.35) * vn * 0.5;
                            ia.VX -= j * nx; ia.VY -= j * ny;
                            ib.VX += j * nx; ib.VY += j * ny;
                        }
                    }
                }

                // Push changes to Explorer and count moved icons. Each individual
                // LVM_SETITEMPOSITION repaints immediately (~2.8 ms per icon at 59
                // icons). Switching redraw off for the burst makes the whole update
                // roughly 8-10x cheaper; the control repaints once WM_SETREDRAW
                // returns to 1.
                bool redrawOff = false;
                try
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        IconState ic = list[i];
                        double dx = ic.X - ic.OX, dy = ic.Y - ic.OY;
                        if (dx * dx + dy * dy > 9.0) moved++;

                        bool needsSend = double.IsNaN(ic.LastSentX) || Math.Abs(ic.X - ic.LastSentX) >= 0.5 || Math.Abs(ic.Y - ic.LastSentY) >= 0.5;
                        if (needsSend)
                        {
                            if (!redrawOff)
                            {
                                Native.SendMessage(lv, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                                redrawOff = true;
                            }
                            int cx = (int)Math.Round(ic.X - originX);
                            int cy = (int)Math.Round(ic.Y - originY);
                            SetItemClientPos(ic.Index, cx, cy);
                            ic.LastSentX = ic.X; ic.LastSentY = ic.Y;
                        }
                    }
                }
                finally
                {
                    if (redrawOff) Native.SendMessage(lv, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                }
            }
            sendMs = (int)((Stopwatch.GetTimestamp() - sendStart) * 1000L / Stopwatch.Frequency);
            movedCount = moved;
        }

        int CountLivePets()
        {
            long now = TickMs();
            int n = 0;
            lock (petLock)
            {
                foreach (var p in pets.Values) if (now - p.LastSeen <= 1500) n++;
            }
            return n;
        }

        // ---------- commands ----------

        public void Enqueue(string kind)
        {
            lock (commands)
            {
                commands.Enqueue(new Command { Kind = kind });
            }
        }

        public bool EnqueueAndWait(string kind, int timeoutMs)
        {
            Command c = new Command { Kind = kind };
            lock (commands) { commands.Enqueue(c); }
            c.Done.Wait(timeoutMs);
            return true;
        }

        void DrainCommands()
        {
            while (true)
            {
                Command c = null;
                lock (commands)
                {
                    if (commands.Count > 0) c = commands.Dequeue();
                }
                if (c == null) return;
                try
                {
                    switch (c.Kind)
                    {
                        case "enable": Enable(); break;
                        case "disable": Disable(); break;
                        case "restore": Restore(); break;
                        case "resync":
                            if (lv == IntPtr.Zero || !Native.IsWindow(lv)) Acquire();
                            if (lv != IntPtr.Zero)
                            {
                                if (active)
                                {
                                    ApplyNoSnap();
                                    ReadIconsKeepOriginals(true);
                                    lock (iconLock) { foreach (var ic in icons) { ic.VX = 0; ic.VY = 0; ic.LastSentX = double.NaN; } }
                                }
                            }
                            break;
                        case "quit": stopping = true; break;
                    }
                }
                catch (Exception e) { lastError = "command-" + c.Kind + "-failed:" + e.Message; }
                c.Done.Set();
            }
        }
    }

    internal static class Program
    {
        static void Main(string[] args)
        {
            try { Native.timeBeginPeriod(1); } catch { }
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
            catch { try { Native.SetProcessDPIAware(); } catch { } }

            string statePath = null;
            int port = 47831;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--state" && i + 1 < args.Length) statePath = args[++i];
                else if (args[i] == "--port" && i + 1 < args.Length) { int.TryParse(args[i + 1], out port); i++; }
            }
            if (string.IsNullOrEmpty(statePath))
            {
                string home = Environment.GetEnvironmentVariable("DSH_HOME");
                if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
                statePath = Path.Combine(home, "pet-scatter", "originals.txt");
            }

            var engine = new Engine(statePath, port);
            engine.Start();
            Console.Out.WriteLine(engine.ReadyJson());
            Console.Out.Flush();

            string line;
            while ((line = Console.In.ReadLine()) != null)
            {
                line = line.Trim();
                if (line.Length == 0) continue;
                string kind = null;
                string cmd = null;
                // Commands are tiny {"cmd":"..."} objects; avoid a full JSON dependency here.
                int idx = line.IndexOf("\"cmd\"", StringComparison.Ordinal);
                if (idx >= 0)
                {
                    int q1 = line.IndexOf('"', idx + 5);
                    if (q1 >= 0)
                    {
                        int q2 = line.IndexOf('"', q1 + 1);
                        if (q2 > q1) cmd = line.Substring(q1 + 1, q2 - q1 - 1);
                    }
                }
                kind = cmd;
                if (kind == "status")
                {
                    Console.Out.WriteLine(engine.StatusJson());
                    Console.Out.Flush();
                    continue;
                }
                if (kind == "enable" || kind == "disable" || kind == "restore" || kind == "resync")
                {
                    engine.EnqueueAndWait(kind, 2500);
                    Console.Out.WriteLine(engine.StatusJson());
                    Console.Out.Flush();
                    continue;
                }
                if (kind == "exit" || kind == "quit")
                {
                    break;
                }
                Console.Out.WriteLine("{\"type\":\"error\",\"error\":\"" + Engine.JsonEscape("unknown-command") + "\"}");
                Console.Out.Flush();
            }

            // stdin closed or exit: never leave the desktop scattered.
            engine.Stop();
            try { Native.timeEndPeriod(1); } catch { }
        }
    }
}
