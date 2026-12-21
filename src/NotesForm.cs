// ============================================================
//  晨间 · 待办便签（按「Soft Paper」设计稿实现）
//  · 数字时钟 + 日期 + 今日进度环 + 问候 + 年第几天/周数/待办数
//  · 便签：新建、编辑、删除、换色、完成勾选、优先级、筛选、进度
//  · 浅色 / 暗色主题、自动保存（%APPDATA%\BiaoPanClock\notes.dat）
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace BiaoPanClock
{
    // ------------------------------------------------------------
    //  数据
    // ------------------------------------------------------------
    public class NoteItem
    {
        public int Id;
        public string Tag = "待办";
        public string Text = "";
        public string Desc = "";
        public string Time = "";
        public bool Done;
        public int Prio;
        public int Color;
    }

    public static class NoteStore
    {
        public static string FilePath
        {
            get { return Path.Combine(Settings.ConfigDir, "notes.dat"); }
        }

        public static bool Exists()
        {
            return File.Exists(FilePath);
        }

        private static string Esc(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("|", "\\p").Replace("\r", "").Replace("\n", "\\n");
        }

        private static string Unesc(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char nx = s[++i];
                    if (nx == 'n') sb.Append('\n');
                    else if (nx == 'p') sb.Append('|');
                    else if (nx == '\\') sb.Append('\\');
                    else sb.Append(nx);
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static List<NoteItem> Load()
        {
            List<NoteItem> list = new List<NoteItem>();
            try
            {
                if (!File.Exists(FilePath)) return list;
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    if (!line.StartsWith("note=")) continue;
                    string[] p = line.Substring(5).Split('|');
                    if (p.Length < 8) continue;
                    NoteItem n = new NoteItem();
                    int.TryParse(p[0], out n.Id);
                    int.TryParse(p[1], out n.Color);
                    n.Done = p[2] == "1";
                    int.TryParse(p[3], out n.Prio);
                    n.Tag = Unesc(p[4]);
                    n.Text = Unesc(p[5]);
                    n.Desc = Unesc(p[6]);
                    n.Time = Unesc(p[7]);
                    n.Color = ((n.Color % 5) + 5) % 5;
                    list.Add(n);
                }
            }
            catch { }
            return list;
        }

        public static void Save(List<NoteItem> list)
        {
            try
            {
                Directory.CreateDirectory(Settings.ConfigDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 表盘时钟 · 待办便签");
                foreach (NoteItem n in list)
                {
                    sb.AppendLine("note=" + n.Id + "|" + n.Color + "|" + (n.Done ? "1" : "0") + "|" + n.Prio + "|" +
                        Esc(n.Tag) + "|" + Esc(n.Text) + "|" + Esc(n.Desc) + "|" + Esc(n.Time));
                }
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        public static int CountPending()
        {
            int c = 0;
            foreach (NoteItem n in Load()) if (!n.Done) c++;
            return c;
        }
    }

    // ------------------------------------------------------------
    //  待办便签窗口（自绘）
    // ------------------------------------------------------------
    public class NotesForm : Form
    {
        private class Pal
        {
            public bool Dark;
            public Color Bg1, Bg2, Bg3, Surface, Surface2, Stroke, StrokeStrong;
            public Color Ink, Ink2, Ink3, Accent, AccentInk, AccentSoft, NoteInk, Shadow, NoteLine;
            public Color[] NoteColors = new Color[5];
        }

        private class NV
        {
            public NoteItem N;
            public RectangleF Rect, Check, Dot, Del, Prio, TextR, DescR, TimeR;
            public int Index;
            public float Tilt;
        }

        private readonly Settings S;
        private readonly Action saveSettings;
        private readonly Action openSettings;
        private readonly List<NoteItem> notes;
        private readonly Timer timer;
        private readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        private TextBox editBox;
        private int editNoteId = -1;
        private bool editIsDesc;
        private bool dark;
        private string filter = "all";
        private float scrollY;
        private float contentH;
        private int hoverNoteId = -1;
        private int hoverPart = 0;
        private string hoverBtn = "";
        private int hoverFilter = -1;
        private bool dragging;
        private Point dragStart;
        private int lastSecond = -1;
        private List<NV> visuals = new List<NV>();
        private int nextId = 1;

        private const float CardX = 14f, CardY = 14f, CardW = 972f, CardH = 632f;
        private const float TitleH = 52f;
        private const float LeftW = 386f;
        private const float DividerX = CardX + LeftW;   // 400
        private const float GridY = 132f, GridH = 438f;
        private const float FooterLineY = 584f;

        private float K { get { return Program.UiScale; } }

        public NotesForm(Settings s, Action saveSettings, Action openSettings)
        {
            S = s;
            this.saveSettings = saveSettings;
            this.openSettings = openSettings;
            dark = S.NotesTheme == "dark";

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = dark ? Color.FromArgb(20, 22, 25) : Color.FromArgb(233, 229, 222);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            KeyPreview = true;
            Text = "晨间 · 待办便签";
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            ShowInTaskbar = true;
            try { AutoScaleMode = AutoScaleMode.None; } catch { }

            ClientSize = new Size((int)Math.Round(1000f * K), (int)Math.Round(660f * K));

            bool restored = false;
            if (S.NotesX != int.MinValue && S.NotesY != int.MinValue)
            {
                Rectangle rr = new Rectangle(S.NotesX, S.NotesY, ClientSize.Width, ClientSize.Height);
                foreach (Screen sc in Screen.AllScreens)
                {
                    if (sc.WorkingArea.IntersectsWith(rr))
                    {
                        Location = new Point(S.NotesX, S.NotesY);
                        restored = true;
                        break;
                    }
                }
            }
            if (!restored)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Left + (wa.Width - ClientSize.Width) / 2,
                                     wa.Top + (wa.Height - ClientSize.Height) / 2);
            }

            notes = NoteStore.Load();
            if (notes.Count == 0 && !NoteStore.Exists())
            {
                notes.Add(new NoteItem { Id = 1, Tag = "工作", Text = "整理 Q4 设计复盘", Desc = "把组件规范补进文档，周五前发出", Time = "09:30", Prio = 1, Done = false, Color = 0 });
                notes.Add(new NoteItem { Id = 2, Tag = "生活", Text = "给绿植浇水", Desc = "阳台那盆琴叶榕", Time = "12:00", Prio = 0, Done = true, Color = 1 });
                notes.Add(new NoteItem { Id = 3, Tag = "灵感", Text = "试一版深色时钟", Desc = "低亮环境更耐看", Time = "16:00", Prio = 0, Done = false, Color = 2 });
                notes.Add(new NoteItem { Id = 4, Tag = "工作", Text = "回复邮件 ×3", Desc = "", Time = "18:30", Prio = 1, Done = false, Color = 3 });
                NoteStore.Save(notes);
            }
            foreach (NoteItem n in notes) if (n.Id >= nextId) nextId = n.Id + 1;

            timer = new Timer();
            timer.Interval = 250;
            timer.Tick += delegate
            {
                int sec = DateTime.Now.Second;
                if (sec != lastSecond)
                {
                    lastSecond = sec;
                    if (Visible) Invalidate();
                }
            };
            timer.Start();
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
            Pal p = new Pal();
            p.Dark = dark;
            if (!dark)
            {
                p.Bg1 = U.Col("#E9E5DE", Color.LightGray);
                p.Bg2 = U.Col("#DAD5CC", Color.Gray);
                p.Bg3 = U.Col("#F2EFE9", Color.White);
                p.Surface = Color.FromArgb(246, 251, 250, 247);
                p.Surface2 = Color.FromArgb(110, 255, 255, 255);
                p.Stroke = Color.FromArgb(24, 38, 33, 28);
                p.StrokeStrong = Color.FromArgb(44, 38, 33, 28);
                p.Ink = U.Col("#24211E", Color.Black);
                p.Ink2 = U.Col("#6E6861", Color.Gray);
                p.Ink3 = U.Col("#A7A099", Color.Gray);
                p.Accent = U.Col("#C9684A", Color.OrangeRed);
                p.AccentInk = U.Col("#B85B3E", Color.Brown);
                p.AccentSoft = Color.FromArgb(32, 201, 104, 74);
                p.NoteInk = Color.FromArgb(220, 48, 42, 36);
                p.Shadow = Color.FromArgb(170, 48, 40, 32);
                p.NoteLine = Color.FromArgb(18, 0, 0, 0);
                p.NoteColors[0] = U.Col("#F5E5D4", Color.Beige);
                p.NoteColors[1] = U.Col("#E3EBE3", Color.Honeydew);
                p.NoteColors[2] = U.Col("#E2E8F0", Color.AliceBlue);
                p.NoteColors[3] = U.Col("#F2E1E3", Color.MistyRose);
                p.NoteColors[4] = U.Col("#EFEADB", Color.Linen);
            }
            else
            {
                p.Bg1 = U.Col("#141619", Color.Black);
                p.Bg2 = U.Col("#1D2024", Color.Black);
                p.Bg3 = U.Col("#25292E", Color.Black);
                p.Surface = Color.FromArgb(250, 35, 39, 43);
                p.Surface2 = Color.FromArgb(20, 255, 255, 255);
                p.Stroke = Color.FromArgb(28, 255, 255, 255);
                p.StrokeStrong = Color.FromArgb(48, 255, 255, 255);
                p.Ink = U.Col("#EFEBE5", Color.White);
                p.Ink2 = U.Col("#A19C95", Color.Gray);
                p.Ink3 = U.Col("#6E6A65", Color.Gray);
                p.Accent = U.Col("#E08A6B", Color.Orange);
                p.AccentInk = U.Col("#E9A081", Color.Orange);
                p.AccentSoft = Color.FromArgb(36, 224, 138, 107);
                p.NoteInk = Color.FromArgb(230, 245, 240, 232);
                p.Shadow = Color.FromArgb(150, 0, 0, 0);
                p.NoteLine = Color.FromArgb(24, 255, 255, 255);
                p.NoteColors[0] = U.Col("#4A3B30", Color.Brown);
                p.NoteColors[1] = U.Col("#334038", Color.DarkSlateGray);
                p.NoteColors[2] = U.Col("#333C48", Color.DarkSlateGray);
                p.NoteColors[3] = U.Col("#443439", Color.DarkSlateGray);
                p.NoteColors[4] = U.Col("#413D31", Color.DarkSlateGray);
            }
            return p;
        }

        private static RectangleF Sc(RectangleF r, float k)
        {
            return new RectangleF(r.X * k, r.Y * k, r.Width * k, r.Height * k);
        }

        // ---------- 逻辑布局 ----------
        private RectangleF CardRect() { return new RectangleF(CardX, CardY, CardW, CardH); }
        private RectangleF CloseBtn() { return new RectangleF(CardX + CardW - 12f - 34f, CardY + 9f, 34f, 34f); }
        private RectangleF ThemeBtn() { RectangleF c = CloseBtn(); return new RectangleF(c.X - 8f - 34f, c.Y, 34f, 34f); }
        private RectangleF GearBtn() { RectangleF c = ThemeBtn(); return new RectangleF(c.X - 8f - 34f, c.Y, 34f, 34f); }
        private float Rx() { return DividerX + 26f; }
        private float Rw() { return CardX + CardW - 26f - Rx(); }
        private RectangleF GridRect() { return new RectangleF(Rx(), GridY, Rw(), GridH); }
        private RectangleF AddBtnRect() { return new RectangleF(Rx() + Rw() - 34f, 88f, 34f, 34f); }
        private float[] FilterW() { return new float[] { 48f, 62f, 62f }; }
        private RectangleF FilterContainer()
        {
            float total = 6f + 48f + 62f + 62f;
            RectangleF a = AddBtnRect();
            return new RectangleF(a.X - 10f - total, 90f, total, 30f);
        }
        private RectangleF FilterBtn(int idx)
        {
            float[] fw = FilterW();
            RectangleF fc = FilterContainer();
            float x = fc.X + 3f;
            for (int i = 0; i < idx; i++) x += fw[i];
            return new RectangleF(x, fc.Y + 3f, fw[idx], 24f);
        }
        private static readonly string[] FilterKeys = { "all", "todo", "done" };
        private static readonly string[] FilterNames = { "全部", "进行中", "已完成" };

        // ---------- 便签布局 ----------
        private List<NV> BuildLayout()
        {
            List<NV> list = new List<NV>();
            List<NoteItem> filtered = new List<NoteItem>();
            foreach (NoteItem n in notes)
            {
                if (filter == "todo" && n.Done) continue;
                if (filter == "done" && !n.Done) continue;
                filtered.Add(n);
            }
            RectangleF grid = GridRect();
            float colW = (grid.Width - 12f) / 2f;
            float curY = 0f;
            int idx = 0;
            for (int i = 0; i < filtered.Count; i += 2)
            {
                float h0 = string.IsNullOrEmpty(filtered[i].Desc) ? 132f : 154f;
                float h1 = (i + 1 < filtered.Count) ? (string.IsNullOrEmpty(filtered[i + 1].Desc) ? 132f : 154f) : 0f;
                float rowH = Math.Max(h0, h1);
                for (int c = 0; c < 2 && i + c < filtered.Count; c++)
                {
                    NoteItem n = filtered[i + c];
                    float h = c == 0 ? h0 : h1;
                    NV v = new NV();
                    v.N = n;
                    v.Index = idx;
                    v.Tilt = (idx % 2 == 1 ? 0.55f : -0.55f);
                    v.Rect = new RectangleF(grid.X + c * (colW + 12f), grid.Y + curY - scrollY, colW, h);
                    v.Dot = new RectangleF(v.Rect.X + 13f, v.Rect.Y + 15f, 14f, 14f);
                    v.Del = new RectangleF(v.Rect.Right - 14f - 20f, v.Rect.Y + 12f, 20f, 20f);
                    v.Check = new RectangleF(v.Rect.X + 14f, v.Rect.Y + 49f, 20f, 20f);
                    float tx = v.Rect.X + 41f;
                    float tw = colW - 41f - 14f;
                    v.TextR = new RectangleF(tx, v.Rect.Y + 46f, tw, string.IsNullOrEmpty(n.Desc) ? 46f : 40f);
                    v.DescR = new RectangleF(tx, v.TextR.Bottom + 2f, tw, 20f);
                    v.Prio = new RectangleF(v.Rect.Right - 14f - 58f, v.Rect.Bottom - 30f, 58f, 22f);
                    v.TimeR = new RectangleF(v.Rect.X + 10f, v.Rect.Bottom - 30f, 60f, 22f);
                    list.Add(v);
                    idx++;
                }
                curY += rowH + 12f;
            }
            contentH = Math.Max(0f, curY - 12f);
            return list;
        }

        private NoteItem FindNote(int id)
        {
            foreach (NoteItem n in notes) if (n.Id == id) return n;
            return null;
        }

        private void EnsureLayout()
        {
            visuals = BuildLayout();
        }

        // ---------- 绘制 ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            Pal p = BuildPal();
            DateTime now = DateTime.Now;

            PaintBackground(g, p);

            // 窗口卡片
            RectangleF card = CardRect();
            ShadowRound(g, card, 28f, p.Shadow, 3.2f);
            FillRound(g, card, 28f, p.Surface);
            StrokeRound(g, card, 28f, p.Stroke, 1f);

            GraphicsState st = g.Save();
            using (GraphicsPath clip = new GraphicsPath())
            {
                clip.AddPath(U.Rounded(Sc(card, K), 28f * K), false);
                g.SetClip(clip);
            }

            PaintTitlebar(g, p);

            // 分隔线
            using (Pen pen = new Pen(p.Stroke, 1f * K))
            {
                g.DrawLine(pen, CardX * K, (CardY + TitleH) * K, (CardX + CardW) * K, (CardY + TitleH) * K);
                g.DrawLine(pen, DividerX * K, (CardY + TitleH) * K, DividerX * K, (CardY + CardH) * K);
            }

            PaintLeftPane(g, p, now);
            PaintRightPane(g, p);
            PaintNotes(g, p);
            PaintFooter(g, p);

            g.Restore(st);
        }

        private void PaintBackground(Graphics g, Pal p)
        {
            float w = ClientSize.Width, h = ClientSize.Height;
            using (LinearGradientBrush bg = new LinearGradientBrush(new RectangleF(0, 0, w, h), p.Bg1, p.Bg2, 45f))
                g.FillRectangle(bg, 0, 0, w, h);
            PaintBlob(g, new RectangleF(-80f * K, -100f * K, 660f * K, 560f * K), Color.FromArgb(215, p.Bg3), Color.FromArgb(0, p.Bg3));
            PaintBlob(g, new RectangleF(w - 520f * K, h - 420f * K, 660f * K, 560f * K), Color.FromArgb(160, p.Bg2), Color.FromArgb(0, p.Bg2));
        }

        private void PaintBlob(Graphics g, RectangleF r, Color center, Color edge)
        {
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(r);
                PointF[] pts = path.PathPoints;
                Color[] sc = new Color[pts.Length];
                for (int i = 0; i < sc.Length; i++) sc[i] = edge;
                using (PathGradientBrush pgb = new PathGradientBrush(path))
                {
                    pgb.CenterColor = center;
                    pgb.SurroundColors = sc;
                    g.FillPath(pgb, path);
                }
            }
        }

        private void ShadowRound(Graphics g, RectangleF lr, float rad, Color shadow, float strength)
        {
            for (int i = 3; i >= 1; i--)
            {
                RectangleF rr = new RectangleF(lr.X - i * 1.5f, lr.Y - i * 0.8f + i * 1.6f,
                                               lr.Width + i * 3f, lr.Height + i * 2.4f + 2f);
                int a = (int)(7f * strength);
                if (a > 60) a = 60;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, shadow.R, shadow.G, shadow.B)))
                using (GraphicsPath path = U.Rounded(Sc(rr, K), (rad + i * 1.5f) * K))
                    g.FillPath(b, path);
            }
        }

        private void FillRound(Graphics g, RectangleF lr, float rad, Color c)
        {
            using (GraphicsPath path = U.Rounded(Sc(lr, K), rad * K))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, path);
        }

        private void StrokeRound(Graphics g, RectangleF lr, float rad, Color c, float w)
        {
            using (GraphicsPath path = U.Rounded(Sc(lr, K), rad * K))
            using (Pen pen = new Pen(c, Math.Max(1f, w * K)))
                g.DrawPath(pen, path);
        }

        private SizeF Measure(Graphics g, string s, Font f)
        {
            return g.MeasureString(s, f, new PointF(10000f, 10000f), StringFormat.GenericTypographic);
        }

        private void DrawSpaced(Graphics g, string text, Font f, Color c, float lx, float ly, float spacing)
        {
            float x = lx;
            using (SolidBrush b = new SolidBrush(c))
            {
                foreach (char ch in text)
                {
                    string s = ch.ToString();
                    g.DrawString(s, f, b, x * K, ly * K, StringFormat.GenericTypographic);
                    x += (Measure(g, s, f).Width / K) + spacing;
                }
            }
        }

        private void PaintTitlebar(Graphics g, Pal p)
        {
            float cy = CardY + TitleH / 2f;
            float[] xs = { CardX + 22f, CardX + 37f, CardX + 52f };
            for (int i = 0; i < 3; i++)
            {
                using (SolidBrush b = new SolidBrush(i == 0 ? p.Accent : p.StrokeStrong))
                    g.FillEllipse(b, xs[i] * K, (cy - 4.5f) * K, 9f * K, 9f * K);
            }
            DrawSpaced(g, "晨间 · 待办", GetFont("Microsoft YaHei UI", 12.5f, FontStyle.Bold), p.Ink2, CardX + 78f, cy - 10f, 1.2f);

            string status = dark ? "本地保存 · 夜间" : "本地保存";
            Font sf = GetFont("Microsoft YaHei UI", 10.5f, FontStyle.Regular);
            float sw = Measure(g, status, sf).Width / K;
            float sx = GearBtn().X - 18f - sw - 12f;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(30, 127, 164, 124)))
                g.FillEllipse(b, (sx - 3f) * K, (cy - 6f) * K, 12f * K, 12f * K);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 127, 164, 124)))
                g.FillEllipse(b, sx * K, (cy - 3f) * K, 6f * K, 6f * K);
            using (SolidBrush b = new SolidBrush(p.Ink3))
                g.DrawString(status, sf, b, (sx + 11f) * K, (cy - 8f) * K, StringFormat.GenericTypographic);

            PaintChromeBtn(g, p, GearBtn(), "\u2699", hoverBtn == "gear");
            PaintChromeBtn(g, p, ThemeBtn(), dark ? "\u263E" : "\u2600", hoverBtn == "theme");
            PaintChromeBtn(g, p, CloseBtn(), "\u2715", hoverBtn == "close");
        }

        private void PaintChromeBtn(Graphics g, Pal p, RectangleF r, string glyph, bool hover)
        {
            if (hover)
                FillRound(g, r, 11f, Color.FromArgb(22, p.Ink.R, p.Ink.G, p.Ink.B));
            Font f = GetFont("Segoe UI Symbol", 15f, FontStyle.Regular);
            using (SolidBrush b = new SolidBrush(hover ? p.Ink : p.Ink2))
            using (StringFormat sfm = new StringFormat())
            {
                sfm.Alignment = StringAlignment.Center;
                sfm.LineAlignment = StringAlignment.Center;
                g.DrawString(glyph, f, b, Sc(r, K), sfm);
            }
        }

        private void PaintLeftPane(Graphics g, Pal p, DateTime now)
        {
            float lx = CardX + 32f;
            float lw = LeftW - 64f;
            float y = CardY + TitleH + 30f;
            StringFormat typo = StringFormat.GenericTypographic;

            string[] wk = { "SUNDAY", "MONDAY", "TUESDAY", "WEDNESDAY", "THURSDAY", "FRIDAY", "SATURDAY" };
            string[] mo = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };
            string eyebrow = wk[(int)now.DayOfWeek] + " · " + now.Day + " " + mo[now.Month - 1] + " " + now.Year;
            DrawSpaced(g, eyebrow, GetFont("Microsoft YaHei UI", 10.5f, FontStyle.Bold), p.Ink3, lx, y, 2.2f);

            // 时间
            float timeY = y + 24f;
            float pct = (now.Hour * 3600f + now.Minute * 60f + now.Second) / 86400f;
            Font big = GetFont("Segoe UI Light", 78f, FontStyle.Regular);
            string hh = now.Hour.ToString("00");
            string mm = now.Minute.ToString("00");
            string ss = now.Second.ToString("00");
            float x = lx;
            using (SolidBrush inkB = new SolidBrush(p.Ink))
            using (SolidBrush accB = new SolidBrush(p.Accent))
            using (SolidBrush secB = new SolidBrush(p.Ink3))
            {
                g.DrawString(hh, big, inkB, x * K, timeY * K, typo);
                x += Measure(g, hh, big).Width / K - 2f;
                g.DrawString(":", big, accB, x * K, timeY * K, typo);
                x += Measure(g, ":", big).Width / K - 5f;
                g.DrawString(mm, big, inkB, x * K, timeY * K, typo);
                x += Measure(g, mm, big).Width / K + 8f;
                Font secF = GetFont("Segoe UI Light", 22f, FontStyle.Regular);
                g.DrawString(ss, secF, secB, x * K, (timeY + 40f) * K, typo);
            }

            // 进度环
            float ringSize = 78f;
            RectangleF ringR = new RectangleF(CardX + LeftW - 32f - ringSize, timeY - 2f, ringSize, ringSize);
            float rcx = ringR.X + ringSize / 2f, rcy = ringR.Y + ringSize / 2f, rr = 35f;
            using (Pen track = new Pen(p.Stroke, 3f * K))
                g.DrawEllipse(track, Sc(new RectangleF(rcx - rr, rcy - rr, rr * 2f, rr * 2f), K));
            if (pct > 0.0005f)
            {
                using (Pen bar = new Pen(p.Accent, 3f * K))
                {
                    bar.StartCap = LineCap.Round;
                    bar.EndCap = LineCap.Round;
                    g.DrawArc(bar, Sc(new RectangleF(rcx - rr, rcy - rr, rr * 2f, rr * 2f), K), -90f, 360f * pct);
                }
            }
            using (StringFormat c = new StringFormat())
            {
                c.Alignment = StringAlignment.Center;
                c.LineAlignment = StringAlignment.Center;
                Font pctFont = GetFont("Segoe UI Light", 19f, FontStyle.Regular); // 缓存字体，不能 using 释放
                using (SolidBrush b = new SolidBrush(p.Ink))
                    g.DrawString(((int)(pct * 100f)) + "%", pctFont, b, Sc(new RectangleF(ringR.X, ringR.Y + 16f, ringSize, 26f), K), c);
                Font lbFont = GetFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
                using (SolidBrush b = new SolidBrush(p.Ink3))
                    g.DrawString("今日已过", lbFont, b, Sc(new RectangleF(ringR.X, ringR.Y + 42f, ringSize, 16f), K), c);
            }

            // 问候
            int hh24 = now.Hour;
            string greet = hh24 < 6 ? "夜深了" : hh24 < 11 ? "早上好" : hh24 < 14 ? "午间好" : hh24 < 18 ? "午后好" : "晚上好";
            using (SolidBrush b = new SolidBrush(p.Ink))
                g.DrawString(greet, GetFont("Microsoft YaHei UI", 19f, FontStyle.Bold), b, lx * K, (timeY + 112f) * K, typo);

            using (SolidBrush b = new SolidBrush(p.Ink2))
            {
                Font subF = GetFont("Microsoft YaHei UI", 12.5f, FontStyle.Regular);
                using (StringFormat para = new StringFormat())
                    g.DrawString("把今天要紧的事，写在便签上。\n剩下的时间，慢慢来。", subF, b,
                        new RectangleF(lx * K, (timeY + 146f) * K, lw * K, 70f * K), para);
            }

            // 分隔
            float sepY = CardY + CardH - 24f - 70f - 24f;
            using (Pen pen = new Pen(p.Stroke, 1f * K))
                g.DrawLine(pen, lx * K, sepY * K, (lx + lw) * K, sepY * K);

            // 指标
            DateTime start = new DateTime(now.Year, 1, 1).AddDays(-1);
            int dayOfYear = (int)(now.Date - start).TotalDays;
            int week = (int)Math.Ceiling((dayOfYear + (int)start.DayOfWeek) / 7.0);
            int daysInYear = DateTime.IsLeapYear(now.Year) ? 366 : 365;
            int pending = 0;
            foreach (NoteItem n in notes) if (!n.Done) pending++;
            string[] keys = { "第几天", "本周", "待办" };
            string[] nums = { dayOfYear.ToString(), week.ToString(), pending.ToString() };
            string[] units = { " / " + daysInYear, " / 52", "项" };

            float my = sepY + 20f;
            float mw = (lw - 16f) / 3f;
            for (int i = 0; i < 3; i++)
            {
                RectangleF mr = new RectangleF(lx + i * (mw + 8f), my, mw, 70f);
                FillRound(g, mr, 11f, p.Surface2);
                StrokeRound(g, mr, 11f, p.Stroke, 1f);
                DrawSpaced(g, keys[i], GetFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold), p.Ink3, mr.X + 12f, mr.Y + 12f, 1.6f);
                Font vf = GetFont("Segoe UI Light", 21f, FontStyle.Regular);
                using (SolidBrush vb = new SolidBrush(p.Ink))
                {
                    g.DrawString(nums[i], vf, vb, (mr.X + 12f) * K, (mr.Y + 30f) * K, typo);
                }
                float vw = Measure(g, nums[i], vf).Width / K;
                using (SolidBrush ub = new SolidBrush(p.Ink3))
                    g.DrawString(units[i], GetFont("Microsoft YaHei UI", 11f, FontStyle.Regular), ub,
                        (mr.X + 12f + vw + 2f) * K, (mr.Y + 40f) * K, typo);
            }
        }

        private void PaintRightPane(Graphics g, Pal p)
        {
            float rx = Rx();
            float headerY = CardY + TitleH + 24f;
            StringFormat typo = StringFormat.GenericTypographic;

            Font titleF = GetFont("Microsoft YaHei UI", 16f, FontStyle.Bold);
            using (SolidBrush b = new SolidBrush(p.Ink))
                g.DrawString("待办", titleF, b, rx * K, headerY * K, typo);
            float tw = Measure(g, "待办", titleF).Width / K;
            using (SolidBrush b = new SolidBrush(p.Ink3))
                g.DrawString("· " + notes.Count + " 张便签", GetFont("Microsoft YaHei UI", 12f, FontStyle.Regular), b,
                    (rx + tw + 10f) * K, (headerY + 4f) * K, typo);

            // 筛选
            RectangleF fc = FilterContainer();
            FillRound(g, fc, 10f, p.Surface2);
            StrokeRound(g, fc, 10f, p.Stroke, 1f);
            for (int i = 0; i < 3; i++)
            {
                RectangleF br = FilterBtn(i);
                bool on = filter == FilterKeys[i];
                if (on) FillRound(g, br, 7f, p.Surface);
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    Color tc = on ? p.Ink : (hoverFilter == i ? p.Ink : p.Ink3);
                    using (SolidBrush b = new SolidBrush(tc))
                        g.DrawString(FilterNames[i], GetFont("Microsoft YaHei UI", 11f, on ? FontStyle.Bold : FontStyle.Regular),
                            b, Sc(br, K), sf);
                }
            }

            // 添加按钮
            RectangleF addR = AddBtnRect();
            ShadowRound(g, addR, 10f, p.Shadow, 0.9f);
            FillRound(g, addR, 10f, hoverBtn == "add" ? p.AccentInk : p.Accent);
            using (Pen pen = new Pen(Color.White, 2f * K))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float ax = (addR.X + addR.Width / 2f) * K;
                float ay = (addR.Y + addR.Height / 2f) * K;
                float l = 7f * K;
                g.DrawLine(pen, ax - l, ay, ax + l, ay);
                g.DrawLine(pen, ax, ay - l, ax, ay + l);
            }
        }

        private void PaintNotes(Graphics g, Pal p)
        {
            visuals = BuildLayout();
            RectangleF grid = GridRect();
            GraphicsState st = g.Save();
            g.SetClip(Sc(grid, K), CombineMode.Intersect);
            foreach (NV v in visuals) PaintNote(g, p, v);
            g.Restore(st);

            // 滚动条
            if (contentH > grid.Height + 1f)
            {
                float trackX = grid.Right + 3f;
                float trackH = grid.Height;
                FillRound(g, new RectangleF(trackX, grid.Y, 4f, trackH), 2f, Color.FromArgb(18, p.Ink.R, p.Ink.G, p.Ink.B));
                float thumbH = Math.Max(30f, trackH * grid.Height / contentH);
                float maxScroll = contentH - grid.Height;
                float t = maxScroll > 0 ? scrollY / maxScroll : 0f;
                float thumbY = grid.Y + (trackH - thumbH) * t;
                FillRound(g, new RectangleF(trackX, thumbY, 4f, thumbH), 2f, p.StrokeStrong);
            }
        }

        private void PaintNote(Graphics g, Pal p, NV v)
        {
            NoteItem n = v.N;
            bool hovered = hoverNoteId == n.Id;
            float lift = hovered ? -4f : 0f;
            float tilt = hovered ? 0f : v.Tilt;
            RectangleF r = new RectangleF(v.Rect.X, v.Rect.Y + lift, v.Rect.Width, v.Rect.Height);
            GraphicsState st = g.Save();
            if (tilt != 0f)
            {
                float cx = (r.X + r.Width / 2f) * K;
                float cy = (r.Y + r.Height / 2f) * K;
                g.TranslateTransform(cx, cy);
                g.RotateTransform(tilt);
                g.TranslateTransform(-cx, -cy);
            }

            ShadowRound(g, r, 18f, p.Shadow, hovered ? 2.0f : 1.1f);
            Color nc = p.NoteColors[n.Color];
            FillRound(g, r, 18f, nc);
            StrokeRound(g, r, 18f, dark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(70, 255, 255, 255), 1f);

            Color inkC = p.NoteInk;
            Color faint = Color.FromArgb((int)(inkC.A * 0.58f), inkC.R, inkC.G, inkC.B);

            // 颜色圆点
            float dotX = r.X + 15f, dotY = r.Y + 19f;
            if (hovered && hoverPart == 3)
            {
                using (SolidBrush b = new SolidBrush(p.Accent))
                    g.FillEllipse(b, (dotX - 1.5f) * K, (dotY - 1.5f) * K, 12f * K, 12f * K);
            }
            else
            {
                using (SolidBrush b = new SolidBrush(p.Accent))
                    g.FillEllipse(b, dotX * K, dotY * K, 9f * K, 9f * K);
            }

            // 标签
            DrawSpaced(g, (n.Tag ?? "").ToUpperInvariant(), GetFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold), faint, r.X + 30f, r.Y + 16f, 1.2f);

            // 删除按钮
            if (hovered)
            {
                RectangleF dr = new RectangleF(r.Right - 14f - 20f, r.Y + 12f, 20f, 20f);
                if (hoverPart == 4) FillRound(g, dr, 6f, Color.FromArgb(18, 0, 0, 0));
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    using (SolidBrush b = new SolidBrush(hoverPart == 4 ? inkC : faint))
                        g.DrawString("\u2715", GetFont("Segoe UI Symbol", 11f, FontStyle.Regular), b, Sc(dr, K), sf);
                }
            }

            // 勾选框
            RectangleF cr = new RectangleF(r.X + 14f, r.Y + 49f, 20f, 20f);
            if (n.Done)
            {
                FillRound(g, new RectangleF(cr.X + 1.5f, cr.Y + 1.5f, 17f, 17f), 5.5f, p.Accent);
                using (Pen pen = new Pen(Color.White, 2.2f * K))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    PointF[] pts = {
                        new PointF((cr.X + 6f) * K, (cr.Y + 10.5f) * K),
                        new PointF((cr.X + 9f) * K, (cr.Y + 13.5f) * K),
                        new PointF((cr.X + 14.5f) * K, (cr.Y + 7f) * K)
                    };
                    g.DrawLines(pen, pts);
                }
            }
            else
            {
                StrokeRound(g, new RectangleF(cr.X + 1.5f, cr.Y + 1.5f, 17f, 17f), 5.5f,
                    Color.FromArgb(120, inkC.R, inkC.G, inkC.B), 1.6f);
            }

            // 标题 + 备注
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                FontStyle ts = n.Done ? (FontStyle.Bold | FontStyle.Strikeout) : FontStyle.Bold;
                Color textColor = Color.FromArgb(n.Done ? (int)(inkC.A * 0.62f) : inkC.A, inkC.R, inkC.G, inkC.B);
                using (SolidBrush b = new SolidBrush(textColor))
                    g.DrawString(n.Text ?? "", GetFont("Microsoft YaHei UI", 13.5f, ts), b, Sc(v.TextR, K), sf);
                if (!string.IsNullOrEmpty(n.Desc))
                {
                    using (SolidBrush db = new SolidBrush(faint))
                    using (StringFormat dsf = new StringFormat())
                    {
                        dsf.Trimming = StringTrimming.EllipsisCharacter;
                        g.DrawString(n.Desc, GetFont("Microsoft YaHei UI", 11f, FontStyle.Regular), db, Sc(v.DescR, K), dsf);
                    }
                }
            }

            // 底部
            using (Pen pen = new Pen(p.NoteLine, 1f * K))
                g.DrawLine(pen, (r.X + 15f) * K, (r.Bottom - 34f) * K, (r.Right - 15f) * K, (r.Bottom - 34f) * K);
            using (SolidBrush b = new SolidBrush(faint))
                g.DrawString(n.Time ?? "", GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular), b,
                    (r.X + 15f) * K, (r.Bottom - 25f) * K, StringFormat.GenericTypographic);

            bool prio = n.Prio == 1;
            string ptxt = prio ? "优先" : "常规";
            Font pf = GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular);
            float ptw = Measure(g, ptxt, pf).Width / K;
            float prX = r.Right - 15f;
            using (SolidBrush b = new SolidBrush(prio ? p.Accent : faint))
            {
                g.DrawString(ptxt, pf, b, (prX - ptw) * K, (r.Bottom - 25f) * K, StringFormat.GenericTypographic);
                float dx = prX - ptw - 10f;
                if (prio)
                {
                    g.FillEllipse(b, dx * K, (r.Bottom - 20.5f) * K, 5f * K, 5f * K);
                }
                else
                {
                    using (SolidBrush lb = new SolidBrush(Color.FromArgb((int)(inkC.A * 0.4f), inkC.R, inkC.G, inkC.B)))
                        g.FillEllipse(lb, dx * K, (r.Bottom - 20.5f) * K, 5f * K, 5f * K);
                }
            }

            g.Restore(st);
        }

        private void PaintFooter(Graphics g, Pal p)
        {
            float rx = Rx();
            float rw = Rw();
            using (Pen pen = new Pen(p.Stroke, 1f * K))
                g.DrawLine(pen, rx * K, FooterLineY * K, (rx + rw) * K, FooterLineY * K);

            int done = 0;
            foreach (NoteItem n in notes) if (n.Done) done++;
            int total = notes.Count;

            float y = FooterLineY + 12f;
            StringFormat typo = StringFormat.GenericTypographic;
            Font lf = GetFont("Microsoft YaHei UI", 11f, FontStyle.Regular);
            using (SolidBrush b = new SolidBrush(p.Ink2))
                g.DrawString("今日完成", lf, b, rx * K, (y + 3f) * K, typo);
            float lw = Measure(g, "今日完成", lf).Width / K;

            string num = done + " / " + total;
            Font nf = GetFont("Segoe UI", 15f, FontStyle.Regular);
            using (SolidBrush b = new SolidBrush(p.Ink))
                g.DrawString(num, nf, b, (rx + lw + 12f) * K, y * K, typo);
            float nw = Measure(g, num, nf).Width / K;

            float trackX = rx + lw + 12f + nw + 16f;
            float trackW = Math.Max(40f, rx + rw - trackX);
            float trackY = y + 8f;
            float trackH = 5f;
            FillRound(g, new RectangleF(trackX, trackY, trackW, trackH), 2.5f, p.Surface2);
            StrokeRound(g, new RectangleF(trackX, trackY, trackW, trackH), 2.5f, p.Stroke, 1f);
            if (total > 0 && done > 0)
            {
                float fw = Math.Max(5f, trackW * done / total);
                using (GraphicsPath path = U.Rounded(new RectangleF(trackX * K, trackY * K, fw * K, trackH * K), 2.5f * K))
                using (LinearGradientBrush lb = new LinearGradientBrush(
                    new RectangleF(trackX * K, trackY * K, Math.Max(1f, fw * K), trackH * K), p.Accent, p.AccentInk, 0f))
                    g.FillPath(lb, path);
            }
        }

        // ---------- 鼠标交互 ----------
        private PointF MouseL(MouseEventArgs e)
        {
            return new PointF(e.X / K, e.Y / K);
        }

        private bool HitChrome(PointF lp, string btn)
        {
            if (btn == "close") return CloseBtn().Contains(lp);
            if (btn == "theme") return ThemeBtn().Contains(lp);
            if (btn == "gear") return GearBtn().Contains(lp);
            if (btn == "add") return AddBtnRect().Contains(lp);
            return false;
        }

        private int HitFilter(PointF lp)
        {
            for (int i = 0; i < 3; i++)
                if (FilterBtn(i).Contains(lp)) return i;
            return -1;
        }

        private NV HitNote(PointF lp)
        {
            EnsureLayout();
            RectangleF grid = GridRect();
            if (!grid.Contains(lp)) return null;
            foreach (NV v in visuals)
            {
                if (v.Rect.Contains(lp)) return v;
            }
            return null;
        }

        private int HitPart(NV v, PointF lp)
        {
            if (v == null) return 0;
            // 与绘制一致：hover 时卡片上移 4px
            PointF p = lp;
            if (hoverNoteId == v.N.Id) p = new PointF(lp.X, lp.Y + 4f);
            if (v.Check.Contains(p)) return 2;
            if (v.Dot.Contains(p)) return 3;
            if (v.Del.Contains(p)) return 4;
            if (v.Prio.Contains(p)) return 5;
            if (v.TextR.Contains(p)) return 6;
            if (v.DescR.Contains(p) && !string.IsNullOrEmpty(v.N.Desc)) return 7;
            if (v.Rect.Contains(p)) return 1;
            return 0;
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
            string nb = "";
            if (HitChrome(lp, "close")) nb = "close";
            else if (HitChrome(lp, "theme")) nb = "theme";
            else if (HitChrome(lp, "gear")) nb = "gear";
            else if (HitChrome(lp, "add")) nb = "add";
            int nf = HitFilter(lp);
            NV nv = nb == "" && nf < 0 ? HitNote(lp) : null;
            int part = nv != null ? HitPart(nv, lp) : 0;
            int nid = nv != null ? nv.N.Id : -1;

            bool changed = (nb != hoverBtn) || (nf != hoverFilter) || (part != hoverPart) || (nid != hoverNoteId);
            hoverBtn = nb;
            hoverFilter = nf;
            hoverPart = part;
            hoverNoteId = nid;

            if (nb != "" || nf >= 0 || part == 2 || part == 3 || part == 4 || part == 5) Cursor = Cursors.Hand;
            else if (part == 6 || part == 7) Cursor = Cursors.IBeam;
            else if (dragging) Cursor = Cursors.SizeAll;
            else Cursor = Cursors.Default;

            if (changed) Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverBtn != "" || hoverFilter >= 0 || hoverPart != 0 || hoverNoteId != -1)
            {
                hoverBtn = "";
                hoverFilter = -1;
                hoverPart = 0;
                hoverNoteId = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (editBox != null)
            {
                CommitEdit(false);
                return;
            }
            PointF lp = MouseL(e);

            if (HitChrome(lp, "close")) { Hide(); return; }
            if (HitChrome(lp, "theme"))
            {
                dark = !dark;
                S.NotesTheme = dark ? "dark" : "light";
                if (saveSettings != null) saveSettings();
                Invalidate();
                return;
            }
            if (HitChrome(lp, "gear"))
            {
                if (openSettings != null) openSettings();
                return;
            }
            if (HitChrome(lp, "add")) { AddNote(); return; }

            int fi = HitFilter(lp);
            if (fi >= 0)
            {
                filter = FilterKeys[fi];
                scrollY = 0;
                Invalidate();
                return;
            }

            NV v = HitNote(lp);
            if (v != null)
            {
                int part = HitPart(v, lp);
                NoteItem n = v.N;
                if (part == 2) { n.Done = !n.Done; NoteStore.Save(notes); Invalidate(); return; }
                if (part == 3) { n.Color = (n.Color + 1) % 5; NoteStore.Save(notes); Invalidate(); return; }
                if (part == 4) { notes.Remove(n); NoteStore.Save(notes); Invalidate(); return; }
                if (part == 5) { n.Prio = n.Prio == 1 ? 0 : 1; NoteStore.Save(notes); Invalidate(); return; }
            }

            // 标题栏拖动
            RectangleF card = CardRect();
            if (lp.Y >= card.Y && lp.Y < CardY + TitleH && lp.X >= card.X && lp.X <= card.Right)
            {
                dragging = true;
                dragStart = new Point(Cursor.Position.X - Location.X, Cursor.Position.Y - Location.Y);
                Capture = true;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging)
            {
                dragging = false;
                Capture = false;
                S.NotesX = Left;
                S.NotesY = Top;
                if (saveSettings != null) saveSettings();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (editBox != null) return;
            PointF lp = MouseL(e);
            NV v = HitNote(lp);
            if (v == null) return;
            int part = HitPart(v, lp);
            if (part == 6) StartEdit(v, false);
            else if (part == 7) StartEdit(v, true);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (editBox != null) CommitEdit(false);
            EnsureLayout();
            RectangleF grid = GridRect();
            PointF lp = MouseL(e);
            if (!new RectangleF(0, CardY, CardX + CardW, CardY + CardH).Contains(lp)) return;
            float maxScroll = Math.Max(0f, contentH - grid.Height);
            if (maxScroll <= 0f) return;
            scrollY -= (e.Delta / 120f) * 52f;
            if (scrollY < 0f) scrollY = 0f;
            if (scrollY > maxScroll) scrollY = maxScroll;
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                if (editBox != null) CancelEdit();
                else Hide();
            }
        }

        // ---------- 便签操作 ----------
        private void AddNote()
        {
            if (editBox != null) CommitEdit(false);
            NoteItem n = new NoteItem();
            n.Id = nextId++;
            n.Tag = "待办";
            n.Text = "写点什么…";
            n.Desc = "";
            n.Time = DateTime.Now.ToString("HH:mm");
            n.Prio = 0;
            n.Done = false;
            n.Color = notes.Count % 5;
            notes.Insert(0, n);
            filter = "all";
            scrollY = 0;
            NoteStore.Save(notes);
            EnsureLayout();
            foreach (NV v in visuals)
            {
                if (v.N.Id == n.Id) { StartEdit(v, false); break; }
            }
            Invalidate();
        }

        // ---------- 行内编辑 ----------
        private void StartEdit(NV v, bool desc)
        {
            if (editBox != null) CommitEdit(false);
            NoteItem n = v.N;
            editNoteId = n.Id;
            editIsDesc = desc;
            Pal p = BuildPal();
            TextBox tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.Multiline = true;
            tb.WordWrap = true;
            tb.AcceptsReturn = desc;
            tb.ScrollBars = ScrollBars.None;
            tb.BackColor = p.NoteColors[n.Color];
            tb.ForeColor = p.NoteInk;
            tb.Font = desc ? GetFont("Microsoft YaHei UI", 11f, FontStyle.Regular) : GetFont("Microsoft YaHei UI", 13.5f, FontStyle.Bold);
            tb.Text = desc ? (n.Desc ?? "") : (n.Text ?? "");
            RectangleF lr = desc ? v.DescR : v.TextR;
            float lx = lr.X - 4f, ly = lr.Y - 3f;
            float lw = lr.Width + 4f;
            float lh = desc ? 24f : Math.Max(28f, lr.Height + 2f);
            tb.SetBounds((int)Math.Round(lx * K), (int)Math.Round(ly * K),
                         (int)Math.Round(lw * K), (int)Math.Round(lh * K));
            tb.KeyDown += EditKeyDown;
            tb.Leave += delegate { if (editBox != null) CommitEdit(false); };
            editBox = tb;
            Controls.Add(tb);
            tb.BringToFront();
            tb.Focus();
            tb.SelectAll();
            Invalidate();
        }

        private void EditKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                CancelEdit();
            }
            else if (e.KeyCode == Keys.Enter && !editIsDesc)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                CommitEdit(false);
            }
        }

        private void CommitEdit(bool cancel)
        {
            if (editBox == null) return;
            TextBox tb = editBox;
            editBox = null;
            NoteItem n = FindNote(editNoteId);
            if (!cancel && n != null)
            {
                string val = tb.Text.Trim();
                if (editIsDesc) n.Desc = val;
                else n.Text = val.Length == 0 ? "未命名" : val;
                NoteStore.Save(notes);
            }
            editNoteId = -1;
            try { Controls.Remove(tb); } catch { }
            tb.Dispose();
            Invalidate();
        }

        private void CancelEdit()
        {
            CommitEdit(true);
        }

        // ---------- 窗口事件 ----------
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            S.NotesX = Left;
            S.NotesY = Top;
            if (saveSettings != null) saveSettings();
            e.Cancel = true;
            Hide();
        }

        public void ReloadTheme()
        {
            dark = S.NotesTheme == "dark";
            BackColor = dark ? Color.FromArgb(20, 22, 25) : Color.FromArgb(233, 229, 222);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (timer != null) timer.Dispose();
                foreach (Font f in fonts.Values) { try { f.Dispose(); } catch { } }
                fonts.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
