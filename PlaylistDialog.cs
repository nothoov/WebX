using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WebX
{
    sealed class PlaylistDialog : Form
    {
        const int Pad = 24, Wide = 480;
        readonly bool light;
        readonly Color sheet, muted, line, accent;
        readonly Font heading = new Font("Segoe UI Semibold",17);
        readonly Font strong = new Font("Segoe UI Semibold",10);
        readonly Font body = new Font("Segoe UI",10);
        readonly TextBox parent, album;
        readonly NumericUpDown limit;
        readonly Label note;
        readonly Button download;

        public string Folder { get; private set; }
        public string Album { get; private set; }
        public int Limit { get { return limit == null ? 0 : (int)limit.Value; } }

        public PlaylistDialog(bool light, bool audio, bool mix, string parentFolder)
        {
            this.light = light;
            string name = mix ? "YouTube Mix" : "YouTube playlist";
            int footer = mix ? 339 : 273;
            SuspendLayout();
            Text = "WebX downloads";
            MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            AutoScroll = true;
            ClientSize = new Size(Wide + 2*Pad, footer + 62);
            Font = body;
            BackColor = Tone(0x10131d,0xf2f5fb);
            ForeColor = Tone(0xf0f1fa,0x172036);
            sheet = Tone(0x1a1f2d,0xffffff);
            muted = Tone(0xa8afc3,0x505d77);
            line = Tone(0x384258,0xc9d1e0);
            accent = Tone(0x94b4ff,0x344ec4);

            Caption("Save " + name,16,36,heading,ForeColor);
            Caption("WebX saves each available public " + (audio ? "track" : "video") +
                " as a numbered file.",54,24,body,muted);
            Caption("Save in",91,22,strong,ForeColor);
            parent = Field("Parent folder",118,Wide-110);
            parent.ReadOnly = true;
            parent.Text = parentFolder ?? "";
            var browse = ActionButton("Browse…",Pad+Wide-100,118,100,false);
            browse.AccessibleName = "Browse for a parent folder";
            browse.Click += delegate { Browse(); };

            Caption("New folder name",168,22,strong,ForeColor);
            album = Field("New folder name",195,Wide);
            album.MaxLength = 64;
            album.Text = name;
            note = Caption("",235,24,body,muted);
            note.AutoEllipsis = true;
            if (mix)
            {
                Caption("Track limit",270,22,strong,ForeColor,Wide-110);
                Caption("Mixes change over time. Choose 1–500 tracks.",294,23,body,muted,Wide-110);
                limit = new NumericUpDown {
                    AccessibleName = "Track limit for this Mix, from 1 to 500",
                    Minimum = 1, Maximum = 500, Value = 25, TextAlign = HorizontalAlignment.Center,
                    BackColor = sheet, ForeColor = ForeColor, BorderStyle = BorderStyle.FixedSingle
                };
                Place(limit,Pad+Wide-100,281,100,29);
            }
            var cancel = ActionButton("Cancel",Pad+Wide-266,footer,96,false);
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            download = ActionButton(audio ? "Download MP3" : "Download MP4",Pad+Wide-160,footer,160,true);
            download.Click += delegate {
                CheckFolder();
                if (download.Enabled) DialogResult = DialogResult.OK;
            };
            AcceptButton = download;
            album.TextChanged += delegate { CheckName(); };
            CheckFolder();
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout();
            Shown += delegate { album.Focus(); album.SelectAll(); };
        }

        void Browse()
        {
            using (var picker = new FolderBrowserDialog {
                Description = "Choose where WebX should create the playlist folder",
                SelectedPath = Folder ?? "", ShowNewFolderButton = true })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                parent.Text = picker.SelectedPath;
                CheckFolder();
            }
        }

        void CheckFolder()
        {
            Folder = Directory.Exists(parent.Text) ? Path.GetFullPath(parent.Text) : null;
            CheckName();
        }

        void CheckName()
        {
            string raw = album.Text.Trim();
            Album = raw.Trim('.', ' ').Length == 0 ? "" : DownloadSafety.SafeName(raw);
            download.Enabled = Folder != null && Album.Length != 0;
            note.ForeColor = download.Enabled ? muted : Tone(0xffaea8,0xa91d2b);
            note.Text = Folder == null ? "Choose an existing folder with Browse." :
                Album.Length == 0 ? "Enter a name for the new folder." :
                Album != raw ? "WebX will use “" + Album + "”." : "Existing folders and files stay untouched.";
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            int dark = light ? 0 : 1;
            DwmSetWindowAttribute(Handle,20,ref dark,4);
            var work = Screen.FromControl(this).WorkingArea;
            if (Width > work.Width || Height > work.Height)
                Bounds = new Rectangle(work.X,work.Y,Math.Min(Width,work.Width),Math.Min(Height,work.Height));
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { heading.Dispose(); strong.Dispose(); body.Dispose(); }
        }

        Color Tone(int dark, int bright) { return Color.FromArgb(unchecked((int)0xff000000) | (light ? bright : dark)); }

        void Place(Control child, int x, int y, int width, int height)
        {
            child.SetBounds(x,y,width,height);
            child.TabIndex = Controls.Count;
            Controls.Add(child);
        }

        Label Caption(string text, int y, int height, Font font, Color color, int width = Wide)
        {
            var label = new Label { Text = text, Font = font, ForeColor = color,
                UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
            Place(label,Pad,y,width,height);
            return label;
        }

        TextBox Field(string name, int y, int width)
        {
            var frame = new Panel { BackColor = sheet };
            var input = new TextBox { AccessibleName = name, BackColor = sheet, ForeColor = ForeColor,
                BorderStyle = BorderStyle.None, Font = body, Left = 11, Top = 9, Width = width-22 };
            frame.Paint += (s,e) => {
                using (var pen = new Pen(input.Focused ? accent : line, input.Focused ? 2 : 1))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.DrawRectangle(pen,1,1,frame.Width-3,frame.Height-3);
                }
            };
            frame.MouseDown += delegate { input.Focus(); };
            input.Enter += delegate { frame.Invalidate(); };
            input.Leave += delegate { frame.Invalidate(); };
            Place(frame,Pad,y,width,37);
            frame.Controls.Add(input);
            return input;
        }

        Button ActionButton(string text, int x, int y, int width, bool primary)
        {
            var button = new Button { Text = text, Font = strong, Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat,
                BackColor = primary ? accent : sheet, ForeColor = primary ? Tone(0x101a34,0xffffff) : ForeColor };
            button.FlatAppearance.BorderColor = primary ? accent : line;
            button.FlatAppearance.MouseOverBackColor = primary ? Tone(0xb8d1ff,0x263da4) : Tone(0x283951,0xd8e7ff);
            button.FlatAppearance.MouseDownBackColor = primary ? Tone(0x7fa3f8,0x1b328c) : line;
            Place(button,x,y,width,37);
            return button;
        }
    }
}
