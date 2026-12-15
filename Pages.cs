using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        // A player click can open a benign-looking relay which immediately
        // redirects. Keep only the opener identity, not a reference to its view.
        sealed class PopupSource
        {
            public int Id;
            public ulong Navigation;
            public ulong? FirstRequest;
            public string BlockedUrl;
            public DateTime Started;
        }

        void CountBlock(Tab t, string request)
        {
            t.Hits++;
            if (t.Domains.Count < 60) t.Domains.Add(Protection.Host(request));
            if (t == active && !full) dirty = true;
        }

        bool BlockPopup(Tab opener, string url)
        {
            var host = Protection.Host(opener.Url);
            if (host.Length == 0 || host == Protection.Host(url) || !guard.Enabled(host,opener.Private) ||
                Options(host,opener.Private).ads == 0) return false;
            GuardEngine.Decision match = null;
            try { match = GuardEngine.Match(url,opener.Url,"document","GET"); }
            catch (Exception) { /* Domain and campaign checks still work without the native engine. */ }
            if (match == null || !match.block)
            {
                if (match != null && match.exception) return false;
                if (!guard.Block(url,opener.Url,opener.Private) && !Guard.IsAdPopup(url)) return false;
            }
            CountBlock(opener,url);
            return true;
        }

        void ReloadPage(Tab t)
        {
            if (t.Core==null) return;
            t.View.Tag = null;
            CaptureBeforeNavigation(t);
            t.Core.Reload();
        }

        async void Go(Tab t, string url, PopupSource popup = null)
        {
            if (!Address.IsWeb(url)) { Notify("Enter a web address or search term"); return; }
            if (t.View != null) t.View.Tag = null;
            t.Prev = t.Next = null;
            if (t.Core != null)
            {
                CaptureBeforeNavigation(t);
                t.Core.Navigate(url);
                if (t == active) t.View.Focus();
                return;
            }
            t.Url = url; t.Title = Protection.Host(url); t.Busy = true;
            if (t.View != null) { Render(); return; }
            var view = new WebView2 { Visible = false, DefaultBackgroundColor = Color.FromArgb(24,26,33), AllowExternalDrop = false, Tag = popup };
            t.View = view;
            Controls.Add(view);
            if (t == active) SelectTab(t);
            try
            {
                var options = env.CreateCoreWebView2ControllerOptions();
                options.ProfileName = t.Private ? "Private" : "Browser";
                options.IsInPrivateModeEnabled = t.Private;
                await view.EnsureCoreWebView2Async(env, options);
                if (view.IsDisposed || view != t.View || IsDisposed) return;
                if (view.CoreWebView2.Profile.IsInPrivateModeEnabled != t.Private)
                    throw new InvalidOperationException("Unexpected browsing profile");
                t.PlayerFilter=null;
                await PreparePlayerFilter(t,view);
                if (view.IsDisposed || view!=t.View || IsDisposed) return;
                await PreparePageFilter(t, view, t.Url);
                if (view.IsDisposed || view!=t.View || IsDisposed) return;
                await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(VideoMenuScript);
                if (view.IsDisposed || view!=t.View || IsDisposed) return;
                t.Ready = true;
                if (t.Muted) view.CoreWebView2.IsMuted = true;
                Connect(t, view);
                LowerTarget(t);
                t.Core.Navigate(t.Url);
                if (t == active) view.Focus();
            }
            catch (Exception)
            {
                if (view != t.View || IsDisposed) return;
                Remove(t);
                Notify("This tab could not start. Try opening it again.");
            }
        }

        static string HistoryRoute(string url)
        {
            int hash=url.IndexOf('#');
            return hash<0 ? url : url.Substring(0,hash);
        }

        void Connect(Tab t, WebView2 view)
        {
            var core = view.CoreWebView2;
            string previousPage = "";
            string loadedRoute=null, pendingTitle=null;
            DateTime changedAt = DateTime.MinValue;
            ConnectAudio(t, view);
            ConnectVideoResume(t, view);
            view.Disposed += (s,e) => {
                if (t.Filter.View != view) return;
                t.Filter.Revision++;
                t.Filter.View = null;
                t.Filter.Rules = null;
                t.Filter.Pending = null;
            };
            core.DOMContentLoaded += (s,e) => {
                if (t.View!=view || e.NavigationId!=t.Navigation) return;
                UpdateYouTubeGuard(t);
                ApplyPageFilter(t,view,e.NavigationId);
            };
            core.ContainsFullScreenElementChanged += (s,e) => Later(() => {
                if (IsDisposed || t != active || view != t.View || t.Core == null) return;
                if (core.ContainsFullScreenElement) SetFullscreen(true, true);
                else if (playerFull) SetFullscreen(false, true);
            });
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsNonClientRegionSupportEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = true;
            ApplyPrefs(t,true);
            view.KeyDown += KeysDown;
            view.Enter += (s,e) => {
                if (t==sideTab && view==t.View && view.Visible && !full) SelectTab(t);
                if (t != active || view != t.View) return;
                DismissContext();
                HideSuggestions();
                Send(new { kind="pageFocus", id=t.Id, pointer=Control.MouseButtons!=MouseButtons.None });
            };
            view.GotFocus += (s,e) => { if (t == active && view == t.View) DismissContext(); };
            core.ContextMenuRequested += (s,e) => {
                DismissContext();
                try { if(view==t.View){MediaMenu(t,e); ExtraMenu(t,e);} }
                catch(Exception){ /* Keep the default menu available if a frame disappears. */ }
            };
            view.ZoomFactorChanged += (s,e) => dirty = true;
            core.NavigationStarting += (s,e) => {
                if (t.View != view)
                {
                    e.Cancel=e.Uri!="about:blank" || !blankingDownloadViews.Remove(view);
                    return;
                }
                if (!Address.IsWeb(e.Uri))
                {
                    e.Cancel = true;
                    if (t == active) Notify("Only HTTP and HTTPS addresses can open here");
                    return;
                }
                var popup = view.Tag as PopupSource;
                if (popup != null)
                {
                    if (!popup.FirstRequest.HasValue)
                    {
                        popup.FirstRequest = e.NavigationId;
                        popup.Started = DateTime.UtcNow;
                    }
                    else if ((e.IsRedirected && e.NavigationId == popup.FirstRequest) ||
                        (!e.IsUserInitiated && DateTime.UtcNow - popup.Started < TimeSpan.FromSeconds(5)))
                    {
                        var opener = tabs.FirstOrDefault(p => p.Id == popup.Id && p.Navigation == popup.Navigation);
                        if (opener != null && BlockPopup(opener,e.Uri))
                        {
                            popup.BlockedUrl = HistoryRoute(e.Uri);
                            e.Cancel = true;
                            t.Busy = false;
                            var navigation = t.Navigation;
                            Later(() => {
                                if (t.View != view || view.Tag != popup || t.Navigation != navigation) return;
                                if (t == active && tabs.Contains(opener)) SelectTab(opener);
                                Remove(t);
                            });
                            return;
                        }
                    }
                    else view.Tag = null;
                }
                if (!e.IsRedirected)
                {
                    previousPage = t.Url;
                    changedAt = DateTime.UtcNow;
                    t.Hits = 0; t.Domains.Clear(); t.Icon = "";
                }
                ClearTabPreview(t);
                t.Navigation = e.NavigationId;
                t.ErrorText = t.Accent = null;
                t.PageCrashed = false;
                if (t==active || t==sideTab) LayoutContent();
                if (Protection.Host(t.Url)!=Protection.Host(e.Uri)) Forget(t);
                t.Url = e.Uri; t.Busy = true; dirty = true;
                ApplyOptions(t);
                QueuePageFilter(t,view,e.Uri);
            };
            core.SourceChanged += (s,e) => {
                if (t.View != view) return;
                if (e.IsNewDocument) loadedRoute=pendingTitle=null;
                var source=core.Source;
                bool changed=t.Url!=source;
                if(changed)ClearTabPreview(t);
                if (!Address.IsWeb(source)) return;
                t.Url = source; dirty = true;
                if(changed && !t.Busy)QueueTabPreview(t);
                // pushState, replaceState and same-document Back/Forward don't
                // complete a new navigation. Track only path or query changes
                // within an already loaded regular page, ignoring anchor jumps.
                if (loadedRoute==null || t.Busy) return;
                var route=HistoryRoute(source);
                if (route==loadedRoute) return;
                loadedRoute=route;
                pendingTitle=null;
                if (HasLogin(t)) CheckSavedLogin(t);
                if (preferences.noHistory || route.Length>8192) return;
                Send(new {kind="visit", url=route, title=t.Title});
                pendingTitle=route;
            };
            core.HistoryChanged += (s,e) => dirty = true;
            core.DocumentTitleChanged += (s,e) => {
                if (t.View != view) return;
                var title = core.DocumentTitle.Trim();
                t.Title = title.Length == 0 ? Protection.Host(t.Url) : title.Substring(0,Math.Min(title.Length,240));
                dirty = true;
                // Site routers often set the new title just after changing the URL.
                if (pendingTitle!=null)
                {
                    if (!t.Busy && !preferences.noHistory)
                        Send(new {kind="visitTitle", url=pendingTitle, title=t.Title});
                    pendingTitle=null;
                }
            };
            core.NavigationCompleted += (s,e) => {
                if (t.View != view || t.Navigation != e.NavigationId) return;
                t.Busy = false; dirty = true;
                if (!e.IsSuccess) ShowLoadFailure(t,e.WebErrorStatus);
                else { ApplySiteZoom(t); ReadPageColor(t); }
                var source=core.Source;
                if (!Address.IsWeb(source)) return;
                t.Url = source;
                // A page restored by Back/Forward may skip DOMContentLoaded.
                if (e.IsSuccess)
                {
                    UpdateYouTubeGuard(t);
                    ApplyPageFilter(t,view,e.NavigationId);
                }
                if (!e.IsSuccess || t.Private) return;
                QueueTabPreview(t);
                CheckSavedLogin(t);
                loadedRoute=HistoryRoute(source);
                pendingTitle=null;
                if (!preferences.noHistory && source.Length<=8192)
                    Send(new {kind="visit", url=source, title=t.Title});
            };
            core.FaviconChanged += async (s,e) => {
                try
                {
                    using (var img = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
                    using (var data = new MemoryStream())
                    {
                        if (img == null || t.View != view) return;
                        img.CopyTo(data);
                        if (data.Length > 0 && data.Length <= 24000)
                            t.Icon = "data:image/png;base64," + Convert.ToBase64String(data.ToArray());
                        dirty = true;
                    }
                }
                catch (Exception) { /* The tab or its icon may already have changed. */ }
            };
            core.IsDocumentPlayingAudioChanged += (s,e) => {
                if(t.View!=view)return;
                t.Audio=core.IsDocumentPlayingAudio;
                if(t.Audio)t.LastAudio=DateTime.UtcNow;
                dirty=true;
            };
            core.IsMutedChanged += (s,e) => { if (t.View == view) t.Muted = core.IsMuted; dirty = true; };
            core.NewWindowRequested += (s,e) => {
                e.Handled = true;
                if (t.View != view) return;
                string link = e.Uri;
                bool web = Address.IsWeb(link);
                if (web && BlockPopup(t,link)) return;
                if (e.IsUserInitiated && web)
                {
                    bool foreground = (ModifierKeys & Keys.Control) == 0;
                    var popup = new PopupSource { Id = t.Id, Navigation = t.Navigation };
                    Later(() => {
                        if (t.View != view || finishing) return;
                        var child = Add(null,t.Private,false);
                        if (foreground) SelectTab(child);
                        Go(child,link,popup);
                    });
                }
                else if (t == active) Notify("Pop-up blocked");
            };
            core.WindowCloseRequested += (s,e) => Later(() => { if (view == t.View) Remove(t); });
            core.LaunchingExternalUriScheme += (s,e) => e.Cancel = true;
            core.PermissionRequested += (s,e) => {
                if (t.View==view) return;
                e.SavesInProfile=false;
                e.State=CoreWebView2PermissionState.Deny;
            };
            core.DownloadStarting += (s,e) => {
                if (t.View != view) { e.Cancel = true; return; }
                AskDownload(e, () => TrackDownload(t,view,e));
            };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (s,e) => {
                // A script redirect can already have a document request pending
                // when NavigationStarting cancels it. Do not send that request.
                var popup = view.Tag as PopupSource;
                if (e.ResourceContext == CoreWebView2WebResourceContext.Document && popup != null &&
                    popup.BlockedUrl != null && popup.BlockedUrl == HistoryRoute(e.Request.Uri))
                {
                    e.Response = env.CreateWebResourceResponse(null,403,"Blocked by WebX Guard","Cache-Control: no-store\r\nContent-Length: 0");
                    return;
                }
                if (t.View != view || t.Url.Length == 0) return;
                var request = e.Request.Uri;
                if (!String.IsNullOrEmpty(preferences.language) && (request.StartsWith("https://")||request.StartsWith("http://")))
                    e.Request.Headers.SetHeader("Accept-Language",preferences.language);
                // A page can send its final beacons after the next navigation starts.
                // Use its own exception and keep it out of the next page's counter.
                bool previousBeacon = false;
                if (e.ResourceContext == CoreWebView2WebResourceContext.Ping &&
                    DateTime.UtcNow - changedAt < TimeSpan.FromSeconds(5))
                {
                    var headers = e.Request.Headers;
                    var origin = headers.Contains("Origin") ? headers.GetHeader("Origin") :
                        (headers.Contains("Referer") ? headers.GetHeader("Referer") : "");
                    var from = Protection.Host(origin);
                    previousBeacon = from.Length != 0 && from == Protection.Host(previousPage) && from != Protection.Host(t.Url);
                }
                if (!FilterRequest(t,e,previousBeacon ? previousPage : t.Url)) return;
                if (previousBeacon) return;
                // Fullscreen hides the Guard badge. Its count will be included
                // in the state sent on exit without redrawing hidden tabs.
                CountBlock(t,request);
            };
            core.ProcessFailed += (s,e) => {
                if (t.View != view || WindowEnding) return;
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    InterfaceLost(true);
                else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                    Later(() => {
                        if (WindowEnding || t.View!=view) return;
                        t.Busy=false;
                        t.PageCrashed=true;
                        ClearTabPreview(t);
                        t.ErrorText="This tab stopped responding and its page closed.";
                        RecordFailure("page renderer", t.Private);
                        if(full && active==t)SetFullscreen(false,true);
                        LayoutContent();
                        dirty=true;
                    });
            };
        }
    }
}
