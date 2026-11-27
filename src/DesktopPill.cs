// DesktopPill - 屏幕顶部中央的「岛式」虚拟桌面指示器
// 只做显示：真正的桌面切换仍由 VirtualDesktopSwitcher（或系统快捷键）完成。
// 状态来源：注册表 CurrentVirtualDesktop + VirtualDesktopIDs 顺序 + Desktops\{GUID}\Name
// 每次切换后把自身窗口搬到当前桌面，这样在任意桌面都能看见。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DesktopPill
{
    static class Native
    {
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int ULW_ALPHA = 0x02;
        public const int WH_MOUSE_LL = 14;
        public const int WM_MOUSEWHEEL = 0x020A;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int cx, cy; public SIZE(int w, int h) { cx = w; cy = h; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        public delegate IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }

        [DllImport("user32.dll")] public static extern IntPtr SetWindowsHookEx(int idHook, MouseHookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)] public static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    }

    [ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")]
    class CVirtualDesktopManager { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
    interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, out bool onCurrent);
        [PreserveSig] int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
        [PreserveSig] int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
    }

    static class Program
    {
        public static IVirtualDesktopManager Vdm;
        public static List<Guid> Ids = new List<Guid>();
        public static Guid Current = Guid.Empty;
        public static int Index = 1;
        public static string Name = "";

        public static PillForm Form;
        static IntPtr _mhook;
        static Native.MouseHookProc _mproc;

        [STAThread]
        static void Main()
        {
            // 单实例：开机自启 + 手动启动同时存在时，不会叠出两个胶囊
            bool fresh;
            using (System.Threading.Mutex one = new System.Threading.Mutex(true, "DesktopPill.SingleInstance.v1", out fresh))
            {
                if (!fresh) return;
                Run();
                GC.KeepAlive(one);
            }
        }

        static void Run()
        {
            Native.SetProcessDPIAware();
            try { Vdm = (IVirtualDesktopManager)new CVirtualDesktopManager(); } catch { }
            Refresh();
            Form = new PillForm();
            _mproc = MouseHook;
            _mhook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mproc, Native.GetModuleHandle(null), 0);
            Application.Run(Form);
            if (_mhook != IntPtr.Zero) Native.UnhookWindowsHookEx(_mhook);
        }

        // 滚轮落在顶部热区时：切桌面并吞掉这次滚轮，避免背后的窗口同时滚动
        static IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && wParam == (IntPtr)Native.WM_MOUSEWHEEL && Form != null)
            {
                Native.MSLLHOOKSTRUCT ms = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                Rectangle hot = Form.HotRect;
                bool inside = hot.Contains(ms.pt.X, ms.pt.Y);
                if (inside)
                {
                    int delta = (short)((ms.mouseData >> 16) & 0xFFFF);
                    int target = Program.Index + (delta > 0 ? -1 : 1);
                    try { Form.BeginInvoke((Action)delegate { SwitchTo(target); }); }
                    catch { SwitchTo(target); }
                    return (IntPtr)1;
                }
            }
            return Native.CallNextHookEx(_mhook, nCode, wParam, lParam);
        }
        // 交给 VDS 自己切（Alt+序号），走的是它那条更直接的路径，手感与原来一致
        static void SwitchTo(int idx)
        {
            if (idx < 1 || idx > Ids.Count || idx == Index) return;
            if (idx <= 9)
            {
                byte vk = (byte)(0x30 + idx);   // 1..9
                Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);                    // Alt
                Native.keybd_event(vk, 0, 0, UIntPtr.Zero);
                Native.keybd_event(vk, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
                Native.keybd_event(0x12, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
            else
            {
                byte key = idx > Index ? (byte)0x27 : (byte)0x25;
                Native.keybd_event(0x11, 0, 0, UIntPtr.Zero);
                Native.keybd_event(0x5B, 0, 0, UIntPtr.Zero);
                Native.keybd_event(key, 0, 0, UIntPtr.Zero);
                Native.keybd_event(key, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
                Native.keybd_event(0x5B, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
                Native.keybd_event(0x11, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
        }

        static RegistryKey Root()
        {
            return Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops");
        }

        public static void Refresh()
        {
            try
            {
                using (RegistryKey k = Root())
                {
                    if (k == null) return;
                    byte[] ids = k.GetValue("VirtualDesktopIDs") as byte[];
                    if (ids != null && ids.Length >= 16 && ids.Length % 16 == 0)
                    {
                        List<Guid> list = new List<Guid>();
                        for (int i = 0; i < ids.Length; i += 16)
                        {
                            byte[] one = new byte[16];
                            Array.Copy(ids, i, one, 0, 16);
                            list.Add(new Guid(one));
                        }
                        if (list.Count > 0) Ids = list;
                    }
                    byte[] cur = k.GetValue("CurrentVirtualDesktop") as byte[];
                    if (cur != null && cur.Length == 16)
                    {
                        Guid g = new Guid(cur);
                        if (g != Current || Index > Ids.Count)
                        {
                            Current = g;
                            Index = Ids.IndexOf(g) + 1;
                            if (Index <= 0) Index = Ids.Count > 0 ? Ids.Count : 1;
                            Name = NameOf(g);
                        }
                    }
                }
            }
            catch { }
        }

        static string NameOf(Guid g)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops\{" + g.ToString().ToUpperInvariant() + "}"))
                {
                    if (k != null)
                    {
                        string n = k.GetValue("Name") as string;
                        if (!string.IsNullOrEmpty(n)) return n.Trim();
                    }
                }
            }
            catch { }
            return "桌面 " + Index;
        }

        public static bool MoveToCurrent(IntPtr hwnd)
        {
            if (Vdm == null || Current == Guid.Empty) return false;
            try
            {
                Guid g = Current;
                return Vdm.MoveWindowToDesktop(hwnd, ref g) == 0;
            }
            catch { return false; }
        }

        public static int Total { get { return Math.Max(1, Ids.Count); } }
    }

    class PillForm : Form
    {
        Timer _poll = new Timer();
        Timer _anim = new Timer();
        DateTime _flashStart = DateTime.MinValue;
        int _w = 300, _h = 62;
        Timer _hover = new Timer();
        Rectangle _bounds;
        string _shown = "";
        float _vis = 0f;          // 当前不透明度 0..1
        float _visTarget = 0f;    // 目标不透明度
        DateTime _showUntil = DateTime.MinValue;

        public Rectangle PillRect { get { return _bounds; } }

        // 顶部中央的隐形热区：鼠标进到这里就淡入（比胶囊宽，藏着也能触发）
        public Rectangle HotRect
        {
            get
            {
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                int hw = Math.Max(460, _w + 160), hh = 110;
                return new Rectangle((scr.Width - hw) / 2, 0, hw, hh);
            }
        }

        public PillForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            AutoScaleMode = AutoScaleMode.None;
            Width = _w; Height = _h;

            _poll.Interval = 250;
            _poll.Tick += delegate { Poll(); };
            _anim.Interval = 16;
            _anim.Tick += delegate
            {
                if ((DateTime.Now - _flashStart).TotalMilliseconds > 620) _flashStart = DateTime.MinValue;
                _vis += (_visTarget - _vis) * 0.22f;
                if (Math.Abs(_visTarget - _vis) < 0.01f) _vis = _visTarget;
                Render();
                if (_flashStart == DateTime.MinValue && Math.Abs(_visTarget - _vis) < 0.001f) _anim.Stop();
            };
            _hover.Interval = 80;
            _hover.Tick += delegate { Hover(); };
        }

        void Hover()
        {
            bool inside = HotRect.Contains(Cursor.Position);
            if (inside) _showUntil = DateTime.Now.AddSeconds(2);
            float t = (inside || DateTime.Now < _showUntil) ? 1f : 0f;
            if (t != _visTarget)
            {
                _visTarget = t;
                if (!_anim.Enabled) _anim.Start();
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        void Poll()
        {
            string before = Key();
            Program.Refresh();
            string now = Key();
            if (now != before)
            {
                Program.MoveToCurrent(Handle);
                _flashStart = DateTime.Now;
                _showUntil = DateTime.Now.AddSeconds(2);
                if (_visTarget < 1f) _visTarget = 1f;
                if (!_anim.Enabled) _anim.Start();
            }
            Render();
        }

        string Key()
        {
            return Program.Name + "|" + Program.Index + "|" + Program.Total + "|" + Program.Current;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Program.MoveToCurrent(Handle);
            _vis = 1f; _visTarget = 1f;
            _showUntil = DateTime.Now.AddSeconds(2);
            _poll.Start();
            _hover.Start();
            Render();
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); Render(); }

        void Place()
        {
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            _bounds = new Rectangle((scr.Width - _w) / 2, 6, _w, _h);
            Location = new Point(_bounds.X, _bounds.Y);
        }

        void Render()
        {
            int idx = Program.Index, total = Program.Total;
            string txt = string.IsNullOrEmpty(Program.Name) ? ("桌面 " + idx) : Program.Name;

            using (Font font = new Font("Microsoft YaHei UI", 25f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Bitmap probe = new Bitmap(1, 1))
            using (Graphics gp = Graphics.FromImage(probe))
            {
                float tw = gp.MeasureString(txt, font, int.MaxValue, StringFormat.GenericTypographic).Width;
                float dotGap = 20f, dotR = 5.5f;
                float dotsW = total * dotGap - (dotGap - 2 * dotR);
                _w = (int)(30 + tw + 20 + dotsW + 30);
                _h = 62;
                Place();
                Width = _w; Height = _h;
                _shown = txt;

                using (Bitmap bmp = new Bitmap(_w, _h, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        g.Clear(Color.Transparent);

                        double t = _flashStart == DateTime.MinValue ? 1.0
                            : Math.Min(1.0, (DateTime.Now - _flashStart).TotalMilliseconds / 620.0);
                        double glow = 1.0 - t;

                        using (GraphicsPath path = RoundRect(new RectangleF(0.5f, 0.5f, _w - 1f, _h - 1f), _h / 2f))
                        {
                            int bg = (int)(26 + 26 * glow);
                            using (SolidBrush b = new SolidBrush(Color.FromArgb(240, bg, bg, bg + 3)))
                                g.FillPath(b, path);
                            using (Pen p = new Pen(Color.FromArgb((int)(38 + 90 * glow), 255, 255, 255), 1f))
                                g.DrawPath(p, path);
                        }

                        using (SolidBrush tb = new SolidBrush(Color.FromArgb(246, 245, 245, 247)))
                            g.DrawString(txt, font, tb, 28f, (_h - font.Height) / 2f - 1f, StringFormat.GenericTypographic);

                        float x0 = 30 + tw + 20 + dotR;
                        float cy = _h / 2f;
                        for (int i = 1; i <= total; i++)
                        {
                            float cx = x0 + (i - 1) * dotGap;
                            if (i == idx)
                            {
                                if (glow > 0.01)
                                {
                                    float rr = dotR + 3f + (float)(7 * t);
                                    using (Pen gp2 = new Pen(Color.FromArgb((int)(190 * glow), 232, 89, 12), 1.6f))
                                        g.DrawEllipse(gp2, cx - rr, cy - rr, rr * 2, rr * 2);
                                }
                                using (SolidBrush fb = new SolidBrush(Color.FromArgb(255, 232, 89, 12)))
                                    g.FillEllipse(fb, cx - dotR, cy - dotR, dotR * 2, dotR * 2);
                            }
                            else
                            {
                                using (Pen hp = new Pen(Color.FromArgb(150, 176, 176, 182), 1.8f))
                                    g.DrawEllipse(hp, cx - dotR, cy - dotR, dotR * 2, dotR * 2);
                            }
                        }
                    }
                    if (_vis >= 0.999f) Blit(bmp);
                    else
                    {
                        using (Bitmap faded = new Bitmap(_w, _h, PixelFormat.Format32bppArgb))
                        {
                            using (Graphics gf = Graphics.FromImage(faded))
                            {
                                gf.Clear(Color.Transparent);
                                ColorMatrix cm = new ColorMatrix();
                                cm.Matrix33 = _vis;
                                using (ImageAttributes ia = new ImageAttributes())
                                {
                                    ia.SetColorMatrix(cm);
                                    gf.DrawImage(bmp, new Rectangle(0, 0, _w, _h), 0, 0, _w, _h, GraphicsUnit.Pixel, ia);
                                }
                            }
                            Blit(faded);
                        }
                    }
                }
            }
        }

        void Blit(Bitmap bmp)
        {
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBmp = IntPtr.Zero;
            IntPtr old = IntPtr.Zero;
            try
            {
                hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(memDc, hBmp);
                Native.POINT ptDst = new Native.POINT(_bounds.X, _bounds.Y);
                Native.SIZE size = new Native.SIZE(bmp.Width, bmp.Height);
                Native.POINT ptSrc = new Native.POINT(0, 0);
                Native.BLENDFUNCTION bf = new Native.BLENDFUNCTION();
                bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = 1;
                Native.UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref bf, Native.ULW_ALPHA);
            }
            finally
            {
                if (old != IntPtr.Zero) Native.SelectObject(memDc, old);
                if (hBmp != IntPtr.Zero) Native.DeleteObject(hBmp);
                Native.DeleteDC(memDc);
                Native.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
