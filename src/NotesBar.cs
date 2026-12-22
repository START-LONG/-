// ============================================================
//  桌面便签条（常驻桌面，显示未完成便签）
//  · 分层窗口逐像素透明：只显示圆角纸卡与柔和阴影，无方形底框
//  · 可直接勾选完成、点击打开完整便签面板、+ 一键新建
//  · 浅色 / 暗色跟随便签主题；位置记忆；置顶显示
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BiaoPanClock
{
    public class NotesBarForm : Form
    {
        private class Pal
        {
            public bool Dark;
            public Color Surface, Stroke, Ink, Ink2, Ink3, Accent, AccentInk, NoteInk, Shadow, Divider, Hover;
            public Color[] NoteColors = new Color[5];
        }

        private readonly Settings S;
        private readonly Action saveSettings;
        private readonly List<NoteItem> pending = new List<NoteItem>();
        private readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        private int hoverRow = -1;
        private string hoverBtn = "";
        private readonly AnimMap am = new AnimMap();
        private Timer animTimer;
        private string pressedBtn = "";
        private int pressedRow = -1;
        private bool dragging;
        private Point dragStart;
        private Bitmap layerBmp;
        private float K { get { return Program.UiScale; } }

        private const float W = 300f;      // 卡片逻辑宽
        private const float Edge = 10f;    // 阴影留边（透明）
        private const float HeaderH = 44f;
        private const float RowH = 42f;
        private const int MaxRows = 4;

        private const int WS_EX_LAYERED = 0x00080000;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObj);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, IntPtr pptDst,
            ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        public event EventHandler Changed;
        public Action OpenFull;
        public Action AddNew;

        public NotesBarForm(Settings s, Action saveSettings)
        {
            S = s;
            this.saveSettings = saveSettings;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = "待办便签条";
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            KeyPreview = true;

            animTimer = new Timer();
            animTimer.Interval = 15;
            animTimer.Tick += delegate
            {
                if (AnimateStep()) RenderLayered();
                else animTimer.Stop();
            };

            Reload();
            LayoutWindow();

            bool restored = false;
            if (S.NotesBarX != int.MinValue && S.NotesBarY != int.MinValue)
            {
                Rectangle rr = new Rectangle(S.NotesBarX, S.NotesBarY, Width, Height);
                foreach (Screen sc in Screen.AllScreens)
                {
                    if (sc.WorkingArea.IntersectsWith(rr))
                    {
                        Location = new Point(S.NotesBarX, S.NotesBarY);
                        restored = true;
                        break;
                    }
                }
            }
            if (!restored)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Right - Width - (int)(18 * K), wa.Bottom - Height - (int)(18 * K));
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | DesktopPin.WS_EX_TOOLWINDOW | DesktopPin.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public void ApplyDesktopPin()
        {
            if (S.PinToDesktop && IsHandleCreated) DesktopPin.SendToBottom(Handle);
        }

        public void SavePosition()
        {
            S.NotesBarX = Left;
            S.NotesBarY = Top;
        }

        protected override void WndProc(ref Message m)
        {
            if (S.PinToDesktop) DesktopPin.ForceBottom(ref m);
            base.WndProc(ref m);
        }

        public void Reload()
        {
            pending.Clear();
            foreach (NoteItem n in NoteStore.Load())
            {
                if (!n.Done) pending.Add(n);
            }
            LayoutWindow();
            RenderLayered();
        }

        private int VisibleRows()
        {
            return Math.Min(pending.Count, MaxRows);
        }

        private float LogicalHeight()
        {
            float body;
            if (pending.Count == 0) body = 58f;
            else
            {
                body = VisibleRows() * RowH;
                if (pending.Count > MaxRows) body += 30f;
            }
            return Edge * 2f + HeaderH + body + 12f;
        }

        private void LayoutWindow()
        {
            int w = (int)Math.Round((W + Edge * 2f) * K);
            int h = (int)Math.Round(LogicalHeight() * K);
            ClientSize = new Size(w, h);
        }

        // ---------- 布局 ----------
        private RectangleF CardRect()
        {
            return new RectangleF(Edge, Edge, W, LogicalHeight() - Edge * 2f);
        }
        private RectangleF CloseBtn()
        {
            RectangleF c = CardRect();
            return new RectangleF(c.Right - 14f - 24f, c.Y + 10f, 24f, 24f);
        }
        private RectangleF AddBtn()
        {
            RectangleF c = CloseBtn();
            return new RectangleF(c.X - 6f - 24f, c.Y, 24f, 24f);
        }
        private float RowsTop()
        {
            return CardRect().Y + HeaderH;
        }
        private RectangleF RowRect(int i)
        {
            RectangleF c = CardRect();
            return new RectangleF(c.X + 8f, RowsTop() + i * RowH, c.Width - 16f, RowH);
        }
        private RectangleF CheckRect(int i)
        {
            RectangleF r = RowRect(i);
            return new RectangleF(r.X + 8f, r.Y + (RowH - 18f) / 2f, 18f, 18f);
        }
        private RectangleF MoreRect()
        {
            RectangleF c = CardRect();
            return new RectangleF(c.X + 8f, RowsTop() + MaxRows * RowH, c.Width - 16f, 30f);
        }

        // ---------- 字体 / 配色 ----------
        private Font GetFont(string family, float logicalPx, FontStyle style)
        {
            string key = family + "|" + logicalPx.ToString("0.##") + "|" + (int)style;
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                float px = Math.Max(4f, logicalPx * K);
                try { f = new Font(family, px, style, GraphicsUnit.Pixel); }
                catch { f = new Font("Microsoft YaHei UI", px, style, GraphicsUnit.Pixel); }
                fonts[key] = f;
            }
            return f;
        }

        private Pal BuildPal()
        {
            bool dark = S.NotesTheme == "dark";
            Pal p = new Pal();
            p.Dark = dark;
            if (!dark)
            {
                p.Surface = Color.FromArgb(252, 251, 250, 247);
                p.Stroke = Color.FromArgb(30, 38, 33, 28);
                p.Ink = U.Col("#24211E", Color.Black);
                p.Ink2 = U.Col("#6E6861", Color.Gray);
                p.Ink3 = U.Col("#A7A099", Color.Gray);
                p.Accent = U.Col("#C9684A", Color.OrangeRed);
                p.AccentInk = U.Col("#B85B3E", Color.Brown);
                p.NoteInk = Color.FromArgb(220, 48, 42, 36);
                p.Shadow = Color.FromArgb(120, 48, 40, 32);
                p.Divider = Color.FromArgb(18, 38, 33, 28);
                p.Hover = Color.FromArgb(14, 38, 33, 28);
                p.NoteColors[0] = U.Col("#F5E5D4", Color.Beige);
                p.NoteColors[1] = U.Col("#E3EBE3", Color.Honeydew);
                p.NoteColors[2] = U.Col("#E2E8F0", Color.AliceBlue);
                p.NoteColors[3] = U.Col("#F2E1E3", Color.MistyRose);
                p.NoteColors[4] = U.Col("#EFEADB", Color.Linen);
            }
            else
            {
                p.Surface = Color.FromArgb(252, 35, 39, 43);
                p.Stroke = Color.FromArgb(30, 255, 255, 255);
                p.Ink = U.Col("#EFEBE5", Color.White);
                p.Ink2 = U.Col("#A19C95", Color.Gray);
                p.Ink3 = U.Col("#6E6A65", Color.Gray);
                p.Accent = U.Col("#E08A6B", Color.Orange);
                p.AccentInk = U.Col("#E9A081", Color.Orange);
                p.NoteInk = Color.FromArgb(230, 245, 240, 232);
                p.Shadow = Color.FromArgb(140, 0, 0, 0);
                p.Divider = Color.FromArgb(24, 255, 255, 255);
                p.Hover = Color.FromArgb(18, 255, 255, 255);
                p.NoteColors[0] = U.Col("#6B5544", Color.Brown);
                p.NoteColors[1] = U.Col("#4D6054", Color.DarkSlateGray);
                p.NoteColors[2] = U.Col("#4B596B", Color.DarkSlateGray);
                p.NoteColors[3] = U.Col("#644D55", Color.DarkSlateGray);
                p.NoteColors[4] = U.Col("#5F5A48", Color.DarkSlateGray);
            }
            return p;
        }

        private static RectangleF Sc(RectangleF r, float k)
        {
            return new RectangleF(r.X * k, r.Y * k, r.Width * k, r.Height * k);
        }

        // ---------- 按钮动画（悬停 / 按下缓动） ----------
        private void KickAnim()
        {
            if (animTimer != null && !animTimer.Enabled) animTimer.Start();
        }

        private bool AnimateStep()
        {
            bool ch = false;
            const float HS = 0.28f, PS = 0.42f;
            ch |= am.Step("add", hoverBtn == "add" ? 1f : 0f, HS);
            ch |= am.Step("close", hoverBtn == "close" ? 1f : 0f, HS);
            ch |= am.Step("p:add", pressedBtn == "add" ? 1f : 0f, PS);
            ch |= am.Step("p:close", pressedBtn == "close" ? 1f : 0f, PS);
            for (int i = 0; i < MaxRows; i++)
            {
                ch |= am.Step("row:" + i, hoverRow == i ? 1f : 0f, HS);
                ch |= am.Step("rowp:" + i, pressedRow == i ? 1f : 0f, PS);
            }
            return ch;
        }

        // ---------- 分层渲染 ----------
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyDesktopPin();
            RenderLayered();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible)
            {
                ApplyDesktopPin();
                RenderLayered();
            }
        }

        private void RenderLayered()
        {
            if (!IsHandleCreated || !Visible) return;
            Size sz = ClientSize;
            if (sz.Width < 20 || sz.Height < 20) return;
            try
            {
                if (layerBmp == null || layerBmp.Width != sz.Width || layerBmp.Height != sz.Height)
                {
                    if (layerBmp != null) layerBmp.Dispose();
                    layerBmp = new Bitmap(sz.Width, sz.Height, PixelFormat.Format32bppArgb);
                }
                using (Graphics g = Graphics.FromImage(layerBmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    PaintBar(g, BuildPal());
                }
                Premultiply(layerBmp);
                UpdateLayered();
            }
            catch (Exception ex)
            {
                Program.LogError("NotesBar.Render", ex);
            }
        }

        private static unsafe void Premultiply(Bitmap bmp)
        {
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
                ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                byte* p = (byte*)data.Scan0;
                int n = data.Stride * data.Height;
                for (int i = 0; i < n; i += 4)
                {
                    byte a = p[i + 3];
                    if (a == 255) continue;
                    if (a == 0) { p[i] = 0; p[i + 1] = 0; p[i + 2] = 0; continue; }
                    p[i] = (byte)(p[i] * a / 255);
                    p[i + 1] = (byte)(p[i + 1] * a / 255);
                    p[i + 2] = (byte)(p[i + 2] * a / 255);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private void UpdateLayered()
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return;
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = layerBmp.GetHbitmap(Color.FromArgb(0));
            IntPtr oldBmp = SelectObject(memDc, hBmp);
            try
            {
                SIZE sz = new SIZE();
                sz.cx = layerBmp.Width;
                sz.cy = layerBmp.Height;
                POINT src = new POINT();
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = 0;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = 1;
                UpdateLayeredWindow(Handle, screenDc, IntPtr.Zero, ref sz, memDc, ref src, 0, ref blend, 2);
            }
            finally
            {
                SelectObject(memDc, oldBmp);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        // ---------- 绘制 ----------
        private void PaintBar(Graphics g, Pal p)
        {
            RectangleF card = CardRect();
            // 柔和投影（画在透明画布上）
            for (int i = 4; i >= 1; i--)
            {
                RectangleF rr = new RectangleF(card.X - i * 1.2f, card.Y - i * 0.6f + i * 1.3f,
                                               card.Width + i * 2.4f, card.Height + i * 2.2f + 1f);
                int a = 9 + (4 - i) * 2;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, p.Shadow.R, p.Shadow.G, p.Shadow.B)))
                using (GraphicsPath path = U.Rounded(Sc(rr, K), (18f + i * 1.2f) * K))
                    g.FillPath(b, path);
            }
            using (GraphicsPath path = U.Rounded(Sc(card, K), 18f * K))
            {
                using (SolidBrush b = new SolidBrush(p.Surface)) g.FillPath(b, path);
                using (Pen pen = new Pen(p.Stroke, 1f * K)) g.DrawPath(pen, path);
            }

            GraphicsState st = g.Save();
            using (GraphicsPath clip = new GraphicsPath())
            {
                clip.AddPath(U.Rounded(Sc(card, K), 18f * K), false);
                g.SetClip(clip);
            }

            // 头部
            float hx = card.X + 16f, hy = card.Y + 12f;
            using (SolidBrush b = new SolidBrush(p.Accent))
                g.FillEllipse(b, hx * K, (hy + 5f) * K, 9f * K, 9f * K);
            string title = pending.Count > 0 ? ("待办便签 · " + pending.Count) : "待办便签";
            using (SolidBrush b = new SolidBrush(p.Ink2))
                g.DrawString(title, GetFont("Microsoft YaHei UI", 12f, FontStyle.Bold), b,
                    (hx + 15f) * K, (hy + 1f) * K, StringFormat.GenericTypographic);

            PaintMiniBtn(g, p, AddBtn(), "add");
            PaintMiniBtn(g, p, CloseBtn(), "close");

            using (Pen pen = new Pen(p.Divider, 1f * K))
                g.DrawLine(pen, (card.X + 14f) * K, RowsTop() * K, (card.Right - 14f) * K, RowsTop() * K);

            if (pending.Count == 0)
            {
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    RectangleF er = new RectangleF(card.X, RowsTop() + 4f, card.Width, 34f);
                    using (SolidBrush b = new SolidBrush(p.Ink3))
                        g.DrawString("今天没有待办，好好休息～", GetFont("Microsoft YaHei UI", 12f, FontStyle.Regular), b, Sc(er, K), sf);
                    er = new RectangleF(card.X, RowsTop() + 30f, card.Width, 22f);
                    using (SolidBrush b = new SolidBrush(p.Ink3))
                        g.DrawString("点右上角 + 新建一张便签", GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular), b, Sc(er, K), sf);
                }
            }
            else
            {
                int rows = VisibleRows();
                for (int i = 0; i < rows; i++)
                {
                    PaintRow(g, p, i, pending[i]);
                }
                if (pending.Count > MaxRows)
                {
                    RectangleF mr = MoreRect();
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        using (SolidBrush b = new SolidBrush(p.Accent))
                            g.DrawString("还有 " + (pending.Count - MaxRows) + " 项待办 · 点击查看全部 →",
                                GetFont("Microsoft YaHei UI", 10.5f, FontStyle.Bold), b, Sc(mr, K), sf);
                    }
                }
            }

            g.Restore(st);
        }

        private void PaintMiniBtn(Graphics g, Pal p, RectangleF r, string kind)
        {
            float h = am.Get(kind);
            float pr = am.Get("p:" + kind);
            RectangleF rr = AnimMap.Scale(r, 1f + 0.08f * h - 0.14f * pr);
            if (kind == "add")
            {
                Color bg = U.Mix(p.Accent, p.AccentInk, Math.Max(h, pr));
                using (GraphicsPath path = U.Rounded(Sc(rr, K), 8f * K))
                using (SolidBrush b = new SolidBrush(bg))
                    g.FillPath(b, path);
                using (Pen pen = new Pen(Color.White, 1.8f * K))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    float cx = (rr.X + rr.Width / 2f) * K, cy = (rr.Y + rr.Height / 2f) * K, l = 5f * K;
                    g.DrawLine(pen, cx - l, cy, cx + l, cy);
                    g.DrawLine(pen, cx, cy - l, cx, cy + l);
                }
                return;
            }
            if (h > 0.01f)
            {
                using (GraphicsPath path = U.Rounded(Sc(rr, K), 8f * K))
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(20 * h), p.Ink.R, p.Ink.G, p.Ink.B)))
                    g.FillPath(b, path);
            }
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                using (SolidBrush b = new SolidBrush(U.Mix(p.Ink2, p.Ink, h)))
                    g.DrawString("\u2715", GetFont("Segoe UI Symbol", 11f, FontStyle.Regular), b, Sc(rr, K), sf);
            }
        }

        private void PaintRow(Graphics g, Pal p, int i, NoteItem n)
        {
            RectangleF r = RowRect(i);
            float rh = am.Get("row:" + i);
            float rp = am.Get("rowp:" + i);
            if (rh > 0.01f)
            {
                RectangleF rr = AnimMap.Scale(r, 1f + 0.012f * rh - 0.025f * rp);
                using (GraphicsPath path = U.Rounded(Sc(rr, K), 10f * K))
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(15 * rh), p.Hover.R, p.Hover.G, p.Hover.B)))
                    g.FillPath(b, path);
            }

            RectangleF cr = CheckRect(i);
            using (GraphicsPath path = U.Rounded(Sc(cr, K), 5.5f * K))
            using (Pen pen = new Pen(Color.FromArgb(110, p.Ink.R, p.Ink.G, p.Ink.B), 1.5f * K))
                g.DrawPath(pen, path);

            using (SolidBrush b = new SolidBrush(p.NoteColors[n.Color]))
                g.FillEllipse(b, (cr.Right + 8f) * K, (r.Y + (RowH - 7f) / 2f) * K, 7f * K, 7f * K);
            using (Pen pen = new Pen(Color.FromArgb(40, p.Ink.R, p.Ink.G, p.Ink.B), 1f * K))
                g.DrawEllipse(pen, (cr.Right + 8f) * K, (r.Y + (RowH - 7f) / 2f) * K, 7f * K, 7f * K);

            string time = string.IsNullOrEmpty(n.Time) ? "" : n.Time;
            Font tf = GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular);
            SizeF tsz = g.MeasureString(time, tf, new PointF(10000f, 10000f), StringFormat.GenericTypographic);
            float tw = tsz.Width / K;
            float tx = r.Right - 10f - tw;
            // 截止日标签：今天 / 逾期 / 周X
            DateTime dueDate;
            string dueLbl = "";
            Color dueColor = p.Ink3;
            if (NoteDates.TryParse(n.Due, out dueDate))
            {
                DateTime today = DateTime.Today;
                if (dueDate.Date == today) { dueLbl = "今天"; dueColor = p.Accent; }
                else if (dueDate.Date < today) { dueLbl = "逾期"; dueColor = p.AccentInk; }
                else { dueLbl = NoteDates.WeekCn[(int)dueDate.DayOfWeek]; }
            }
            float dueW = 0f;
            if (dueLbl.Length > 0)
            {
                SizeF dsz = g.MeasureString(dueLbl, tf, new PointF(10000f, 10000f), StringFormat.GenericTypographic);
                dueW = dsz.Width / K;
                using (SolidBrush b = new SolidBrush(dueColor))
                    g.DrawString(dueLbl, tf, b, (tx - 8f - dueW) * K, (r.Y + 14f) * K, StringFormat.GenericTypographic);
            }
            bool overdue = NoteDates.IsOverdue(n, DateTime.Now);
            using (SolidBrush b = new SolidBrush(overdue ? p.AccentInk : p.Ink3))
                g.DrawString(time, tf, b, tx * K, (r.Y + 14f) * K, StringFormat.GenericTypographic);

            float textX = cr.Right + 22f;
            float textW = Math.Max(20f, tx - 8f - dueW - (dueLbl.Length > 0 ? 8f : 0f) - textX);
            RectangleF tr = new RectangleF(textX, r.Y + 11f, textW, 22f);
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                using (SolidBrush b = new SolidBrush(p.Ink))
                    g.DrawString(n.Text ?? "", GetFont("Microsoft YaHei UI", 12f, FontStyle.Bold), b, Sc(tr, K), sf);
            }

            if (i < VisibleRows() - 1 || pending.Count > MaxRows)
            {
                using (Pen pen = new Pen(p.Divider, 1f * K))
                    g.DrawLine(pen, (r.X + 8f) * K, r.Bottom * K, (r.Right - 8f) * K, r.Bottom * K);
            }
        }

        // ---------- 交互 ----------
        private PointF MouseL(MouseEventArgs e)
        {
            return new PointF(e.X / K, e.Y / K);
        }

        private bool HitClose(PointF lp) { return CloseBtn().Contains(lp); }
        private bool HitAdd(PointF lp) { return AddBtn().Contains(lp); }
        private int HitRow(PointF lp)
        {
            int rows = VisibleRows();
            for (int i = 0; i < rows; i++)
                if (RowRect(i).Contains(lp)) return i;
            return -1;
        }
        private bool HitCheck(int i, PointF lp)
        {
            return i >= 0 && CheckRect(i).Contains(lp);
        }
        private bool HitMore(PointF lp)
        {
            return pending.Count > MaxRows && MoreRect().Contains(lp);
        }
        private bool InHeader(PointF lp)
        {
            RectangleF c = CardRect();
            return lp.X >= c.X && lp.X <= c.Right && lp.Y >= c.Y && lp.Y < RowsTop();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                Point sp = Cursor.Position;
                Location = new Point(sp.X - dragStart.X, sp.Y - dragStart.Y);
                return;
            }
            PointF lp = MouseL(e);
            string nb = HitClose(lp) ? "close" : (HitAdd(lp) ? "add" : "");
            int hr = nb == "" ? HitRow(lp) : -1;
            if (nb != hoverBtn || hr != hoverRow)
            {
                hoverBtn = nb;
                hoverRow = hr;
                KickAnim();
                RenderLayered();
            }
            if (nb != "" || hr >= 0 || HitMore(lp)) Cursor = Cursors.Hand;
            else if (InHeader(lp) && !S.LockNotesPosition) Cursor = Cursors.SizeAll;
            else Cursor = Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverBtn != "" || hoverRow != -1)
            {
                hoverBtn = "";
                hoverRow = -1;
                KickAnim();
                RenderLayered();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            PointF lp = MouseL(e);
            if (HitClose(lp))
            {
                pressedBtn = "close";
                KickAnim();
                S.ShowNotesBar = false;
                S.NotesBarX = Left;
                S.NotesBarY = Top;
                if (saveSettings != null) saveSettings();
                Hide();
                return;
            }
            if (HitAdd(lp))
            {
                pressedBtn = "add";
                KickAnim();
                if (AddNew != null) AddNew();
                return;
            }
            int row = HitRow(lp);
            if (row >= 0 && row < pending.Count)
            {
                pressedRow = row;
                KickAnim();
                if (HitCheck(row, lp))
                {
                    ToggleDone(pending[row].Id);
                    return;
                }
                if (OpenFull != null) OpenFull();
                return;
            }
            if (HitMore(lp))
            {
                if (OpenFull != null) OpenFull();
                return;
            }
            if (InHeader(lp) && !S.LockNotesPosition)
            {
                dragging = true;
                dragStart = new Point(Cursor.Position.X - Location.X, Cursor.Position.Y - Location.Y);
                Capture = true;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (pressedBtn != "" || pressedRow >= 0)
            {
                pressedBtn = "";
                pressedRow = -1;
                KickAnim();
            }
            if (dragging)
            {
                dragging = false;
                Capture = false;
                S.NotesBarX = Left;
                S.NotesBarY = Top;
                if (saveSettings != null) saveSettings();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Hide();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RenderLayered();
            // 固定到桌面时：Win+D / 显示桌面 把窗口最小化后自动回到桌面层
            if (S.PinToDesktop && WindowState == FormWindowState.Minimized && IsHandleCreated)
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                    ApplyDesktopPin();
                    RenderLayered();
                });
            }
        }

        private void ToggleDone(int id)
        {
            List<NoteItem> all = NoteStore.Load();
            bool found = false;
            foreach (NoteItem n in all)
            {
                if (n.Id == id) { n.Done = true; found = true; break; }
            }
            if (found)
            {
                NoteStore.Save(all);
                Reload();
                if (Changed != null) Changed(this, EventArgs.Empty);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (animTimer != null) animTimer.Dispose();
                if (layerBmp != null) layerBmp.Dispose();
                foreach (Font f in fonts.Values) { try { f.Dispose(); } catch { } }
                fonts.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
