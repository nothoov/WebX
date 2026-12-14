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
        void ReloadPage(Tab t)
        {
            if (t.Core==null) return;
            CaptureBeforeNavigation(t);
            t.Core.Reload();
        }

        async void Go(Tab t, string url)
        {
            if (!Address.IsWeb(url)) { Notify("Enter a web address or search term"); return; }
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
            var view = new WebView2 { Visible = false, DefaultBackgroundColor = Color.FromArgb(24,26,33), AllowExternalDrop = false };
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
                try { if(view==t.View)MediaMenu(t,e); }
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
                if (!e.IsRedirected)
                {
                    previousPage = t.Url;
                    changedAt = DateTime.UtcNow;
                    t.Hits = 0; t.Domains.Clear(); t.Icon = "";
                }
                t.Navigation = e.NavigationId;
                if (Protection.Host(t.Url)!=Protection.Host(e.Uri)) Forget(t);
                t.Url = e.Uri; t.Busy = true; dirty = true;
                ApplyOptions(t);
                QueuePageFilter(t,view,e.Uri);
            };
            core.SourceChanged += (s,e) => {
                if (t.View != view) return;
                if (e.IsNewDocument) loadedRoute=pendingTitle=null;
                var source=core.Source;
                if (!Address.IsWeb(source)) return;
                t.Url = source; dirty = true;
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
                if (e.IsUserInitiated && Address.IsWeb(link))
                {
                    bool foreground = (ModifierKeys & Keys.Control) == 0;
                    Later(() => Add(link, t.Private, foreground));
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
                t.Hits++;
                if (t.Domains.Count < 60) t.Domains.Add(Protection.Host(request));
                // Fullscreen hides the Guard badge. Its count will be included
                // in the state sent on exit without redrawing hidden tabs.
                if (t == active && !full) dirty = true;
            };
            core.ProcessFailed += (s,e) => {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited && t.View == view)
                    Later(() => ReloadPage(t));
            };
        }
    }
}
