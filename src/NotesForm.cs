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
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace BiaoPanClock
{
    // ------------------------------------------------------------
    //  日期工具：便签的截止日（Due = yyyy-MM-dd 或空）与周历
    // ------------------------------------------------------------
    public static class NoteDates
    {
        public static readonly string[] WeekCn = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };

        public static string Key(DateTime d)
        {
            return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static bool TryParse(string s, out DateTime d)
        {
            d = default(DateTime);
            if (string.IsNullOrEmpty(s)) return false;
            return DateTime.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        // 以周一为一周的开始
        public static DateTime WeekStart(DateTime d)
        {
            int diff = ((int)d.DayOfWeek + 6) % 7;
            return d.Date.AddDays(-diff);
        }

        public static bool IsOverdue(NoteItem n, DateTime now)
        {
            if (n.Done) return false;
            DateTime d;
            bool hasDue = TryParse(n.Due, out d);
            if (hasDue)
            {
                if (d.Date < now.Date) return true;
                if (d.Date > now.Date) return false;
            }
            bool validTime = !string.IsNullOrEmpty(n.Time) && n.Time.Length == 5 && n.Time[2] == ':';
            if (!validTime) return false;
            return string.CompareOrdinal(now.ToString("HH:mm"), n.Time) > 0;
        }
    }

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
        public string Due = "";   // 截止日 yyyy-MM-dd，空 = 未安排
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
                    if (p.Length >= 9) n.Due = Unesc(p[8]);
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
                        Esc(n.Tag) + "|" + Esc(n.Text) + "|" + Esc(n.Desc) + "|" + Esc(n.Time) + "|" + Esc(n.Due));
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
            public RectangleF Rect, Check, Dot, Del, Prio, TextR, DescR, TimeR, DueR;
            public int Index;
            public float Tilt;
        }

        private readonly Settings S;
        private readonly Action saveSettings;
        private readonly Action openSettings;
        private readonly List<NoteItem> notes;
        private readonly Timer timer;
        private readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        private class WeekRow
        {
            public int DayIndex;
            public DateTime Date;
            public RectangleF Rect, DayCol, ChipArea;
            public List<NoteItem> Items = new List<NoteItem>();
            public int MoreCount;
            public RectangleF MoreRect;
        }

        private TextBox editBox;
        private int editNoteId = -1;
        private int editKind; // 0 标题 / 1 备注 / 2 时间 / 3 截止日
        private bool dark;
        private string filter = "all";
        private string view = "week";   // "week" 周历 / "cards" 卡片
        private int weekOffset = 0;     // 相对本周的周偏移
        private float scrollY;
        private float contentH;
        private int hoverNoteId = -1;
        private int hoverPart = 0;
        private string hoverBtn = "";
        private int hoverFilter = -1;
        private int hoverView = -1;
        private string hoverWeekNav = "";
        private int hoverWeekNote = -1;
        private int hoverWeekDay = -2;
        private NoteItem pressedNote;       // 按下但未松开的周历标签（未移动=点击，移动=拖动）
        private PointF pressedPt;
        private int pressedDayIndex = -1;
        private bool chipDragActive;
        private PointF chipDragPos;
        private float chipGrabX, chipGrabY, dragChipW, dragChipH;
        private int dragDropRow = -1;
        private readonly AnimMap am = new AnimMap();
        private Timer animTimer;
        private string pressedBtn = "";     // 按下的自绘按钮（用于按压动画）
        private int pressedCardNoteId = -1;
        private int pressedCardPart = 0;
        private List<WeekRow> weekRows = new List<WeekRow>();
        private bool dragging;
        private Point dragStart;
        private int lastSecond = -1;
        private List<NV> visuals = new List<NV>();
        private int nextId = 1;

        private const float CardX = 0f, CardY = 0f, CardW = 1000f, CardH = 660f;
        private const float TitleH = 52f;
        private const float LeftW = 386f;
        private const float DividerX = CardX + LeftW;   // 386
        private const float GridY = 128f, GridH = 428f;
        private const float FooterLineY = 570f;

        private float K { get { return Program.UiScale; } }

        public event EventHandler NotesChanged;

        private void SaveNotes()
        {
            NoteStore.Save(notes);
            if (NotesChanged != null)
            {
                try { NotesChanged(this, EventArgs.Empty); }
                catch (Exception ex) { Program.LogError("SaveNotes.Notify", ex); }
            }
        }

        public void ReloadFromStore()
        {
            if (editBox != null) CommitEdit(true);
            List<NoteItem> fresh = NoteStore.Load();
            notes.Clear();
            notes.AddRange(fresh);
            foreach (NoteItem n in notes) if (n.Id >= nextId) nextId = n.Id + 1;
            Invalidate();
        }

        public void SavePosition()
        {
            S.NotesX = Left;
            S.NotesY = Top;
        }

        public void ShowAndAdd()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            AddNote();
        }

        public NotesForm(Settings s, Action saveSettings, Action openSettings)
        {
            S = s;
            this.saveSettings = saveSettings;
            this.openSettings = openSettings;
            dark = S.NotesTheme == "dark";
            view = S.NotesView == "cards" ? "cards" : "week";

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
            UpdateWindowRegion();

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
                SaveNotes();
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

            animTimer = new Timer();
            animTimer.Interval = 15;
            animTimer.Tick += delegate
            {
                bool ch = AnimateStep();
                if (ch) Invalidate();
                else animTimer.Stop();
            };
        }

        // ---------- 交互动画（悬停 / 按下缓动） ----------
        private void KickAnim()
        {
            if (animTimer != null && !animTimer.Enabled) animTimer.Start();
        }

        private bool AnimateStep()
        {
            bool ch = false;
            const float HS = 0.28f, PS = 0.40f;
            ch |= am.Step("btn:add", hoverBtn == "add" ? 1f : 0f, HS);
            ch |= am.Step("btn:close", hoverBtn == "close" ? 1f : 0f, HS);
            ch |= am.Step("btn:theme", hoverBtn == "theme" ? 1f : 0f, HS);
            ch |= am.Step("btn:gear", hoverBtn == "gear" ? 1f : 0f, HS);
            ch |= am.Step("pr:add", pressedBtn == "add" ? 1f : 0f, PS);
            ch |= am.Step("pr:close", pressedBtn == "close" ? 1f : 0f, PS);
            ch |= am.Step("pr:theme", pressedBtn == "theme" ? 1f : 0f, PS);
            ch |= am.Step("pr:gear", pressedBtn == "gear" ? 1f : 0f, PS);
            for (int i = 0; i < 2; i++)
            {
                ch |= am.Step("btn:view" + i, hoverView == i ? 1f : 0f, HS);
                ch |= am.Step("pr:view" + i, pressedBtn == "view" + i ? 1f : 0f, PS);
            }
            for (int i = 0; i < 3; i++)
            {
                ch |= am.Step("btn:flt" + i, hoverFilter == i ? 1f : 0f, HS);
                ch |= am.Step("pr:flt" + i, pressedBtn == "flt" + i ? 1f : 0f, PS);
            }
            ch |= am.Step("btn:prev", hoverWeekNav == "prev" ? 1f : 0f, HS);
            ch |= am.Step("btn:next", hoverWeekNav == "next" ? 1f : 0f, HS);
            ch |= am.Step("btn:wkreset", hoverWeekNav == "reset" ? 1f : 0f, HS);
            ch |= am.Step("pr:prev", pressedBtn == "prev" ? 1f : 0f, PS);
            ch |= am.Step("pr:next", pressedBtn == "next" ? 1f : 0f, PS);

            for (int i = 0; i < 8; i++)
            {
                ch |= am.Step("day:" + i, (view == "week" && hoverWeekDay == i && hoverWeekNote < 0) ? 1f : 0f, HS);
                ch |= am.Step("drop:" + i, (view == "week" && chipDragActive && dragDropRow == i) ? 1f : 0f, 0.35f);
                ch |= am.Step("dayp:" + i, pressedBtn == "day" + i ? 1f : 0f, PS);
            }

            // 动态 key（按便签 id）：悬停/按下（周历与卡片视图共用卡片动画）
            if (hoverNoteId >= 0)
            {
                am.Touch("card:" + hoverNoteId);
                if (hoverPart > 0) am.Touch("part:" + hoverNoteId + ":" + hoverPart);
            }
            if (pressedCardNoteId >= 0) am.Touch("partp:" + pressedCardNoteId + ":" + pressedCardPart);
            if (pressedNote != null && chipDragActive) am.Touch("partp:" + pressedNote.Id + ":2");

            string[] keys = am.Keys.ToArray();
            foreach (string k in keys)
            {
                float target = 0f;
                float speed = HS;
                if (k.StartsWith("card:"))
                {
                    int id; int.TryParse(k.Substring(5), out id);
                    target = (hoverNoteId == id) ? 1f : 0f;
                }
                else if (k.StartsWith("part:"))
                {
                    string[] seg = k.Split(':');
                    int nid, pt;
                    if (seg.Length == 3 && int.TryParse(seg[1], out nid) && int.TryParse(seg[2], out pt))
                        target = (hoverNoteId == nid && hoverPart == pt) ? 1f : 0f;
                }
                else if (k.StartsWith("partp:"))
                {
                    string[] seg = k.Split(':');
                    int nid, pt;
                    if (seg.Length == 3 && int.TryParse(seg[1], out nid) && int.TryParse(seg[2], out pt))
                        target = (pressedCardNoteId == nid && pressedCardPart == pt) ? 1f : 0f;
                    speed = PS;
                }
                else continue;
                ch |= am.Step(k, target, speed);
            }
            return ch;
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
        // 头部控件统一基准线：y 88..116（高 28），与下方网格留 12px 间距
        private RectangleF AddBtnRect() { return new RectangleF(Rx() + Rw() - 32f, 86f, 32f, 32f); }
        private float[] FilterW() { return new float[] { 48f, 62f, 62f }; }
        private RectangleF FilterContainer()
        {
            float total = 6f + 48f + 62f + 62f;
            RectangleF a = AddBtnRect();
            return new RectangleF(a.X - 8f - total, 88f, total, 28f);
        }
        private RectangleF FilterBtn(int idx)
        {
            float[] fw = FilterW();
            RectangleF fc = FilterContainer();
            float x = fc.X + 3f;
            for (int i = 0; i < idx; i++) x += fw[i];
            return new RectangleF(x, fc.Y + 3f, fw[idx], 22f);
        }
        private static readonly string[] FilterKeys = { "all", "todo", "done" };
        private static readonly string[] FilterNames = { "全部", "进行中", "已完成" };
        private static readonly string[] ViewKeys = { "week", "cards" };
        private static readonly string[] ViewNames = { "周历", "卡片" };

        // 视图切换（周历 / 卡片）
        private RectangleF ViewContainer()
        {
            RectangleF fc = FilterContainer();
            float total = 6f + 44f + 44f;
            return new RectangleF(fc.X - 8f - total, 88f, total, 28f);
        }
        private RectangleF ViewBtn(int idx)
        {
            RectangleF vc = ViewContainer();
            return new RectangleF(vc.X + 3f + idx * 44f, vc.Y + 3f, 44f, 22f);
        }
        private int HitView(PointF lp)
        {
            for (int i = 0; i < 2; i++) if (ViewBtn(i).Contains(lp)) return i;
            return -1;
        }
        private void SetView(string v)
        {
            view = v == "cards" ? "cards" : "week";
            S.NotesView = view;
            scrollY = 0f;
            if (saveSettings != null) saveSettings();
            Invalidate();
        }

        // 周历顶部：< 周范围 >
        private RectangleF WeekPrevRect() { return new RectangleF(596f, 91f, 22f, 22f); }
        private RectangleF WeekNextRect() { return new RectangleF(622f, 91f, 22f, 22f); }
        private RectangleF WeekLabelRect() { return new RectangleF(Rx() + 44f, 88f, 140f, 28f); }

        // ---------- 便签布局 ----------
        private static NV MakeNoteNV(NoteItem n, RectangleF rect, int idx)
        {
            NV v = new NV();
            v.N = n;
            v.Index = idx;
            v.Tilt = (idx % 2 == 1 ? 0.55f : -0.55f);
            v.Rect = rect;
            v.Dot = new RectangleF(rect.X + 13f, rect.Y + 15f, 14f, 14f);
            v.Del = new RectangleF(rect.Right - 14f - 20f, rect.Y + 12f, 20f, 20f);
            v.Check = new RectangleF(rect.X + 14f, rect.Y + 49f, 20f, 20f);
            float tx = rect.X + 41f;
            float tw = rect.Width - 41f - 14f;
            v.TextR = new RectangleF(tx, rect.Y + 46f, tw, string.IsNullOrEmpty(n.Desc) ? 46f : 40f);
            v.DescR = new RectangleF(tx, v.TextR.Bottom + 2f, tw, 20f);
            v.Prio = new RectangleF(rect.Right - 14f - 58f, rect.Bottom - 30f, 58f, 22f);
            v.TimeR = new RectangleF(rect.X + 10f, rect.Bottom - 30f, 60f, 22f);
            v.DueR = new RectangleF(rect.X + 74f, rect.Bottom - 30f, 106f, 22f);
            return v;
        }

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
                    list.Add(MakeNoteNV(n, new RectangleF(grid.X + c * (colW + 12f), grid.Y + curY - scrollY, colW, h), idx));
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

        // ---------- 周历布局：2 列日期方框，方框内直接放卡片页同款卡片 ----------
        private static void SortDayItems(List<NoteItem> items)
        {
            items.Sort(delegate(NoteItem a, NoteItem b)
            {
                if (a.Done != b.Done) return a.Done ? 1 : -1;
                return string.CompareOrdinal(a.Time ?? "", b.Time ?? "");
            });
        }

        private void BuildWeekLayout(Graphics g)
        {
            weekRows = new List<WeekRow>();
            visuals = new List<NV>();
            DateTime today = DateTime.Today;
            DateTime ws = NoteDates.WeekStart(today).AddDays(weekOffset * 7);
            List<NoteItem> filtered = new List<NoteItem>();
            foreach (NoteItem n in notes)
            {
                if (filter == "todo" && n.Done) continue;
                if (filter == "done" && !n.Done) continue;
                filtered.Add(n);
            }
            for (int i = 0; i < 7; i++)
            {
                WeekRow r = new WeekRow();
                r.DayIndex = i;
                r.Date = ws.AddDays(i);
                foreach (NoteItem n in filtered)
                {
                    DateTime d;
                    if (NoteDates.TryParse(n.Due, out d) && d.Date == r.Date) r.Items.Add(n);
                }
                SortDayItems(r.Items);
                weekRows.Add(r);
            }
            List<NoteItem> und = new List<NoteItem>();
            foreach (NoteItem n in filtered)
            {
                DateTime d;
                if (!NoteDates.TryParse(n.Due, out d)) und.Add(n);
            }
            if (und.Count > 0)
            {
                SortDayItems(und);
                WeekRow r = new WeekRow();
                r.DayIndex = 7;
                r.Items = und;
                weekRows.Add(r);
            }

            RectangleF grid = GridRect();
            float gap = 10f;
            float colW = (grid.Width - gap) / 2f;
            float cardW = colW - 20f;
            const float headH = 44f;
            const float addH = 26f;
            const float cardGap = 8f;

            int nBox = weekRows.Count;
            int rows = (nBox + 1) / 2;
            float[] bh = new float[nBox];
            for (int i = 0; i < nBox; i++)
            {
                WeekRow r = weekRows[i];
                float h = headH + 4f + addH + 6f;
                if (r.Items.Count == 0) h += 46f;
                else
                    for (int k = 0; k < r.Items.Count; k++)
                        h += (string.IsNullOrEmpty(r.Items[k].Desc) ? 132f : 154f) + cardGap;
                bh[i] = h - cardGap;
            }
            float[] rowH = new float[rows];
            for (int i = 0; i < nBox; i++) rowH[i / 2] = Math.Max(rowH[i / 2], bh[i]);

            float y = grid.Y - scrollY;
            for (int ri = 0; ri < rows; ri++)
            {
                for (int c = 0; c < 2; c++)
                {
                    int bi = ri * 2 + c;
                    if (bi >= nBox) continue;
                    WeekRow r = weekRows[bi];
                    r.Rect = new RectangleF(grid.X + c * (colW + gap), y, colW, rowH[ri]);
                    r.DayCol = new RectangleF(r.Rect.X + 14f, r.Rect.Y + 10f, colW - 28f, 28f);
                }
                y += rowH[ri] + gap;
            }
            contentH = rows > 0 ? (y - gap - (grid.Y - scrollY)) : 0f;

            int idx = 0;
            foreach (WeekRow r in weekRows)
            {
                float cy = r.Rect.Y + headH + 2f;
                r.ChipArea = new RectangleF(r.Rect.X + 10f, cy, cardW, Math.Max(0f, r.Rect.Height - headH - addH - 6f));
                for (int k = 0; k < r.Items.Count; k++)
                {
                    NoteItem n = r.Items[k];
                    float ch = string.IsNullOrEmpty(n.Desc) ? 132f : 154f;
                    visuals.Add(MakeNoteNV(n, new RectangleF(r.Rect.X + 10f, cy, cardW, ch), idx));
                    cy += ch + cardGap;
                    idx++;
                }
            }
        }

        private void EnsureWeekLayout()
        {
            using (Graphics g = CreateGraphics()) BuildWeekLayout(g);
        }

        private WeekRow HitWeekRow(PointF lp)
        {
            foreach (WeekRow r in weekRows) if (r.Rect.Contains(lp)) return r;
            return null;
        }

        private int HitWeekRowIndex(PointF lp)
        {
            for (int i = 0; i < weekRows.Count; i++) if (weekRows[i].Rect.Contains(lp)) return i;
            return -1;
        }

        private void ResetChipPress()
        {
            pressedNote = null;
            pressedDayIndex = -1;
            chipDragActive = false;
            dragDropRow = -1;
        }

        private void UpdateWindowRegion()
        {
            // 窗口按圆角裁形，去掉圆角卡片外的方形底框
            if (ClientSize.Width < 10 || ClientSize.Height < 10) return;
            using (GraphicsPath path = U.Rounded(new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), 18f * K))
                Region = new Region(path);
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

            g.Clear(p.Surface);
            StrokeRound(g, new RectangleF(0.5f, 0.5f, 1000f - 1f, 660f - 1f), 17.5f, p.Stroke, 1f);

            PaintTitlebar(g, p);

            using (Pen pen = new Pen(p.Stroke, 1f * K))
            {
                g.DrawLine(pen, CardX * K, (CardY + TitleH) * K, (CardX + CardW) * K, (CardY + TitleH) * K);
                g.DrawLine(pen, DividerX * K, (CardY + TitleH) * K, DividerX * K, (CardY + CardH) * K);
            }

            PaintLeftPane(g, p, now);
            PaintRightPane(g, p);
            PaintNotes(g, p);
            PaintFooter(g, p);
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

            PaintChromeBtn(g, p, GearBtn(), "\u2699", "gear");
            PaintChromeBtn(g, p, ThemeBtn(), dark ? "\u263E" : "\u2600", "theme");
            PaintChromeBtn(g, p, CloseBtn(), "\u2715", "close");
        }

        private void PaintChromeBtn(Graphics g, Pal p, RectangleF r, string glyph, string name)
        {
            float h = am.Get("btn:" + name);
            float pr = am.Get("pr:" + name);
            RectangleF rr = AnimMap.Scale(r, 1f + 0.06f * h - 0.14f * pr);
            if (h > 0.01f)
                FillRound(g, rr, 11f, Color.FromArgb((int)(26 * h), p.Ink.R, p.Ink.G, p.Ink.B));
            Font f = GetFont("Segoe UI Symbol", 15f, FontStyle.Regular);
            using (SolidBrush b = new SolidBrush(U.Mix(p.Ink2, p.Ink, h)))
            using (StringFormat sfm = new StringFormat())
            {
                sfm.Alignment = StringAlignment.Center;
                sfm.LineAlignment = StringAlignment.Center;
                g.DrawString(glyph, f, b, Sc(rr, K), sfm);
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

            Font titleF = GetFont("Microsoft YaHei UI", 16f, FontStyle.Bold);
            DrawLeftMid(g, "待办", titleF, p.Ink, new RectangleF(rx, 84f, 60f, 36f));
            float tw = Measure(g, "待办", titleF).Width / K;

            if (view == "week")
            {
                // 周范围 + 上一周 / 下一周
                DateTime today = DateTime.Today;
                DateTime ws = NoteDates.WeekStart(today).AddDays(weekOffset * 7);
                DateTime we = ws.AddDays(6);
                string lbl = (weekOffset == 0 ? "本周 · " : "") + ws.Month + "/" + ws.Day + " – " + we.Month + "/" + we.Day;
                Font lf = GetFont("Microsoft YaHei UI", 11.5f, weekOffset == 0 ? FontStyle.Regular : FontStyle.Bold);
                float wrh = am.Get("btn:wkreset");
                Color lc = weekOffset == 0 ? U.Mix(p.Ink3, p.Ink, wrh) : U.Mix(p.AccentInk, p.Accent, wrh);
                DrawLeftMid(g, lbl, lf, lc, WeekLabelRect());
                DrawChevronBtn(g, p, WeekPrevRect(), true, "prev");
                DrawChevronBtn(g, p, WeekNextRect(), false, "next");
            }
            else
            {
                DrawLeftMid(g, "· " + notes.Count + " 张便签", GetFont("Microsoft YaHei UI", 11.5f, FontStyle.Regular), p.Ink3,
                    new RectangleF(rx + tw + 8f, 84f, 220f, 36f));
            }

            // 视图切换：周历 / 卡片
            RectangleF vc = ViewContainer();
            FillRound(g, vc, 10f, p.Surface2);
            StrokeRound(g, vc, 10f, p.Stroke, 1f);
            for (int i = 0; i < 2; i++)
            {
                RectangleF br = ViewBtn(i);
                float h = am.Get("btn:view" + i);
                float pr = am.Get("pr:view" + i);
                RectangleF rb = AnimMap.Scale(br, 1f + 0.035f * h - 0.09f * pr);
                bool on = view == ViewKeys[i];
                if (on) FillRound(g, rb, 7f, p.Surface);
                else if (h > 0.01f) FillRound(g, rb, 7f, Color.FromArgb((int)(24 * h), p.Ink.R, p.Ink.G, p.Ink.B));
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    Color tc = on ? p.Ink : U.Mix(p.Ink3, p.Ink, h);
                    using (SolidBrush b = new SolidBrush(tc))
                        g.DrawString(ViewNames[i], GetFont("Microsoft YaHei UI", 11f, on ? FontStyle.Bold : FontStyle.Regular),
                            b, Sc(rb, K), sf);
                }
            }

            // 筛选
            RectangleF fc = FilterContainer();
            FillRound(g, fc, 10f, p.Surface2);
            StrokeRound(g, fc, 10f, p.Stroke, 1f);
            for (int i = 0; i < 3; i++)
            {
                RectangleF br = FilterBtn(i);
                float h = am.Get("btn:flt" + i);
                float pr = am.Get("pr:flt" + i);
                RectangleF rb = AnimMap.Scale(br, 1f + 0.035f * h - 0.09f * pr);
                bool on = filter == FilterKeys[i];
                if (on) FillRound(g, rb, 7f, p.Surface);
                else if (h > 0.01f) FillRound(g, rb, 7f, Color.FromArgb((int)(24 * h), p.Ink.R, p.Ink.G, p.Ink.B));
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    Color tc = on ? p.Ink : U.Mix(p.Ink3, p.Ink, h);
                    using (SolidBrush b = new SolidBrush(tc))
                        g.DrawString(FilterNames[i], GetFont("Microsoft YaHei UI", 11f, on ? FontStyle.Bold : FontStyle.Regular),
                            b, Sc(rb, K), sf);
                }
            }

            // 添加按钮（悬停放大提亮、按下缩小）
            float ah = am.Get("btn:add");
            float ap = am.Get("pr:add");
            RectangleF addR = AnimMap.Scale(AddBtnRect(), 1f + 0.06f * ah - 0.13f * ap);
            ShadowRound(g, addR, 10f, p.Shadow, 0.9f + 0.6f * ah);
            FillRound(g, addR, 10f, U.Mix(p.Accent, p.AccentInk, Math.Max(ah, ap)));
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

        private void DrawLeftMid(Graphics g, string text, Font f, Color c, RectangleF rect)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                using (SolidBrush b = new SolidBrush(c))
                    g.DrawString(text, f, b, Sc(rect, K), sf);
            }
        }

        private void DrawChevronBtn(Graphics g, Pal p, RectangleF r, bool left, string name)
        {
            float h = am.Get("btn:" + name);
            float pr = am.Get("pr:" + name);
            RectangleF rr = AnimMap.Scale(r, 1f + 0.07f * h - 0.14f * pr);
            if (h > 0.01f) FillRound(g, rr, 7f, Color.FromArgb((int)(26 * h), p.Ink.R, p.Ink.G, p.Ink.B));
            using (Pen pen = new Pen(U.Mix(p.Ink3, p.Accent, h), 1.8f * K))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                float cx = rr.X + rr.Width / 2f, cy = rr.Y + rr.Height / 2f;
                float dx = left ? 2.5f : -2.5f;
                PointF[] pts =
                {
                    new PointF((cx + dx) * K, (cy - 5f) * K),
                    new PointF((cx - dx) * K, cy * K),
                    new PointF((cx + dx) * K, (cy + 5f) * K)
                };
                g.DrawLines(pen, pts);
            }
        }

        private void PaintWeek(Graphics g, Pal p)
        {
            DateTime today = DateTime.Today;
            Font dayF = GetFont("Microsoft YaHei UI", 13f, FontStyle.Bold);
            Font dateF = GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular);
            Font hintF = GetFont("Microsoft YaHei UI", 10.5f, FontStyle.Regular);
            Font badgeF = GetFont("Microsoft YaHei UI", 9f, FontStyle.Bold);
            StringFormat typo = StringFormat.GenericTypographic;

            for (int ri = 0; ri < weekRows.Count; ri++)
            {
                WeekRow r = weekRows[ri];
                bool isStrip = r.DayIndex == 7;
                bool isToday = !isStrip && r.Date == today;
                float hv = am.Get("day:" + r.DayIndex);
                float drop = am.Get("drop:" + r.DayIndex);
                float prs = am.Get("dayp:" + r.DayIndex);
                Color baseFill = isToday ? p.AccentSoft : p.Surface2;
                Color rowFill = U.Mix(baseFill, Color.FromArgb(70, p.Accent.R, p.Accent.G, p.Accent.B), Math.Max(hv * 0.4f, drop));
                float stMix = Math.Max(isToday ? 0.65f : 0f, Math.Max(hv * 0.9f, drop));
                Color rowStroke = U.Mix(p.Stroke, p.Accent, Math.Min(1f, stMix));
                float strokeW = 1f + 0.7f * drop;
                RectangleF boxRect = AnimMap.Scale(r.Rect, 1f - 0.012f * prs);
                FillRound(g, boxRect, 14f, rowFill);
                StrokeRound(g, boxRect, 14f, rowStroke, strokeW);

                float hx = r.Rect.X + 14f, hy = r.Rect.Y + 10f;
                if (isStrip)
                {
                    using (SolidBrush b = new SolidBrush(U.Mix(p.Ink2, p.Accent, Math.Max(hv, drop) * 0.8f)))
                        g.DrawString("未安排", dayF, b, hx * K, hy * K, typo);
                    using (SolidBrush b = new SolidBrush(U.Mix(p.Ink3, p.Accent, hv)))
                        g.DrawString(r.Items.Count == 0 ? "点这里新建，或把卡片拖进来" : "把卡片拖进来可清除日期", dateF, b, (hx + 52f) * K, (hy + 5f) * K, typo);
                }
                else
                {
                    string dayName = NoteDates.WeekCn[(int)r.Date.DayOfWeek];
                    int dow = (int)r.Date.DayOfWeek;
                    Color dayColor = U.Mix((dow == 0 || dow == 6) ? p.Ink2 : p.Ink, p.Accent, Math.Max(isToday ? 1f : 0f, Math.Max(hv * 0.85f, drop)));
                    using (SolidBrush b = new SolidBrush(dayColor))
                        g.DrawString(dayName, dayF, b, hx * K, hy * K, typo);
                    using (SolidBrush b = new SolidBrush(isToday ? p.AccentInk : p.Ink3))
                        g.DrawString(r.Date.Month + "/" + r.Date.Day, dateF, b, (hx + 36f) * K, (hy + 5f) * K, typo);
                    if (isToday)
                    {
                        RectangleF badge = new RectangleF(hx + 82f, hy + 3f, 34f, 18f);
                        FillRound(g, badge, 9f, p.Accent);
                        using (StringFormat sf = new StringFormat())
                        {
                            sf.Alignment = StringAlignment.Center;
                            sf.LineAlignment = StringAlignment.Center;
                            using (SolidBrush b = new SolidBrush(Color.White))
                                g.DrawString("今天", badgeF, b, Sc(badge, K), sf);
                        }
                    }
                }

                // 空白提示 / 底部「＋ 添加」
                if (r.Items.Count == 0)
                {
                    string hint = drop > 0.35f
                        ? (isStrip ? "松手：移回未安排" : (isToday ? "松手：安排到今天" : "松手：安排到 " + NoteDates.WeekCn[(int)r.Date.DayOfWeek]))
                        : "＋ 点击添加";
                    Color hc = drop > 0.35f ? p.Accent : U.Mix(p.Ink3, p.Accent, hv);
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        RectangleF hr = new RectangleF(r.Rect.X + 12f, r.Rect.Y + 48f, r.Rect.Width - 24f, 34f);
                        using (SolidBrush b = new SolidBrush(hc))
                            g.DrawString(hint, hintF, b, Sc(hr, K), sf);
                    }
                }
                else
                {
                    string addHint = drop > 0.35f ? "松手放到这里" : "＋ 添加";
                    Color hc = drop > 0.35f ? p.Accent : U.Mix(p.Ink3, p.Ink, hv);
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        RectangleF hr = new RectangleF(r.Rect.X + 12f, r.Rect.Bottom - 26f, r.Rect.Width - 24f, 20f);
                        using (SolidBrush b = new SolidBrush(hc))
                            g.DrawString(addHint, GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular), b, Sc(hr, K), sf);
                    }
                }
            }
        }

        private void PaintScrollbar(Graphics g, Pal p, RectangleF grid)
        {
            if (contentH <= grid.Height + 1f) return;
            float trackX = grid.Right + 3f;
            float trackH = grid.Height;
            FillRound(g, new RectangleF(trackX, grid.Y, 4f, trackH), 2f, Color.FromArgb(18, p.Ink.R, p.Ink.G, p.Ink.B));
            float thumbH = Math.Max(30f, trackH * grid.Height / contentH);
            float maxScroll = contentH - grid.Height;
            float t = maxScroll > 0 ? scrollY / maxScroll : 0f;
            float thumbY = grid.Y + (trackH - thumbH) * t;
            FillRound(g, new RectangleF(trackX, thumbY, 4f, thumbH), 2f, p.StrokeStrong);
        }

        private void PaintNotes(Graphics g, Pal p)
        {
            RectangleF grid = GridRect();
            if (view == "week")
            {
                BuildWeekLayout(g);
                GraphicsState wst = g.Save();
                g.SetClip(Sc(grid, K), CombineMode.Intersect);
                PaintWeek(g, p);
                foreach (NV v in visuals)
                {
                    bool srcDim = chipDragActive && pressedNote != null && v.N.Id == pressedNote.Id;
                    if (srcDim)
                    {
                        Color nc = p.NoteColors[v.N.Color];
                        FillRound(g, v.Rect, 18f, Color.FromArgb(40, nc.R, nc.G, nc.B));
                        StrokeRound(g, v.Rect, 18f, Color.FromArgb(130, p.Accent.R, p.Accent.G, p.Accent.B), 1.4f);
                    }
                    else PaintNote(g, p, v);
                }
                if (chipDragActive && pressedNote != null)
                {
                    RectangleF gr = new RectangleF(chipDragPos.X - chipGrabX, chipDragPos.Y - chipGrabY, dragChipW, dragChipH);
                    NV gv = MakeNoteNV(pressedNote, gr, 0);
                    gv.Tilt = 0f;
                    PaintNote(g, p, gv);
                }
                g.Restore(wst);
                PaintScrollbar(g, p, grid);
                return;
            }
            visuals = BuildLayout();
            GraphicsState st = g.Save();
            g.SetClip(Sc(grid, K), CombineMode.Intersect);
            foreach (NV v in visuals) PaintNote(g, p, v);
            g.Restore(st);
            PaintScrollbar(g, p, grid);
        }

        private void PaintNote(Graphics g, Pal p, NV v)
        {
            NoteItem n = v.N;
            float hv = am.Get("card:" + n.Id);
            float lift = -4f * hv;
            float tilt = v.Tilt * (1f - hv);
            float hChk = am.Get("part:" + n.Id + ":2"), pChk = am.Get("partp:" + n.Id + ":2");
            float hDot = am.Get("part:" + n.Id + ":3"), pDot = am.Get("partp:" + n.Id + ":3");
            float hDel = am.Get("part:" + n.Id + ":4"), pDel = am.Get("partp:" + n.Id + ":4");
            float hPr = am.Get("part:" + n.Id + ":5"), pPr = am.Get("partp:" + n.Id + ":5");
            float hTime = am.Get("part:" + n.Id + ":8");
            float hDue = am.Get("part:" + n.Id + ":9");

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

            ShadowRound(g, r, 18f, p.Shadow, 1.1f + 0.9f * hv);
            Color nc = p.NoteColors[n.Color];
            FillRound(g, r, 18f, nc);
            StrokeRound(g, r, 18f, dark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(70, 255, 255, 255), 1f);

            Color inkC = p.NoteInk;
            Color faint = Color.FromArgb((int)(inkC.A * 0.58f), inkC.R, inkC.G, inkC.B);

            // 颜色圆点（悬停放大、按下回弹）
            float dotX = r.X + 15f, dotY = r.Y + 19f;
            float ds = 1f + 0.28f * hDot - 0.18f * pDot;
            float dw = 9f * ds;
            using (SolidBrush b = new SolidBrush(U.Mix(p.Accent, p.AccentInk, hDot)))
                g.FillEllipse(b, (dotX + 4.5f - dw / 2f) * K, (dotY + 4.5f - dw / 2f) * K, dw * K, dw * K);

            // 标签
            DrawSpaced(g, (n.Tag ?? "").ToUpperInvariant(), GetFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold), faint, r.X + 30f, r.Y + 16f, 1.2f);

            // 删除按钮（随卡片悬停淡入）
            if (hv > 0.03f)
            {
                Color cf = Color.FromArgb((int)(faint.A * hv), faint.R, faint.G, faint.B);
                RectangleF dr = new RectangleF(r.Right - 14f - 20f, r.Y + 12f, 20f, 20f);
                float dls = 1f + 0.12f * hDel - 0.16f * pDel;
                RectangleF drs = AnimMap.Scale(dr, dls);
                if (hDel > 0.02f) FillRound(g, drs, 6f, Color.FromArgb((int)(22 * hDel), 0, 0, 0));
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    using (SolidBrush b = new SolidBrush(U.Mix(cf, Color.FromArgb((int)(255 * hv), inkC.R, inkC.G, inkC.B), hDel)))
                        g.DrawString("\u2715", GetFont("Segoe UI Symbol", 11f, FontStyle.Regular), b, Sc(drs, K), sf);
                }
            }

            // 勾选框
            RectangleF cr = new RectangleF(r.X + 14f, r.Y + 49f, 20f, 20f);
            RectangleF crs = AnimMap.Scale(cr, 1f + 0.12f * hChk - 0.18f * pChk);
            if (n.Done)
            {
                FillRound(g, new RectangleF(crs.X + 1.5f, crs.Y + 1.5f, 17f, 17f), 5.5f, U.Mix(p.Accent, p.AccentInk, pChk));
                using (Pen pen = new Pen(Color.White, 2.2f * K))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    PointF[] pts = {
                        new PointF((crs.X + 6f) * K, (crs.Y + 10.5f) * K),
                        new PointF((crs.X + 9f) * K, (crs.Y + 13.5f) * K),
                        new PointF((crs.X + 14.5f) * K, (crs.Y + 7f) * K)
                    };
                    g.DrawLines(pen, pts);
                }
            }
            else
            {
                StrokeRound(g, new RectangleF(crs.X + 1.5f, crs.Y + 1.5f, 17f, 17f), 5.5f,
                    U.Mix(Color.FromArgb(120, inkC.R, inkC.G, inkC.B), p.Accent, Math.Max(hChk, pChk)), 1.6f + 0.4f * hChk);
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
            bool overdue = NoteDates.IsOverdue(n, DateTime.Now);
            Color timeColor = U.Mix(overdue ? p.AccentInk : faint, p.Accent, hTime);
            using (SolidBrush b = new SolidBrush(timeColor))
                g.DrawString(n.Time ?? "", GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular), b,
                    (r.X + 15f) * K, (r.Bottom - 25f) * K, StringFormat.GenericTypographic);
            if (overdue)
            {
                using (SolidBrush b = new SolidBrush(p.Accent))
                    g.FillEllipse(b, (r.X + 47f) * K, (r.Bottom - 20.5f) * K, 5f * K, 5f * K);
            }

            // 截止日（周几 + 日期），双击可改
            DateTime dd;
            bool hasDue = NoteDates.TryParse(n.Due, out dd);
            DateTime today = DateTime.Now.Date;
            bool dueOverdue = !n.Done && hasDue && dd.Date < today;
            bool dueToday = !n.Done && hasDue && dd.Date == today;
            string dueTxt = hasDue ? (NoteDates.WeekCn[(int)dd.DayOfWeek] + " " + dd.Month + "/" + dd.Day) : "未安排";
            Color dueColor = U.Mix(dueOverdue ? p.AccentInk : (dueToday ? p.Accent : faint), p.Accent, hDue);
            Font dueF = GetFont("Microsoft YaHei UI", 10f, (dueOverdue || dueToday) ? FontStyle.Bold : FontStyle.Regular);
            using (SolidBrush b = new SolidBrush(dueColor))
                g.DrawString(dueTxt, dueF, b, (r.X + 76f) * K, (r.Bottom - 25f) * K, StringFormat.GenericTypographic);

            bool prio = n.Prio == 1;
            string ptxt = prio ? "优先" : "常规";
            Font pf = GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular);
            float ptw = Measure(g, ptxt, pf).Width / K;
            float prX = r.Right - 15f;
            Color prioC = U.Mix(prio ? p.Accent : faint, prio ? p.AccentInk : p.Accent, Math.Max(hPr, pPr));
            using (SolidBrush b = new SolidBrush(prioC))
            {
                g.DrawString(ptxt, pf, b, (prX - ptw) * K, (r.Bottom - 25f) * K, StringFormat.GenericTypographic);
                float dx = prX - ptw - 10f;
                float ps = 1f + 0.3f * hPr - 0.2f * pPr;
                float pw = 5f * ps;
                if (prio)
                {
                    g.FillEllipse(b, (dx + 2.5f - pw / 2f) * K, (r.Bottom - 18f - pw / 2f) * K, pw * K, pw * K);
                }
                else
                {
                    using (SolidBrush lb = new SolidBrush(U.Mix(Color.FromArgb((int)(inkC.A * 0.4f), inkC.R, inkC.G, inkC.B), p.Accent, hPr)))
                        g.FillEllipse(lb, (dx + 2.5f - pw / 2f) * K, (r.Bottom - 18f - pw / 2f) * K, pw * K, pw * K);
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
                g.DrawString("已完成", lf, b, rx * K, (y + 3f) * K, typo);
            float lw = Measure(g, "已完成", lf).Width / K;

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
            if (view == "cards") EnsureLayout();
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
            if (v.TimeR.Contains(p)) return 8;
            if (v.DueR.Contains(p)) return 9;
            if (v.Rect.Contains(p)) return 1;
            return 0;
        }

        private bool InTitleBar(PointF lp)
        {
            RectangleF card = CardRect();
            return lp.Y >= card.Y && lp.Y < CardY + TitleH && lp.X >= card.X && lp.X <= card.Right;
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
            if (view == "week" && pressedNote != null)
            {
                // 按住标签：移动超过 6px 进入拖动（拖到某天即可改期），否则松开算点击
                float ddx = lp.X - pressedPt.X, ddy = lp.Y - pressedPt.Y;
                if (!chipDragActive && (ddx * ddx + ddy * ddy) >= 36f) chipDragActive = true;
                if (chipDragActive)
                {
                    chipDragPos = lp;
                    dragDropRow = HitWeekRowIndex(lp);
                    hoverBtn = "";
                    hoverView = -1;
                    hoverWeekNav = "";
                    hoverFilter = -1;
                    hoverWeekNote = -1;
                    hoverWeekDay = -2;
                    Cursor = Cursors.SizeAll;
                    Invalidate();
                    KickAnim();
                    return;
                }
                Cursor = Cursors.Hand;
                return;
            }
            string nb = "";
            if (HitChrome(lp, "close")) nb = "close";
            else if (HitChrome(lp, "theme")) nb = "theme";
            else if (HitChrome(lp, "gear")) nb = "gear";
            else if (HitChrome(lp, "add")) nb = "add";
            int nview = nb == "" ? HitView(lp) : -1;
            string wnav = "";
            if (nb == "" && nview < 0 && view == "week")
            {
                if (WeekPrevRect().Contains(lp)) wnav = "prev";
                else if (WeekNextRect().Contains(lp)) wnav = "next";
                else if (weekOffset != 0 && WeekLabelRect().Contains(lp)) wnav = "reset";
            }
            int nf = nb == "" && nview < 0 && wnav == "" ? HitFilter(lp) : -1;

            if (view == "week")
            {
                int hwNote = -1, hwPart = 0, hwDay = -2;
                if (nb == "" && nview < 0 && wnav == "" && nf < 0)
                {
                    NV wnv = HitNote(lp);
                    if (wnv != null) { hwNote = wnv.N.Id; hwPart = HitPart(wnv, lp); }
                    else
                    {
                        WeekRow wr = HitWeekRow(lp);
                        if (wr != null) hwDay = wr.DayIndex;
                    }
                }
                bool changedW = (nb != hoverBtn) || (nview != hoverView) || (wnav != hoverWeekNav) || (nf != hoverFilter)
                    || (hwNote != hoverNoteId) || (hwPart != hoverPart) || (hwDay != hoverWeekDay);
                hoverBtn = nb;
                hoverView = nview;
                hoverWeekNav = wnav;
                hoverFilter = nf;
                hoverNoteId = hwNote;
                hoverPart = hwPart;
                hoverWeekNote = hwNote;
                hoverWeekDay = hwDay;
                if (nb != "" || nview >= 0 || wnav != "" || nf >= 0) Cursor = Cursors.Hand;
                else if (hwNote >= 0)
                {
                    if (hwPart == 2 || hwPart == 3 || hwPart == 4 || hwPart == 5) Cursor = Cursors.Hand;
                    else if (hwPart == 6 || hwPart == 7 || hwPart == 8 || hwPart == 9) Cursor = Cursors.IBeam;
                    else Cursor = Cursors.Default;
                }
                else if (hwDay >= 0) Cursor = Cursors.Hand;
                else if (InTitleBar(lp) && !S.LockNotesPosition) Cursor = Cursors.SizeAll;
                else Cursor = Cursors.Default;
                if (changedW) Invalidate();
                KickAnim();
                return;
            }

            NV nv = nb == "" && nview < 0 && nf < 0 ? HitNote(lp) : null;
            int part = nv != null ? HitPart(nv, lp) : 0;
            int nid = nv != null ? nv.N.Id : -1;

            bool changed = (nb != hoverBtn) || (nview != hoverView) || (nf != hoverFilter) || (part != hoverPart) || (nid != hoverNoteId)
                || hoverWeekNav != "" || hoverWeekNote != -1 || hoverWeekDay != -2;
            hoverBtn = nb;
            hoverView = nview;
            hoverFilter = nf;
            hoverPart = part;
            hoverNoteId = nid;
            hoverWeekNav = "";
            hoverWeekNote = -1;
            hoverWeekDay = -2;

            if (nb != "" || nview >= 0 || nf >= 0 || part == 2 || part == 3 || part == 4 || part == 5) Cursor = Cursors.Hand;
            else if (part == 6 || part == 7 || part == 8 || part == 9) Cursor = Cursors.IBeam;
            else if (InTitleBar(lp) && !S.LockNotesPosition) Cursor = Cursors.SizeAll;
            else Cursor = Cursors.Default;

            if (changed) Invalidate();
            KickAnim();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverBtn != "" || hoverFilter >= 0 || hoverPart != 0 || hoverNoteId != -1 || hoverView >= 0
                || hoverWeekNav != "" || hoverWeekNote != -1 || hoverWeekDay != -2)
            {
                hoverBtn = "";
                hoverFilter = -1;
                hoverPart = 0;
                hoverNoteId = -1;
                hoverView = -1;
                hoverWeekNav = "";
                hoverWeekNote = -1;
                hoverWeekDay = -2;
                Invalidate();
                KickAnim();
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

            if (HitChrome(lp, "close"))
            {
                pressedBtn = "close";
                KickAnim();
                S.NotesX = Left;
                S.NotesY = Top;
                if (saveSettings != null) saveSettings();
                Hide();
                return;
            }
            if (HitChrome(lp, "theme"))
            {
                pressedBtn = "theme";
                KickAnim();
                dark = !dark;
                S.NotesTheme = dark ? "dark" : "light";
                if (saveSettings != null) saveSettings();
                Invalidate();
                return;
            }
            if (HitChrome(lp, "gear"))
            {
                pressedBtn = "gear";
                KickAnim();
                if (openSettings != null) openSettings();
                return;
            }
            if (HitChrome(lp, "add")) { pressedBtn = "add"; KickAnim(); AddNote(); return; }

            int vi = HitView(lp);
            if (vi >= 0) { pressedBtn = "view" + vi; KickAnim(); SetView(ViewKeys[vi]); return; }

            if (view == "week")
            {
                if (WeekPrevRect().Contains(lp)) { pressedBtn = "prev"; KickAnim(); weekOffset--; scrollY = 0f; Invalidate(); return; }
                if (WeekNextRect().Contains(lp)) { pressedBtn = "next"; KickAnim(); weekOffset++; scrollY = 0f; Invalidate(); return; }
                if (weekOffset != 0 && WeekLabelRect().Contains(lp)) { weekOffset = 0; scrollY = 0f; KickAnim(); Invalidate(); return; }
            }

            int fi = HitFilter(lp);
            if (fi >= 0)
            {
                pressedBtn = "flt" + fi;
                KickAnim();
                filter = FilterKeys[fi];
                scrollY = 0;
                Invalidate();
                return;
            }

            if (view == "week") EnsureWeekLayout();
            NV v = HitNote(lp);
            if (v != null)
            {
                int part = HitPart(v, lp);
                NoteItem n = v.N;
                if (part == 2) { pressedCardNoteId = n.Id; pressedCardPart = 2; KickAnim(); n.Done = !n.Done; SaveNotes(); Invalidate(); return; }
                if (part == 3) { pressedCardNoteId = n.Id; pressedCardPart = 3; KickAnim(); n.Color = (n.Color + 1) % 5; SaveNotes(); Invalidate(); return; }
                if (part == 4) { pressedCardNoteId = n.Id; pressedCardPart = 4; pressedBtn = "del" + n.Id; KickAnim(); notes.Remove(n); SaveNotes(); Invalidate(); return; }
                if (part == 5) { pressedCardNoteId = n.Id; pressedCardPart = 5; KickAnim(); n.Prio = n.Prio == 1 ? 0 : 1; SaveNotes(); Invalidate(); return; }
                if (view == "week" && !(part >= 2 && part <= 5))
                {
                    // 按住卡片（除勾选/圆点/删除/优先级外任意位置）：可拖到别的日期方框改期
                    pressedNote = n;
                    pressedPt = lp;
                    chipGrabX = lp.X - v.Rect.X;
                    chipGrabY = lp.Y - v.Rect.Y;
                    dragChipW = v.Rect.Width;
                    dragChipH = v.Rect.Height;
                    chipDragActive = false;
                    dragDropRow = -1;
                    Capture = true;
                    KickAnim();
                    return;
                }
            }
            else if (view == "week")
            {
                WeekRow wr = HitWeekRow(lp);
                if (wr != null)
                {
                    pressedBtn = "day" + wr.DayIndex;
                    KickAnim();
                    AddNoteForDay(wr.DayIndex == 7 ? "" : NoteDates.Key(wr.Date));
                    return;
                }
            }

            // 标题栏拖动（锁定便签位置时禁止拖动）
            if (!S.LockNotesPosition && InTitleBar(lp))
            {
                dragging = true;
                dragStart = new Point(Cursor.Position.X - Location.X, Cursor.Position.Y - Location.Y);
                Capture = true;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (pressedBtn != "" || pressedCardNoteId >= 0)
            {
                pressedBtn = "";
                pressedCardNoteId = -1;
                pressedCardPart = 0;
                KickAnim();
            }
            if (dragging)
            {
                dragging = false;
                Capture = false;
                S.NotesX = Left;
                S.NotesY = Top;
                if (saveSettings != null) saveSettings();
            }
            if (pressedNote != null)
            {
                NoteItem n = pressedNote;
                bool wasDrag = chipDragActive;
                int dropIdx = dragDropRow;
                string oldDue = n.Due ?? "";
                ResetChipPress();
                Capture = false;
                if (wasDrag)
                {
                    if (dropIdx >= 0 && dropIdx < weekRows.Count)
                    {
                        WeekRow target = weekRows[dropIdx];
                        string newDue = target.DayIndex == 7 ? "" : NoteDates.Key(target.Date);
                        if (newDue != oldDue)
                        {
                            n.Due = newDue;
                            SaveNotes();
                        }
                    }
                }
                Invalidate();
                KickAnim();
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
            if (part == 6) StartEdit(v, 0);
            else if (part == 7) StartEdit(v, 1);
            else if (part == 8) StartEdit(v, 2);
            else if (part == 9) StartEdit(v, 3);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (editBox != null) CommitEdit(false);
            if (view == "week") EnsureWeekLayout(); else EnsureLayout();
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
                if (pressedNote != null)
                {
                    ResetChipPress();
                    Capture = false;
                    Invalidate();
                }
                else if (editBox != null) CancelEdit();
                else Hide();
            }
        }

        // ---------- 便签操作 ----------
        private void AddNote()
        {
            AddNoteForDay(NoteDates.Key(DateTime.Today));
        }

        private void AddNoteForDay(string due)
        {
            if (editBox != null) CommitEdit(false);
            NoteItem n = new NoteItem();
            n.Id = nextId++;
            n.Tag = "待办";
            n.Text = "写点什么…";
            n.Desc = "";
            n.Time = DateTime.Now.ToString("HH:mm");
            n.Due = due ?? "";
            n.Prio = 0;
            n.Done = false;
            n.Color = notes.Count % 5;
            notes.Insert(0, n);
            filter = "all";
            scrollY = 0;
            DateTime dueDate;
            if (view == "week" && NoteDates.TryParse(n.Due, out dueDate))
            {
                // 切到新便签所在的那一周
                DateTime ws = NoteDates.WeekStart(DateTime.Today);
                DateTime tws = NoteDates.WeekStart(dueDate);
                weekOffset = (int)Math.Round((tws - ws).TotalDays / 7.0);
            }
            SaveNotes();
            if (view == "week") EnsureWeekLayout(); else EnsureLayout();
            foreach (NV v in visuals)
            {
                if (v.N.Id == n.Id) { StartEdit(v, 0); break; }
            }
            Invalidate();
        }

        private static bool IsValidTime(string s)
        {
            if (s == null || s.Length != 5 || s[2] != ':') return false;
            int h, m;
            if (!int.TryParse(s.Substring(0, 2), out h)) return false;
            if (!int.TryParse(s.Substring(3, 2), out m)) return false;
            return h >= 0 && h <= 23 && m >= 0 && m <= 59;
        }

        // 截止日输入：支持 今天/明天/后天/昨天、周一..周日、MM-dd、M/d、yyyy-MM-dd；空 = 未安排
        private static string ParseDueInput(string s)
        {
            if (s == null) return null;
            s = s.Trim().Replace("星期", "周");
            if (s.Length == 0) return "";
            DateTime today = DateTime.Today;
            if (s == "今天" || s == "今日" || s.Equals("today", StringComparison.OrdinalIgnoreCase)) return NoteDates.Key(today);
            if (s == "明天" || s.Equals("tomorrow", StringComparison.OrdinalIgnoreCase)) return NoteDates.Key(today.AddDays(1));
            if (s == "后天") return NoteDates.Key(today.AddDays(2));
            if (s == "昨天") return NoteDates.Key(today.AddDays(-1));
            string[] wkNames = { "周日", "周天", "周一", "周二", "周三", "周四", "周五", "周六" };
            int[] wkIdx = { 0, 0, 1, 2, 3, 4, 5, 6 };
            for (int i = 0; i < wkNames.Length; i++)
            {
                if (s == wkNames[i])
                {
                    DateTime ws = NoteDates.WeekStart(today);
                    int offsetInWeek = wkIdx[i] == 0 ? 6 : wkIdx[i] - 1; // Mon=0..Sun=6
                    DateTime target = ws.AddDays(offsetInWeek);
                    if (target < today) target = target.AddDays(7); // 取最近的下一个周X
                    return NoteDates.Key(target);
                }
            }
            string[] fmts = { "yyyy-M-d", "yyyy/M/d", "yyyy.M.d", "yyyyMMdd", "M-d", "M/d", "M.d" };
            DateTime dt;
            foreach (string f in fmts)
            {
                if (DateTime.TryParseExact(s, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                {
                    if (f.StartsWith("yyyy")) return NoteDates.Key(dt);
                    try { return NoteDates.Key(new DateTime(today.Year, dt.Month, dt.Day)); }
                    catch { return null; }
                }
            }
            return null;
        }

        // ---------- 行内编辑 ----------
        private void StartEdit(NV v, int kind)
        {
            if (editBox != null) CommitEdit(false);
            NoteItem n = v.N;
            editNoteId = n.Id;
            editKind = kind;
            bool isDesc = kind == 1;
            bool isTime = kind == 2;
            bool isDue = kind == 3;
            Pal p = BuildPal();
            TextBox tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.Multiline = true;
            tb.WordWrap = true;
            tb.AcceptsReturn = isDesc;
            tb.ScrollBars = ScrollBars.None;
            tb.BackColor = p.NoteColors[n.Color];
            tb.ForeColor = p.NoteInk;
            tb.Font = (isTime || isDue) ? GetFont("Microsoft YaHei UI", 10f, FontStyle.Regular)
                    : isDesc ? GetFont("Microsoft YaHei UI", 11f, FontStyle.Regular)
                    : GetFont("Microsoft YaHei UI", 13.5f, FontStyle.Bold);
            tb.Text = isDue ? (n.Due ?? "") : isTime ? (n.Time ?? "") : isDesc ? (n.Desc ?? "") : (n.Text ?? "");
            RectangleF lr = isDue ? v.DueR : (isTime ? v.TimeR : (isDesc ? v.DescR : v.TextR));
            float lx = lr.X - 4f, ly = lr.Y - 3f;
            float lw = lr.Width + 4f;
            float lh = (isTime || isDue) ? 22f : isDesc ? 24f : Math.Max(28f, lr.Height + 2f);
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
            else if (e.KeyCode == Keys.Enter && editKind != 1)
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
                if (editKind == 2)
                {
                    if (IsValidTime(val)) n.Time = val;
                }
                else if (editKind == 3)
                {
                    if (val.Length == 0) n.Due = "";
                    else
                    {
                        string dk = ParseDueInput(val);
                        if (dk != null) n.Due = dk;
                    }
                }
                else if (editKind == 1)
                {
                    n.Desc = val;
                }
                else
                {
                    n.Text = val.Length == 0 ? "未命名" : val;
                }
                SaveNotes();
            }
            editNoteId = -1;
            editKind = 0;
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
