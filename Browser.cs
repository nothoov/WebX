using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser : Form
    {
        const string Home = "https://webx.invalid/";
        WebView2 chrome;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8000000 };
        readonly List<Tab> tabs = new List<Tab>();
        Stack<string> closed = new Stack<string>();
        readonly Timer updates = new Timer { Interval = 90 };
        readonly string launch;
        readonly bool privateWindow = Environment.GetCommandLineArgs().Skip(1).Contains("--private");
        bool playerFull, sizingPlayer, finishing;
        string windowLabel = "";
        readonly Timer fullTimer = new Timer { Interval=3300 };
        readonly Label hint = new Label { Visible=false, TextAlign=ContentAlignment.MiddleCenter,
            AutoEllipsis=true, ForeColor=Color.White, BackColor=Color.FromArgb(28,32,46), Font=new Font("Segoe UI",11) };
        CoreWebView2Environment env;
        Protection guard;
        bool ready, dirty, full, catalog, manager;
        int sequence, top = 92, left, right;
        Tab active;
        Tab sideTab;
        bool rightFocused;
        int splitPercent=50;
        Rectangle previousBounds;
        Rectangle normalBounds;
        bool wasMaximized;
        string downloadFolder;

        sealed class Tab
        {
            public int Id;
            public TabGroup Group;
            public string Accent, ErrorText;
            public bool PageCrashed;
            public string Url = "", Title = "New tab", Icon = "", Prev, Next;
            public bool Private, Busy, Ready, Audio, Muted, Pinned;
            public DateTime LastAudio;
            public bool Sleeping, Waiting, Deferred, PlayerSleep;
            public bool PreviewPending;
            public byte[] PreviewJpeg;
            public DateTime RetrySleepAt;
            public int Downloading;
            public string PlayerFilter;
            public int PlayerFilterRevision;
            public readonly PageFilter Filter = new PageFilter();
            public DateTime HiddenAt = DateTime.UtcNow;
            public int Gain = 100, HomeZoom = 100;
            public bool EqEnabled;
            public int DelayMs;
            public int[] Bands = new int[5];
            public int Hits;
            public ulong Navigation;
            public readonly HashSet<string> Domains = new HashSet<string>();
            public WebView2 View;
            public CoreWebView2 Core { get { return Ready && View != null ? View.CoreWebView2 : null; } }
        }

        public Browser(string initial)
        {
            launch = initial;
            Text = "WebX";
            Icon = new Icon(Program.Asset("icon"));
            BackColor = Color.FromArgb(22, 24, 34);
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            var work = Screen.FromPoint(Cursor.Position).WorkingArea;
            var scale = Math.Min(1.45, work.Width / 1500.0);
            Size = new Size(Math.Min((int)(1320 * scale), work.Width - 40), Math.Min((int)(860 * scale), work.Height - 48));
            MinimumSize = new Size(Math.Min(780, work.Width), Math.Min(520, work.Height));
            CreateInterface();
            Controls.Add(hint);
            fullTimer.Tick += (s,e) => { hint.Hide(); fullTimer.Stop(); };
            Deactivate += (s,e) => { isBackground=true; DismissContext(); HideSuggestions(); };
            LocationChanged += (s,e) => {
                DismissContext();
                if (!full && !sizingPlayer && !wasMaximized && IsHandleCreated &&
                    WindowState==FormWindowState.Normal && !IsZoomed(Handle)) normalBounds=Bounds;
            };
            updates.Tick += (s,e) => { if (ready && dirty) Render(); };
            sleepTimer.Tick += (s,e) => SleepIdle(false);
            Activated += (s,e) => {
                isBackground=false;
                if (!ready) return;
                ReadAcceleration();
                if (catalog) CheckDefaultBrowser();
            };
            Shown += Start;
            SetupTabTools();
            if (!privateWindow && Program.AppSite==null) Shown += (s,e) => ExternalLinks.Listen(this, url => {
                if (!ready || finishing || IsDisposed || Disposing) return false;
                RestoreFromTray();
                Add(url, false, true);
                Activate();
                return true;
            });
            Resize += (s,e) => { DismissContext(); HideSuggestions(); LayoutContent(); dirty = true; };
            Resize += WindowPlaybackChanged;
            // WinForms normally adds the stock title bar when restoring client bounds.
            // The custom title strip is already inside our saved rectangle.
            SizeChanged += (s,e) => {
                if (full || sizingPlayer || !IsHandleCreated) return;
                if (WindowState == FormWindowState.Maximized) wasMaximized = true;
                else if (WindowState == FormWindowState.Normal)
                {
                    if (wasMaximized && !normalBounds.IsEmpty)
                    {
                        wasMaximized = false;
                        var restore = normalBounds;
                        Later(() => { if (!full && WindowState == FormWindowState.Normal) Bounds = restore; });
                    }
                    else normalBounds = Bounds;
                }
            };
            FormClosing += async (s,e) => {
                DismissContext();
                if (!finishing)
                {
                    if(e.CloseReason==CloseReason.UserClosing && ready && Visible &&
                        !exitingWindow && CanKeepPlayer() && KeepPlayerOnly())
                    {
                        e.Cancel=true;
                        return;
                    }
                    if(e.CloseReason==CloseReason.UserClosing && !ConfirmDownloadExit(false)){
                        e.Cancel=true;return;
                    }
                    closingWindow = true;
                    updates.Stop();
                    sleepTimer.Stop();
                    var cleanup = Task.WhenAll(FlushVideoResumeAsync(),ForgetAllAsync(),PauseDownloadQueueAsync());
                    if(!cleanup.IsCompleted){
                        finishing = true; e.Cancel = true;
                        await cleanup; Later(Close); return;
                    }
                }
                RememberWindow();
                ready = false; updates.Stop(); sleepTimer.Stop(); };
            FormClosed += (s,e) => {
                DisposeMusic();
                EndRecovery(); DisposeDownloads(); StopUpdates(e.CloseReason);
                if(storeRequest!=null)storeRequest.Cancel();
                if(extensionCheck!=null)extensionCheck.Cancel();
                updates.Dispose(); sleepTimer.Dispose(); fullTimer.Dispose();
            };
        }

        // Keep the system frame for Windows resize handles, snapping and keyboard commands.
        [StructLayout(LayoutKind.Sequential)]
        struct Box { public int L,T,R,B; }
        // Preserve the HWND and its placement without an animated restore.
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int style);
        const int styleIndex=-16, frameMask=0x01000000 | 0x00C00000 | 0x00040000; // maximize, caption, sizing frame
        int originalFrame;
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int val,int size);
        [DllImport("user32.dll", SetLastError=true)] static extern bool SetWindowPos(
            IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0xA1 || m.Msg == 0xA4 || m.Msg == 0xA7) DismissContext(); // Non-client presses.
            if (full && m.Msg == 0x84) { m.Result = (IntPtr)1; return; } // No edge resize in fullscreen.
            if (m.Msg == 0x83 && m.WParam != IntPtr.Zero) // WM_NCCALCSIZE
            {
                if (full) { m.Result = IntPtr.Zero; return; }
                var b = (Box)Marshal.PtrToStructure(m.LParam, typeof(Box));
                if (IsZoomed(m.HWnd))
                {
                    var a = Screen.FromRectangle(Rectangle.FromLTRB(b.L,b.T,b.R,b.B)).WorkingArea;
                    b.L = a.Left; b.R = a.Right; b.T = a.Top; b.B = a.Bottom;
                }
                else if (!full)
                {
                    int edge = Math.Max(3, (int)GetDpiForWindow(m.HWnd) * 3 / 96);
                    b.L += edge; b.R -= edge; b.T += edge; b.B -= edge;
                }
                Marshal.StructureToPtr(b,m.LParam,false);
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        async Task OpenEnvironment(string path)
        {
            ReadAcceleration();
            bool retry = false;
            // Windows sharing a WebView2 profile must use matching options until
            // the last window exits. Prefer the saved mode with extensions enabled.
            foreach (bool extensions in new[] { true, false })
            foreach (bool accelerated in new[] { hardwareAcceleration, !hardwareAcceleration })
            {
                // A failed controller can leave the outgoing connection alive
                // briefly. Immediate retries can reuse its incompatible options.
                if (retry) await Task.Delay(300);
                if (IsDisposed || Disposing) throw new OperationCanceledException();
                retry = true;
                var options = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = extensions };
                if (!accelerated) options.AdditionalBrowserArguments = "--disable-gpu";
                try
                {
                    env = await CoreWebView2Environment.CreateAsync(null, path, options);
                    // A shared runtime can reject incompatible flags as late as
                    // controller creation, even after CreateAsync succeeded.
                    var controller = env.CreateCoreWebView2ControllerOptions();
                    controller.ProfileName = "Interface";
                    await chrome.EnsureCoreWebView2Async(env, controller);
                    accelerationAtStartup = accelerated;
                    extensionsReady = extensions;
                    return;
                }
                catch (Exception error)
                {
                    env = null;
                    bool incompatible = error.GetBaseException().HResult == Program.InvalidState;
                    if (!incompatible && extensions) break;
                    if (!incompatible || (!extensions && accelerated != hardwareAcceleration)) throw;
                }
            }
        }

        async void Start(object sender, EventArgs args)
        {
            try
            {
                normalBounds = Bounds;
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                var loading = Task.Run(() => {
                    var protection=new Protection();
                    var engine=GuardEngine.Info;
                    return protection;
                });
                await OpenEnvironment(Path.Combine(Program.Data, "Profile"));
                guard = await loading;
                if (WindowEnding) return;
                ConnectInterface();
            }
            catch (Exception e) { if (!WindowEnding) { Program.Failure(e); Close(); } }
        }

        void ConnectInterface()
        {
            var control = chrome;
            var environment = env;
            var host = control.CoreWebView2;
            if(host==null){ InterfaceLost(true); return; }
            DefaultDownloads = host.Profile.DefaultDownloadFolderPath;
            environment.BrowserProcessExited += (s,e) => {
                if (control == chrome && e.BrowserProcessExitKind == CoreWebView2BrowserProcessExitKind.Failed)
                    InterfaceLost(true);
            };
            host.ProcessFailed += (s,e) => {
                if (control != chrome) return;
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) InterfaceLost(true);
                else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) InterfaceLost(false);
            };
            host.Settings.AreDefaultContextMenusEnabled = false;
            host.Settings.IsZoomControlEnabled = false;
            host.Settings.IsPinchZoomEnabled = false;
            host.Settings.AreDevToolsEnabled = false;
            host.Settings.AreBrowserAcceleratorKeysEnabled = false;
            host.Settings.AreHostObjectsAllowed = false;
            host.Settings.IsStatusBarEnabled = false;
            host.Settings.IsNonClientRegionSupportEnabled = true;
            host.Settings.IsGeneralAutofillEnabled = false;
            host.Settings.IsPasswordAutosaveEnabled = false;
            host.NavigationStarting += (s,e) => e.Cancel = e.Uri != Home;
            host.NewWindowRequested += (s,e) => e.Handled = true;
            host.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            host.WebResourceRequested += Serve;
            host.WebMessageReceived += (s,e) => {
                if (control != chrome || WindowEnding || e.Source != Home) return;
                int generation = interfaceGeneration;
                Command command;
                try { command = json.Deserialize<Command>(e.WebMessageAsJson); }
                catch (ArgumentException) { Notify("WebX couldn’t process this request."); return; }
                Later(() => {
                    if (!WindowEnding && control == chrome && generation == interfaceGeneration) HandleCommand(command);
                });
            };
            host.Navigate(Home);
        }

        void Serve(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var uri = new Uri(e.Request.Uri);
            string asset = uri.AbsolutePath.TrimStart('/');
            if (asset == "") asset = "index.html";
            string type = null;
            switch (asset)
            {
                case "index.html": type = "text/html; charset=utf-8"; break;
                case "grabber.css": case "permissions.css": case "downloads.css": case "recovery.css": case "updates.css": case "navigation.css":
                case "library.css": case "tabs-plus.css": case "profiles.css": case "collections.css": case "extras.css": case "theme.css": case "settings.css": case "profile.css": case "panels.css": type = "text/css"; break;
                case "extension-updates.js": case "extensions.js": case "bookmark-sync.js": case "library.js": case "grabber.js": case "permissions.js": case "downloads.js": case "recovery.js": case "updates.js": case "navigation.js":
                case "settings.js": case "profile.js": case "extended.js": case "hub.js": case "profiles.js": case "tabs-plus.js": case "collections.js": case "extras.js": case "shell.js": case "sites.js": case "context.js": case "brands.js": case "icons.js": case "search.js": case "addressbar.js": type = "text/javascript; charset=utf-8"; break;
                case "mark.png": type = "image/png"; break;
                case "dusk.jpg": type = "image/jpeg"; break;
            }
            var data = uri.Host == "webx.invalid" && type != null ? Program.Asset(asset) : null;
            e.Response = data == null ? env.CreateWebResourceResponse(null,404,"Not Found","") :
                env.CreateWebResourceResponse(data,200,"OK","Content-Type: " + type +
                    "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'self'; img-src 'self' data:; object-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'");
        }

        void Later(Action fn) { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { if (!IsDisposed) fn(); })); }
        void Send(object value)
        {
            if (ready && !WindowEnding) PostInterface(json.Serialize(value));
        }
        void Notify(string text) { Send(new { kind = "toast", text }); }
        void Shell(string action) { chrome.Focus(); Send(new { kind = "key", action }); }
        void Render()
        {
            if (!ready || active == null || WindowEnding || InterfaceCore()==null) return;
            TrackRecovery();
            dirty = false;
            var a = active;
            bool canGoForward = false;
            int zoom = preferences.pageZoom;
            // A page controller can detach before the interface receives the
            // process exit event. Don't run the timer through a stale controller.
            try
            {
                var page = a.Core;
                canGoForward = page != null && page.CanGoForward;
                zoom = CurrentZoom(a);
            }
            catch (InvalidOperationException) { InterfaceLost(true); return; }
            catch (COMException) { InterfaceLost(true); return; }
            var playlist = PlaylistLink.Parse(a.Url);
            Text = a.Private ? "Private browsing  –  WebX" : profileLabel + windowLabel + a.Title + "  –  WebX";
            Send(new {
                kind = "state", active = a.Id, hasLogin=HasLogin(a), folder=FolderName(), extensionsReady, gain = a.Gain,
                musicTab=musicTab==null || musicTab.Private!=a.Private ? 0 : musicTab.Id,
                musicSite=MusicSite(a),
                playlist=playlist==null?null:(playlist.IsMix?"YouTube Mix":"Entire playlist"),
                keepPlayer=CanKeepPlayer(),
                storeId = !a.Private && !a.Busy ? ExtensionStore.ListingId(a.Url) : null,
                sideTab=sideTab==null?0:sideTab.Id, splitPercent, rightFocused, engineRules=GuardEngine.Info.rules,
                eqEnabled = a.EqEnabled, bands = a.Bands, delayMs = a.DelayMs, privateWindow, options = Options(a), startup = Program.Startup, appSite = Program.AppSite, accent = a.Accent, errorText = a.ErrorText, crashed = a.PageCrashed,
                hardwareAcceleration, accelerationPending = hardwareAcceleration != accelerationAtStartup,
                tabs = tabs.Select(t => new { id=t.Id, title=t.Title, url=t.Url, icon=t.Icon, busy=t.Busy, hidden=t.Private, pinned=t.Pinned, group=t.Group, canSleep=CanSleepTab(t), audio=t.Audio, muted=t.Muted, sleeping=t.Sleeping||t.Deferred }).ToArray(),
                back = a.View != null || a.Prev != null, forward = a.Next != null || canGoForward,
                host = Protection.Host(a.Url), enabled = guard.Enabled(Protection.Host(a.Url), a.Private),
                hits = a.Hits, domains = a.Domains.Take(60).ToArray(), rules = guard.Count, updating = guard.Updating,
                zoom,
                memory = mode, maximized = WindowState == FormWindowState.Maximized, full
            });
        }

        void LayoutContent()
        {
            if (sizingPlayer || active == null || active.View == null || WindowState == FormWindowState.Minimized) return;
            bool visible=full || (!catalog && !manager);
            active.View.Visible = visible && active.ErrorText==null;
            int x = full ? 0 : left, y = full ? 0 : top;
            var target = new Rectangle(x,y, Math.Max(1, ClientSize.Width-x-(full ? 0 : right)), Math.Max(1, ClientSize.Height-y));
            if(sideTab!=null && sideTab.View!=null)
            {
                bool both=visible && !full && target.Width>180;
                sideTab.View.Visible=both && sideTab.ErrorText==null;
                if(both)
                {
                    int divider=(target.Width-5)*splitPercent/100;
                    var first=new Rectangle(x,y,divider,target.Height);
                    var second=new Rectangle(x+divider+5,y,target.Width-divider-5,target.Height);
                    sideTab.View.Bounds=rightFocused?first:second;
                    target=rightFocused?second:first;
                }
            }
            if (active.View.Bounds != target) active.View.Bounds = target;
        }
        void EndSplit()
        {
            var other=sideTab;
            sideTab=null; rightFocused=false;
            if(other!=null && other.View!=null)Background(other);
        }
        void SplitWith(Tab other)
        {
            if(active==null || active.View==null || full || other==active || other.Private!=active.Private ||
                String.IsNullOrEmpty(other.Url))return;
            EndSplit();
            if(other.Deferred){other.Deferred=false;Go(other,other.Url);}
            if(other.View==null)return;
            sideTab=other;splitPercent=50;
            Wake(other);
            LayoutContent();
            other.View.BringToFront();
            Render();
        }
        void Window(bool hidden)
        {
            Process.Start(new ProcessStartInfo(Application.ExecutablePath,Program.ProfileArgs+(hidden ? "--private" : "--new")) { UseShellExecute=false });
        }
        void Fullscreen() { SetFullscreen(!full, false); }

        // Keep the same native window, maximize state and renderer throughout.
        // Replacing FormBorderStyle or restoring before maximizing can expose
        // several intermediate frames at different sizes during a movie.
        void SetFullscreen(bool enter, bool player)
        {
            if (enter == full || sizingPlayer || IsDisposed || WindowState == FormWindowState.Minimized) return;
            DismissContext();
            HideSuggestions();
            if (!enter)
            {
                if (!player && active != null && active.Core != null && active.Core.ContainsFullScreenElement)
                    ExitPlayer(active.Core);
                fullTimer.Stop();
                hint.Hide();
            }
            else previousBounds = Bounds;
            var target = enter ? Screen.FromControl(this).Bounds : previousBounds;

            const uint keepZOrder = 0x0004, noActivate = 0x0010, frameChanged = 0x0020;
            sizingPlayer = true;
            SuspendLayout();
            try
            {
                full = enter;
                var style=GetWindowLong(Handle,styleIndex);
                if (enter) originalFrame = style & frameMask;
                SetWindowLong(Handle,styleIndex,(style & ~frameMask) | (enter ? 0 : originalFrame));
                if (!SetWindowPos(Handle, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height,
                    keepZOrder | noActivate | frameChanged))
                {
                    SetWindowLong(Handle,styleIndex,style);
                    full = !enter;
                    Notify("Couldn’t switch fullscreen mode.");
                    return;
                }
                playerFull = enter && player;
                int corners = enter ? 1 : 0;
                DwmSetWindowAttribute(Handle, 33, ref corners, sizeof(int));
            }
            finally
            {
                sizingPlayer = false;
                LayoutContent();
                ResumeLayout(true);
            }
            if (enter)
            {
                hint.Text = (active == null || active.Url == "" ? "WebX" : Protection.Host(active.Url)) + "    •    Press Esc to exit full screen";
                hint.SetBounds(Math.Max(0,(ClientSize.Width - 520)/2),24,Math.Min(520,ClientSize.Width),44);
                hint.Show(); hint.BringToFront(); fullTimer.Start();
            }
            Render();
        }
        async void ExitPlayer(CoreWebView2 core)
        {
            try { await core.ExecuteScriptAsync("if (document.fullscreenElement) document.exitFullscreen().catch(()=>{});"); }
            catch (Exception) { /* The player may have navigated or the tab closed. */ }
        }

        Tab Add(string url, bool hidden, bool focus)
        {
            var t = new Tab { Id = ++sequence, Private = privateWindow || hidden };
            tabs.Add(t);
            if (focus) SelectTab(t);
            if (!String.IsNullOrEmpty(url)) Go(t,url);
            else if (focus) Shell("newAddress");
            return t;
        }
        Tab PrepareSession(string[] links,int index,int pinnedCount=0)
        {
            if (privateWindow || preferences.noHistory || active==null || active.Private ||
                active.Url!="" || tabs.Count!=1 || links==null) return null;

            // Reuse the empty startup tab. Only the selected page needs a renderer.
            Tab selected=null;
            for (int i=0; i<links.Length && tabs.Count<24; i++)
            {
                if (!Address.IsWeb(links[i])) continue;
                var tab=active.Url=="" ? active : Add(null,false,false);
                tab.Url=links[i];
                tab.Pinned=i<pinnedCount;
                tab.Title=Protection.Host(tab.Url);
                tab.Deferred=true;
                if (i==index) selected=tab;
            }
            return selected ?? (active.Deferred ? active : null);
        }

        void SelectTab(Tab t)
        {
            if (t == null || !tabs.Contains(t)) return;
            HideTabCard();
            if(active!=t)CancelLinkChecks();
            DismissContext();
            HideSuggestions();
            if (full && t != active) Fullscreen();
            if(t!=active && t==sideTab)
            {
                sideTab=active;
                rightFocused=!rightFocused;
            }
            else if(t!=active)
            {
                EndSplit();
                if(active!=null && active.View!=null)Background(active);
            }
            bool switching=t!=active;
            if (switching) catalog=manager=false;
            active = t;
            if (t.Deferred) {
                t.Deferred=false;
                Go(t,t.Url);
                return;
            }
            LayoutContent();
            if (t.View != null)
            {
                Wake(t);
                t.View.BringToFront(); t.View.Visible = !catalog && !manager && t.ErrorText==null;
                if (t.Ready) t.View.Focus();
                if (switching && t.Ready) CheckSavedLogin(t);
                if (switching) QueueTabPreview(t);
            }
            else chrome.Focus();
            Render();
        }
        void Remove(Tab t, bool batch=false)
        {
            if (t == null || !tabs.Contains(t)) return;
            if(t.Private && !tabs.Any(x=>x!=t && x.Private) && !ConfirmDownloadExit(true))return;
            if (full && t == active) Fullscreen();
            Tab paired=t==active?sideTab:null;
            if(t==active || t==sideTab)EndSplit();
            int index = tabs.IndexOf(t);
            tabs.Remove(t);
            var popup = t.View == null ? null : t.View.Tag as PopupSource;
            if (popup == null || popup.BlockedUrl == null) RememberClosed(t);
            DropView(t);
            if (!tabs.Any(x => x.Private)) { guard.ResetPrivate(); ResetPrivateOptions(); ClearPrivateDownloads(); }
            if (tabs.Count == 0 && privateWindow) { active = null; Close(); }
            else if (tabs.Count == 0) { active = null; Add(null,false,true); }
            else if (t == active) SelectTab(paired??tabs[Math.Min(index,tabs.Count-1)]);
            else if (!batch) Render();
        }
        void DropView(Tab t)
        {
            ClearTabPreview(t);
            if(t==musicTab)CloseMusic();
            if (t.Core != null) Forget(t);
            var view = t.View; t.View = null; t.Ready = t.Sleeping = t.Waiting = t.PlayerSleep = false; t.Downloading = 0;
            t.RetrySleepAt = DateTime.MinValue;
            if (view != null) ReleaseWithVideoResume(view);
        }
        void ToHome(bool back)
        {
            EndSplit();
            if (active.View == null) { Shell("address"); return; }
            if (full) Fullscreen();
            var t = active;
            t.Prev = back ? null : t.Url;
            t.Next = back ? t.Url : null;
            DropView(t);
            t.Busy = t.Audio = t.Muted = false; t.Hits = 0; t.Domains.Clear();
            t.Url = t.Icon = ""; t.Title = "New tab"; t.ErrorText=t.Accent=null; t.PageCrashed=false;
            chrome.Focus(); Render();
        }
        void NavigateHistory(bool back)
        {
            var a = active;
            if (a.View == null) { var u = back ? a.Prev : a.Next; if (u != null) Go(a,u); return; }
            if (back && (a.Core == null || !a.Core.CanGoBack)) { ToHome(true); return; }
            if (a.Core == null) return;
            CaptureBeforeNavigation(a);
            if (back) a.Core.GoBack(); else if (a.Core.CanGoForward) a.Core.GoForward();
        }
    }
}
