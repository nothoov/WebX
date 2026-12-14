using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WebX
{
    // This dialog owns all password input and file selection. Only the native
    // vault sees the CSV, account metadata and values entered in the editor.
    sealed class PasswordDialog : Form
    {
        readonly LoginVault vault;
        readonly string initialSite;
        readonly bool light;
        readonly Color sheet, line, muted, accent, selected, danger;
        readonly Font title = new Font("Segoe UI Semibold",17);
        readonly Font strong = new Font("Segoe UI Semibold",10);
        readonly Font body = new Font("Segoe UI",10);
        readonly Panel browse = new Panel(), editor = new Panel(), preview = new Panel();
        readonly ListBox list = new ListBox();
        readonly CheckBox automatic = new CheckBox();
        TextBox search, site, user, password;
        Label count, empty, heading, passwordLabel, ready, duplicates, skipped, summary;
        Button clear, edit, done, save, remove, cancel, confirm, back;
        LoginVault.Entry[] entries = new LoginVault.Entry[0];
        LoginVault.Entry editing;
        LoginVault.ImportPlan plan;
        bool busy, readError;
        const int W = 600, H = 466, Pad = 24, Wide = W - 2*Pad, Footer = 406;

        public PasswordDialog(LoginVault vault, bool light, string origin, bool importOnOpen)
        {
            this.vault = vault;
            this.light = light;
            initialSite = LoginVault.OriginFor(origin) ?? "";
            SuspendLayout();
            Text = "WebX passwords";
            MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            AutoScroll = true;
            ClientSize = new Size(W,H);
            Font = body;
            BackColor = Tone(0x10131d,0xf2f5fb);
            ForeColor = Tone(0xf0f1fa,0x172036);
            sheet = Tone(0x1a1f2d,0xffffff);
            muted = Tone(0xa8afc3,0x505d77);
            line = Tone(0x384258,0xc9d1e0);
            accent = Tone(0x94b4ff,0x344ec4);
            selected = Tone(0x283951,0xd8e7ff);
            danger = Tone(0xffaea8,0xa91d2b);
            BuildList();
            BuildEditor();
            BuildPreview();
            Controls.AddRange(new Control[]{ browse, editor, preview });
            foreach (var page in new[]{ browse, editor, preview }) page.Size = ClientSize;
            editor.Visible = preview.Visible = false;
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout();
            Shown += delegate {
                search.Text = initialSite;
                ShowList(null);
                if (importOnOpen) ChooseCsv();
            };
            FormClosing += (s,e) => {
                if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
                else { password.Clear(); plan = null; }
            };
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
            if (disposing) { title.Dispose(); strong.Dispose(); body.Dispose(); }
        }

        Color Tone(int dark, int bright) { return Color.FromArgb(unchecked((int)0xff000000) | (light ? bright : dark)); }

        static void Place(Control page, Control child, int x, int y, int width, int height)
        {
            child.SetBounds(x,y,width,height);
            child.TabIndex = page.Controls.Count;
            page.Controls.Add(child);
        }

        Label Caption(Control page, string text, int y, int height, Font font, Color color, int width = Wide)
        {
            var label = new Label { Text = text, Font = font, ForeColor = color, UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft };
            Place(page,label,Pad,y,width,height);
            return label;
        }

        static void Surface(Control control, Graphics g, Color fill, Color border, bool focus)
        {
            int w = control.Width-2, h = control.Height-2, d = h*2/5;
            if (d <= 0 || w < d) return;
            g.Clear(control.Parent.BackColor);
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(border,focus ? 2 : 1))
            {
                path.AddArc(1,1,d,d,180,90);
                path.AddArc(w-d,1,d,d,270,90);
                path.AddArc(w-d,h-d,d,d,0,90);
                path.AddArc(1,h-d,d,d,90,90);
                path.CloseFigure();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(brush,path);
                g.DrawPath(pen,path);
            }
        }

        sealed class DialogButton : Button
        {
            public Color Border, FocusColor, Disabled;
            protected override void OnPaint(PaintEventArgs e)
            {
                bool hover = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
                var fill = !Enabled ? Parent.BackColor : !hover ? BackColor :
                    Capture ? FlatAppearance.MouseDownBackColor : FlatAppearance.MouseOverBackColor;
                Surface(this,e.Graphics,fill,Focused ? FocusColor : Border,Focused);
                TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Enabled ? ForeColor : Disabled,
                    TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        Button ActionButton(Control page, string text, int x, int width, Action action, bool primary = false, int y = Footer)
        {
            var button = new DialogButton { Text = text, Font = strong, Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat,
                Border = primary ? accent : line, FocusColor = primary ? ForeColor : accent, Disabled = muted,
                BackColor = primary ? accent : sheet, ForeColor = primary ? Tone(0x101a34,0xffffff) : ForeColor };
            button.FlatAppearance.MouseOverBackColor = primary ? Tone(0xb8d1ff,0x263da4) : selected;
            button.FlatAppearance.MouseDownBackColor = primary ? Tone(0x7fa3f8,0x1b328c) : line;
            button.Click += delegate { action(); };
            Place(page,button,x,y,width,36);
            return button;
        }

        TextBox Field(Control page, string name, int y, int width = Wide)
        {
            var frame = new Panel { BackColor = sheet };
            var input = new TextBox { AccessibleName = name, BackColor = sheet, ForeColor = ForeColor,
                BorderStyle = BorderStyle.None, Font = body };
            frame.Paint += (s,e) => Surface(frame,e.Graphics,sheet,input.Focused ? accent : line,input.Focused);
            frame.MouseDown += delegate { input.Focus(); };
            input.Enter += delegate { frame.Invalidate(); };
            input.Leave += delegate { frame.Invalidate(); };
            Place(page,frame,Pad,y,width,37);
            Place(frame,input,11,9,width-22,20);
            return input;
        }

        void BuildList()
        {
            Caption(browse,"Passwords",14,36,title,ForeColor,300);
            Caption(browse,"Encrypted for your Windows account",49,22,body,muted,300);
            ActionButton(browse,"Import CSV…",334,120,ChooseCsv,false,25);
            ActionButton(browse,"Add login",464,112,() => Edit(null),true,25);
            Caption(browse,"Search by site or username",83,22,strong,ForeColor);
            search = Field(browse,"Search by site or username",110,460);
            clear = ActionButton(browse,"Clear",494,82,() => { search.Clear(); search.Focus(); },false,110);
            search.TextChanged += delegate { Filter(null); };
            list.AccessibleName = "Saved logins";
            list.BackColor = sheet;
            list.ForeColor = ForeColor;
            list.BorderStyle = BorderStyle.None;
            list.IntegralHeight = false;
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.FormattingEnabled = true;
            list.Format += (s,e) => {
                var row = (LoginVault.Entry)e.ListItem;
                e.Value = row.Origin + ", " + Account(row) + (row.AutoLogin ? ", automatic sign-in" : "");
            };
            list.DrawItem += DrawLogin;
            list.Resize += delegate { list.ItemHeight = Math.Max(1,list.Height/4); };
            list.SelectedIndexChanged += delegate { edit.Enabled = list.SelectedIndex >= 0; };
            list.MouseDoubleClick += (s,e) => { if (list.IndexFromPoint(e.Location) >= 0) EditSelected(); };
            Place(browse,list,Pad,161,Wide,228);
            empty = Caption(browse,"",161,228,body,muted);
            empty.BackColor = sheet;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            count = Caption(browse,"",Footer,36,body,muted,300);
            edit = ActionButton(browse,"Edit login",346,116,EditSelected);
            done = ActionButton(browse,"Done",472,104,Close);
        }

        static string Account(LoginVault.Entry entry)
        {
            return String.IsNullOrEmpty(entry.Username) ? "No username" : entry.Username;
        }

        void DrawLogin(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            var entry = (LoginVault.Entry)list.Items[e.Index];
            var active = (e.State & DrawItemState.Selected) != 0;
            var b = e.Bounds;
            using (var fill = new SolidBrush(active ? selected : sheet)) e.Graphics.FillRectangle(fill,b);
            int pad = b.Height/4, right = entry.AutoLogin ? pad*9 : 0;
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            var area = new Rectangle(b.Left+pad,b.Top,b.Width-pad*2-right,b.Height/2);
            TextRenderer.DrawText(e.Graphics,entry.Origin,strong,area,ForeColor,flags | TextFormatFlags.Bottom);
            area.Y += area.Height;
            TextRenderer.DrawText(e.Graphics,Account(entry),body,area,muted,flags | TextFormatFlags.Top);
            if (entry.AutoLogin)
                TextRenderer.DrawText(e.Graphics,"Auto sign-in",strong,
                    new Rectangle(b.Right-right-pad,b.Top,right,b.Height),accent,flags | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            using (var pen = new Pen(line)) e.Graphics.DrawLine(pen,b.Left+pad,b.Bottom-1,b.Right-pad,b.Bottom-1);
            if (active) using (var mark = new SolidBrush(accent)) e.Graphics.FillRectangle(mark,b.Left,b.Top,Math.Max(3,pad/4),b.Height);
            if (list.Focused) e.DrawFocusRectangle();
        }

        void ShowList(string selectId)
        {
            password.Clear();
            password.ClearUndo();
            editing = null;
            plan = null;
            editor.Visible = preview.Visible = false;
            browse.Visible = true;
            AcceptButton = edit;
            CancelButton = done;
            try
            {
                entries = vault.List().OrderBy(x => x.Origin,StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x.Username,StringComparer.CurrentCultureIgnoreCase).ToArray();
                readError = false;
            }
            catch (Exception)
            {
                entries = new LoginVault.Entry[0];
                readError = true;
            }
            Filter(selectId);
            if (selectId != null && list.Visible) list.Focus();
            else { search.Focus(); search.SelectAll(); }
        }

        void Filter(string id)
        {
            string term = search.Text.Trim();
            bool exactSite = term.Length != 0 && term == initialSite;
            clear.Enabled = search.TextLength > 0;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                int selectedIndex = 0;
                foreach (var entry in entries)
                {
                    if (exactSite ? entry.Origin != initialSite :
                        entry.Origin.IndexOf(term,StringComparison.OrdinalIgnoreCase) < 0 &&
                        entry.Username.IndexOf(term,StringComparison.OrdinalIgnoreCase) < 0) continue;
                    int index = list.Items.Add(entry);
                    if (id == entry.Id) selectedIndex = index;
                }
                int n = list.Items.Count;
                list.Visible = edit.Visible = edit.Enabled = n > 0;
                empty.Visible = n == 0;
                if (n > 0) list.SelectedIndex = selectedIndex;
                empty.Text = readError ? "Couldn’t read saved logins. Press F5 to try again." :
                    entries.Length == 0 ? "No saved passwords yet.\nAdd a login or import a password CSV."
                    : "No matching logins. Try another site or username.";
                count.Text = readError ? "" : (term.Length == 0 ? "" : n + " of ") + entries.Length +
                    (entries.Length == 1 ? " saved login" : " saved logins");
            }
            finally { list.EndUpdate(); }
        }

        void BuildEditor()
        {
            heading = Caption(editor,"",14,36,title,ForeColor);
            Caption(editor,"Encrypted for your Windows account",49,22,body,muted);
            Caption(editor,"Website (HTTPS)",83,22,strong,ForeColor);
            site = Field(editor,"HTTPS website",110);
            Caption(editor,"Username (optional)",158,22,strong,ForeColor);
            user = Field(editor,"Username",185);
            passwordLabel = Caption(editor,"",233,22,strong,ForeColor);
            password = Field(editor,"Password",260);
            password.UseSystemPasswordChar = true;
            automatic.Text = "Sign in automatically";
            automatic.Font = strong;
            automatic.FlatStyle = FlatStyle.Flat;
            Place(editor,automatic,Pad,315,Wide,28);
            Caption(editor,"WebX can submit a supported sign-in form once per session on this site. The tab must be active and outside private browsing.",343,46,body,muted);
            remove = ActionButton(editor,"Delete login",Pad,120,() => Delete(editing));
            remove.ForeColor = danger;
            cancel = ActionButton(editor,"Cancel",358,104,() => ShowList(editing == null ? null : editing.Id));
            save = ActionButton(editor,"Save",472,104,Save,true);
        }

        void EditSelected()
        {
            if (list.SelectedIndex >= 0) Edit((LoginVault.Entry)list.SelectedItem);
        }

        void Edit(LoginVault.Entry entry)
        {
            editing = entry;
            bool adding = entry == null;
            heading.Text = adding ? "Add login" : "Edit login";
            site.ReadOnly = !adding;
            site.ForeColor = adding ? ForeColor : muted;
            site.Text = adding ? initialSite : entry.Origin;
            user.Text = adding ? "" : entry.Username;
            passwordLabel.Text = password.AccessibleName = adding ? "Password" : "New password (leave blank to keep the current password)";
            automatic.Checked = !adding && entry.AutoLogin;
            remove.Visible = !adding;
            browse.Visible = false;
            editor.Visible = true;
            AcceptButton = save;
            CancelButton = cancel;
            // Form.CancelButton assigns DialogResult.Cancel by default. Escape
            // goes back to the list without closing the modal dialog.
            cancel.DialogResult = DialogResult.None;
            if (site.TextLength == 0) { site.Text = "https://"; site.Focus(); site.SelectionStart = site.TextLength; }
            else user.Focus();
        }

        bool Ask(string message, string question)
        {
            return MessageBox.Show(this,message,question,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        void Warn(string text)
        {
            MessageBox.Show(this,text,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }

        void Save()
        {
            var origin = LoginVault.OriginFor(site.Text.Trim());
            if (origin == null || (editing != null && editing.Origin != origin))
            {
                Warn("Enter a secure website such as https://example.com.");
                site.Focus();
                return;
            }
            site.Text = origin;
            if (user.TextLength > 1024) { Warn("Enter a username of up to 1,024 characters."); user.Focus(); return; }
            if (automatic.Checked && String.IsNullOrWhiteSpace(user.Text))
            { Warn("Enter a username for automatic sign-in."); user.Focus(); return; }
            if (password.TextLength > 4096 || (editing == null && password.TextLength == 0))
            { Warn("Enter a password of up to 4,096 characters."); password.Focus(); return; }
            if (automatic.Checked && !Ask("Allow WebX to fill and submit this login automatically on this exact site?\n\n" +
                origin + "\n\nThis replaces automatic sign-in for any other account on this site.","Allow automatic sign-in?")) return;
            try
            {
                // Null preserves the encrypted password for this exact login and
                // site. The editor never requests a stored password.
                string id = vault.Save(editing == null ? null : editing.Id,origin,user.Text,
                    password.TextLength == 0 ? null : password.Text,automatic.Checked);
                search.Clear();
                ShowList(id);
            }
            catch (InvalidOperationException)
            {
                Warn("This login may already exist or have changed in another window. Check your saved logins and try again.");
            }
            catch (Exception) { Warn("WebX couldn’t save the login. Check the website and try again."); }
        }

        void Delete(LoginVault.Entry entry)
        {
            if (entry == null || !Ask("Delete this saved login?\n\n" + entry.Origin + "\n" + Account(entry) +
                "\n\nYou can’t undo this.","Delete this login?")) return;
            try { vault.Delete(entry.Id); }
            catch (Exception) { Warn("WebX couldn’t delete the login. It may have changed in another window."); }
            ShowList(null);
        }

        void BuildPreview()
        {
            Caption(preview,"Import passwords",14,36,title,ForeColor);
            summary = Caption(preview,"",49,30,body,muted);
            ready = PreviewRow("New HTTPS logins",96);
            duplicates = PreviewRow("Duplicates",147);
            skipped = PreviewRow("Other rows skipped",198);
            Caption(preview,"Existing passwords stay unchanged. Automatic sign-in starts off for imported logins.",260,52,body,muted);
            Caption(preview,"The CSV contains unencrypted passwords.",322,23,strong,danger);
            Caption(preview,"Anyone who can read it can see them. Delete the file after importing.",347,42,body,ForeColor);
            back = ActionButton(preview,"Cancel",358,104,() => ShowList(null));
            confirm = ActionButton(preview,"Import",472,104,Import,true);
        }

        Label PreviewRow(string name, int y)
        {
            var row = Caption(preview,name,y,50,body,ForeColor,Wide-120);
            row.Padding = new Padding(14,0,0,0);
            var value = new Label { Font = strong, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0,0,14,0) };
            Place(preview,value,W-Pad-120,y,120,50);
            row.BackColor = value.BackColor = sheet;
            return value;
        }

        void Working(bool state)
        {
            UseWaitCursor = busy = state;
            back.Enabled = !busy;
            confirm.Enabled = !busy && plan != null && plan.Count > 0;
            if (!busy) back.Focus();
        }

        async void ChooseCsv()
        {
            if (busy) return;
            string path;
            using (var picker = new OpenFileDialog { Title = "Choose your exported password CSV",
                Filter = "Password CSV (*.csv)|*.csv", CheckFileExists = true, RestoreDirectory = true })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                path = picker.FileName;
            }
            await PreviewCsv(path);
        }

        async Task PreviewCsv(string path)
        {
            browse.Visible = false;
            preview.Visible = true;
            CancelButton = back;
            back.DialogResult = DialogResult.None;
            AcceptButton = null;
            summary.Text = "Reading your CSV…";
            ready.Text = duplicates.Text = skipped.Text = "…";
            Working(true);
            try
            {
                var result = await Task.Run(() => vault.Preview(path));
                if (IsDisposed) return;
                plan = result;
                ready.Text = plan.Count.ToString();
                duplicates.Text = plan.Duplicates.ToString();
                skipped.Text = plan.Skipped.ToString();
                summary.Text = plan.Count > 0 ? "Review the counts before importing." : "No new logins to import.";
            }
            catch (Exception)
            {
                if (!IsDisposed) summary.Text = "Couldn’t read the file. Choose a local password CSV up to 16 MB.";
            }
            finally { if (!IsDisposed) Working(false); }
        }

        async void Import()
        {
            if (busy || plan == null || plan.Count == 0) return;
            var selectedPlan = plan;
            summary.Text = "Importing passwords…";
            Working(true);
            int imported;
            try { imported = await Task.Run(() => vault.Import(selectedPlan)); }
            catch (Exception)
            {
                plan = null;
                if (!IsDisposed) summary.Text = "Couldn’t import the passwords. Cancel and review your CSV again.";
                return;
            }
            finally { if (!IsDisposed) Working(false); }
            if (IsDisposed) return;
            search.Clear();
            ShowList(null);
            MessageBox.Show(this,"Imported " + imported + (imported == 1 ? " login." : " logins.") +
                "\n\nDelete the unencrypted CSV when you’re done with it.",Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (browse.Visible)
            {
                if (key == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
                if (key == (Keys.Control | Keys.N)) { Edit(null); return true; }
                if (key == (Keys.Control | Keys.I)) { ChooseCsv(); return true; }
                if (key == Keys.F5) { ShowList(null); return true; }
                if (key == Keys.Delete && list.Focused) { Delete((LoginVault.Entry)list.SelectedItem); return true; }
                if (key == Keys.Down && search.Focused && list.Visible) { list.Focus(); return true; }
                if (key == Keys.Escape && search.TextLength > 0) { search.Clear(); search.Focus(); return true; }
            }
            return base.ProcessCmdKey(ref msg,key);
        }
    }
}
