// ============================================================
//  表盘时钟 安装程序 / 卸载程序
//  · 把内嵌的 表盘时钟.exe 安装到 %LOCALAPPDATA%\Programs\BiaoPanClock
//  · 自动创建桌面与开始菜单快捷方式
//  · 写入卸载信息（设置 → 应用 中可卸载）
//  · 支持静默安装：--install    静默卸载：--uninstall --silent
//  编译：csc /target:winexe /codepage:65001 /win32icon:app.ico
//        /resource:表盘时钟.exe,app.exe /resource:...exe.config,app.exe.config
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BiaoPanSetup
{
    internal static class Program
    {
        public static float UiScale = 1f;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                UiScale = Math.Max(1f, Math.Min(3f, GetDpiForSystem() / 96f));
            }
            catch { UiScale = 1f; }

            bool silent = HasArg(args, "--silent");
            bool install = HasArg(args, "--install");
            bool uninstall = HasArg(args, "--uninstall");
            bool isUninstaller = string.Equals(
                Path.GetFileNameWithoutExtension(Application.ExecutablePath), "Uninstall",
                StringComparison.OrdinalIgnoreCase);

            if (uninstall || (isUninstaller && !install))
            {
                Uninstaller.Run(silent);
                return;
            }

            if (install)
            {
                try
                {
                    Installer.Run(delegate(string msg, int pct) { }, true);
                }
                catch { }
                if (HasArg(args, "--run"))
                {
                    try { Process.Start(Paths.InstalledExe); } catch { }
                }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }

        private static bool HasArg(string[] args, string name)
        {
            foreach (string a in args)
            {
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    internal static class Paths
    {
        public const string RunValueName = "BiaoPanClock";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BiaoPanClock";

        public static string InstallDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    @"Programs\BiaoPanClock");
            }
        }

        public static string InstalledExe
        {
            get { return Path.Combine(InstallDir, "表盘时钟.exe"); }
        }

        public static string InstalledConfig
        {
            get { return Path.Combine(InstallDir, "表盘时钟.exe.config"); }
        }

        public static string UninstallerExe
        {
            get { return Path.Combine(InstallDir, "Uninstall.exe"); }
        }

        public static string DesktopLnk
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "表盘时钟.lnk"); }
        }

        public static string StartMenuLnk
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "表盘时钟.lnk"); }
        }

        public static string SettingsDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BiaoPanClock");
            }
        }
    }

    public static class Installer
    {
        public static void Run(Action<string, int> progress, bool silent)
        {
            KillInstances(silent);

            progress("正在创建安装目录…", 10);
            Directory.CreateDirectory(Paths.InstallDir);

            progress("正在复制程序文件…", 30);
            WriteResource("app.exe", Paths.InstalledExe);

            progress("正在写入配置文件…", 50);
            WriteResource("app.exe.config", Paths.InstalledConfig);

            progress("正在创建卸载程序…", 62);
            try
            {
                if (!string.Equals(Path.GetFullPath(Application.ExecutablePath),
                                   Path.GetFullPath(Paths.UninstallerExe), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(Application.ExecutablePath, Paths.UninstallerExe, true);
                }
            }
            catch { }

            progress("正在创建快捷方式…", 78);
            Shortcut.Create(Paths.DesktopLnk, Paths.InstalledExe, "", Paths.InstallDir,
                            Paths.InstalledExe, "表盘时钟 - 悬浮圆形桌面钟表");
            Shortcut.Create(Paths.StartMenuLnk, Paths.InstalledExe, "", Paths.InstallDir,
                            Paths.InstalledExe, "表盘时钟 - 悬浮圆形桌面钟表");

            progress("正在写入注册信息…", 92);
            UpdateAutostart();
            WriteUninstallKey();

            progress("安装完成", 100);
        }

        private static void WriteResource(string name, string destPath)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) throw new Exception("安装包缺少文件：" + name);
                using (FileStream fs = new FileStream(destPath, FileMode.Create, FileAccess.Write))
                {
                    byte[] buf = new byte[65536];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                }
            }
        }

        private static void KillInstances(bool silent)
        {
            bool found = false;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.ProcessName == "表盘时钟") { found = true; break; }
                }
                catch { }
            }
            if (!found) return;

            if (!silent)
            {
                DialogResult r = MessageBox.Show(
                    "检测到表盘时钟正在运行，安装前需要先关闭它。\r\n\r\n是否关闭并继续安装？",
                    "表盘时钟 安装程序", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) throw new OperationCanceledException();
            }
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.ProcessName == "表盘时钟")
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch { }
            }
            System.Threading.Thread.Sleep(300);
        }

        private static void UpdateAutostart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k == null) return;
                    object v = k.GetValue(Paths.RunValueName);
                    if (v == null) return;
                    string old = v.ToString();
                    bool hidden = old.IndexOf("--hidden", StringComparison.OrdinalIgnoreCase) >= 0;
                    k.SetValue(Paths.RunValueName,
                        "\"" + Paths.InstalledExe + "\"" + (hidden ? " --hidden" : ""),
                        RegistryValueKind.String);
                }
            }
            catch { }
        }

        private static void WriteUninstallKey()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Paths.UninstallKey))
                {
                    k.SetValue("DisplayName", "表盘时钟", RegistryValueKind.String);
                    k.SetValue("DisplayVersion", "1.4.0", RegistryValueKind.String);
                    k.SetValue("Publisher", "表盘时钟", RegistryValueKind.String);
                    k.SetValue("InstallLocation", Paths.InstallDir, RegistryValueKind.String);
                    k.SetValue("DisplayIcon", Paths.InstalledExe + ",0", RegistryValueKind.String);
                    k.SetValue("UninstallString", "\"" + Paths.UninstallerExe + "\" --uninstall", RegistryValueKind.String);
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    try
                    {
                        long bytes = DirSize(Paths.InstallDir);
                        k.SetValue("EstimatedSize", (int)(bytes / 1024), RegistryValueKind.DWord);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static long DirSize(string dir)
        {
            long total = 0;
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; } catch { }
            }
            return total;
        }
    }

    public static class Uninstaller
    {
        public static void Run(bool silent)
        {
            string dir = Paths.InstallDir;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Paths.UninstallKey))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("InstallLocation");
                        if (v != null && Directory.Exists(v.ToString())) dir = v.ToString();
                    }
                }
            }
            catch { }

            if (!silent)
            {
                DialogResult r = MessageBox.Show(
                    "确定要卸载「表盘时钟」吗？\r\n\r\n程序文件、桌面和开始菜单快捷方式将被删除。",
                    "卸载表盘时钟", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }

            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.ProcessName == "表盘时钟")
                        {
                            p.Kill();
                            p.WaitForExit(3000);
                        }
                    }
                    catch { }
                }
            }
            catch { }
            System.Threading.Thread.Sleep(300);

            try { File.Delete(Paths.DesktopLnk); } catch { }
            try { File.Delete(Paths.StartMenuLnk); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Paths.UninstallKey, false); } catch { }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k != null) k.DeleteValue(Paths.RunValueName, false);
                }
            }
            catch { }

            if (!silent)
            {
                DialogResult r = MessageBox.Show(
                    "是否同时删除个人设置（颜色、提醒、自定义图片等）？\r\n\r\n选择「否」将保留设置，重新安装后仍可使用。",
                    "卸载表盘时钟", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes)
                {
                    try { Directory.Delete(Paths.SettingsDir, true); } catch { }
                }
            }

            bool selfInDir = string.Equals(
                Path.GetFullPath(Application.ExecutablePath).Substring(0,
                    Math.Max(0, Path.GetFullPath(Application.ExecutablePath).LastIndexOf('\\'))),
                Path.GetFullPath(dir).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);

            try
            {
                if (selfInDir)
                {
                    string args = "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + Application.ExecutablePath +
                                  "\" & rmdir /s /q \"" + dir + "\"";
                    Process.Start(new ProcessStartInfo("cmd.exe", args)
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        WindowStyle = ProcessWindowStyle.Hidden
                    });
                }
                else
                {
                    try { File.Delete(Path.Combine(dir, "表盘时钟.exe")); } catch { }
                    try { File.Delete(Path.Combine(dir, "表盘时钟.exe.config")); } catch { }
                    try { File.Delete(Path.Combine(dir, "Uninstall.exe")); } catch { }
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
            catch { }

            if (!silent)
            {
                MessageBox.Show("卸载完成。", "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    public static class Shortcut
    {
        public static void Create(string lnkPath, string target, string arguments, string workDir, string iconPath, string desc)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new Exception("无法创建快捷方式（WScript.Shell 不可用）");
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null,
                    shell, new object[] { lnkPath });
                try
                {
                    Type st = sc.GetType();
                    st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                    st.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { arguments ?? "" });
                    st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                    st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { iconPath + ",0" });
                    st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
                    st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                }
                finally
                {
                    Marshal.ReleaseComObject(sc);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(shell);
            }
        }
    }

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

    // 带悬停 / 按压缩放动画的按钮（安装向导用，自包含实现）
    public class AnimBtn : Button
    {
        private readonly Dictionary<string, float> vals = new Dictionary<string, float>();
        private readonly Timer timer;
        private bool hover, down;

        public AnimBtn()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            timer = new Timer();
            timer.Interval = 15;
            timer.Tick += delegate
            {
                bool ch = Step("h", hover && Enabled ? 1f : 0f, 0.28f) | Step("p", down && Enabled ? 1f : 0f, 0.42f);
                if (ch) Invalidate();
                else timer.Stop();
            };
        }

        private float Get(string k) { float v; return vals.TryGetValue(k, out v) ? v : 0f; }
        private bool Step(string k, float target, float speed)
        {
            float cur = Get(k);
            float nx = cur + (target - cur) * speed;
            if (Math.Abs(target - nx) < 0.02f) nx = target;
            if (nx == cur) return false;
            vals[k] = nx;
            return true;
        }
        private void Kick() { if (timer != null && !timer.Enabled) timer.Start(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Kick(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Kick(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Kick(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Kick(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Kick(); }

        private static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(a.A + (int)((b.A - a.A) * t), a.R + (int)((b.R - a.R) * t), a.G + (int)((b.G - a.G) * t), a.B + (int)((b.B - a.B) * t));
        }
        private static Color Dark(Color c, float f) { return Color.FromArgb(c.A, (int)(c.R * (1f - f)), (int)(c.G * (1f - f)), (int)(c.B * (1f - f))); }
        private static GraphicsPath Round(RectangleF r, float rad)
        {
            float w = r.Width, h = r.Height, x = r.X, y = r.Y;
            float d = Math.Min(Math.Min(rad * 2f, w), h);
            GraphicsPath p = new GraphicsPath();
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color canvas = (Parent != null && Parent.BackColor.A == 255) ? Parent.BackColor : Color.FromArgb(251, 250, 247);
            g.Clear(canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float h = Get("h"), pr = Get("p");
            Color baseCol = Enabled ? BackColor : Mix(BackColor, Color.FromArgb(230, 226, 220), 0.6f);
            Color fill = Mix(Mix(baseCol, Dark(baseCol, 0.08f), h), Dark(baseCol, 0.17f), pr);
            float k = Math.Max(1f, Program.UiScale);
            RectangleF r = new RectangleF(1.5f, 1.5f, Width - 3f, Height - 3f);
            float s = 1f + 0.018f * h - 0.075f * pr;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            r = new RectangleF(cx - r.Width * s / 2f, cy - r.Height * s / 2f, r.Width * s, r.Height * s);
            using (GraphicsPath path = Round(r, 9f * k))
            using (SolidBrush b = new SolidBrush(fill))
                g.FillPath(b, path);
            Color tc = Enabled ? ForeColor : Color.FromArgb(150, 144, 136);
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                using (SolidBrush b = new SolidBrush(tc))
                    g.DrawString(Text, Font, b, r, sf);
            }
        }
    }

    public class SetupForm : Form
    {
        private readonly Label lblStatus;
        private readonly ProgressBar bar;
        private readonly Button btnInstall;
        private readonly Button btnExit;
        private readonly CheckBox chkRun;

        public SetupForm()
        {
            Text = "表盘时钟 安装程序";
            try
            {
                Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (appIcon != null) Icon = appIcon;
            }
            catch { }

            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(480, 330);
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Color.FromArgb(251, 250, 247);
            AutoScaleMode = AutoScaleMode.None;

            PictureBox pic = new PictureBox();
            pic.SetBounds(24, 20, 54, 54);
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            try
            {
                using (Icon ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                {
                    if (ico != null) pic.Image = ico.ToBitmap();
                }
            }
            catch { }
            Controls.Add(pic);

            Label title = new Label();
            title.Text = "表盘时钟";
            title.Font = new Font("Microsoft YaHei UI", 17f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(36, 33, 30);
            title.SetBounds(90, 20, 340, 36);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "晨间 · 悬浮桌面钟表 · 安装程序";
            sub.ForeColor = Color.FromArgb(110, 104, 97);
            sub.SetBounds(92, 56, 340, 22);
            Controls.Add(sub);

            Label lp = new Label();
            lp.Text = "安装位置";
            lp.ForeColor = Color.FromArgb(110, 104, 97);
            lp.SetBounds(24, 100, 80, 18);
            Controls.Add(lp);

            Label lblPath = new Label();
            lblPath.Text = Paths.InstallDir;
            lblPath.ForeColor = Color.FromArgb(110, 104, 97);
            lblPath.SetBounds(24, 120, 432, 20);
            lblPath.AutoEllipsis = true;
            Controls.Add(lblPath);

            Label hint = new Label();
            hint.Text = "安装完成后会自动在桌面和开始菜单创建快捷方式。";
            hint.ForeColor = Color.FromArgb(110, 104, 97);
            hint.SetBounds(24, 146, 432, 20);
            Controls.Add(hint);

            chkRun = new CheckBox();
            chkRun.Text = "安装完成后立即运行表盘时钟";
            chkRun.ForeColor = Color.FromArgb(36, 33, 30);
            chkRun.Checked = true;
            chkRun.SetBounds(24, 174, 320, 24);
            Controls.Add(chkRun);

            bar = new ProgressBar();
            bar.SetBounds(24, 212, 432, 14);
            bar.Minimum = 0;
            bar.Maximum = 100;
            Controls.Add(bar);

            lblStatus = new Label();
            lblStatus.Text = "点击「安装」开始。";
            lblStatus.ForeColor = Color.FromArgb(110, 104, 97);
            lblStatus.SetBounds(24, 234, 432, 22);
            lblStatus.AutoEllipsis = true;
            Controls.Add(lblStatus);

            btnInstall = new AnimBtn();
            btnInstall.Text = "安装";
            btnInstall.BackColor = Color.FromArgb(201, 104, 74);
            btnInstall.ForeColor = Color.White;
            btnInstall.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            btnInstall.Cursor = Cursors.Hand;
            btnInstall.SetBounds(258, 272, 124, 38);
            btnInstall.Click += InstallClick;
            Controls.Add(btnInstall);

            btnExit = new AnimBtn();
            btnExit.Text = "退出";
            btnExit.BackColor = Color.FromArgb(240, 234, 226);
            btnExit.ForeColor = Color.FromArgb(74, 68, 62);
            btnExit.Cursor = Cursors.Hand;
            btnExit.SetBounds(394, 272, 62, 38);
            btnExit.Click += delegate { Close(); };
            Controls.Add(btnExit);

            DpiScaling.Apply(this, Program.UiScale);
        }

        private void InstallClick(object sender, EventArgs e)
        {
            btnInstall.Enabled = false;
            btnExit.Enabled = false;
            chkRun.Enabled = false;
            try
            {
                Installer.Run(delegate(string msg, int pct)
                {
                    lblStatus.Text = msg;
                    if (pct < bar.Minimum) pct = bar.Minimum;
                    if (pct > bar.Maximum) pct = bar.Maximum;
                    bar.Value = pct;
                    Application.DoEvents();
                }, false);

                if (chkRun.Checked)
                {
                    try { Process.Start(Paths.InstalledExe); } catch { }
                }
                MessageBox.Show("安装完成！\r\n\r\n已在桌面和开始菜单创建「表盘时钟」快捷方式。",
                    "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (OperationCanceledException)
            {
                lblStatus.Text = "已取消安装。";
                btnInstall.Enabled = true;
                btnExit.Enabled = true;
                chkRun.Enabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("安装失败：" + ex.Message, "表盘时钟",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                lblStatus.Text = "安装失败：" + ex.Message;
                btnInstall.Enabled = true;
                btnExit.Enabled = true;
                chkRun.Enabled = true;
            }
        }
    }
}
