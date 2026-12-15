using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        sealed class Command
        {
            public string cmd {get;set;}
            public Preferences prefs {get;set;}
            public bool catalog {get;set;}
            public bool manager {get;set;}
            public bool history {get;set;}
            public bool bookmarks {get;set;}
            public BookmarkSync.Item[] items {get;set;}
            public string[] links {get;set;}
            public string field {get;set;}
            public string package {get;set;}
            public string selection {get;set;}
            public string value {get;set;}
            public bool undo {get;set;}
            public bool light {get;set;}
            public bool showFull {get;set;}
            public int x {get;set;}
            public int y {get;set;}
            public int id {get;set;}
            public int index {get;set;}
            public int pinnedCount {get;set;}
            public bool eqEnabled {get;set;}
            public int gain {get;set;}
            public int delayMs {get;set;}
            public int[] bands {get;set;}
            public string url {get;set;}
            public string provider {get;set;}
            public int top {get;set;}
            public int left {get;set;}
            public int right {get;set;}
        }

        async void HandleCommand(Command c)
        {
            if (c == null || IsDisposed) return;
            try
            {
                if (c.cmd == "layout")
                {
                    if (full || sizingPlayer) return;
                    top = c.top; left = c.left; right = c.right; catalog=c.catalog; manager=c.manager;
                    LayoutContent(); return;
                }
                if (c.cmd == "ready")
                {
                    InterfaceReady(c.index);
                    return;
                }
                if (!ready) return;
                if (c.cmd == "importSources" || c.cmd == "browserImport") { await ImportBrave(c); return; }
                if (c.cmd == "dismissContext") { DismissContext(); return; }
                var t = c.id == 0 ? active : tabs.FirstOrDefault(x => x.Id == c.id);
                if (t == null) return;
                var core = t.Core;
                switch (c.cmd)
                {
                    case "prefs": SetPreferences(c.prefs); ConfigureRecovery(); RestoreDownloadQueue(); break;
                    case "recovery": RecoveryCommand(c.field); break;
                    case "logins": if (t==active) LoginCommand(t,c.field,c.light); break;
                    case "library": LibraryCommand(c); break;
                    case "permissions": await ManagePermissions(t,c); break;
                    case "bookmarkSync": await SyncBookmarks(c); break;
                    case "webxUpdate": WebXUpdate(c.field); break;
                    case "acceleration": SetAcceleration(c.index != 0); break;
                    case "chooseDownloads": ChooseDownloads(); break;
                    case "defaultStatus": CheckDefaultBrowser(); break;
                    case "defaultApps":
                        try { RegisterForWindows(); }
                        catch { Notify("Couldn’t set up WebX. Check Windows Settings → Apps → Default apps."); }
                        break;
                    case "pin":
                        Process.Start(new ProcessStartInfo("explorer.exe", "/select,\""+Application.ExecutablePath+"\"") { UseShellExecute=true });
                        break;
                    case "extensionUpdates": CheckExtensionUpdates(c.field,c.value); break;
                    case "extensions":
                        if(extensionsReady)Extensions(c.field,c.value,c.id,c.x,c.y);
                        else Notify("Reopen all WebX windows to manage extensions");
                        break;
                    case "title": windowLabel=String.IsNullOrWhiteSpace(c.value)?"":c.value+" · "; Render(); break;
                    case "stats":
                        System.Collections.Generic.IEnumerable<CoreWebView2ProcessExtendedInfo> info=null;
                        try { info=await env.GetProcessExtendedInfosAsync(); }
                        catch (Exception) { /* The runtime may not have process details. Publish unavailable rows. */ }
                        if(!IsDisposed) Send(new {kind="stats",items=tabs.Select(x=>new {id=x.Id,bytes=TabBytes(x,info)}).ToArray()});
                        break;
                    case "readProgress": await ReadProgress(t,c); break;
                    case "webSuggest": await WebSuggest(t,c); break;
                    case "profiles": ProfileAction(c); break;
                    case "tabTools": TabTool(t,c); break;
                    case "extras": await ExtraAction(t,c); break;
                    case "option": Option(t,c.field,c.index); break;
                    case "restore":
                        SelectTab(PrepareSession(c.links,c.index,c.pinnedCount));
                        break;
                    case "window": Window(false); break;
                    case "privateWindow": Window(true); break;
                    case "gain": SetGain(t,c.index); break;
                    case "eq": SetEqualizer(t,c.eqEnabled,c.bands); break;
                    case "delay": SetDelay(t,c.index); break;
                    case "applyAudio": ApplyAudioPreset(t,c); break;
                    case "pip": TogglePiP(t); break;
                    case "music": OpenMusic(false); break;
                    case "tray": MinimizeToTray(); break;
                    case "mediaFile": if(t==active && (c.field=="mp3" || c.field=="mp4"))ChooseMedia(t,t.Url,c.field=="mp3"); break;
                    case "mediaPlaylist":
                        if(t==active && (c.field=="mp3" || c.field=="mp4")){
                            var playlist=PlaylistLink.Parse(t.Url);
                            if(playlist!=null)ChooseMedia(t,playlist.Url,c.field=="mp3",playlist);
                        }
                        break;
                    case "mediaInfo": InspectPlayback(t,false); break;
                    case "resync": InspectPlayback(t,true); break;
                    case "directAudio": DirectAudio(t); break;
                    case "print": case "find": case "save": case "copyUrl": PageTool(c.cmd); break;
                    case "context": Context(c); break;
                    case "suggest": Suggestions(c); break;
                    case "cancelSuggest": HideSuggestions(); break;
                    case "copyClean": CopyText(CleanLink.Clean(c.value)); break;
                    case "memory": ConfigureMemory(c.index); Render(); break;
                    case "sleep": SleepIdle(true); break;
                    case "navigate":
                    case "backgroundLink":
                    case "newlink":
                        var url = Address.Resolve(c.url,c.provider);
                        if (url == null) { Notify("Enter a web address or search term"); return; }
                        if (c.cmd == "navigate") Go(t,url); else Add(url,t.Private,c.cmd=="newlink");
                        break;
                    case "new": Add(null,t.Private,true); break;
                    case "private": Add(null,true,true); break;
                    case "reopen": ReopenClosed(); break;
                    case "select": SelectTab(t); break;
                    case "split": SplitWith(t); break;
                    case "splitSize": splitPercent=Math.Max(30,Math.Min(70,c.index)); LayoutContent(); Render(); break;
                    case "endSplit": EndSplit(); LayoutContent(); Render(); break;
                    case "close": Remove(t); break;
                    case "reorder": ReorderTab(t,c.index); break;
                    case "back": if(manager)Shell("dismiss");else if(catalog)Shell("settingsBack");else NavigateHistory(true); break;
                    case "forward": if(catalog)Shell("settingsForward");else NavigateHistory(false); break;
                    case "home": if(catalog)Shell("dismiss");else ToHome(false); break;
                    case "reload":
                        if (core != null) { if (t.Busy) core.Stop(); else ReloadPage(t); }
                        break;
                    case "refresh": if (core != null) ReloadPage(t); break;
                    case "hardRefresh":
                        if(core!=null)await core.CallDevToolsProtocolMethodAsync("Page.reload","{\"ignoreCache\":true}");
                        break;
                    case "stop": if (core != null) core.Stop(); break;
                    case "mute": ToggleMute(t); break;
                    case "reader": ToggleReader(t); break;
                    case "focus": if (core != null) t.View.Focus(); break;
                    case "zoom":
                        if (t == active) ChangeZoom(t,c.index);
                        break;
                    case "guard":
                        if (core == null) break;
                        guard.Toggle(Protection.Host(t.Url), t.Private);
                        ApplyOptions(t);
                        Render();
                        await RefreshPlayerFilters(t);
                        if(!IsDisposed && t.Core==core)ReloadPage(t);
                        break;
                    case "update":
                        if (guard.Updating) break;
                        var updating = guard.Update(); Render();
                        try { await updating; Notify("Domain list updated"); }
                        catch { Notify("Couldn’t update the domain list. WebX is still using the previous list."); }
                        Render(); break;
                    case "clear":
                        var target = tabs.FirstOrDefault(x => x.Ready && !x.Private);
                        WebView2 temporary = null;
                        try
                        {
                            var profile = target == null ? null : target.Core.Profile;
                            if (profile == null)
                            {
                                temporary = new WebView2 { Visible=false };
                                Controls.Add(temporary);
                                var opts = env.CreateCoreWebView2ControllerOptions();
                                opts.ProfileName = "Browser";
                                await temporary.EnsureCoreWebView2Async(env,opts);
                                profile = temporary.CoreWebView2.Profile;
                            }
                            var kinds = (CoreWebView2BrowsingDataKinds)0;
                            if ((c.index & 1)!=0 || c.index==0) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
                            if ((c.index & 2)!=0) kinds |= CoreWebView2BrowsingDataKinds.AllSite;
                            if ((c.index & 4)!=0) kinds |= CoreWebView2BrowsingDataKinds.DiskCache;
                            await profile.ClearBrowsingDataAsync(kinds);
                            if ((c.index & 2)!=0) Send(new {kind="sitesCleared"});
                            if ((kinds & CoreWebView2BrowsingDataKinds.BrowsingHistory)!=0) {
                                ClearSiteZoom(); ClearRecovery(); Send(new { kind="cleared" });
                            }
                            else Notify("Selected browser data cleared");
                        }
                        finally { if (temporary != null) temporary.Dispose(); }
                        break;
                    case "downloads": Shell("downloads"); break;
                    case "download": if(t==active)DownloadCommand(c.field,c.value,c.package,c.index); break;
                    case "checkLinks": if(t==active)await CheckDownloadLinks(t,c); break;
                    case "stopChecks": CancelLinkChecks(c.index); break;
                    case "fileLinks": await FindFileLinks(t,c.index); break;
                    case "folder":
                        var folder = FolderName();
                        if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
                        else Notify("Downloads folder is unavailable");
                        break;
                    case "min": WindowState = FormWindowState.Minimized; break;
                    case "max": WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
                    case "closeWindow": Close(); break;
                    case "quit": ExitWebX(); break;
                    case "full": Fullscreen(); break;
                    case "enterFull": SetFullscreen(true,false); break;
                    case "exitFull": SetFullscreen(false,false); break;
                    case "tools": if (core != null) core.OpenDevToolsWindow(); break;
                }
            }
            catch (Exception) { Notify("WebX couldn’t finish that action"); }
        }

        // Accelerator callbacks run while Chromium is waiting. Always defer browser work.
        long TabBytes(Tab t, System.Collections.Generic.IEnumerable<CoreWebView2ProcessExtendedInfo> info)
        {
            if(info==null || t.Core==null)return 0;
            try {
                var proc = info.First(p=>p.AssociatedFrameInfos.Any(f=>f.FrameId==t.Core.FrameId));
                using(var process=Process.GetProcessById((int)proc.ProcessInfo.ProcessId)) return process.PrivateMemorySize64;
            }
            catch { return 0; }
        }

        void KeysDown(object sender, KeyEventArgs e)
        {
            if (!ready || active == null) return;
            if (activeContext != null && e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                Later(DismissContext);
                return;
            }
            string cmd = null, ui = null;
            int select = -1;
            var key = e.KeyCode;
            if (e.Control && !e.Alt)
            {
                if (HandleZoomKey(key,e)) return;
                if (key == Keys.T) cmd = e.Shift ? "reopen" : "new";
                if (key == Keys.N) cmd = e.Shift ? "privateWindow" : "window";
                if (key == Keys.Delete && e.Shift) ui = "erase";
                if (key == Keys.W || key == Keys.F4) cmd = "close";
                if (key == Keys.L || key == Keys.E) ui = "address";
                if (key == Keys.D) ui = "star";
                if (key == Keys.B) ui = e.Shift?"bookmarkBar":"bookmarks";
                if (key == Keys.H) ui = "history";
                if (key == Keys.J) ui = "downloadManager";
                if (key == Keys.R) cmd = e.Shift?"hardRefresh":"refresh";
                if (key == Keys.F5) cmd = "hardRefresh";
                if (key == Keys.Oemcomma) ui = "settings";
                if (key == Keys.F && sender==chrome && !catalog && active.Core!=null) cmd = "find";
                if (key == Keys.S && sender==chrome && active.Core!=null) cmd = "save";
                if (key == Keys.P && sender==chrome && active.Core!=null) cmd = "print";
                if (key == Keys.Y && e.Shift) cmd = "resync";
                if (key == Keys.M && e.Shift) cmd = "music";
                if (key == Keys.A && e.Shift) ui = "tabsearch";
                if (key == Keys.Space) ui = "tools";
                if (key == Keys.K) ui = "commands";
                if (key == Keys.S && e.Shift) { cmd = null; ui = "capture"; }
                if (e.Shift && (key == Keys.PageUp || key == Keys.PageDown))
                {
                    var moving = active;
                    int step = key == Keys.PageUp ? -1 : 1;
                    e.Handled = true;
                    Later(() => ReorderTab(moving,tabs.IndexOf(moving)+step));
                    return;
                }
                if (key == Keys.Tab || key == Keys.PageDown || key == Keys.PageUp)
                    select = (tabs.IndexOf(active) + (e.Shift || key == Keys.PageUp ? -1 : 1) + tabs.Count) % tabs.Count;
                if (key >= Keys.D1 && key <= Keys.D9) select = key == Keys.D9 ? tabs.Count-1 : (int)key-(int)Keys.D1;
            }
            else if (e.Alt)
            {
                if (key == Keys.Left) cmd = "back";
                if (key == Keys.Right) cmd = "forward";
                if (key == Keys.Home) cmd = "home";
                if (key == Keys.D) ui = "address";
                if (key == Keys.F) ui = "hub";
                if (key == Keys.R && !e.Shift && !catalog && !manager) cmd = "reader";
            }
            else
            {
                if (key == Keys.F5) cmd = "refresh";
                if (key == Keys.Escape && e.Shift && !full) ui = "tasks";
                if (key == Keys.F6) ui = "address";
                if (key == Keys.F11 || (full && key == Keys.Escape)) cmd = full ? "exitFull" : "enterFull";
                if (key == Keys.Escape && active.Busy && sender != chrome && !full) cmd = "stop";
            }
            if (cmd == null && ui == null && select < 0) return;
            e.Handled = true;
            Later(() => {
                if (ui != null) { if (full) Fullscreen(); Shell(ui); }
                else if (cmd != null) HandleCommand(new Command { cmd = cmd });
                else if (select < tabs.Count) SelectTab(tabs[select]);
            });
        }
    }
}

