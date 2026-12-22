// ============================================================
//  表盘时钟 (TrayClock) —— 悬浮圆形表盘版
//  · 窗口逐像素透明（分层窗口），只显示圆形表盘与柔和阴影
//  · 常驻系统托盘，可设开机自启、默认隐藏
//  · 下班提醒（托盘气泡 + 弹窗，可提前提醒、稍后提醒）
//  · 定时 / 立即：关机、重启、休眠、睡眠
//  · 外观：颜色、文字、字体、日期、尺寸、配色预设
//  编译：csc /target:winexe /unsafe /codepage:65001 ...
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Media;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BiaoPanClock
{
    internal static class Program
    {
        private const string MutexName = "BiaoPanClock_SingleInstance_v1";

        public const string AppVersion = "1.4.0";
        public const string RepoOwner = "START-LONG";
        public const string RepoName = "-";
        public const string RepoUrl = "https://github.com/START-LONG/-";
        public const string ReleasesApi = "https://api.github.com/repos/START-LONG/-/releases/latest";

        public static float UiScale = 1f;
        public static Icon AppIcon;
        private static Stream appIconStream;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        private static Icon LoadAppIcon()
        {
            try
            {
                System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (Stream res = asm.GetManifestResourceStream("app.ico"))
                {
                    if (res != null)
                    {
                        byte[] bytes = new byte[res.Length];
                        int read = 0;
                        while (read < bytes.Length)
                        {
                            int n = res.Read(bytes, read, bytes.Length - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        appIconStream = new MemoryStream(bytes);
                        return new Icon(appIconStream, 256, 256);
                    }
                }
            }
            catch { }
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }
            return null;
        }

        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                UiScale = Math.Max(1f, Math.Min(3f, GetDpiForSystem() / 96f));
            }
            catch { UiScale = 1f; }

            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                LogError("ThreadException", e.Exception);
                MessageBox.Show("发生异常（详情已写入 error.log）：\r\n" + e.Exception.Message,
                    "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                LogError("UnhandledException", e.ExceptionObject as Exception);
            };

            bool hidden = HasArg(args, "--hidden");
            bool showSettings = HasArg(args, "--show-settings");
            bool testReminder = HasArg(args, "--test-reminder");

            bool created;
            using (System.Threading.Mutex mutex = new System.Threading.Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    MessageBox.Show("表盘时钟已经在运行中。\r\n\r\n请查看任务栏右下角的托盘图标（可能在 ^ 折叠区域中）。",
                        "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                AppIcon = LoadAppIcon();

                TrayApp app = new TrayApp(hidden, showSettings, testReminder);
                Application.Run(app);
            }
        }

        private static bool HasArg(string[] args, string name)
        {
            foreach (string a in args)
            {
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static void LogError(string where, Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Settings.ConfigDir);
                File.AppendAllText(Path.Combine(Settings.ConfigDir, "error.log"),
                    "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + where + "\r\n" +
                    (ex == null ? "(null)" : ex.ToString()) + "\r\n\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public static void LogDebug(string msg)
        {
            if (Environment.GetEnvironmentVariable("BIAOPAN_DEBUG") != "1") return;
            try
            {
                Directory.CreateDirectory(Settings.ConfigDir);
                File.AppendAllText(Path.Combine(Settings.ConfigDir, "debug.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------
    //  通用工具
    // ------------------------------------------------------------
    public static class U
    {
        public static Color Col(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            try { return ColorTranslator.FromHtml(hex); }
            catch { return fallback; }
        }

        public static string Hex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        public static int Clamp(int v, int lo, int hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                a.A + (int)((b.A - a.A) * t),
                a.R + (int)((b.R - a.R) * t),
                a.G + (int)((b.G - a.G) * t),
                a.B + (int)((b.B - a.B) * t));
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Max(1f, radius * 2f);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180f, 90f);
            p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }
    }

    // ------------------------------------------------------------
    //  轻量动画：数值缓动表（悬停/按下进度 0..1）+ 矩形等比缩放
    // ------------------------------------------------------------
    public class AnimMap
    {
        private readonly Dictionary<string, float> map = new Dictionary<string, float>();

        public float Get(string key)
        {
            float v;
            return map.TryGetValue(key, out v) ? v : 0f;
        }

        // 返回 true 表示数值仍在变化（需要继续刷新）
        public bool Step(string key, float target, float speed)
        {
            float cur = Get(key);
            float nx = cur + (target - cur) * speed;
            if (Math.Abs(target - nx) < 0.02f) nx = target;
            if (nx == cur) return false;
            map[key] = nx;
            return true;
        }

        public void Touch(string key)
        {
            if (!map.ContainsKey(key)) map[key] = 0f;
        }

        public List<string> Keys
        {
            get { return new List<string>(map.Keys); }
        }

        public void Remove(string key) { map.Remove(key); }

        public static RectangleF Scale(RectangleF r, float s)
        {
            if (Math.Abs(s - 1f) < 0.001f) return r;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            float w = r.Width * s, h = r.Height * s;
            return new RectangleF(cx - w / 2f, cy - h / 2f, w, h);
        }
    }

    // ------------------------------------------------------------
    //  带悬停 / 按压缩放动画的自绘按钮（替代系统 Button，全应用统一）
    // ------------------------------------------------------------
    public class AnimButton : Button
    {
        private readonly AnimMap am = new AnimMap();
        private readonly Timer timer;
        private bool hover;
        private bool down;

        public int Radius = 9;
        public Color BorderColor = Color.Empty;
        public Color HoverBorderColor = Color.Empty;
        public bool LeftAlign = false;
        public int TextInset = 0;

        public AnimButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Gui.Paper;
            ForeColor = Gui.TextPrimary;
            Font = new Font("Microsoft YaHei UI", 9f);
            Cursor = Cursors.Hand;
            timer = new Timer();
            timer.Interval = 15;
            timer.Tick += delegate
            {
                bool h = am.Step("h", (hover && Enabled) ? 1f : 0f, 0.28f);
                bool d = am.Step("p", (down && Enabled) ? 1f : 0f, 0.42f);
                if (h || d) Invalidate();
                else timer.Stop();
            };
        }

        private void Kick()
        {
            if (timer != null && !timer.Enabled) timer.Start();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Kick(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Kick(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Kick(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Kick(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Kick(); }
        protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); Invalidate(); }
        protected override void OnForeColorChanged(EventArgs e) { base.OnForeColorChanged(e); Invalidate(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Invalidate(); }

        private Color CanvasColor()
        {
            Control p = Parent;
            int guard = 0;
            while (p != null && guard++ < 8)
            {
                if (p is Card) return Gui.Paper;
                Color c = p.BackColor;
                if (c.A == 255) return c;
                p = p.Parent;
            }
            return Gui.Paper;
        }

        private static Color Darken(Color c, float f)
        {
            return Color.FromArgb(c.A, (int)(c.R * (1f - f)), (int)(c.G * (1f - f)), (int)(c.B * (1f - f)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(CanvasColor());
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float h = am.Get("h");
            float pr = am.Get("p");
            Color baseCol = BackColor;
            if (!Enabled) baseCol = U.Mix(baseCol, Color.FromArgb(230, 226, 220), 0.6f);
            Color fill = U.Mix(U.Mix(baseCol, Darken(baseCol, 0.08f), h), Darken(baseCol, 0.17f), pr);
            float k = Math.Max(1f, Program.UiScale);
            RectangleF rect = AnimMap.Scale(new RectangleF(1.5f, 1.5f, Width - 3f, Height - 3f), 1f + 0.018f * h - 0.075f * pr);
            using (GraphicsPath path = U.Rounded(rect, Radius * k))
            using (SolidBrush b = new SolidBrush(fill))
                g.FillPath(b, path);
            if (!BorderColor.IsEmpty || !HoverBorderColor.IsEmpty)
            {
                Color bc = BorderColor.IsEmpty ? Color.FromArgb(214, 206, 196) : BorderColor;
                Color hc = HoverBorderColor.IsEmpty ? bc : HoverBorderColor;
                using (GraphicsPath path = U.Rounded(rect, Radius * k))
                using (Pen pen = new Pen(U.Mix(bc, hc, Math.Max(h, pr)), Math.Max(1f, 1f * k)))
                    g.DrawPath(pen, path);
            }
            Color tc = Enabled ? ForeColor : Color.FromArgb(150, 144, 136);
            using (StringFormat sf = new StringFormat())
            {
                sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                if (LeftAlign)
                {
                    sf.Alignment = StringAlignment.Near;
                    sf.LineAlignment = StringAlignment.Center;
                }
                else
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                }
                RectangleF tr = new RectangleF(rect.X + (LeftAlign ? TextInset * k : 4f * k), rect.Y, rect.Width - (LeftAlign ? TextInset * k : 8f * k), rect.Height);
                using (SolidBrush b = new SolidBrush(tc))
                    g.DrawString(Text, Font, b, tr, sf);
            }
        }
    }

    // ------------------------------------------------------------
    //  界面配色与控件助手
    // ------------------------------------------------------------
    public static class Gui
    {
        public static readonly Color Accent = Color.FromArgb(201, 104, 74);
        public static readonly Color AccentDark = Color.FromArgb(184, 91, 62);
        public static readonly Color AccentLight = Color.FromArgb(245, 231, 224);
        public static readonly Color TextPrimary = Color.FromArgb(36, 33, 30);
        public static readonly Color TextSecondary = Color.FromArgb(110, 104, 97);
        public static readonly Color Border = Color.FromArgb(226, 220, 211);
        public static readonly Color PageBg = Color.FromArgb(237, 232, 225);
        public static readonly Color Paper = Color.FromArgb(251, 250, 247);
        public static readonly Color Danger = Color.FromArgb(192, 80, 63);

        public static Button FlatButton(string text, Color back, Color fore)
        {
            AnimButton b = new AnimButton();
            b.Text = text;
            b.BackColor = back;
            b.ForeColor = fore;
            b.Font = new Font("Microsoft YaHei UI", 9f);
            b.Cursor = Cursors.Hand;
            b.Height = 34;
            return b;
        }

        public static Button PrimaryButton(string text)
        {
            return FlatButton(text, Accent, Color.White);
        }

        public static Button SecondaryButton(string text)
        {
            return FlatButton(text, Color.FromArgb(240, 234, 226), Color.FromArgb(74, 68, 62));
        }

        public static void StyleTextBox(TextBox tb)
        {
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.BackColor = Gui.Paper;
            tb.ForeColor = TextPrimary;
        }

        public static Label Label(string text, Color fore, float size, bool bold)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = false;
            l.ForeColor = fore;
            l.BackColor = Color.Transparent;
            l.Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }
    }

    // ------------------------------------------------------------
    //  在线更新（GitHub Releases）
    // ------------------------------------------------------------
    public class UpdateInfo
    {
        public string Tag = "";
        public string AssetUrl = "";
        public string PageUrl = "";

        public bool IsNewerThanCurrent()
        {
            int[] cur = UpdateChecker.ParseVersion(Program.AppVersion);
            int[] lat = UpdateChecker.ParseVersion(Tag);
            for (int i = 0; i < 4; i++)
            {
                if (lat[i] != cur[i]) return lat[i] > cur[i];
            }
            return false;
        }
    }

    public static class UpdateChecker
    {
        public static void CheckAsync(Action<UpdateInfo> done, Action<string> fail)
        {
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                try
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol =
                            ServicePointManager.SecurityProtocol | SecurityProtocolType.Tls12;
                    }
                    catch { }
                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "BiaoPanClock/" + Program.AppVersion);
                        wc.Encoding = Encoding.UTF8;
                        string json = wc.DownloadString(Program.ReleasesApi);
                        UpdateInfo info = Parse(json);
                        if (done != null) done(info);
                    }
                }
                catch (WebException wex)
                {
                    string msg = "网络请求失败。";
                    try
                    {
                        HttpWebResponse hr = wex.Response as HttpWebResponse;
                        if (hr != null)
                        {
                            if ((int)hr.StatusCode == 404) msg = "仓库暂时还没有发布版本。";
                            else msg = "网络错误（HTTP " + (int)hr.StatusCode + "）。";
                        }
                        else
                        {
                            msg = wex.Message;
                        }
                    }
                    catch { msg = wex.Message; }
                    if (fail != null) fail(msg);
                }
                catch (Exception ex)
                {
                    if (fail != null) fail(ex.Message);
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        public static int[] ParseVersion(string tag)
        {
            int[] r = new int[4];
            if (string.IsNullOrEmpty(tag)) return r;
            string t = tag.Trim();
            if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = t.Substring(1);
            int cut = t.IndexOfAny(new char[] { '-', '+', ' ' });
            if (cut >= 0) t = t.Substring(0, cut);
            string[] parts = t.Split('.');
            for (int i = 0; i < 4 && i < parts.Length; i++)
            {
                int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out r[i]);
            }
            return r;
        }

        private static UpdateInfo Parse(string json)
        {
            UpdateInfo info = new UpdateInfo();
            int ti = json.IndexOf("\"tag_name\"", StringComparison.Ordinal);
            if (ti >= 0) info.Tag = ReadStringValue(json, ti);
            int hi = json.IndexOf("\"html_url\"", StringComparison.Ordinal);
            if (hi >= 0) info.PageUrl = ReadStringValue(json, hi);
            int idx = 0;
            while (true)
            {
                int k = json.IndexOf("browser_download_url", idx, StringComparison.Ordinal);
                if (k < 0) break;
                string url = ReadStringValue(json, k);
                if (!string.IsNullOrEmpty(url) && url.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    info.AssetUrl = url;
                    break;
                }
                idx = k + 1;
            }
            if (string.IsNullOrEmpty(info.Tag)) info.Tag = "最新版本";
            return info;
        }

        private static string ReadStringValue(string json, int keyIndex)
        {
            int i = json.IndexOf(':', keyIndex);
            if (i < 0) return null;
            i++;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            if (i >= json.Length || json[i] != '"') return null;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < json.Length)
            {
                char c = json[i];
                if (c == '\\')
                {
                    i++;
                    if (i < json.Length) { sb.Append(json[i]); i++; }
                    continue;
                }
                if (c == '"') break;
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------
    //  托盘菜单 · 晨间纸感配色
    // ------------------------------------------------------------
    public class MorningMenuColors : ProfessionalColorTable
    {
        private readonly Color paper = Color.FromArgb(251, 250, 247);
        private readonly Color line = Color.FromArgb(226, 220, 211);
        private readonly Color soft = Color.FromArgb(245, 231, 224);
        private readonly Color press = Color.FromArgb(238, 226, 217);

        public override Color ToolStripDropDownBackground { get { return paper; } }
        public override Color ImageMarginGradientBegin { get { return paper; } }
        public override Color ImageMarginGradientMiddle { get { return paper; } }
        public override Color ImageMarginGradientEnd { get { return paper; } }
        public override Color MenuBorder { get { return line; } }
        public override Color MenuItemBorder { get { return soft; } }
        public override Color MenuItemSelected { get { return soft; } }
        public override Color MenuItemSelectedGradientBegin { get { return soft; } }
        public override Color MenuItemSelectedGradientEnd { get { return soft; } }
        public override Color MenuItemPressedGradientBegin { get { return press; } }
        public override Color MenuItemPressedGradientEnd { get { return press; } }
        public override Color SeparatorDark { get { return line; } }
        public override Color SeparatorLight { get { return paper; } }
        public override Color CheckBackground { get { return soft; } }
        public override Color CheckSelectedBackground { get { return soft; } }
        public override Color CheckPressedBackground { get { return soft; } }
    }

    public class MorningMenuRenderer : ToolStripProfessionalRenderer
    {
        public MorningMenuRenderer() : base(new MorningMenuColors()) { RoundedEdges = false; }
    }

    // 圆角卡片容器
    public class Card : Panel    {
        public string Title = "";

        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Program.UiScale;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = U.Rounded(r, 14f * s))
            {
                using (SolidBrush b = new SolidBrush(Gui.Paper)) g.FillPath(b, path);
                using (Pen p = new Pen(Color.FromArgb(24, 38, 33, 28), 1f)) g.DrawPath(p, path);
            }
            if (!string.IsNullOrEmpty(Title))
            {
                using (SolidBrush b = new SolidBrush(Gui.TextPrimary))
                using (Font f = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold))
                {
                    g.DrawString(Title, f, b, 18f * s, 15f * s);
                }
            }
        }
    }

    // ------------------------------------------------------------
    //  设置
    // ------------------------------------------------------------
    public class Settings
    {
        public string DialBg = "#FBFAF7";
        public string TickColor = "#6E6861";
        public string NumberColor = "#24211E";
        public string HandColor = "#24211E";
        public string SecondColor = "#C9684A";
        public string HubColor = "#24211E";
        public string HubInnerColor = "#FBFAF7";

        public string[] Labels = { "12", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11" };
        public string FontFamily = "Segoe UI Light";
        public int NumberScale = 100;
        public bool ShowNumbers = true;
        public bool ShowSecond = true;
        public bool Smooth = true;
        public bool HandShadow = true;
        public bool AlwaysOnTop = false;
        public bool PinToDesktop = true; // 表盘与桌面便签条固定在桌面层，不遮挡其他窗口
        public bool ShowDate = false;
        public bool LockPosition = false;
        public string DialImage = "";
        public int DateScale = 100;
        public string DateFontFamily = "";
        public string DateColor = "";

        public bool AutoCheckUpdates = true;
        public string LastUpdateCheck = "";
        public string LastNotifiedVersion = "";

        public bool ShowNotesOnStart = false;
        public bool ShowNotesBar = true;
        public bool NoteRemindEnabled = true;
        public bool LockNotesPosition = false;
        public string NotesTheme = "light";
        public string NotesView = "week";   // "week" 周历 / "cards" 卡片
        public int NotesX = int.MinValue;
        public int NotesY = int.MinValue;
        public int NotesBarX = int.MinValue;
        public int NotesBarY = int.MinValue;

        public int WinX = int.MinValue;
        public int WinY = int.MinValue;
        public int WinW = 0;
        public int WinH = 0;

        public bool ReminderEnabled = false;
        public int ReminderHour = 18;
        public int ReminderMinute = 0;
        public int ReminderAdvance = 0;
        public string ReminderText = "下班时间到了，记得早点休息～";
        public bool ReminderPopup = true;

        public bool PowerEnabled = false;
        public int PowerHour = 18;
        public int PowerMinute = 30;
        public string PowerAction = "关机";

        public bool StartWithWindows = false;
        public bool StartHidden = true;
        public bool CloseToTray = true;

        public static string ConfigDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BiaoPanClock");
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(ConfigDir, "settings.ini"); }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            bool design2 = false;
            bool hasPinKey = false;
            try
            {
                if (File.Exists(ConfigPath))
                {
                    foreach (string raw in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = line.Substring(eq + 1).Trim();
                        switch (k)
                        {
                            case "design": if (v == "2") design2 = true; break;
                            case "dialbg": s.DialBg = v; break;
                            case "tickcolor": s.TickColor = v; break;
                            case "numbercolor": s.NumberColor = v; break;
                            case "handcolor": s.HandColor = v; break;
                            case "secondcolor": s.SecondColor = v; break;
                            case "hubcolor": s.HubColor = v; break;
                            case "hubinnercolor": s.HubInnerColor = v; break;
                            case "font": s.FontFamily = v; break;
                            case "numberscale": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.NumberScale); break;
                            case "shownumbers": s.ShowNumbers = v == "1"; break;
                            case "showsecond": s.ShowSecond = v == "1"; break;
                            case "smooth": s.Smooth = v == "1"; break;
                            case "handshadow": s.HandShadow = v == "1"; break;
                            case "alwaysontop": s.AlwaysOnTop = v == "1"; break;
                            case "pintodesktop": s.PinToDesktop = v == "1"; hasPinKey = true; break;
                            case "showdate": s.ShowDate = v == "1"; break;
                            case "lockposition": s.LockPosition = v == "1"; break;
                            case "dialimage": s.DialImage = v; break;
                            case "datescale": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.DateScale); break;
                            case "datefont": s.DateFontFamily = v; break;
                            case "datecolor": s.DateColor = v; break;
                            case "autocheck": s.AutoCheckUpdates = v == "1"; break;
                            case "lastupdatecheck": s.LastUpdateCheck = v; break;
                            case "lastnotifiedversion": s.LastNotifiedVersion = v; break;
                            case "shownotesonstart": s.ShowNotesOnStart = v == "1"; break;
                            case "shownotesbar": s.ShowNotesBar = v == "1"; break;
                            case "noteremindenabled": s.NoteRemindEnabled = v == "1"; break;
                            case "locknotesposition": s.LockNotesPosition = v == "1"; break;
                            case "notestheme": s.NotesTheme = v; break;
                            case "notesview": s.NotesView = v == "cards" ? "cards" : "week"; break;
                            case "notesx": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.NotesX); break;
                            case "notesy": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.NotesY); break;
                            case "notesbarx": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.NotesBarX); break;
                            case "notesbary": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.NotesBarY); break;
                            case "winx": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.WinX); break;
                            case "winy": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.WinY); break;
                            case "winw": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.WinW); break;
                            case "winh": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.WinH); break;
                            case "reminderenabled": s.ReminderEnabled = v == "1"; break;
                            case "reminderhour": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.ReminderHour); break;
                            case "reminderminute": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.ReminderMinute); break;
                            case "reminderadvance": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.ReminderAdvance); break;
                            case "remindertext": s.ReminderText = v.Replace("\\n", "\n"); break;
                            case "reminderpopup": s.ReminderPopup = v == "1"; break;
                            case "powerenabled": s.PowerEnabled = v == "1"; break;
                            case "powerhour": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.PowerHour); break;
                            case "powerminute": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.PowerMinute); break;
                            case "poweraction": s.PowerAction = v; break;
                            case "startwithwindows": s.StartWithWindows = v == "1"; break;
                            case "starthidden": s.StartHidden = v == "1"; break;
                            case "closetotray": s.CloseToTray = v == "1"; break;
                            case "labels":
                                string[] parts = v.Split('|');
                                for (int i = 0; i < 12 && i < parts.Length; i++) s.Labels[i] = parts[i];
                                break;
                        }
                    }
                }
            }
            catch { }
            // 1.4.0「晨间」设计迁移：旧版未改动过的默认外观换成晨间预设；隐藏的“提前提醒”关闭
            if (!design2)
            {
                bool oldDefaultLook =
                    string.Equals(s.DialBg, "#FFFFFF", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(s.TickColor, "#2F6FED", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(s.NumberColor, "#1B3A6B", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(s.HandColor, "#1B3A6B", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(s.SecondColor, "#FF5A5F", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(s.FontFamily, "Segoe UI", StringComparison.OrdinalIgnoreCase);
                if (oldDefaultLook)
                {
                    s.DialBg = "#FBFAF7"; s.TickColor = "#6E6861"; s.NumberColor = "#24211E";
                    s.HandColor = "#24211E"; s.SecondColor = "#C9684A"; s.HubColor = "#24211E"; s.HubInnerColor = "#FBFAF7";
                    s.FontFamily = "Segoe UI Light"; s.NumberScale = 100;
                    s.ShowNumbers = true; s.Smooth = true; s.HandShadow = true;
                    s.DateScale = 100; s.DateFontFamily = ""; s.DateColor = "";
                    s.Labels = new string[] { "12", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11" };
                }
                s.ReminderAdvance = 0;
            }
            if (!File.Exists(ConfigPath) || !hasPinKey)
            {
                // 旧版本没有“固定到桌面”选项：升级后默认开启（以前“窗口置顶”的旧值不再生效）
                s.PinToDesktop = true;
                s.AlwaysOnTop = false;
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 表盘时钟设置（自动生成）");
                sb.AppendLine("design=2");
                sb.AppendLine("dialBg=" + DialBg);
                sb.AppendLine("tickColor=" + TickColor);
                sb.AppendLine("numberColor=" + NumberColor);
                sb.AppendLine("handColor=" + HandColor);
                sb.AppendLine("secondColor=" + SecondColor);
                sb.AppendLine("hubColor=" + HubColor);
                sb.AppendLine("hubInnerColor=" + HubInnerColor);
                sb.AppendLine("labels=" + string.Join("|", Labels));
                sb.AppendLine("font=" + FontFamily);
                sb.AppendLine("numberScale=" + NumberScale.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("showNumbers=" + (ShowNumbers ? "1" : "0"));
                sb.AppendLine("showSecond=" + (ShowSecond ? "1" : "0"));
                sb.AppendLine("smooth=" + (Smooth ? "1" : "0"));
                sb.AppendLine("handShadow=" + (HandShadow ? "1" : "0"));
                sb.AppendLine("alwaysOnTop=" + (AlwaysOnTop ? "1" : "0"));
                sb.AppendLine("pinToDesktop=" + (PinToDesktop ? "1" : "0"));
                sb.AppendLine("showDate=" + (ShowDate ? "1" : "0"));
                sb.AppendLine("lockPosition=" + (LockPosition ? "1" : "0"));
                sb.AppendLine("dialImage=" + DialImage);
                sb.AppendLine("dateScale=" + DateScale.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("dateFont=" + DateFontFamily);
                sb.AppendLine("dateColor=" + DateColor);
                sb.AppendLine("autoCheck=" + (AutoCheckUpdates ? "1" : "0"));
                sb.AppendLine("lastUpdateCheck=" + LastUpdateCheck);
                sb.AppendLine("lastNotifiedVersion=" + LastNotifiedVersion);
                sb.AppendLine("showNotesOnStart=" + (ShowNotesOnStart ? "1" : "0"));
                sb.AppendLine("showNotesBar=" + (ShowNotesBar ? "1" : "0"));
                sb.AppendLine("noteRemindEnabled=" + (NoteRemindEnabled ? "1" : "0"));
                sb.AppendLine("lockNotesPosition=" + (LockNotesPosition ? "1" : "0"));
                sb.AppendLine("notesTheme=" + NotesTheme);
                sb.AppendLine("notesView=" + NotesView);
                sb.AppendLine("notesX=" + NotesX.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("notesY=" + NotesY.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("notesBarX=" + NotesBarX.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("notesBarY=" + NotesBarY.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("winX=" + WinX.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("winY=" + WinY.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("winW=" + WinW.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("winH=" + WinH.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("reminderEnabled=" + (ReminderEnabled ? "1" : "0"));
                sb.AppendLine("reminderHour=" + ReminderHour.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("reminderMinute=" + ReminderMinute.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("reminderAdvance=" + ReminderAdvance.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("reminderText=" + ReminderText.Replace("\r", "").Replace("\n", "\\n"));
                sb.AppendLine("reminderPopup=" + (ReminderPopup ? "1" : "0"));
                sb.AppendLine("powerEnabled=" + (PowerEnabled ? "1" : "0"));
                sb.AppendLine("powerHour=" + PowerHour.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("powerMinute=" + PowerMinute.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("powerAction=" + PowerAction);
                sb.AppendLine("startWithWindows=" + (StartWithWindows ? "1" : "0"));
                sb.AppendLine("startHidden=" + (StartHidden ? "1" : "0"));
                sb.AppendLine("closeToTray=" + (CloseToTray ? "1" : "0"));
                File.WriteAllText(ConfigPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }
    }

    // ------------------------------------------------------------
    //  DPI 布局缩放
    // ------------------------------------------------------------
    public static class DpiScaling
    {
        public static void Apply(Form form, float scale)
        {
            if (scale <= 1.01f) return;
            form.ClientSize = new Size(
                (int)Math.Round(form.ClientSize.Width * scale),
                (int)Math.Round(form.ClientSize.Height * scale));
            ScaleChildren(form, scale);
        }

        private static void ScaleChildren(Control parent, float scale)
        {
            foreach (Control c in parent.Controls)
            {
                Rectangle b = c.Bounds;
                c.SetBounds(
                    (int)Math.Round(b.X * scale),
                    (int)Math.Round(b.Y * scale),
                    (int)Math.Round(b.Width * scale),
                    (int)Math.Round(b.Height * scale));
                ScaleChildren(c, scale);
            }
        }
    }

    // ------------------------------------------------------------
    //  固定到桌面：把窗口压到桌面层（普通窗口之下），不抢焦点、不进任务栏 / Alt+Tab
    // ------------------------------------------------------------
    public static class DesktopPin
    {
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x, y, cx, cy;
            public uint flags;
        }

        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        public static void SendToBottom(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try { SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); }
            catch { }
        }

        // 在 WndProc 中调用：固定到桌面时，把任何改变 z-order 的请求都改写为放到最底层
        public static void ForceBottom(ref Message m)
        {
            if (m.Msg != 0x0046 || m.LParam == IntPtr.Zero) return; // WM_WINDOWPOSCHANGING
            try
            {
                WINDOWPOS wp = (WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(WINDOWPOS));
                if ((wp.flags & 0x0004) != 0) return; // SWP_NOZORDER，无需改动
                wp.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(wp, m.LParam, false);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------
    //  表盘窗口（逐像素透明 / 分层窗口）
    // ------------------------------------------------------------
    public class ClockForm : Form
    {
        private readonly Settings S;
        private readonly Action openSettings;
        private readonly Action exitRequest;
        private readonly Action saveBounds;
        private readonly Action openNotes;
        private readonly Timer timer;
        private readonly Timer boundsTimer;

        private Bitmap layerBmp;
        private Image dialPhoto;
        private string dialPhotoPath;
        private Bitmap dialPhotoCache;
        private int dialPhotoCacheSize;
        private Point dragStartScreen;
        private bool dragging;
        private bool hoverChrome;
        private bool hoverGear;
        private bool hoverClose;
        private bool hoverNotes;
        private string pressedChrome = "";
        private readonly AnimMap am = new AnimMap();
        private Rectangle gearRect;
        private Rectangle closeRect;
        private Rectangle notesRect;
        private Rectangle pillRect;
        private const int BtnSize = 32;
        private const int PillPad = 4;
        private const int BtnGap = 2;
        private const int PillMargin = 12;

        private static readonly Dictionary<string, Font> fontCache = new Dictionary<string, Font>();
        private static readonly string[] LatinOnly = { "Segoe UI", "Arial", "Georgia", "Consolas", "Bahnschrift" };
        private static readonly string[] WeekCn = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };

        private const int WS_EX_LAYERED = 0x00080000;

        // ---- Win32 分层窗口 ----
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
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

        public ClockForm(Settings s, Action openSettings, Action exitRequest, Action saveBounds, Action openNotes)
        {
            S = s;
            this.openSettings = openSettings;
            this.exitRequest = exitRequest;
            this.saveBounds = saveBounds;
            this.openNotes = openNotes;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
            Text = "表盘时钟";
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            BackColor = Gui.Paper;
            MinimumSize = new Size(200, 200);

            ApplyBounds();
            UpdateChromeRects();

            timer = new Timer();
            timer.Interval = 40;
            timer.Tick += delegate { if (Visible) RenderLayered(); };
            timer.Start();

            boundsTimer = new Timer();
            boundsTimer.Interval = 600;
            boundsTimer.Tick += delegate
            {
                boundsTimer.Stop();
                SaveBoundsNow();
            };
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

        protected override void WndProc(ref Message m)
        {
            if (S.PinToDesktop) DesktopPin.ForceBottom(ref m);
            base.WndProc(ref m);
        }

        public void ApplyBounds()
        {
            int size = S.WinW > 0 ? U.Clamp(S.WinW, 200, 1600) : (int)(540 * Program.UiScale);
            Size sz = new Size(size, size);

            bool onScreen = false;
            Point loc = new Point(S.WinX, S.WinY);
            if (S.WinX != int.MinValue && S.WinY != int.MinValue)
            {
                foreach (Screen sc in Screen.AllScreens)
                {
                    if (sc.WorkingArea.IntersectsWith(new Rectangle(loc, sz)))
                    {
                        onScreen = true;
                        break;
                    }
                }
            }
            if (!onScreen)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                loc = new Point(wa.Left + (wa.Width - sz.Width) / 2, wa.Top + (wa.Height - sz.Height) / 2);
            }
            Bounds = new Rectangle(loc, sz);
        }

        public void SaveBoundsNow()
        {
            try
            {
                S.WinX = Left;
                S.WinY = Top;
                S.WinW = Width;
                S.WinH = Height;
                if (saveBounds != null) saveBounds();
            }
            catch { }
        }

        public void SetDialSize(int px)
        {
            int size = U.Clamp(px, 200, 1600);
            Point center = new Point(Left + Width / 2, Top + Height / 2);
            S.WinW = size;
            S.WinH = size;
            Bounds = new Rectangle(center.X - size / 2, center.Y - size / 2, size, size);
            UpdateChromeRects();
            RenderLayered();
            if (saveBounds != null) saveBounds();
        }

        public void RefreshClock()
        {
            if (Visible) RenderLayered();
        }

        private void UpdateChromeRects()
        {
            float k = Program.UiScale;
            int bs = (int)Math.Round(BtnSize * k);
            int gap = (int)Math.Round(BtnGap * k);
            int pad = (int)Math.Round(PillPad * k);
            int margin = (int)Math.Round(PillMargin * k);
            int pw = pad * 2 + bs * 3 + gap * 2;
            int ph = pad * 2 + bs;
            pillRect = new Rectangle(ClientSize.Width - margin - pw, margin, pw, ph);
            int x = pillRect.X + pad, y = pillRect.Y + pad;
            notesRect = new Rectangle(x, y, bs, bs);
            gearRect = new Rectangle(x + bs + gap, y, bs, bs);
            closeRect = new Rectangle(x + (bs + gap) * 2, y, bs, bs);
        }

        // ---------- 事件 ----------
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

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateChromeRects();
            if (boundsTimer != null) { boundsTimer.Stop(); boundsTimer.Start(); }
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

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (boundsTimer != null) { boundsTimer.Stop(); boundsTimer.Start(); }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hoverChrome = true;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverChrome = false;
            hoverGear = false;
            hoverClose = false;
            hoverNotes = false;
            pressedChrome = "";
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            bool gh = gearRect.Contains(e.Location);
            bool ch = closeRect.Contains(e.Location);
            bool nh = notesRect.Contains(e.Location);
            hoverGear = gh;
            hoverClose = ch;
            hoverNotes = nh;

            if (dragging)
            {
                Point sp = Cursor.Position;
                Location = new Point(sp.X - dragStartScreen.X, sp.Y - dragStartScreen.Y);
                Cursor = Cursors.SizeAll;
            }
            else if (gh || ch || nh)
            {
                Cursor = Cursors.Hand;
            }
            else if (S.LockPosition)
            {
                Cursor = Cursors.Default;
            }
            else
            {
                Cursor = Cursors.SizeAll;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (gearRect.Contains(e.Location)) { pressedChrome = "gear"; RenderLayered(); return; }
            if (closeRect.Contains(e.Location)) { pressedChrome = "close"; RenderLayered(); return; }
            if (notesRect.Contains(e.Location)) { pressedChrome = "notes"; RenderLayered(); return; }
            if (S.LockPosition) return;
            dragging = true;
            dragStartScreen = new Point(Cursor.Position.X - Location.X, Cursor.Position.Y - Location.Y);
            Capture = true;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (pressedChrome != "")
            {
                pressedChrome = "";
                RenderLayered();
            }
            if (dragging)
            {
                dragging = false;
                Capture = false;
                SaveBoundsNow();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (notesRect.Contains(e.Location))
            {
                if (openNotes != null) openNotes();
            }
            else if (gearRect.Contains(e.Location))
            {
                if (openSettings != null) openSettings();
            }
            else if (closeRect.Contains(e.Location))
            {
                Close();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (gearRect.Contains(e.Location) || closeRect.Contains(e.Location) || notesRect.Contains(e.Location)) return;
            if (openSettings != null) openSettings();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((ModifierKeys & Keys.Control) != Keys.None)
            {
                SetDialSize(Width + Math.Sign(e.Delta) * (int)(48 * Program.UiScale));
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            SaveBoundsNow();
            e.Cancel = true;
            if (S.CloseToTray)
            {
                Hide();
            }
            else if (exitRequest != null)
            {
                BeginInvoke(exitRequest);
            }
        }

        // ---------- 分层渲染 ----------
        private void RenderLayered()
        {
            if (!IsHandleCreated || !Visible) return;
            Size sz = ClientSize;
            if (sz.Width < 32 || sz.Height < 32) return;

            EnsureDialPhoto();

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

                    // 悬停 / 按下缓动动画（时钟计时器 40ms 驱动）
                    am.Step("chrome", (hoverChrome && !dragging) ? 1f : 0f, 0.38f);
                    am.Step("h:notes", hoverNotes ? 1f : 0f, 0.42f);
                    am.Step("h:gear", hoverGear ? 1f : 0f, 0.42f);
                    am.Step("h:close", hoverClose ? 1f : 0f, 0.42f);
                    am.Step("p:notes", pressedChrome == "notes" ? 1f : 0f, 0.5f);
                    am.Step("p:gear", pressedChrome == "gear" ? 1f : 0f, 0.5f);
                    am.Step("p:close", pressedChrome == "close" ? 1f : 0f, 0.5f);

                    DrawFace(g, new Rectangle(0, 0, sz.Width, sz.Height), S, DateTime.Now);
                    DrawChrome(g);
                }

                Premultiply(layerBmp);
                UpdateLayeredWindow();
            }
            catch (Exception ex)
            {
                Program.LogError("RenderLayered", ex);
            }
        }

        // 圆形抗锯齿蒙版：按像素覆盖率衰减 alpha，得到平滑的矢量级边缘
        private unsafe static void ApplyCircleMask(Bitmap bmp)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h),
                ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                byte* p = (byte*)data.Scan0;
                float ccx = w / 2f;
                float ccy = h / 2f;
                float Rr = Math.Min(w, h) / 2f - 0.5f;
                for (int y = 0; y < h; y++)
                {
                    byte* row = p + y * data.Stride;
                    float dy = y + 0.5f - ccy;
                    for (int x = 0; x < w; x++)
                    {
                        float dx = x + 0.5f - ccx;
                        float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                        float cover = Rr - dist + 0.5f;
                        int idx = x * 4 + 3;
                        if (cover <= 0f)
                        {
                            row[idx] = 0;
                        }
                        else if (cover < 1f)
                        {
                            row[idx] = (byte)(row[idx] * cover);
                        }
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private void EnsureDialPhoto()
        {
            string path = S.DialImage == null ? "" : S.DialImage;
            if (path == dialPhotoPath) return;
            dialPhotoPath = path;
            if (dialPhoto != null) { dialPhoto.Dispose(); dialPhoto = null; }
            if (dialPhotoCache != null)
            {
                dialPhotoCache.Dispose();
                dialPhotoCache = null;
                dialPhotoCacheSize = 0;
            }
            if (path.Length == 0) return;
            try
            {
                using (Image tmp = Image.FromFile(path))
                {
                    dialPhoto = new Bitmap(tmp);
                }
            }
            catch
            {
                dialPhoto = null;
            }
        }

        private unsafe static void Premultiply(Bitmap bmp)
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
                    if (a == 0)
                    {
                        p[i] = 0;
                        p[i + 1] = 0;
                        p[i + 2] = 0;
                        continue;
                    }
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

        private bool UpdateLayeredWindow()
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = layerBmp.GetHbitmap(Color.FromArgb(0));
            IntPtr oldBmp = SelectObject(memDc, hBmp);
            bool ok = false;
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
                ok = UpdateLayeredWindow(Handle, screenDc, IntPtr.Zero, ref sz, memDc, ref src, 0, ref blend, 2);
            }
            finally
            {
                SelectObject(memDc, oldBmp);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
            return ok;
        }

        // ---------- 绘制 ----------
        private void DrawChrome(Graphics g)
        {
            float ca = am.Get("chrome");
            if (ca <= 0.02f || dragging) return;
            // 纸感胶囊工具条（淡入淡出）
            float rad = pillRect.Height / 2f;
            for (int i = 3; i >= 1; i--)
            {
                RectangleF sr = new RectangleF(pillRect.X - i * 1.5f, pillRect.Y - i * 0.8f + i * 1.6f,
                                               pillRect.Width + i * 3f, pillRect.Height + i * 2.4f + 1f);
                using (SolidBrush sb = new SolidBrush(Color.FromArgb((int)(9 * ca), 0, 0, 0)))
                using (GraphicsPath sp = U.Rounded(sr, rad + i * 1.5f))
                    g.FillPath(sb, sp);
            }
            using (GraphicsPath path = U.Rounded(new RectangleF(pillRect.X, pillRect.Y, pillRect.Width, pillRect.Height), rad))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(246 * ca), 251, 250, 247))) g.FillPath(b, path);
                using (Pen pen = new Pen(Color.FromArgb((int)(40 * ca), 38, 33, 28), 1f)) g.DrawPath(pen, path);
            }
            DrawChromeButton(g, notesRect, "\u2261", "notes");
            DrawChromeButton(g, gearRect, "\u2699", "gear");
            DrawChromeButton(g, closeRect, "\u2715", "close");
        }

        private void DrawChromeButton(Graphics g, Rectangle r, string glyph, string name)
        {
            float h = am.Get("h:" + name);
            float pr = am.Get("p:" + name);
            RectangleF rr = AnimMap.Scale(new RectangleF(r.X, r.Y, r.Width, r.Height), 1f + 0.10f * h - 0.18f * pr);
            if (h > 0.01f)
            {
                using (GraphicsPath hp = U.Rounded(rr, rr.Height / 2f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * h), 245, 231, 224)))
                    g.FillPath(b, hp);
            }
            Font f = GetFont("Segoe UI Symbol", r.Height * 0.48f, false); // 缓存字体，不可 using 释放
            Color gc = U.Mix(Color.FromArgb(225, 36, 33, 30), Color.FromArgb(235, 184, 91, 62), h);
            using (SolidBrush b = new SolidBrush(gc))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(glyph, f, b, rr, sf);
            }
        }

        private void DrawFace(Graphics g, Rectangle area, Settings s, DateTime now)
        {
            float R = Math.Min(area.Width, area.Height) / 2f;
            float cx = area.X + area.Width / 2f;
            float cy = area.Y + area.Height / 2f;
            if (R < 40f) return;

            float Rd = R * 0.925f;
            Color dial = U.Col(s.DialBg, Color.White);
            Color tick = U.Col(s.TickColor, Color.Black);

            // 悬浮阴影（平滑径向渐变，避免分层圆环）
            {
                float rr = Rd + Math.Max(6f, R * 0.05f);
                float shcx = cx;
                float shcy = cy + R * 0.012f;
                using (GraphicsPath sh = new GraphicsPath())
                {
                    sh.AddEllipse(shcx - rr, shcy - rr, rr * 2f, rr * 2f);
                    PointF[] pp = sh.PathPoints;
                    Color[] surround = new Color[pp.Length];
                    for (int i = 0; i < surround.Length; i++) surround[i] = Color.FromArgb(0, 0, 0, 0);
                    using (PathGradientBrush pgb = new PathGradientBrush(sh))
                    {
                        pgb.CenterPoint = new PointF(shcx, shcy);
                        pgb.CenterColor = Color.FromArgb(64, 0, 0, 0);
                        pgb.SurroundColors = surround;
                        pgb.FocusScales = new PointF(0.88f, 0.88f);
                        g.FillPath(pgb, sh);
                    }
                }
            }

            // 表盘（轻微渐变增加质感）
            Color top = U.Mix(dial, Color.White, 0.10f);
            Color bottom = U.Mix(dial, Color.Black, 0.05f);
            RectangleF rect = new RectangleF(cx - Rd, cy - Rd, Rd * 2f, Rd * 2f);
            using (LinearGradientBrush br = new LinearGradientBrush(rect, top, bottom, 65f))
            {
                g.FillEllipse(br, rect);
            }

            // 自定义表盘图片（圆形裁切、等比铺满）
            if (dialPhoto != null)
            {
                int dsize = (int)Math.Round(Rd * 2f);
                if (dsize > 16)
                {
                    if (dialPhotoCache == null || dialPhotoCacheSize != dsize)
                    {
                        if (dialPhotoCache != null) dialPhotoCache.Dispose();
                        dialPhotoCache = new Bitmap(dsize, dsize, PixelFormat.Format32bppArgb);
                        using (Graphics cg = Graphics.FromImage(dialPhotoCache))
                        {
                            cg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            cg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            cg.SmoothingMode = SmoothingMode.AntiAlias;
                            float sc = Math.Max((float)dsize / dialPhoto.Width, (float)dsize / dialPhoto.Height);
                            float dw = dialPhoto.Width * sc;
                            float dh = dialPhoto.Height * sc;
                            cg.DrawImage(dialPhoto, (dsize - dw) / 2f, (dsize - dh) / 2f, dw, dh);
                        }
                        ApplyCircleMask(dialPhotoCache);
                        dialPhotoCacheSize = dsize;
                    }
                    g.DrawImageUnscaled(dialPhotoCache, (int)Math.Round(cx - Rd), (int)Math.Round(cy - Rd));
                }
            }

            // 细边框
            using (Pen pen = new Pen(Color.FromArgb(30, tick), Math.Max(1f, R * 0.0035f)))
            {
                g.DrawEllipse(pen, cx - Rd + 0.5f, cy - Rd + 0.5f, Rd * 2f - 1f, Rd * 2f - 1f);
            }

            // 刻度
            float outer = Rd * 0.962f;
            float minLen = Rd * 0.050f;
            float hourLen = Rd * 0.120f;
            float minW = Math.Max(1f, Rd * 0.0050f);
            float hourW = Math.Max(2f, Rd * 0.0150f);
            using (Pen pen = new Pen(tick, minW))
            {
                pen.StartCap = LineCap.Flat;
                pen.EndCap = LineCap.Flat;
                for (int i = 0; i < 60; i++)
                {
                    if (i % 5 == 0) continue;
                    DrawTick(g, pen, cx, cy, i / 60f, outer, minLen);
                }
                pen.Width = hourW;
                for (int i = 0; i < 12; i++)
                {
                    DrawTick(g, pen, cx, cy, i / 12f, outer, hourLen);
                }
            }

            // 数字 / 文字
            if (s.ShowNumbers)
            {
                float rn = Rd * 0.720f;
                float baseFs = Rd * 0.165f * (s.NumberScale / 100f);
                float maxW = Rd * 0.34f;
                using (SolidBrush brush = new SolidBrush(U.Col(s.NumberColor, Color.Black)))
                using (StringFormat sf = new StringFormat())
                using (StringFormat typo = (StringFormat)StringFormat.GenericTypographic.Clone())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    typo.Alignment = StringAlignment.Center;
                    typo.LineAlignment = StringAlignment.Center;
                    typo.FormatFlags = StringFormatFlags.NoWrap;
                    bool numBold = !s.FontFamily.StartsWith("Segoe UI Light", StringComparison.OrdinalIgnoreCase);
                    for (int i = 0; i < 12; i++)
                    {
                        string txt = s.Labels[i];
                        if (txt == null) continue;
                        txt = txt.Trim();
                        if (txt.Length == 0) continue;

                        Font font = GetFontForText(txt, s.FontFamily, baseFs, numBold);
                        SizeF mSize = g.MeasureString(txt, font, new PointF(10000f, 10000f), typo);
                        if (mSize.Width > maxW)
                        {
                            float nf = baseFs * (maxW / mSize.Width);
                            font = GetFontForText(txt, s.FontFamily, nf, numBold);
                        }
                        double ang = i / 12.0 * Math.PI * 2.0;
                        float x = cx + (float)Math.Sin(ang) * rn;
                        float y = cy - (float)Math.Cos(ang) * rn;
                        float h = Rd * 0.30f;
                        g.DrawString(txt, font, brush, new RectangleF(x - maxW, y - h / 2f, maxW * 2f, h), sf);
                    }
                }
            }

            // 日期
            if (s.ShowDate)
            {
                string ds = now.ToString("M月d日") + " " + WeekCn[(int)now.DayOfWeek];
                float dscale = (s.DateScale > 0 ? s.DateScale : 100) / 100f;
                float fs = Rd * 0.062f * dscale;
                string fam = string.IsNullOrEmpty(s.DateFontFamily) ? s.FontFamily : s.DateFontFamily;
                Font df = GetFontForText(ds, fam, fs, false);
                Color dc = string.IsNullOrEmpty(s.DateColor)
                    ? U.Mix(U.Col(s.NumberColor, Color.Black), dial, 0.45f)
                    : U.Col(s.DateColor, Color.Gray);

                using (StringFormat measFmt = (StringFormat)StringFormat.GenericTypographic.Clone())
                using (SolidBrush b = new SolidBrush(dc))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    float maxW = Rd * 0.95f;
                    SizeF ms = g.MeasureString(ds, df, new PointF(10000f, 10000f), measFmt);
                    if (ms.Width > maxW)
                    {
                        float nf = fs * (maxW / ms.Width);
                        df = GetFontForText(ds, fam, nf, false);
                        fs = nf;
                    }
                    float w = maxW;
                    float h = Math.Max(Rd * 0.14f, fs * 1.8f);
                    g.DrawString(ds, df, b, new RectangleF(cx - w / 2f, cy + Rd * 0.44f - h / 2f, w, h), sf);
                }
            }

            // 时间分量
            float sec = s.ShowSecond
                ? (s.Smooth ? now.Second + now.Millisecond / 1000f : (float)now.Second)
                : 0f;
            float min = now.Minute + sec / 60f;
            float hour = (now.Hour % 12) + min / 60f;

            // 指针（带柔和投影）
            Color handColor = U.Col(s.HandColor, Color.Black);
            DrawHand(g, cx, cy, hour / 12f * 360f, Rd * 0.470f, Rd * 0.074f, Rd * 0.032f, handColor, s.HandShadow, Rd);
            DrawHand(g, cx, cy, min / 60f * 360f, Rd * 0.720f, Rd * 0.050f, Rd * 0.032f, handColor, s.HandShadow, Rd);

            // 秒针
            if (s.ShowSecond)
            {
                GraphicsState st = g.Save();
                g.TranslateTransform(cx, cy);
                g.RotateTransform(sec / 60f * 360f);
                using (Pen pen = new Pen(U.Col(s.SecondColor, Color.Red), Math.Max(1.2f, Rd * 0.0075f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 0f, Rd * 0.130f, 0f, -Rd * 0.800f);
                }
                g.Restore(st);
            }

            // 中心圆点
            float hubR = Math.Max(4f, Rd * 0.038f);
            using (SolidBrush b = new SolidBrush(U.Col(s.HubColor, Color.Black)))
            {
                g.FillEllipse(b, cx - hubR, cy - hubR, hubR * 2f, hubR * 2f);
            }
            float innerR = Math.Max(1.5f, Rd * 0.0165f);
            using (SolidBrush b = new SolidBrush(U.Col(s.HubInnerColor, Color.White)))
            {
                g.FillEllipse(b, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
            }
        }

        private static void DrawTick(Graphics g, Pen pen, float cx, float cy, float frac, float outer, float len)
        {
            double a = frac * Math.PI * 2.0;
            float sx = cx + (float)Math.Sin(a) * outer;
            float sy = cy - (float)Math.Cos(a) * outer;
            float ex = cx + (float)Math.Sin(a) * (outer - len);
            float ey = cy - (float)Math.Cos(a) * (outer - len);
            g.DrawLine(pen, sx, sy, ex, ey);
        }

        private static void DrawHand(Graphics g, float cx, float cy, float angleDeg, float len, float width, float tail, Color color, bool shadow, float R)
        {
            using (GraphicsPath path = new GraphicsPath())
            {
                float hw = width / 2f;
                path.StartFigure();
                path.AddLine(0f, -len, hw, tail);
                path.AddBezier(new PointF(hw, tail), new PointF(hw / 3f, tail * 1.6f),
                               new PointF(-hw / 3f, tail * 1.6f), new PointF(-hw, tail));
                path.CloseFigure();

                if (shadow)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(11, 0, 0, 0)))
                        {
                            GraphicsState st = g.Save();
                            float off = R * 0.005f * (k + 1);
                            g.TranslateTransform(cx + off, cy + off);
                            g.RotateTransform(angleDeg);
                            g.FillPath(sb, path);
                            g.Restore(st);
                        }
                    }
                }

                using (SolidBrush br = new SolidBrush(color))
                {
                    GraphicsState st = g.Save();
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform(angleDeg);
                    g.FillPath(br, path);
                    g.Restore(st);
                }
            }
        }

        private static Font GetFont(string family, float px, bool bold)
        {
            px = (float)Math.Round(px * 2f) / 2f;
            if (px < 4f) px = 4f;
            string key = family + "|" + px.ToString(CultureInfo.InvariantCulture) + "|" + (bold ? "b" : "n");
            Font f;
            if (!fontCache.TryGetValue(key, out f))
            {
                if (fontCache.Count > 400)
                {
                    foreach (Font old in fontCache.Values) old.Dispose();
                    fontCache.Clear();
                }
                try
                {
                    f = new Font(family, px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                }
                catch
                {
                    f = new Font("Microsoft YaHei UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                }
                fontCache[key] = f;
            }
            return f;
        }

        private static Font GetFontForText(string text, string family, float px, bool bold)
        {
            bool cjk = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] > 0xFF) { cjk = true; break; }
            }
            if (cjk)
            {
                bool latin = false;
                for (int i = 0; i < LatinOnly.Length; i++)
                {
                    if (LatinOnly[i] == family) { latin = true; break; }
                }
                if (latin) family = "Microsoft YaHei UI";
            }
            return GetFont(family, px, bold);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (timer != null) timer.Dispose();
                if (boundsTimer != null) boundsTimer.Dispose();
                if (layerBmp != null) layerBmp.Dispose();
                if (dialPhoto != null) dialPhoto.Dispose();
                if (dialPhotoCache != null) dialPhotoCache.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------
    //  托盘应用主体
    // ------------------------------------------------------------
    public class TrayApp : ApplicationContext
    {
        public Settings S;
        public ClockForm Clock;
        public NotifyIcon Tray;
        public Scheduler Scheduler;

        private ContextMenuStrip menu;
        private SettingsForm settingsForm;
        private NotesForm notesForm;
        private NotesBarForm notesBar;
        private Timer notesSyncTimer;
        private bool notesDirtyForm;
        private bool notesDirtyBar;
        private Timer saveTimer;
        private Timer bootTimer;
        private Timer autoUpdateTimer;
        private Timer updatePollTimer;
        private UpdateInfo pendingUpdate;
        private string pendingError;
        private bool exiting;
        private bool notifiedHide;

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public TrayApp(bool startHidden, bool showSettings, bool testReminder)
        {
            S = Settings.Load();

            Clock = new ClockForm(S, OpenSettings, ExitApp, delegate { S.Save(); }, OpenNotes);
            Clock.VisibleChanged += delegate
            {
                if (!Clock.Visible) NotifyHiddenOnce();
            };

            BuildTray();
            Scheduler = new Scheduler(this);
            RefreshTrayTooltip();

            saveTimer = new Timer();
            saveTimer.Interval = 500;
            saveTimer.Tick += delegate { saveTimer.Stop(); S.Save(); };

            if (!startHidden) ShowClock();

            bootTimer = new Timer();
            bootTimer.Interval = 300;
            bootTimer.Tick += delegate
            {
                bootTimer.Stop();
                bootTimer.Dispose();
                bootTimer = null;
                if (showSettings)
                {
                    int tab = 0;
                    int.TryParse(Environment.GetEnvironmentVariable("BIAOPAN_TAB"), out tab);
                    OpenSettings(tab);
                }
                if (testReminder) Scheduler.ShowTestReminder();
                if (S.ShowNotesOnStart) OpenNotes();
                if (S.ShowNotesBar) OpenNotesBar();
                if (Environment.GetEnvironmentVariable("BIAOPAN_TEST_NOTES") == "1") OpenNotes();
                if (Environment.GetEnvironmentVariable("BIAOPAN_TEST_BAR") == "1") OpenNotesBar();

                if (Environment.GetEnvironmentVariable("BIAOPAN_TEST_UPDATE") == "1")
                {
                    Timer tu = new Timer();
                    tu.Interval = 1500;
                    tu.Tick += delegate
                    {
                        tu.Stop();
                        tu.Dispose();
                        CheckForUpdates(false);
                    };
                    tu.Start();
                }
                else if (S.AutoCheckUpdates && S.LastUpdateCheck != DateTime.Now.ToString("yyyyMMdd"))
                {
                    autoUpdateTimer = new Timer();
                    autoUpdateTimer.Interval = 5000;
                    autoUpdateTimer.Tick += delegate
                    {
                        autoUpdateTimer.Stop();
                        autoUpdateTimer.Dispose();
                        autoUpdateTimer = null;
                        CheckForUpdates(true);
                    };
                    autoUpdateTimer.Start();
                }
            };
            bootTimer.Start();
        }

        private void NotifyHiddenOnce()
        {
            if (notifiedHide) return;
            notifiedHide = true;
            Balloon("表盘时钟", "已隐藏在托盘，双击托盘图标可重新显示。");
        }

        private void BuildTray()
        {
            menu = new ContextMenuStrip();
            menu.Renderer = new MorningMenuRenderer();
            menu.ForeColor = Gui.TextPrimary;
            menu.Font = new Font("Microsoft YaHei UI", 9f);
            menu.Opening += delegate { RebuildMenu(); };

            Tray = new NotifyIcon();
            Tray.Icon = MakeTrayIcon(DateTime.Now);
            Tray.Text = "表盘时钟";
            Tray.ContextMenuStrip = menu;
            Tray.Visible = true;
            Tray.DoubleClick += delegate { ToggleClock(); };
            Tray.BalloonTipClicked += delegate { ShowClock(); };
            Clock.ContextMenuStrip = menu;
        }

        private void RebuildMenu()
        {
            menu.Items.Clear();

            menu.Items.Add(Clock.Visible ? "隐藏表盘" : "显示表盘", null, delegate { ToggleClock(); });
            int pendingNotes = NoteStore.CountPending();
            menu.Items.Add(pendingNotes > 0 ? "待办便签（" + pendingNotes + " 项待办）…" : "待办便签…", null, delegate { OpenNotes(); });
            menu.Items.Add("新建待办便签…", null, delegate { OpenNotesAdd(); });
            ToolStripMenuItem notesBarItem = new ToolStripMenuItem("桌面便签条");
            notesBarItem.Checked = S.ShowNotesBar;
            notesBarItem.Click += delegate
            {
                S.ShowNotesBar = !S.ShowNotesBar;
                S.Save();
                if (S.ShowNotesBar) OpenNotesBar(); else HideNotesBar();
                RefreshTrayTooltip();
                if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.ReloadUI();
            };
            menu.Items.Add(notesBarItem);
            menu.Items.Add("表盘设置...", null, delegate { OpenSettings(0); });
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem pin = new ToolStripMenuItem("固定到桌面（不遮挡其他窗口）");
            pin.Checked = S.PinToDesktop;
            pin.Click += delegate
            {
                S.PinToDesktop = !S.PinToDesktop;
                ApplyDesktopPinAll();
                ApplyQuickChange();
            };
            menu.Items.Add(pin);

            ToolStripMenuItem sec = new ToolStripMenuItem("显示秒针");
            sec.Checked = S.ShowSecond;
            sec.Click += delegate
            {
                S.ShowSecond = !S.ShowSecond;
                ApplyQuickChange();
            };
            menu.Items.Add(sec);

            ToolStripMenuItem date = new ToolStripMenuItem("显示日期");
            date.Checked = S.ShowDate;
            date.Click += delegate
            {
                S.ShowDate = !S.ShowDate;
                ApplyQuickChange();
            };
            menu.Items.Add(date);

            ToolStripMenuItem lockPos = new ToolStripMenuItem("锁定表盘位置");
            lockPos.Checked = S.LockPosition;
            lockPos.Click += delegate
            {
                S.LockPosition = !S.LockPosition;
                ApplyQuickChange();
            };
            menu.Items.Add(lockPos);

            ToolStripMenuItem lockNotes = new ToolStripMenuItem("锁定便签位置");
            lockNotes.Checked = S.LockNotesPosition;
            lockNotes.Click += delegate
            {
                S.LockNotesPosition = !S.LockNotesPosition;
                ApplyQuickChange();
            };
            menu.Items.Add(lockNotes);

            menu.Items.Add(new ToolStripSeparator());

            string rem = S.ReminderEnabled
                ? string.Format("{0:00}:{1:00}", S.ReminderHour, S.ReminderMinute)
                : "未启用";
            menu.Items.Add("下班提醒：" + rem, null, delegate { OpenSettings(2); });

            string pwr = S.PowerEnabled
                ? string.Format("{0:00}:{1:00}", S.PowerHour, S.PowerMinute)
                : "未启用";
            menu.Items.Add("定时" + S.PowerAction + "：" + pwr, null, delegate { OpenSettings(3); });

            if (Scheduler.CountdownActive)
            {
                menu.Items.Add("取消当前倒计时", null, delegate { Scheduler.CancelCountdown(); });
            }

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("立即休眠", null, delegate { Scheduler.ManualPower("休眠"); });
            menu.Items.Add("立即睡眠", null, delegate { Scheduler.ManualPower("睡眠"); });
            menu.Items.Add("立即关机...", null, delegate { Scheduler.ManualPower("关机"); });
            menu.Items.Add("立即重启...", null, delegate { Scheduler.ManualPower("重启"); });

            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem auto = new ToolStripMenuItem("开机自动启动");
            auto.Checked = S.StartWithWindows;
            auto.Click += delegate
            {
                S.StartWithWindows = !S.StartWithWindows;
                SetAutostart(S.StartWithWindows, S.StartHidden);
                S.Save();
            };
            menu.Items.Add(auto);

            menu.Items.Add("检查更新…", null, delegate { CheckForUpdates(false); });

            menu.Items.Add("退出", null, delegate { ExitApp(); });
        }

        private void ApplyQuickChange()
        {
            Clock.RefreshClock();
            SaveSoon();
            S.Save();
            RefreshTrayTooltip();
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.ReloadUI();
        }

        public void ApplyDesktopPinAll()
        {
            if (Clock != null && !Clock.IsDisposed) Clock.ApplyDesktopPin();
            if (notesBar != null && !notesBar.IsDisposed) notesBar.ApplyDesktopPin();
        }

        public static void SetAutostart(bool on, bool hidden)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (on)
                    {
                        string cmd = "\"" + Application.ExecutablePath + "\"" + (hidden ? " --hidden" : "");
                        k.SetValue("BiaoPanClock", cmd, RegistryValueKind.String);
                    }
                    else
                    {
                        if (k.GetValue("BiaoPanClock") != null) k.DeleteValue("BiaoPanClock", false);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("写入开机自启失败：" + ex.Message, "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public void ShowClock()
        {
            Clock.Show();
            if (Clock.WindowState == FormWindowState.Minimized) Clock.WindowState = FormWindowState.Normal;
            Clock.RefreshClock();
            Clock.ApplyDesktopPin();
        }

        public void ToggleClock()
        {
            if (Clock.Visible)
            {
                Clock.Hide();
            }
            else
            {
                ShowClock();
            }
        }

        public void OpenSettings()
        {
            OpenSettings(0);
        }

        public void OpenSettings(int tab)
        {
            if (settingsForm == null || settingsForm.IsDisposed)
            {
                settingsForm = new SettingsForm(S, this);
                settingsForm.FormClosed += delegate
                {
                    settingsForm = null;
                };
                settingsForm.Show();
            }
            else
            {
                settingsForm.Activate();
            }
            settingsForm.SelectTab(tab);
        }

        public void OpenNotes()
        {
            if (notesForm == null || notesForm.IsDisposed)
            {
                notesForm = new NotesForm(S, delegate
                {
                    S.Save();
                    if (notesBar != null && !notesBar.IsDisposed) notesBar.Invalidate();
                }, delegate { OpenSettings(0); });
                notesForm.NotesChanged += delegate { OnNotesDataChanged(notesForm); };
                notesForm.Show();
            }
            else
            {
                notesForm.Show();
                if (notesForm.WindowState == FormWindowState.Minimized) notesForm.WindowState = FormWindowState.Normal;
            }
            notesForm.BringToFront();
            notesForm.Activate();
        }

        public void OpenNotesAdd()
        {
            OpenNotes();
            if (notesForm != null && !notesForm.IsDisposed) notesForm.ShowAndAdd();
        }

        public void OpenNotesBar()
        {
            if (notesBar == null || notesBar.IsDisposed)
            {
                notesBar = new NotesBarForm(S, delegate { S.Save(); });
                notesBar.OpenFull = delegate { OpenNotes(); };
                notesBar.AddNew = delegate { OpenNotesAdd(); };
                notesBar.Changed += delegate { OnNotesDataChanged(notesBar); };
                notesBar.Show();
            }
            else
            {
                notesBar.Reload();
                notesBar.Show();
            }
            notesBar.BringToFront();
        }

        public void HideNotesBar()
        {
            if (notesBar != null && !notesBar.IsDisposed) notesBar.Hide();
        }

        public void OnNotesSettingChanged()
        {
            S.Save();
            if (S.ShowNotesBar) OpenNotesBar(); else HideNotesBar();
            RefreshTrayTooltip();
        }

        private void OnNotesDataChanged(object source)
        {
            // 跨窗口刷新改为异步延后（30ms），避免在保存/鼠标事件栈内重入导致崩溃
            if (!ReferenceEquals(source, notesForm) && notesForm != null && !notesForm.IsDisposed) notesDirtyForm = true;
            if (!ReferenceEquals(source, notesBar) && notesBar != null && !notesBar.IsDisposed) notesDirtyBar = true;
            if (notesSyncTimer == null)
            {
                notesSyncTimer = new Timer();
                notesSyncTimer.Interval = 30;
                notesSyncTimer.Tick += delegate
                {
                    notesSyncTimer.Stop();
                    try
                    {
                        if (notesDirtyForm && notesForm != null && !notesForm.IsDisposed)
                        {
                            notesDirtyForm = false;
                            notesForm.ReloadFromStore();
                        }
                        if (notesDirtyBar && notesBar != null && !notesBar.IsDisposed)
                        {
                            notesDirtyBar = false;
                            notesBar.Reload();
                        }
                        RefreshTrayTooltip();
                    }
                    catch (Exception ex)
                    {
                        Program.LogError("SyncNotesViews", ex);
                    }
                };
            }
            notesSyncTimer.Stop();
            notesSyncTimer.Start();
        }

        public void OnSettingsChanged()
        {
            ApplyDesktopPinAll();
            Clock.RefreshClock();
            SaveSoon();
            RefreshTrayTooltip();
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.RefreshStatus();
        }

        private void RefreshTrayTooltip()
        {
            try
            {
                string t = "表盘时钟";
                int pending = NoteStore.CountPending();
                if (pending > 0) t += " · 待办 " + pending;
                if (S.ReminderEnabled)
                    t += " · 提醒 " + string.Format("{0:00}:{1:00}", S.ReminderHour, S.ReminderMinute);
                if (S.PowerEnabled)
                    t += " · " + S.PowerAction + " " + string.Format("{0:00}:{1:00}", S.PowerHour, S.PowerMinute);
                if (t.Length > 60) t = t.Substring(0, 60);
                Tray.Text = t;
            }
            catch { }
        }

        public void SaveSoon()
        {
            if (saveTimer == null) return;
            saveTimer.Stop();
            saveTimer.Start();
        }

        public void Balloon(string title, string text)
        {
            try
            {
                if (Tray != null && Tray.Visible) Tray.ShowBalloonTip(10000, title, text, ToolTipIcon.Info);
            }
            catch { }
        }

        // ---------- 托盘图标 ----------
        public void UpdateTrayIcon(DateTime now)
        {
            try
            {
                Icon icon = MakeTrayIcon(now);
                Icon old = Tray.Icon;
                Tray.Icon = icon;
                if (old != null) old.Dispose();
            }
            catch (Exception ex)
            {
                Program.LogError("UpdateTrayIcon", ex);
            }
        }

        private static Icon MakeTrayIcon(DateTime now)
        {
            int sz = 32;
            using (Bitmap bmp = new Bitmap(sz, sz, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    // 蓝色圆角底
                    float m = 0.6f;
                    RectangleF rect = new RectangleF(m, m, sz - 2 * m, sz - 2 * m);
                    using (GraphicsPath path = U.Rounded(rect, sz * 0.235f))
                    using (LinearGradientBrush bg = new LinearGradientBrush(rect,
                        Color.FromArgb(255, 99, 158, 255), Color.FromArgb(255, 38, 84, 191), 90f))
                    {
                        g.FillPath(bg, path);
                    }

                    // 白色表盘
                    float cx = sz / 2f, cy = sz / 2f, R = sz * 0.335f;
                    using (SolidBrush w = new SolidBrush(Color.White))
                        g.FillEllipse(w, cx - R, cy - R, R * 2f, R * 2f);

                    float hourAng = (now.Hour % 12 + now.Minute / 60f) * 30f;
                    float minAng = (now.Minute + now.Second / 60f) * 6f;
                    Color hand = Color.FromArgb(255, 23, 32, 48);
                    Color sec = Color.FromArgb(255, 225, 29, 72);

                    using (Pen pen = new Pen(hand, 2.4f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        DrawSpinLine(g, pen, cx, cy, hourAng, R * 0.50f, 0.6f);
                        DrawSpinLine(g, pen, cx, cy, minAng, R * 0.76f, 0.6f);
                    }
                    using (Pen pen = new Pen(sec, 0.9f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        DrawSpinLine(g, pen, cx, cy, now.Second * 6f, R * 0.86f, R * 0.14f);
                    }
                    using (SolidBrush hb = new SolidBrush(hand))
                        g.FillEllipse(hb, cx - 1.5f, cy - 1.5f, 3f, 3f);
                }

                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(h);
                }
            }
        }

        private static void DrawSpinLine(Graphics g, Pen pen, float cx, float cy, float angleDeg, float tipLen, float tailLen)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(angleDeg);
            g.DrawLine(pen, 0f, tailLen, 0f, -tipLen);
            g.Restore(st);
        }

        // ---------- 电源操作 ----------
        public void ManualPower(string action)
        {
            string ask;
            if (action == "关机" || action == "重启")
                ask = "确定立即" + action + "吗？\r\n\r\n未保存的工作请先保存。";
            else if (action == "休眠")
                ask = "确定立即进入休眠吗？";
            else
                ask = "确定立即进入睡眠吗？";

            if (MessageBox.Show(ask, "表盘时钟", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                ExecutePower(action);
            }
        }

        public void ExecutePower(string action)
        {
            if (Environment.GetEnvironmentVariable("BIAOPAN_TEST") == "1")
            {
                Program.LogDebug("TESTPOWER action=" + action);
                MessageBox.Show("（测试模式）本应执行：" + action + "。", "表盘时钟",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                if (action == "关机") RunTool("shutdown.exe", "/s /t 0");
                else if (action == "重启") RunTool("shutdown.exe", "/r /t 0");
                else if (action == "休眠") Hibernate();
                else if (action == "睡眠") SleepNow();
            }
            catch (Exception ex)
            {
                MessageBox.Show("执行失败：" + ex.Message, "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void RunTool(string exe, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            using (Process p = Process.Start(psi))
            {
                p.WaitForExit(5000);
            }
        }

        private static void Hibernate()
        {
            ProcessStartInfo psi = new ProcessStartInfo("shutdown.exe", "/h");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                p.WaitForExit(5000);
                if (p.ExitCode != 0)
                {
                    MessageBox.Show("休眠失败（错误码 " + p.ExitCode + "）。\r\n\r\n可能是系统未启用休眠：\r\n控制面板 → 电源选项 → 选择电源按钮的功能 → 更改当前不可用的设置 → 勾选「休眠」。",
                        "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private static void SleepNow()
        {
            SetSuspendState(false, false, false);
        }

        // ---------- 检查更新 ----------
        public void CheckForUpdates(bool silent)
        {
            if (updatePollTimer != null) return;
            pendingUpdate = null;
            pendingError = null;
            updatePollTimer = new Timer();
            updatePollTimer.Interval = 200;
            updatePollTimer.Tick += delegate
            {
                if (pendingUpdate == null && pendingError == null) return;
                updatePollTimer.Stop();
                updatePollTimer.Dispose();
                updatePollTimer = null;
                UpdateInfo info = pendingUpdate;
                string err = pendingError;

                try
                {
                    S.LastUpdateCheck = DateTime.Now.ToString("yyyyMMdd");
                    S.Save();
                }
                catch { }

                if (err != null)
                {
                    if (!silent)
                        MessageBox.Show("检查更新失败：" + err, "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (info != null && info.IsNewerThanCurrent())
                {
                    if (silent)
                    {
                        if (S.LastNotifiedVersion != info.Tag)
                        {
                            S.LastNotifiedVersion = info.Tag;
                            try { S.Save(); } catch { }
                            Balloon("发现新版本 " + info.Tag, "右键托盘图标 →「检查更新…」即可更新。");
                        }
                    }
                    else
                    {
                        DialogResult r = MessageBox.Show(
                            "发现新版本 " + info.Tag + "（当前 v" + Program.AppVersion + "）。\r\n\r\n是否下载并安装？",
                            "检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (r == DialogResult.Yes) DownloadAndInstall(info);
                    }
                }
                else if (!silent)
                {
                    MessageBox.Show("当前已是最新版本（v" + Program.AppVersion + "）。",
                        "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            updatePollTimer.Start();

            UpdateChecker.CheckAsync(
                delegate(UpdateInfo i) { pendingUpdate = i; },
                delegate(string e) { pendingError = e; });
        }

        private void DownloadAndInstall(UpdateInfo info)
        {
            if (string.IsNullOrEmpty(info.AssetUrl))
            {
                MessageBox.Show("该版本没有提供安装包，请稍后再试。", "检查更新",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            using (UpdateDownloadForm dlg = new UpdateDownloadForm(info))
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                try { S.Save(); } catch { }
                try
                {
                    Process.Start(new ProcessStartInfo(dlg.InstallerPath, "--install --run")
                    {
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show("启动安装程序失败：" + ex.Message, "表盘时钟",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                Environment.Exit(0);
            }
        }

        public void ExitApp()
        {
            if (exiting) return;
            exiting = true;
            try { Clock.SaveBoundsNow(); } catch { }
            try { if (notesForm != null && !notesForm.IsDisposed) notesForm.SavePosition(); } catch { }
            try { if (notesBar != null && !notesBar.IsDisposed) notesBar.SavePosition(); } catch { }
            S.Save();
            if (Tray != null)
            {
                Tray.Visible = false;
                Tray.Dispose();
            }
            if (Scheduler != null) Scheduler.Dispose();
            if (saveTimer != null) saveTimer.Dispose();
            if (bootTimer != null) bootTimer.Dispose();
            if (notesForm != null && !notesForm.IsDisposed) notesForm.Dispose();
            if (notesBar != null && !notesBar.IsDisposed) notesBar.Dispose();
            if (notesSyncTimer != null) notesSyncTimer.Dispose();
            Clock.Dispose();
            ExitThread();
        }
    }

    // ------------------------------------------------------------
    //  调度：下班提醒 + 定时电源
    // ------------------------------------------------------------
    public class Scheduler : IDisposable
    {
        private readonly TrayApp app;
        private readonly Timer timer;
        private readonly HashSet<string> fired = new HashSet<string>();
        private ReminderForm reminderForm;
        private CountdownForm countdown;
        private DateTime? snoozeAt;
        private string lastNoteMinute = "";

        public Scheduler(TrayApp app)
        {
            this.app = app;
            timer = new Timer();
            timer.Interval = 1000;
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        public bool CountdownActive
        {
            get { return countdown != null && !countdown.IsDisposed; }
        }

        public void Dispose()
        {
            if (timer != null) timer.Dispose();
        }

        private void Tick()
        {
            try
            {
                TickCore();
            }
            catch (Exception ex)
            {
                Program.LogError("Scheduler.Tick", ex);
            }
        }

        private void TickCore()
        {
            DateTime now = DateTime.Now;
            Settings s = app.S;

            if (now.Second % 15 == 0) app.UpdateTrayIcon(now);

            if (s.ReminderEnabled)
            {
                DateTime main = SafeTime(now, s.ReminderHour, s.ReminderMinute);
                if (s.ReminderAdvance > 0)
                {
                    DateTime adv = main.AddMinutes(-s.ReminderAdvance);
                    if (Due(now, adv) && Mark("ra" + now.ToString("yyyyMMdd")))
                        FireReminder(true, main);
                }
                if (Due(now, main) && Mark("rm" + now.ToString("yyyyMMdd")))
                    FireReminder(false, main);
            }

            if (snoozeAt.HasValue && now >= snoozeAt.Value)
            {
                snoozeAt = null;
                FireReminder(false, null);
            }

            if (s.PowerEnabled && !CountdownActive)
            {
                DateTime main = SafeTime(now, s.PowerHour, s.PowerMinute);
                if (Due(now, main) && Mark("pw" + now.ToString("yyyyMMdd")))
                    StartCountdown();
            }

            if (s.NoteRemindEnabled)
            {
                string minuteKey = now.ToString("yyyyMMddHHmm");
                if (minuteKey != lastNoteMinute)
                {
                    lastNoteMinute = minuteKey;
                    string hm = now.ToString("HH:mm");
                    string dueText = null;
                    foreach (NoteItem n in NoteStore.Load())
                    {
                        if (n.Done || string.IsNullOrEmpty(n.Time)) continue;
                        DateTime nd;
                        if (NoteDates.TryParse(n.Due, out nd) && nd.Date != now.Date) continue; // 只在截止日当天提醒
                        if (n.Time == hm && Mark("nt" + n.Id + ":" + minuteKey))
                            dueText = (dueText == null ? "" : dueText + "；") + n.Text;
                    }
                    if (dueText != null)
                    {
                        app.Balloon("待办提醒", dueText);
                        try { SystemSounds.Asterisk.Play(); } catch { }
                    }
                }
            }
        }

        private static DateTime SafeTime(DateTime day, int hour, int minute)
        {
            hour = U.Clamp(hour, 0, 23);
            minute = U.Clamp(minute, 0, 59);
            return new DateTime(day.Year, day.Month, day.Day, hour, minute, 0);
        }

        private static bool Due(DateTime now, DateTime target)
        {
            return now >= target && now < target.AddSeconds(120);
        }

        private bool Mark(string key)
        {
            if (fired.Contains(key)) return false;
            fired.Add(key);
            if (fired.Count > 50) fired.Clear();
            return true;
        }

        public void FireReminder(bool advance, DateTime? mainTime)
        {
            Settings s = app.S;
            string title = "下班提醒";
            string msg;
            if (advance && mainTime.HasValue)
            {
                msg = "还有 " + s.ReminderAdvance + " 分钟就到 " + mainTime.Value.ToString("HH:mm") + " 了，准备收尾吧～";
            }
            else
            {
                msg = string.IsNullOrWhiteSpace(s.ReminderText) ? "下班时间到了，记得早点休息～" : s.ReminderText;
            }

            app.Balloon(title, msg);
            try { SystemSounds.Exclamation.Play(); } catch { }
            if (s.ReminderPopup) ShowReminderPopup(title, msg);
        }

        public void ShowTestReminder()
        {
            Settings s = app.S;
            string msg = string.IsNullOrWhiteSpace(s.ReminderText) ? "下班时间到了，记得早点休息～" : s.ReminderText;
            app.Balloon("下班提醒（测试）", msg);
            ShowReminderPopup("下班提醒（测试）", msg);
        }

        private void ShowReminderPopup(string title, string msg)
        {
            if (reminderForm != null && !reminderForm.IsDisposed && reminderForm.Visible)
            {
                reminderForm.SetMessage(msg);
                reminderForm.Activate();
                return;
            }
            reminderForm = new ReminderForm(title, msg);
            reminderForm.SnoozeRequested += delegate
            {
                snoozeAt = DateTime.Now.AddMinutes(10);
                app.Balloon("稍后提醒", "好的，10 分钟后再提醒你。");
            };
            reminderForm.FormClosed += delegate { reminderForm = null; };
            reminderForm.Show();
            reminderForm.Activate();
        }

        private void StartCountdown()
        {
            Settings s = app.S;
            CountdownForm form = new CountdownForm(s.PowerAction, 60);
            countdown = form;
            form.Canceled += delegate
            {
                app.Balloon("已取消", "定时" + s.PowerAction + "已取消，今天不会再触发。");
            };
            form.Expired += delegate
            {
                app.ExecutePower(s.PowerAction);
            };
            form.FormClosed += delegate
            {
                if (countdown == form) countdown = null;
            };
            form.Show();
        }

        public void CancelCountdown()
        {
            if (CountdownActive)
            {
                countdown.Cancel();
            }
            else
            {
                app.Balloon("表盘时钟", "当前没有进行中的倒计时。");
            }
        }

        public void ManualPower(string action)
        {
            app.ManualPower(action);
        }
    }

    // ------------------------------------------------------------
    //  提醒弹窗
    // ------------------------------------------------------------
    public class ReminderForm : Form
    {
        private readonly Label lblMessage;
        public event EventHandler SnoozeRequested;

        public ReminderForm(string title, string message)
        {
            Text = "表盘时钟 · " + title;
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            ClientSize = new Size(470, 240);
            Font = new Font("Microsoft YaHei UI", 9.5f);
            BackColor = Gui.Paper;

            Panel stripe = new Panel();
            stripe.SetBounds(0, 0, 470, 7);
            stripe.BackColor = Gui.Accent;

            Label lblTitle = Gui.Label("下班提醒", Gui.TextPrimary, 15f, true);
            lblTitle.SetBounds(28, 30, 400, 32);

            lblMessage = Gui.Label(message, Gui.TextSecondary, 11f, false);
            lblMessage.SetBounds(28, 72, 414, 76);

            Button snooze = Gui.SecondaryButton("10 分钟后再提醒");
            snooze.SetBounds(28, 180, 156, 36);
            snooze.Click += delegate
            {
                if (SnoozeRequested != null) SnoozeRequested(this, EventArgs.Empty);
                Close();
            };

            Button ok = Gui.PrimaryButton("知道了");
            ok.SetBounds(350, 180, 92, 36);
            ok.Click += delegate { Close(); };

            AcceptButton = ok;
            Controls.Add(stripe);
            Controls.Add(lblTitle);
            Controls.Add(lblMessage);
            Controls.Add(snooze);
            Controls.Add(ok);
            DpiScaling.Apply(this, Program.UiScale);
        }

        public void SetMessage(string m)
        {
            lblMessage.Text = m;
        }
    }

    // ------------------------------------------------------------
    //  定时电源倒计时
    // ------------------------------------------------------------
    public class CountdownForm : Form
    {
        private readonly string action;
        private int remaining;
        private readonly Label lbl;
        private readonly ProgressBar bar;
        private readonly Timer timer;
        private bool finished;

        public event EventHandler Canceled;
        public event EventHandler Expired;

        public CountdownForm(string action, int seconds)
        {
            this.action = action;
            remaining = seconds;

            Text = "表盘时钟 · 定时" + action;
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            ClientSize = new Size(420, 184);
            Font = new Font("Microsoft YaHei UI", 9.5f);
            BackColor = Gui.Paper;

            Panel stripe = new Panel();
            stripe.SetBounds(0, 0, 420, 6);
            stripe.BackColor = Gui.Accent;

            lbl = new Label();
            lbl.SetBounds(24, 26, 372, 34);
            lbl.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            lbl.ForeColor = Gui.TextPrimary;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lbl);

            bar = new ProgressBar();
            bar.SetBounds(24, 70, 372, 14);
            bar.Minimum = 0;
            bar.Maximum = Math.Max(1, seconds);
            bar.Value = seconds;
            Controls.Add(bar);

            Button cancel = Gui.SecondaryButton("取消" + action);
            cancel.SetBounds(306, 112, 90, 34);
            cancel.Click += delegate { Cancel(); };
            Controls.Add(cancel);

            Controls.Add(stripe);

            UpdateText();

            timer = new Timer();
            timer.Interval = 1000;
            timer.Tick += delegate { OnTick(); };
            timer.Start();
            DpiScaling.Apply(this, Program.UiScale);
        }

        private void UpdateText()
        {
            lbl.Text = "将在 " + remaining + " 秒后执行：" + action;
        }

        private void OnTick()
        {
            remaining--;
            if (remaining <= 0)
            {
                timer.Stop();
                finished = true;
                UpdateText();
                if (Expired != null) Expired(this, EventArgs.Empty);
                Close();
                return;
            }
            UpdateText();
            if (remaining <= bar.Maximum) bar.Value = remaining;
        }

        public void Cancel()
        {
            if (finished) return;
            finished = true;
            timer.Stop();
            if (Canceled != null) Canceled(this, EventArgs.Empty);
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!finished)
            {
                finished = true;
                timer.Stop();
                if (Canceled != null) Canceled(this, EventArgs.Empty);
            }
        }
    }

    // ------------------------------------------------------------
    //  更新下载窗口
    // ------------------------------------------------------------
    public class UpdateDownloadForm : Form
    {
        private readonly WebClient wc = new WebClient();
        private readonly Label lbl;
        private readonly ProgressBar bar;
        public string InstallerPath = "";

        public UpdateDownloadForm(UpdateInfo info)
        {
            Text = "下载更新";
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            ClientSize = new Size(420, 176);
            Font = new Font("Microsoft YaHei UI", 9.5f);
            BackColor = Gui.Paper;

            lbl = new Label();
            lbl.SetBounds(24, 26, 372, 24);
            lbl.Text = "正在下载新版本 " + info.Tag + "…";
            lbl.ForeColor = Gui.TextPrimary;
            Controls.Add(lbl);

            bar = new ProgressBar();
            bar.SetBounds(24, 62, 372, 16);
            bar.Minimum = 0;
            bar.Maximum = 100;
            Controls.Add(bar);

            Button cancel = Gui.SecondaryButton("取消");
            cancel.SetBounds(306, 104, 90, 34);
            cancel.Click += delegate
            {
                try { wc.CancelAsync(); } catch { }
                Close();
            };
            Controls.Add(cancel);

            InstallerPath = Path.Combine(Path.GetTempPath(),
                "BiaoPanClockSetup-" + SafeName(info.Tag) + ".exe");

            try
            {
                wc.Headers.Add("User-Agent", "BiaoPanClock/" + Program.AppVersion);
                wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
                {
                    if (e.TotalBytesToReceive > 0)
                    {
                        int p = e.ProgressPercentage;
                        if (p < 0) p = 0;
                        if (p > 100) p = 100;
                        bar.Value = p;
                    }
                    lbl.Text = "正在下载新版本 " + info.Tag + "… " + e.ProgressPercentage + "%";
                };
                wc.DownloadFileCompleted += delegate(object s, System.ComponentModel.AsyncCompletedEventArgs e)
                {
                    if (e.Cancelled) return;
                    if (e.Error != null)
                    {
                        MessageBox.Show("下载失败：" + e.Error.Message, "检查更新",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        DialogResult = DialogResult.Cancel;
                        Close();
                        return;
                    }
                    if (!File.Exists(InstallerPath) || new FileInfo(InstallerPath).Length < 102400)
                    {
                        MessageBox.Show("下载的安装包无效，请稍后再试。", "检查更新",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        DialogResult = DialogResult.Cancel;
                        Close();
                        return;
                    }
                    DialogResult = DialogResult.OK;
                    Close();
                };
                wc.DownloadFileAsync(new Uri(info.AssetUrl), InstallerPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show("下载失败：" + ex.Message, "检查更新",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
            }

            DpiScaling.Apply(this, Program.UiScale);
        }

        private static string SafeName(string s)
        {
            StringBuilder sb = new StringBuilder();
            if (s != null)
            {
                foreach (char c in s)
                {
                    if (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_') sb.Append(c);
                }
            }
            return sb.Length == 0 ? "latest" : sb.ToString();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try { wc.CancelAsync(); } catch { }
            base.OnFormClosing(e);
        }
    }
}
