using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Battlecast Builder")]
[assembly: AssemblyProduct("Battlecast Builder")]
[assembly: AssemblyDescription("Builds a playable Skylanders Battlecast 1.4.1187 from your own copy of the game")]
[assembly: AssemblyVersion("1.15.6.0")]
[assembly: AssemblyFileVersion("1.15.6.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.6.1", FrameworkDisplayName = ".NET Framework 4.6.1")]

namespace BattlecastBuilder
{
    static class Look
    {
        public static readonly Color Back = Color.FromArgb(20, 24, 43), Card = Color.FromArgb(29, 35, 64), Field = Color.FromArgb(13, 16, 30),
            Text = Color.FromArgb(238, 238, 255), Soft = Color.FromArgb(169, 178, 216), Blue = Color.FromArgb(47, 123, 255),
            Gray = Color.FromArgb(58, 65, 102), Green = Color.FromArgb(74, 214, 130), Red = Color.FromArgb(255, 139, 116);
    }

    class FlatButton : Button
    {
        public FlatButton(string text, Color color)
        {
            Text = text; Paint2(color); ForeColor = Color.White; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand; UseVisualStyleBackColor = false;
        }
        public void Paint2(Color color)
        {
            BackColor = color;
            FlatAppearance.MouseOverBackColor = Color.FromArgb(Math.Min(255, color.R + 22), Math.Min(255, color.G + 22), Math.Min(255, color.B + 22));
            FlatAppearance.MouseDownBackColor = color;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Enabled) return;            // Windows draws disabled text in a colour that cannot be read here
            using (var b = new SolidBrush(Look.Card)) e.Graphics.FillRectangle(b, ClientRectangle);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Look.Soft, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    class Bar : Control
    {
        double value;
        public Bar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
        public double Value { get { return value; } set { this.value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Look.Gray);
            using (var b = new SolidBrush(value >= 1 ? Look.Green : Look.Blue)) e.Graphics.FillRectangle(b, 0, 0, (int)(Width * value), Height);
        }
    }

    class FileRow
    {
        public Label Title, State; public TextBox Path; public FlatButton Browse;
    }

    class Window : Form
    {
        const int Wide = 640, Side = 24;
        const string NoIpa = "Adds the real Kaos and the HD graphics, which the Android version does not have";
        readonly FileRow apk, obb, ipa, output, key;
        readonly TextBox server, password;
        readonly CheckBox pc, relief;
        readonly Panel advanced;
        readonly LinkLabel more;
        readonly FlatButton build, folder;
        readonly Bar bar;
        readonly Label status;
        readonly int foot;
        readonly float zoom;
        Builder running;
        bool outputChosen, apkGood, obbGood = true, ipaGood = true;
        string finished;

        public Window()
        {
            AutoScaleMode = AutoScaleMode.None;         // positions are written for 96 dpi, then multiplied by "zoom" below
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) zoom = g.DpiX / 96f;
            Text = "Battlecast Builder";
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Look.Back; ForeColor = Look.Text;
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            Note("Battlecast Builder", Side, 18, Wide - 2 * Side, 34, Look.Text, new Font("Segoe UI", 18f, FontStyle.Bold), this);
            Note("Makes Skylanders Battlecast 1.4.1187 playable again on Android, without a PC: its server goes inside the game. You need your own copy of the game.",
                Side + 2, 56, Wide - 2 * Side, 40, Look.Soft, Font, this);

            int y = 108;
            apk = Row("1.  Original game (APK or XAPK)", ref y, this, "Browse...");
            obb = Row("2.  Game data (OBB)", ref y, this, "Browse...");
            ipa = Row("3.  iPad version (IPA), optional", ref y, this, "Browse...");
            output = Row("4.  New APK", ref y, this, "Change...");
            State(obb, "The file named main.1187.com.activision.skylanders.battlecast.sl.obb (not needed with an XAPK)", Look.Soft);
            State(ipa, NoIpa, Look.Soft);
            State(output, "About 580 MB, everything included", Look.Soft);
            apk.Browse.Click += delegate { Choose(apk, "APK or XAPK|*.apk;*.xapk|All files|*.*"); };
            obb.Browse.Click += delegate { Choose(obb, "OBB or XAPK|*.obb;*.xapk|All files|*.*"); };
            ipa.Browse.Click += delegate { Choose(ipa, "IPA|*.ipa|All files|*.*"); };
            output.Browse.Click += delegate { ChooseOutput(); };
            apk.Path.TextChanged += delegate { CheckApk(); };
            obb.Path.TextChanged += delegate { CheckObb(); };
            ipa.Path.TextChanged += delegate { CheckIpa(); };
            output.Path.TextChanged += delegate { Refresh2(); };

            relief = new CheckBox { Text = "Repair the missing relief of some characters (not ticked: same as the original game)", Left = Side, Top = y - 4, Width = Wide - 2 * Side, Height = 24, ForeColor = Look.Text, Checked = true };
            Controls.Add(relief);
            y += 28;
            more = new LinkLabel { Text = "Advanced options", Left = Side, Top = y, AutoSize = true, LinkColor = Look.Soft, ActiveLinkColor = Look.Text, LinkBehavior = LinkBehavior.HoverUnderline };
            more.LinkClicked += delegate { ShowAdvanced(!advanced.Visible); };
            Controls.Add(more);
            foot = y + 30;

            advanced = new Panel { Left = 0, Top = foot, Width = Wide, Height = 122, Visible = false, BackColor = Look.Back };
            Controls.Add(advanced);
            int a = 4;
            key = Row("Your own signing key (.p12)", ref a, advanced, "Browse...");
            key.Path.Width = 310; key.Title.Width = 310; key.Browse.Left = Side + 320;
            Note("Its password", Side + 432, 4, 160, 22, Look.Text, key.Title.Font, advanced);
            password = Box(Side + 432, 28, Wide - 2 * Side - 432, advanced);
            password.UseSystemPasswordChar = true;
            State(key, "Empty: a key is made once on this PC, then used again for every update", Look.Soft);
            key.Browse.Click += delegate { Choose(key, "Signing key|*.p12;*.pfx;*.pem|All files|*.*"); };
            pc = new CheckBox { Text = "BlueStacks version, with server.py running on a PC at", Left = Side, Top = a, Width = 370, Height = 24, ForeColor = Look.Text };
            advanced.Controls.Add(pc);
            server = Box(Side + 382, a, Wide - 2 * Side - 382, advanced);
            server.Text = "http://10.0.2.2:8000"; server.Enabled = false;
            pc.CheckedChanged += delegate { server.Enabled = pc.Checked; Suggest(); CheckObb(); };

            build = new FlatButton("Build", Look.Blue) { Width = Wide - 2 * Side, Height = 46, Left = Side, Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
            build.Click += delegate { if (running == null) Start(); else running.Cancelled = true; };
            bar = new Bar { Left = Side, Width = Wide - 2 * Side, Height = 10 };
            status = Note("", Side, 0, Wide - 2 * Side - 130, 48, Look.Soft, Font, this);
            folder = new FlatButton("Open folder", Look.Gray) { Left = Wide - Side - 120, Width = 120, Height = 32, Visible = false };
            folder.Click += delegate { OpenFolder(); };
            Controls.Add(build); Controls.Add(bar); Controls.Add(folder);
            Zoom(this);
            ShowAdvanced(false);
            Refresh2();

            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop) && running == null) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { foreach (string f in (string[])e.Data.GetData(DataFormats.FileDrop)) Take(f); };
            FormClosing += (s, e) =>
            {
                if (running == null) return;
                e.Cancel = true;
                if (MessageBox.Show(this, "Stop building the APK?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes && running != null)
                { running.Cancelled = true; closeAfter = true; }
            };
        }
        bool closeAfter;

        // --- Pieces of the window ----------------------------------------------------------------

        Label Note(string text, int x, int y, int w, int h, Color color, Font font, Control where)
        {
            var l = new Label { Text = text, Left = x, Top = y, Width = w, Height = h, ForeColor = color, Font = font, UseMnemonic = false };
            where.Controls.Add(l);
            return l;
        }

        TextBox Box(int x, int y, int w, Control where)
        {
            var t = new TextBox { Left = x, Top = y, Width = w, BackColor = Look.Field, ForeColor = Look.Text, BorderStyle = BorderStyle.FixedSingle };
            where.Controls.Add(t);
            return t;
        }

        FileRow Row(string title, ref int y, Control where, string button)
        {
            var r = new FileRow();
            r.Title = Note(title, Side, y, Wide - 2 * Side, 22, Look.Text, new Font("Segoe UI", 9.75f, FontStyle.Bold), where);
            r.Path = Box(Side, y + 24, Wide - 2 * Side - 110, where);
            r.Browse = new FlatButton(button, Look.Gray) { Left = Wide - Side - 100, Top = y + 23, Width = 100, Height = 27 };
            where.Controls.Add(r.Browse);
            r.State = Note("", Side, y + 52, Wide - 2 * Side, 20, Look.Soft, new Font("Segoe UI", 8.5f), where);
            y += 76;
            return r;
        }

        static void State(FileRow row, string text, Color color) { row.State.Text = text; row.State.ForeColor = color; }

        void Zoom(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                c.SetBounds((int)(c.Left * zoom), (int)(c.Top * zoom), (int)(c.Width * zoom), (int)(c.Height * zoom));
                Zoom(c);
            }
        }

        void ShowAdvanced(bool show)
        {
            advanced.Visible = show;
            more.Text = show ? "Hide advanced options" : "Advanced options";
            int y = (int)((foot + 6) * zoom) + (show ? advanced.Height : 0);
            build.Top = y; bar.Top = y + (int)(60 * zoom); status.Top = folder.Top = y + (int)(82 * zoom);
            ClientSize = new Size((int)(Wide * zoom), y + (int)(134 * zoom));
            Rectangle screen = Screen.FromControl(this).WorkingArea;
            if (IsHandleCreated && Bottom > screen.Bottom) Top = Math.Max(screen.Top, screen.Bottom - Height);
        }

        // --- Files -------------------------------------------------------------------------------

        void Choose(FileRow row, string filter)
        {
            using (var d = new OpenFileDialog { Filter = filter, Title = row.Title.Text.TrimStart('1', '2', '3', '4', '.', ' ') })
            {
                string from = row.Path.Text != "" ? row.Path.Text : apk.Path.Text;
                try { if (from != "") d.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(from)); } catch (Exception) { }
                if (d.ShowDialog(this) == DialogResult.OK) row.Path.Text = d.FileName;
            }
        }

        void ChooseOutput()
        {
            using (var d = new SaveFileDialog { Filter = "APK|*.apk", DefaultExt = "apk", OverwritePrompt = false, FileName = Path.GetFileName(output.Path.Text) })
            {
                try { d.InitialDirectory = Path.GetDirectoryName(output.Path.Text); } catch (Exception) { }
                if (d.ShowDialog(this) != DialogResult.OK) return;
                outputChosen = true;
                output.Path.Text = d.FileName;
            }
        }

        void Take(string file)
        {
            if (file.EndsWith("apk", StringComparison.OrdinalIgnoreCase)) apk.Path.Text = file;       // .apk and .xapk
            else if (file.EndsWith(".obb", StringComparison.OrdinalIgnoreCase)) obb.Path.Text = file;
            else if (file.EndsWith(".ipa", StringComparison.OrdinalIgnoreCase)) ipa.Path.Text = file;
        }

        void CheckApk()
        {
            apkGood = false;
            string file = apk.Path.Text.Trim('"', ' ');
            if (file == "") State(apk, "", Look.Soft);
            else
            {
                string trouble = Builder.CheckApk(file);
                apkGood = trouble == null;
                State(apk, trouble ?? "\u2713 Original game, version 1.4.1187", apkGood ? Look.Green : Look.Red);
            }
            if (apkGood)
            {
                Suggest();
                if (Chosen.HasObb(file)) obb.Path.Text = file;
                else if (obb.Path.Text == "")
                    try
                    {
                        string[] near = Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(file)), "main.1187.*.obb");
                        if (near.Length == 1) obb.Path.Text = near[0];
                    }
                    catch (Exception) { }
            }
            Refresh2();
        }

        void CheckObb()
        {
            string file = obb.Path.Text.Trim('"', ' ');
            bool needed = !pc.Checked;
            obbGood = true;
            if (!needed) State(obb, "Not needed: the game already has its data in BlueStacks", Look.Soft);
            else if (file == "") State(obb, "Without it, the game asks for this file the first time it starts", Look.Soft);
            else
            {
                string trouble = Builder.CheckObb(file);
                obbGood = trouble == null;
                State(obb, trouble ?? (Chosen.HasObb(file) ? "\u2713 Game data found in the XAPK" : "\u2713 Game data found"), obbGood ? Look.Green : Look.Red);
            }
            CheckIpa();
        }

        /// <summary>The iPad models go with the game data, inside the APK.</summary>
        void CheckIpa()
        {
            string file = ipa.Path.Text.Trim('"', ' ');
            bool data = !pc.Checked && obb.Path.Text.Trim('"', ' ') != "";
            ipaGood = true;
            if (file == "") State(ipa, NoIpa, Look.Soft);
            else if (pc.Checked) State(ipa, "Not used in the BlueStacks version with server.py", Look.Soft);
            else
            {
                string trouble = data ? Builder.CheckIpa(file) : "The game data (2) is needed too";
                ipaGood = trouble == null;
                State(ipa, trouble ?? "\u2713 iPad version 1.4.3673", ipaGood ? Look.Green : Look.Red);
            }
            State(output, !data ? "About 50 MB" : file == "" || !ipaGood ? "About 580 MB, everything included" : "About 850 MB, everything included", Look.Soft);
            Refresh2();
        }

        void Suggest()
        {
            if (outputChosen || !apkGood) return;
            try
            {
                output.Path.Text = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(apk.Path.Text.Trim('"', ' '))), pc.Checked ? "Battlecast-BlueStacks.apk" : "Battlecast.apk");
            }
            catch (Exception) { }
        }

        void Refresh2()
        {
            bool busy = running != null;
            build.Enabled = busy || apkGood && obbGood && ipaGood && output.Path.Text.Trim() != "";
            build.Text = busy ? "Cancel" : "Build";
            build.Paint2(busy ? Look.Gray : Look.Blue);
            apk.Browse.Enabled = output.Browse.Enabled = advanced.Enabled = !busy;
            apk.Path.ReadOnly = output.Path.ReadOnly = busy;
            ipa.Browse.Enabled = !busy && !pc.Checked; ipa.Path.ReadOnly = !ipa.Browse.Enabled;
            more.Visible = !busy;
            relief.Enabled = !busy && !pc.Checked && obb.Path.Text.Trim('"', ' ') != "";
            obb.Browse.Enabled = !busy && !pc.Checked; obb.Path.ReadOnly = !obb.Browse.Enabled;
        }

        // --- Build -------------------------------------------------------------------------------

        void Say(string text, Color color) { status.Text = text; status.ForeColor = color; }

        void Start()
        {
            string target = output.Path.Text.Trim('"', ' ');
            if (File.Exists(target) && MessageBox.Show(this, Path.GetFileName(target) + " already exists. Replace it?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var request = new BuildRequest
            {
                Apk = apk.Path.Text.Trim('"', ' '), Obb = pc.Checked ? null : obb.Path.Text.Trim('"', ' '), Output = target,
                Ipa = pc.Checked ? null : ipa.Path.Text.Trim('"', ' '),
                Relief = relief.Checked,
                Server = pc.Checked ? server.Text.Trim() : null, KeyFile = key.Path.Text.Trim('"', ' '), KeyPassword = password.Text
            };
            var builder = running = new Builder();
            folder.Visible = false; finished = null; bar.Value = 0;
            int shown = -1; string last = null;
            builder.Progress = (part, text) =>
            {
                int percent = (int)(part * 1000);
                if (percent == shown && text == last) return;
                shown = percent; last = text;
                BeginInvoke((Action)delegate { if (running == builder) { bar.Value = part; Say(string.Format("{0}... {1} %", text, percent / 10), Look.Soft); } });
            };
            Refresh2();
            new Thread(delegate ()
            {
                string trouble = null; bool stopped = false;
                try { builder.Build(request); }
                catch (OperationCanceledException) { stopped = true; }
                catch (BuildException e) { trouble = e.Message; }
                catch (UnauthorizedAccessException e) { trouble = e.Message; }
                catch (IOException e) { trouble = e.Message; }
                catch (Exception e) { trouble = "Unexpected problem: " + e; }
                string report = builder.Report; bool repaired = builder.Relief;
                BeginInvoke((Action)delegate { End(target, trouble, stopped, report, repaired); });
            }) { IsBackground = true }.Start();
        }

        void End(string target, string trouble, bool stopped, string report, bool repaired)
        {
            running = null;
            if (stopped) { bar.Value = 0; Say("Stopped. Nothing was changed.", Look.Soft); }
            else if (trouble != null) { bar.Value = 0; Say(trouble, Look.Red); }
            else
            {
                finished = target; bar.Value = 1; folder.Visible = true;
                Say(string.Format("Done: {0} ({1} MB). {2}{3}", Path.GetFileName(target), (new FileInfo(target).Length + 500000) / 1000000,
                    report != "" ? report : pc.Checked ? "Install it in BlueStacks." : "Copy it to the phone and open it to install.",
                    repaired ? " Missing relief of some characters repaired." : ""), Look.Green);
            }
            Refresh2();
            if (closeAfter) Close();
        }

        void OpenFolder()
        {
            if (finished == null) return;
            try { Process.Start("explorer.exe", "/select,\"" + finished + "\""); }
            catch (Exception) { try { Process.Start(Path.GetDirectoryName(finished)); } catch (Exception) { } }
        }

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var window = new Window();
            foreach (string file in args) window.Take(file);
            Application.Run(window);
            return 0;
        }
    }
}
