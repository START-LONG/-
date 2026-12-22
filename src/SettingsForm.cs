// ============================================================
//  设置窗口（晨间 · Soft Paper 风格）—— 精简为 5 页
//  外观（预设/图片/显示尺寸）· 便签 · 提醒 · 电源 · 启动
// ============================================================
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace BiaoPanClock
{
    // 自绘复选框：与“晨间”陶土色一致的圆角勾选框（悬停 / 按压缩放动画）
    public class MorningCheck : CheckBox
    {
        private readonly AnimMap am = new AnimMap();
        private readonly Timer timer;
        private bool hover;
        private bool down;

        public MorningCheck()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            // 注意：不能设为 Transparent —— 透明父容器(Card)上会模拟出黑色底，直接铺卡片纸色
            BackColor = Gui.Paper;
            ForeColor = Gui.TextPrimary;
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

        private void Kick() { if (timer != null && !timer.Enabled) timer.Start(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Kick(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Kick(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Kick(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Kick(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Kick(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float k = Program.UiScale;
            float h = am.Get("h"), pr = am.Get("p");
            int box = (int)Math.Round(18f * k);
            float y = (Height - box) / 2f;
            RectangleF r0 = new RectangleF(0.5f, y + 0.5f, box - 1f, box - 1f);
            RectangleF r = AnimMap.Scale(r0, 1f + 0.10f * h - 0.16f * pr);
            using (GraphicsPath path = U.Rounded(r, 4.5f * k * Math.Max(0.5f, r.Width / r0.Width)))
            {
                if (Checked)
                {
                    Color fc = Enabled ? U.Mix(U.Mix(Gui.Accent, Gui.AccentDark, h * 0.5f), Gui.AccentDark, pr) : Color.FromArgb(190, 180, 172);
                    using (SolidBrush b = new SolidBrush(fc)) g.FillPath(b, path);
                    using (Pen pen = new Pen(Color.White, 2f * k))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        float bx = r.X, by = r.Y, bs = r.Width;
                        g.DrawLines(pen, new PointF[]
                        {
                            new PointF(bx + bs * 0.24f, by + bs * 0.52f),
                            new PointF(bx + bs * 0.43f, by + bs * 0.70f),
                            new PointF(bx + bs * 0.77f, by + bs * 0.31f)
                        });
                    }
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(U.Mix(Color.FromArgb(240, 251, 250, 247), Gui.AccentLight, h * 0.95f))) g.FillPath(b, path);
                    Color borderC = U.Mix(Color.FromArgb(120, 110, 104, 97), Gui.Accent, Math.Max(h * 0.9f, pr));
                    using (Pen pen = new Pen(borderC, Math.Max(1f, (1.2f + 0.5f * h) * k))) g.DrawPath(pen, path);
                }
            }
            float tx = box + 8f * k;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (SolidBrush tb = new SolidBrush(Enabled ? ForeColor : Color.FromArgb(160, 154, 146)))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                RectangleF tr = new RectangleF(tx, 0, Math.Max(0f, Width - tx - 2f), Height);
                g.DrawString(Text, Font, tb, tr, sf);
            }
        }
    }

    public class SettingsForm : Form
    {
        private readonly Settings S;
        private readonly TrayApp app;
        private readonly Panel contentHost;
        private readonly Panel[] pages = new Panel[5];
        private readonly Button[] navs = new Button[5];

        private PictureBox pboxDialImage;
        private Label lblDialImage;
        private Button btnClearDial;
        private NumericUpDown numSize;
        private CheckBox chkSecond, chkDate, chkPin, chkLock;

        private CheckBox chkNotesBar, chkNoteRemind, chkShowNotes, chkLockNotes;

        private CheckBox chkReminder;
        private DateTimePicker dtpReminder;
        private TextBox txtReminder;

        private CheckBox chkPower;
        private ComboBox cboPowerAction;
        private DateTimePicker dtpPower;
        private Label lblPowerNext;

        private CheckBox chkAuto, chkStartHidden, chkCloseToTray;
        private CheckBox chkAutoUpdate;

        private bool loading = true;
        private int currentPage;

        // 名称, 表盘底色, 刻度, 数字, 指针, 秒针, 中心点, 中心内点, 数字字体
        private static readonly string[][] Presets =
        {
            new string[] { "晨间",     "#FBFAF7", "#6E6861", "#24211E", "#24211E", "#C9684A", "#24211E", "#FBFAF7", "Segoe UI Light" },
            new string[] { "经典黑白", "#FFFFFF", "#111111", "#111111", "#111111", "#D0021B", "#111111", "#FFFFFF", "Segoe UI" },
            new string[] { "暗夜",     "#171B22", "#8B95A3", "#E9EDF3", "#F5F7FA", "#FF4D5E", "#F5F7FA", "#171B22", "Segoe UI" },
            new string[] { "复古",     "#FBF6EC", "#5A4A38", "#42352A", "#42352A", "#B3541E", "#42352A", "#FBF6EC", "Georgia" },
            new string[] { "海军蓝",   "#FFFFFF", "#2F6FED", "#1B3A6B", "#1B3A6B", "#FF5A5F", "#1B3A6B", "#FFFFFF", "Segoe UI" },
            new string[] { "玫瑰金",   "#FFF8F5", "#D8B4A4", "#7C4B3E", "#7C4B3E", "#E06666", "#7C4B3E", "#FFF8F5", "Georgia" }
        };

        public SettingsForm(Settings s, TrayApp app)
        {
            S = s;
            this.app = app;

            Text = "表盘时钟 · 设置";
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            ClientSize = new Size(900, 660);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Gui.PageBg;
            AutoScaleMode = AutoScaleMode.None;

            Panel sidebar = new Panel();
            sidebar.SetBounds(0, 0, 196, 660);
            sidebar.BackColor = Gui.Paper;
            Controls.Add(sidebar);

            Label title = Gui.Label("表盘时钟", Gui.TextPrimary, 17f, true);
            title.SetBounds(24, 28, 150, 38);
            sidebar.Controls.Add(title);

            Label subtitle = Gui.Label("晨间 · 悬浮桌面钟表", Gui.TextSecondary, 8.5f, false);
            subtitle.SetBounds(24, 64, 170, 22);
            sidebar.Controls.Add(subtitle);

            string[] navNames = { "外观", "便签", "提醒", "电源", "启动" };
            for (int i = 0; i < 5; i++)
            {
                AnimButton nav = new AnimButton();
                nav.Text = navNames[i];
                nav.LeftAlign = true;
                nav.TextInset = 18;
                nav.Radius = 10;
                nav.BackColor = Gui.Paper;
                nav.ForeColor = Gui.TextSecondary;
                nav.Font = new Font("Microsoft YaHei UI", 10f);
                nav.Cursor = Cursors.Hand;
                nav.TabStop = false;
                nav.SetBounds(16, 104 + i * 46, 164, 40);
                int idx = i;
                nav.Click += delegate { SelectTab(idx); };
                sidebar.Controls.Add(nav);
                navs[i] = nav;
            }

            Label foot = Gui.Label("设置会自动保存", Color.FromArgb(158, 151, 142), 8f, false);
            foot.SetBounds(24, 620, 160, 20);
            sidebar.Controls.Add(foot);

            Panel divider = new Panel();
            divider.SetBounds(196, 0, 1, 660);
            divider.BackColor = Gui.Border;
            Controls.Add(divider);

            contentHost = new Panel();
            contentHost.SetBounds(197, 0, 703, 660);
            contentHost.BackColor = Gui.PageBg;
            Controls.Add(contentHost);

            for (int i = 0; i < 5; i++)
            {
                Panel page = new Panel();
                page.Bounds = contentHost.ClientRectangle;
                page.AutoScroll = true;
                page.BackColor = Gui.PageBg;
                page.Visible = false;
                contentHost.Controls.Add(page);
                pages[i] = page;
            }

            BuildAppearance(pages[0]);
            BuildNotes(pages[1]);
            BuildReminder(pages[2]);
            BuildPower(pages[3]);
            BuildStartup(pages[4]);

            SyncUI();
            loading = false;
            SelectTab(0);
            RefreshStatus();
            DpiScaling.Apply(this, Program.UiScale);
        }

        // ---------- 页面构建 ----------
        private Card NewCard(Panel page, string title, int y, int h)
        {
            Card c = new Card();
            c.Title = title;
            c.SetBounds(24, y, 656, h);
            page.Controls.Add(c);
            return c;
        }

        private void BuildAppearance(Panel p)
        {
            // 配色预设
            Card cPreset = NewCard(p, "配色方案", 20, 126);
            for (int i = 0; i < Presets.Length; i++)
            {
                string[] pr = Presets[i];
                AnimButton b = new AnimButton();
                b.Text = pr[0];
                b.Radius = 10;
                b.BorderColor = Color.FromArgb(214, 206, 196);
                b.HoverBorderColor = Gui.Accent;
                b.BackColor = U.Col(pr[1], Color.White);
                b.ForeColor = U.Col(pr[3], Color.Black);
                b.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
                b.Cursor = Cursors.Hand;
                b.SetBounds(18 + i * 101, 50, 95, 42);
                int pi = i;
                b.Click += delegate { ApplyPreset(Presets[pi]); };
                cPreset.Controls.Add(b);
            }
            Label presetHint = Gui.Label("一键切换表盘整体风格（颜色与数字字体同步变化）。",
                Color.FromArgb(158, 151, 142), 8f, false);
            presetHint.SetBounds(18, 98, 620, 20);
            cPreset.Controls.Add(presetHint);

            // 表盘图片
            Card cPhoto = NewCard(p, "表盘图片", 158, 122);
            Button btnPick = Gui.SecondaryButton("选择图片…");
            btnPick.SetBounds(18, 50, 124, 34);
            btnPick.Click += delegate { PickDialImage(); };
            cPhoto.Controls.Add(btnPick);

            btnClearDial = Gui.SecondaryButton("清除");
            btnClearDial.SetBounds(152, 50, 88, 34);
            btnClearDial.Click += delegate { ClearDialImage(); };
            cPhoto.Controls.Add(btnClearDial);

            lblDialImage = Gui.Label("未使用自定义图片", Gui.TextSecondary, 8.5f, false);
            lblDialImage.SetBounds(252, 55, 306, 24);
            lblDialImage.AutoEllipsis = true;
            cPhoto.Controls.Add(lblDialImage);

            pboxDialImage = new PictureBox();
            pboxDialImage.SetBounds(572, 40, 64, 64);
            pboxDialImage.SizeMode = PictureBoxSizeMode.Zoom;
            pboxDialImage.BackColor = Gui.Paper;
            pboxDialImage.BorderStyle = BorderStyle.FixedSingle;
            cPhoto.Controls.Add(pboxDialImage);

            Label photoHint = Gui.Label("图片会按圆形裁切并铺满表盘，建议使用正方形图片。",
                Color.FromArgb(158, 151, 142), 8f, false);
            photoHint.SetBounds(18, 94, 540, 20);
            cPhoto.Controls.Add(photoHint);

            // 显示与尺寸
            Card cShow = NewCard(p, "显示与尺寸", 292, 196);
            chkSecond = MakeCheck(cShow, "显示秒针", 18, 48, 112);
            chkDate = MakeCheck(cShow, "显示日期", 150, 48, 112);
            chkPin = MakeCheck(cShow, "固定到桌面", 282, 48, 112);
            chkLock = MakeCheck(cShow, "锁定位置", 414, 48, 112);

            chkSecond.CheckedChanged += delegate { if (loading) return; S.ShowSecond = chkSecond.Checked; Changed(); };
            chkDate.CheckedChanged += delegate { if (loading) return; S.ShowDate = chkDate.Checked; Changed(); };
            chkPin.CheckedChanged += delegate { if (loading) return; S.PinToDesktop = chkPin.Checked; Changed(); };
            chkLock.CheckedChanged += delegate { if (loading) return; S.LockPosition = chkLock.Checked; Changed(); };

            Label lsize = Gui.Label("表盘直径", Gui.TextSecondary, 9f, false);
            lsize.SetBounds(18, 94, 64, 28);
            cShow.Controls.Add(lsize);

            numSize = new NumericUpDown();
            numSize.SetBounds(84, 92, 80, 28);
            numSize.Minimum = 220;
            numSize.Maximum = 1600;
            numSize.Increment = 20;
            numSize.ValueChanged += delegate
            {
                if (loading) return;
                app.Clock.SetDialSize((int)numSize.Value);
            };
            cShow.Controls.Add(numSize);

            Label lhint = Gui.Label("像素 · Ctrl+滚轮 可快速缩放", Color.FromArgb(158, 151, 142), 8f, false);
            lhint.SetBounds(172, 96, 260, 24);
            cShow.Controls.Add(lhint);

            Button reset = Gui.SecondaryButton("恢复默认外观");
            reset.SetBounds(486, 88, 130, 34);
            reset.Click += delegate { ResetAppearance(); };
            cShow.Controls.Add(reset);

            Label tip = Gui.Label("提示：双击表盘打开设置；鼠标移到表盘上，右上角会出现 便签 / 设置 / 隐藏 工具条。\n勾选「固定到桌面」后，表盘与桌面便签条停在桌面层，不会遮挡其他窗口。",
                Color.FromArgb(158, 151, 142), 8f, false);
            tip.SetBounds(18, 144, 620, 36);
            cShow.Controls.Add(tip);
        }

        private void BuildNotes(Panel p)
        {
            Card c1 = NewCard(p, "桌面便签条", 20, 232);

            chkNotesBar = MakeCheck(c1, "在桌面显示便签条（常驻显示未完成便签）", 18, 48, 480);
            chkNotesBar.CheckedChanged += delegate
            {
                if (loading) return;
                S.ShowNotesBar = chkNotesBar.Checked;
                app.OnNotesSettingChanged();
            };

            Label h1 = Gui.Label("便签条常驻桌面：可直接勾选完成、点击打开完整面板、点 + 新建便签。",
                Color.FromArgb(158, 151, 142), 8.5f, false);
            h1.SetBounds(18, 78, 620, 24);
            c1.Controls.Add(h1);

            chkNoteRemind = MakeCheck(c1, "便签到点提醒（按便签上的时间弹出托盘提醒）", 18, 116, 480);
            chkNoteRemind.CheckedChanged += delegate
            {
                if (loading) return;
                S.NoteRemindEnabled = chkNoteRemind.Checked;
                S.Save();
            };

            Label h2 = Gui.Label("双击便签上的时间可修改提醒时间（格式 HH:mm）；已完成的便签不会提醒。",
                Color.FromArgb(158, 151, 142), 8.5f, false);
            h2.SetBounds(18, 146, 620, 24);
            c1.Controls.Add(h2);

            chkLockNotes = MakeCheck(c1, "锁定便签位置（便签条与便签面板不可拖动）", 18, 184, 480);
            chkLockNotes.CheckedChanged += delegate
            {
                if (loading) return;
                S.LockNotesPosition = chkLockNotes.Checked;
                Changed();
            };

            Card c2 = NewCard(p, "完整便签面板", 264, 190);
            chkShowNotes = MakeCheck(c2, "启动时打开完整便签面板", 18, 48, 440);
            chkShowNotes.CheckedChanged += delegate
            {
                if (loading) return;
                S.ShowNotesOnStart = chkShowNotes.Checked;
                S.Save();
            };

            Button btnOpen = Gui.SecondaryButton("打开便签面板");
            btnOpen.SetBounds(18, 86, 132, 34);
            btnOpen.Click += delegate { app.OpenNotes(); };
            c2.Controls.Add(btnOpen);

            Button btnAdd = Gui.PrimaryButton("新建便签");
            btnAdd.SetBounds(162, 86, 112, 34);
            btnAdd.Click += delegate { app.OpenNotesAdd(); };
            c2.Controls.Add(btnAdd);

            Label h3 = Gui.Label("周历里拖动卡片到某天即可改期；双击文字/日期可编辑，点圆点换色，点「优先 / 常规」切优先级。",
                Color.FromArgb(158, 151, 142), 8.5f, false);
            h3.SetBounds(18, 128, 626, 46);
            c2.Controls.Add(h3);
        }

        private void BuildReminder(Panel p)
        {
            Card c = NewCard(p, "下班提醒", 20, 240);

            chkReminder = MakeCheck(c, "启用下班提醒", 18, 48, 300);
            chkReminder.CheckedChanged += delegate
            {
                if (loading) return;
                S.ReminderEnabled = chkReminder.Checked;
                Changed();
            };

            Label l1 = Gui.Label("提醒时间", Gui.TextSecondary, 9f, false);
            l1.SetBounds(18, 88, 70, 28);
            c.Controls.Add(l1);

            dtpReminder = new DateTimePicker();
            dtpReminder.Format = DateTimePickerFormat.Custom;
            dtpReminder.CustomFormat = "HH:mm";
            dtpReminder.ShowUpDown = true;
            dtpReminder.SetBounds(100, 86, 92, 28);
            dtpReminder.ValueChanged += delegate
            {
                if (loading) return;
                S.ReminderHour = dtpReminder.Value.Hour;
                S.ReminderMinute = dtpReminder.Value.Minute;
                Changed();
            };
            c.Controls.Add(dtpReminder);

            Label l4 = Gui.Label("提醒内容", Gui.TextSecondary, 9f, false);
            l4.SetBounds(18, 126, 70, 28);
            c.Controls.Add(l4);

            txtReminder = new TextBox();
            txtReminder.SetBounds(100, 124, 520, 28);
            txtReminder.MaxLength = 120;
            Gui.StyleTextBox(txtReminder);
            txtReminder.TextChanged += delegate
            {
                if (loading) return;
                S.ReminderText = txtReminder.Text;
                Changed();
            };
            c.Controls.Add(txtReminder);

            Button btnTest = Gui.SecondaryButton("立即测试提醒");
            btnTest.SetBounds(100, 166, 140, 34);
            btnTest.Click += delegate { app.Scheduler.ShowTestReminder(); };
            c.Controls.Add(btnTest);

            Label hint = Gui.Label("到点后弹出托盘提醒与提示音；每天触发一次，程序需保持运行（可隐藏在托盘）。",
                Color.FromArgb(158, 151, 142), 8.5f, false);
            hint.SetBounds(18, 210, 620, 22);
            c.Controls.Add(hint);
        }

        private void BuildPower(Panel p)
        {
            Card c = NewCard(p, "定时电源操作（每天）", 20, 236);

            chkPower = MakeCheck(c, "启用定时电源操作", 18, 48, 300);
            chkPower.CheckedChanged += delegate
            {
                if (loading) return;
                S.PowerEnabled = chkPower.Checked;
                Changed();
                RefreshStatus();
            };

            Label l1 = Gui.Label("操作", Gui.TextSecondary, 9f, false);
            l1.SetBounds(18, 88, 40, 28);
            c.Controls.Add(l1);

            cboPowerAction = new ComboBox();
            cboPowerAction.DropDownStyle = ComboBoxStyle.DropDownList;
            cboPowerAction.SetBounds(64, 86, 108, 28);
            cboPowerAction.Items.AddRange(new object[] { "关机", "重启", "休眠", "睡眠" });
            cboPowerAction.SelectedIndexChanged += delegate
            {
                if (loading || cboPowerAction.SelectedItem == null) return;
                S.PowerAction = (string)cboPowerAction.SelectedItem;
                Changed();
                RefreshStatus();
            };
            c.Controls.Add(cboPowerAction);

            Label l2 = Gui.Label("时间", Gui.TextSecondary, 9f, false);
            l2.SetBounds(200, 88, 40, 28);
            c.Controls.Add(l2);

            dtpPower = new DateTimePicker();
            dtpPower.Format = DateTimePickerFormat.Custom;
            dtpPower.CustomFormat = "HH:mm";
            dtpPower.ShowUpDown = true;
            dtpPower.SetBounds(246, 86, 92, 28);
            dtpPower.ValueChanged += delegate
            {
                if (loading) return;
                S.PowerHour = dtpPower.Value.Hour;
                S.PowerMinute = dtpPower.Value.Minute;
                Changed();
                RefreshStatus();
            };
            c.Controls.Add(dtpPower);

            lblPowerNext = Gui.Label("定时未启用", Gui.TextSecondary, 8.5f, false);
            lblPowerNext.SetBounds(18, 128, 600, 24);
            c.Controls.Add(lblPowerNext);

            Button cancel = Gui.SecondaryButton("取消当前倒计时");
            cancel.SetBounds(18, 160, 150, 36);
            cancel.Click += delegate
            {
                app.Scheduler.CancelCountdown();
                RefreshStatus();
            };
            c.Controls.Add(cancel);

            Label note = Gui.Label("到点会先弹出 60 秒倒计时窗口，可随时取消；关机/重启前会再次确认。",
                Color.FromArgb(158, 151, 142), 8.5f, false);
            note.SetBounds(18, 202, 600, 24);
            c.Controls.Add(note);

            Card now = NewCard(p, "立即执行", 272, 118);
            AddActionButton(now, "立即关机", 18, 48, 130, "关机");
            AddActionButton(now, "立即重启", 166, 48, 130, "重启");
            AddActionButton(now, "立即休眠", 314, 48, 130, "休眠");
            AddActionButton(now, "立即睡眠", 462, 48, 130, "睡眠");

            Label lnote = Gui.Label("执行前会弹出确认提示；若休眠不可用，请先在系统电源选项中开启休眠。",
                Color.FromArgb(158, 151, 142), 8.5f, false);
            lnote.SetBounds(18, 90, 620, 22);
            now.Controls.Add(lnote);
        }

        private void BuildStartup(Panel p)
        {
            Card c = NewCard(p, "启动与托盘", 20, 200);

            chkAuto = MakeCheck(c, "开机自动启动（写入当前用户启动项）", 18, 46, 440);
            chkAuto.CheckedChanged += delegate { AutostartChanged(); };

            chkStartHidden = MakeCheck(c, "开机启动时直接隐藏到托盘", 18, 78, 440);
            chkStartHidden.CheckedChanged += delegate { AutostartChanged(); };

            chkCloseToTray = MakeCheck(c, "关闭表盘窗口时隐藏到托盘（而不是退出程序）", 18, 110, 500);
            chkCloseToTray.CheckedChanged += delegate
            {
                if (loading) return;
                S.CloseToTray = chkCloseToTray.Checked;
                S.Save();
            };

            Label lp = Gui.Label("程序路径：" + Application.ExecutablePath, Color.FromArgb(158, 151, 142), 8f, false);
            lp.SetBounds(18, 152, 620, 24);
            lp.AutoEllipsis = true;
            c.Controls.Add(lp);

            Card c2 = NewCard(p, "设置文件", 236, 116);
            Label l2 = Gui.Label(Settings.ConfigPath, Color.FromArgb(158, 151, 142), 8f, false);
            l2.SetBounds(18, 48, 500, 24);
            l2.AutoEllipsis = true;
            c2.Controls.Add(l2);

            Button open = Gui.SecondaryButton("打开所在文件夹");
            open.SetBounds(18, 76, 150, 32);
            open.Click += delegate
            {
                try
                {
                    Directory.CreateDirectory(Settings.ConfigDir);
                    Process.Start("explorer.exe", "\"" + Settings.ConfigDir + "\"");
                }
                catch { }
            };
            c2.Controls.Add(open);

            Card c3 = NewCard(p, "关于与更新", 368, 186);
            Label lv = Gui.Label("当前版本：v" + Program.AppVersion, Gui.TextPrimary, 9.5f, true);
            lv.SetBounds(18, 48, 320, 24);
            c3.Controls.Add(lv);

            Label lr = Gui.Label("项目地址：" + Program.RepoUrl, Color.FromArgb(158, 151, 142), 8f, false);
            lr.SetBounds(18, 74, 520, 22);
            lr.AutoEllipsis = true;
            c3.Controls.Add(lr);

            Button btnCheck = Gui.SecondaryButton("检查更新");
            btnCheck.SetBounds(18, 104, 120, 34);
            btnCheck.Click += delegate { app.CheckForUpdates(false); };
            c3.Controls.Add(btnCheck);

            Button btnRepo = Gui.SecondaryButton("打开项目主页");
            btnRepo.SetBounds(150, 104, 130, 34);
            btnRepo.Click += delegate
            {
                try { Process.Start(Program.RepoUrl); } catch { }
            };
            c3.Controls.Add(btnRepo);

            chkAutoUpdate = MakeCheck(c3, "启动时自动检查更新（每天一次）", 18, 146, 320);
            chkAutoUpdate.CheckedChanged += delegate
            {
                if (loading) return;
                S.AutoCheckUpdates = chkAutoUpdate.Checked;
                S.Save();
            };
        }

        // ---------- 控件助手 ----------
        private CheckBox MakeCheck(Control parent, string text, int x, int y, int w)
        {
            CheckBox c = new MorningCheck();
            c.Text = text;
            c.SetBounds(x, y, w, 24);
            c.ForeColor = Gui.TextPrimary;
            parent.Controls.Add(c);
            return c;
        }

        private void AddActionButton(Control parent, string text, int x, int y, int w, string action)
        {
            Button b = Gui.SecondaryButton(text);
            b.SetBounds(x, y, w, 34);
            b.Click += delegate
            {
                app.Scheduler.ManualPower(action);
                RefreshStatus();
            };
            parent.Controls.Add(b);
        }

        private void ApplyPreset(string[] pr)
        {
            S.DialBg = pr[1];
            S.TickColor = pr[2];
            S.NumberColor = pr[3];
            S.HandColor = pr[4];
            S.SecondColor = pr[5];
            S.HubColor = pr[6];
            S.HubInnerColor = pr[7];
            if (pr.Length > 8 && !string.IsNullOrEmpty(pr[8])) S.FontFamily = pr[8];
            SyncUI();
            Changed();
        }

        private void AutostartChanged()
        {
            if (loading) return;
            S.StartWithWindows = chkAuto.Checked;
            S.StartHidden = chkStartHidden.Checked;
            TrayApp.SetAutostart(S.StartWithWindows, S.StartHidden);
            S.Save();
        }

        private void Changed()
        {
            if (loading) return;
            app.OnSettingsChanged();
        }

        private void PickDialImage()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择表盘图片";
                dlg.Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (Image probe = Image.FromFile(dlg.FileName)) { }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("无法读取该图片：" + ex.Message, "表盘时钟", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                S.DialImage = dlg.FileName;
                Changed();
                UpdateDialImageUI();
            }
        }

        private void ClearDialImage()
        {
            if (string.IsNullOrEmpty(S.DialImage)) return;
            S.DialImage = "";
            Changed();
            UpdateDialImageUI();
        }

        private void UpdateDialImageUI()
        {
            if (btnClearDial == null || lblDialImage == null || pboxDialImage == null) return;
            bool has = !string.IsNullOrEmpty(S.DialImage) && File.Exists(S.DialImage);
            if (!has)
            {
                lblDialImage.Text = "未使用自定义图片";
                btnClearDial.Enabled = false;
                try
                {
                    if (pboxDialImage.Image != null)
                    {
                        pboxDialImage.Image.Dispose();
                        pboxDialImage.Image = null;
                    }
                }
                catch { }
                return;
            }
            lblDialImage.Text = Path.GetFileName(S.DialImage);
            btnClearDial.Enabled = true;
            try
            {
                using (Image tmp = Image.FromFile(S.DialImage))
                {
                    if (pboxDialImage.Image != null) pboxDialImage.Image.Dispose();
                    pboxDialImage.Image = new Bitmap(tmp);
                }
            }
            catch
            {
                pboxDialImage.Image = null;
            }
        }

        public void ResetAppearance()
        {
            Settings d = new Settings();
            S.DialBg = d.DialBg;
            S.TickColor = d.TickColor;
            S.NumberColor = d.NumberColor;
            S.HandColor = d.HandColor;
            S.SecondColor = d.SecondColor;
            S.HubColor = d.HubColor;
            S.HubInnerColor = d.HubInnerColor;
            S.Labels = d.Labels;
            S.FontFamily = d.FontFamily;
            S.NumberScale = d.NumberScale;
            S.ShowNumbers = d.ShowNumbers;
            S.ShowSecond = d.ShowSecond;
            S.Smooth = d.Smooth;
            S.HandShadow = d.HandShadow;
            S.ShowDate = d.ShowDate;
            S.DateScale = d.DateScale;
            S.DateFontFamily = d.DateFontFamily;
            S.DateColor = d.DateColor;
            S.DialImage = "";
            S.AlwaysOnTop = d.AlwaysOnTop;
            S.PinToDesktop = d.PinToDesktop;
            S.LockPosition = d.LockPosition;
            SyncUI();
            Changed();
        }

        // ---------- 页面切换 ----------
        public void SelectTab(int index)
        {
            if (index < 0 || index > 4) index = 0;
            currentPage = index;
            for (int i = 0; i < 5; i++)
            {
                bool on = (i == index);
                pages[i].Visible = on;
                navs[i].BackColor = on ? Gui.AccentLight : Gui.Paper;
                navs[i].ForeColor = on ? Gui.Accent : Gui.TextSecondary;
                navs[i].Font = new Font("Microsoft YaHei UI", 10f, on ? FontStyle.Bold : FontStyle.Regular);
            }
            RefreshStatus();
        }

        // ---------- 数据同步 ----------
        private void SyncUI()
        {
            loading = true;
            try
            {
                chkSecond.Checked = S.ShowSecond;
                chkDate.Checked = S.ShowDate;
                chkPin.Checked = S.PinToDesktop;
                chkLock.Checked = S.LockPosition;

                int size = S.WinW > 0 ? S.WinW : (int)(540 * Program.UiScale);
                numSize.Value = U.Clamp(size, (int)numSize.Minimum, (int)numSize.Maximum);
                UpdateDialImageUI();

                chkNotesBar.Checked = S.ShowNotesBar;
                chkNoteRemind.Checked = S.NoteRemindEnabled;
                chkShowNotes.Checked = S.ShowNotesOnStart;
                chkLockNotes.Checked = S.LockNotesPosition;

                chkReminder.Checked = S.ReminderEnabled;
                dtpReminder.Value = DateTime.Today.AddHours(U.Clamp(S.ReminderHour, 0, 23)).AddMinutes(U.Clamp(S.ReminderMinute, 0, 59));
                txtReminder.Text = S.ReminderText == null ? "" : S.ReminderText;

                chkPower.Checked = S.PowerEnabled;
                int ai = cboPowerAction.FindStringExact(S.PowerAction);
                cboPowerAction.SelectedIndex = ai < 0 ? 0 : ai;
                dtpPower.Value = DateTime.Today.AddHours(U.Clamp(S.PowerHour, 0, 23)).AddMinutes(U.Clamp(S.PowerMinute, 0, 59));

                chkAuto.Checked = S.StartWithWindows;
                chkStartHidden.Checked = S.StartHidden;
                chkCloseToTray.Checked = S.CloseToTray;
                chkAutoUpdate.Checked = S.AutoCheckUpdates;
            }
            finally
            {
                loading = false;
            }
        }

        public void ReloadUI()
        {
            SyncUI();
            RefreshStatus();
        }

        public void RefreshStatus()
        {
            if (lblPowerNext == null) return;
            if (!S.PowerEnabled)
            {
                lblPowerNext.Text = "定时未启用";
                return;
            }
            DateTime now = DateTime.Now;
            DateTime t = DateTime.Today.AddHours(U.Clamp(S.PowerHour, 0, 23)).AddMinutes(U.Clamp(S.PowerMinute, 0, 59));
            if (t <= now) t = t.AddDays(1);
            string day = t.Date == DateTime.Today ? "今天" : (t.Date == DateTime.Today.AddDays(1) ? "明天" : t.ToString("M月d日"));
            lblPowerNext.Text = "下一次触发：" + day + " " + t.ToString("HH:mm") + "（" + S.PowerAction + "）";
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            RefreshStatus();
        }
    }
}
