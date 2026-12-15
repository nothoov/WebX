using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        public sealed class SiteOptions
        {
            public bool scripts { get; set; }
            public bool fingerprints { get; set; }
            public bool cookies { get; set; }
            public bool forget { get; set; }
            public int ads { get; set; }
            public SiteOptions() { ads = 1; }
        }

        readonly string optionsFile = Path.Combine(Program.Data, "site-options.json");
        readonly Dictionary<string, SiteOptions> privateSites = new Dictionary<string, SiteOptions>();
        Dictionary<string, SiteOptions> savedSites;
        static readonly SiteOptions defaults = new SiteOptions();

        void ResetPrivateOptions() { privateSites.Clear(); privateZoom.Clear(); }

        Dictionary<string, SiteOptions> Sites(bool hidden)
        {
            if (hidden) return privateSites;
            if (savedSites == null)
            {
                try
                {
                    if (File.Exists(optionsFile))
                        savedSites = json.Deserialize<Dictionary<string, SiteOptions>>(File.ReadAllText(optionsFile));
                }
                catch (Exception) { Notify("WebX couldn’t read saved site settings."); }
                if (savedSites == null) savedSites = new Dictionary<string, SiteOptions>();
            }
            return savedSites;
        }

        SiteOptions Options(string host, bool hidden)
        {
            SiteOptions item;
            return Sites(hidden).TryGetValue(host, out item) && item != null ? item : defaults;
        }

        SiteOptions Options(Tab t) { return Options(Protection.Host(t.Url), t.Private); }

        void StoreOptions(string host, bool hidden, SiteOptions item)
        {
            var sites = Sites(hidden);
            if (item.ads == defaults.ads && !item.scripts && !item.fingerprints && !item.cookies && !item.forget)
                sites.Remove(host);
            else sites[host] = item;
            if (hidden) return;
            try
            {
                var temp = optionsFile + Guid.NewGuid().ToString("N");
                File.WriteAllText(temp, json.Serialize(sites));
                if (File.Exists(optionsFile)) File.Replace(temp, optionsFile, null);
                else File.Move(temp, optionsFile);
            }
            catch (Exception) { Notify("Site settings will only last for this window."); }
        }

        async void Option(Tab t, string key, int value)
        {
            var core = t.Core;
            string host = Protection.Host(t.Url);
            if (core == null || host.Length == 0 || !guard.Enabled(host, t.Private)) return;
            var item = Options(t);
            if (item == defaults) item = new SiteOptions { ads = defaults.ads };
            switch (key)
            {
                case "ads": item.ads = Math.Max(0, Math.Min(2, value)); break;
                case "scripts": item.scripts = value != 0; break;
                case "fingerprints": item.fingerprints = value != 0; break;
                case "forget": item.forget = value != 0; break;
                case "cookies":
                    if (!await CookieControl(t, value != 0) || IsDisposed || t.Core != core ||
                        Protection.Host(t.Url) != host) return;
                    item = Options(t);
                    if (item == defaults) item = new SiteOptions { ads = defaults.ads };
                    item.cookies = value != 0;
                    break;
                default: return;
            }
            StoreOptions(host, t.Private, item);
            ApplyOptions(t);
            Render();
            await RefreshPlayerFilters(t);
            if(!IsDisposed && t.Core==core)ReloadPage(t);
        }

        // An override belongs to one WebView. Reset it when leaving a restricted site.
        sealed class CookieState { public bool Restricted; public int Revision; }
        readonly ConditionalWeakTable<WebView2, CookieState> cookieStates =
            new ConditionalWeakTable<WebView2, CookieState>();

        async Task<bool> CookieControl(Tab t, bool restrict)
        {
            var view = t.View;
            var core = t.Core;
            var state = cookieStates.GetOrCreateValue(view);
            if (state.Restricted == restrict) return true;
            int revision = ++state.Revision;
            state.Restricted = restrict;
            try
            {
                // This limits cookies sent on third-party requests. It does not
                // isolate iframe storage. The network domain must be active even
                // on runtimes that accept the command without enabling it.
                // Queue both commands while NavigationStarting is still active.
                var enable = restrict ? core.CallDevToolsProtocolMethodAsync("Network.enable",
                    "{\"maxTotalBufferSize\":1024,\"maxResourceBufferSize\":1024,\"maxPostDataSize\":0}") : null;
                var change = core.CallDevToolsProtocolMethodAsync("Network.setCookieControls",
                    json.Serialize(new { enableThirdPartyCookieRestriction = restrict }));
                if (enable != null) await Task.WhenAll(enable, change);
                else await change;
                if (!restrict && revision == state.Revision) ReleaseNetwork(core);
                return revision == state.Revision && t.View == view;
            }
            catch (Exception)
            {
                if (revision == state.Revision && t.View == view && !IsDisposed)
                {
                    state.Restricted = !restrict;
                    if (restrict) ReleaseNetwork(core);
                    Notify("This WebView2 runtime couldn’t change third-party cookie blocking.");
                    Render();
                }
                return false;
            }
        }

        async void ReleaseNetwork(CoreWebView2 core)
        {
            try { await core.CallDevToolsProtocolMethodAsync("Network.disable", "{}"); }
            catch (Exception) { /* The controller may have been closed. */ }
        }

        async void ApplyOptions(Tab t)
        {
            var core = t.Core;
            if (core == null) return;
            string host = Protection.Host(t.Url);
            bool enabled = guard.Enabled(host, t.Private);
            var item = Options(host, t.Private);
            core.Settings.IsScriptEnabled = !enabled || !item.scripts;
            // Site exceptions also apply to other open tabs in this profile.
            // New documents get their own guard as soon as the DOM is ready.
            if (!t.Busy && IsYouTubeHost(host))
                foreach (var page in tabs)
                    if (page.Private==t.Private && page.Core!=null && Protection.Host(page.Url)==host)
                        UpdateYouTubeGuard(page);
            bool restrict = enabled && item.cookies;
            if (!await CookieControl(t, restrict) && restrict && !IsDisposed && t.Core == core &&
                Protection.Host(t.Url) == host && guard.Enabled(host, t.Private) && item.cookies)
            {
                item.cookies = false;
                StoreOptions(host, t.Private, item);
                Render();
            }
        }

        static readonly Regex fingerprintScript = new Regex(
            @"(?:^|/)(?:fingerprint(?:js)?2?|fpjs)(?:[.-][a-z0-9_]+)*\.m?js$|/@fingerprintjs/",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex adResource = new Regex(
            @"/(?:pagead|adserver|adservice|adverts|advertisements|ads|ad-delivery)/|/(?:adsbygoogle|ads|prebid|adloader|adserver|doubleclick|analytics|tracking|pixel)(?:\.min)?\.js$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly string[] fingerprintHosts = {
            "fingerprint.com", "fingerprintjs.com", "fpjs.io", "fpjs.dev", "fpcdn.io", "openfpcdn.io"
        };

        static bool MatchExtra(SiteOptions item, string request, CoreWebView2WebResourceContext context, string host)
        {
            if ((!item.fingerprints && item.ads != 2) || context == CoreWebView2WebResourceContext.Document)
                return false;
            Uri url;
            if (!Uri.TryCreate(request, UriKind.Absolute, out url) ||
                (url.Scheme != "http" && url.Scheme != "https" && url.Scheme != "ws" && url.Scheme != "wss"))
                return false;
            string target = url.IdnHost.TrimEnd('.');
            if (item.fingerprints)
            {
                if (context == CoreWebView2WebResourceContext.Script && fingerprintScript.IsMatch(url.AbsolutePath))
                    return true;
                if (target != host)
                    foreach (string domain in fingerprintHosts)
                        if (target == domain || target.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
                            return true;
            }
            return item.ads == 2 && ((context == CoreWebView2WebResourceContext.Ping && target != host) ||
                                     adResource.IsMatch(url.AbsolutePath));
        }

        bool ExtraBlock(Tab t, string request, CoreWebView2WebResourceContext context)
        {
            string host = Protection.Host(t.Url);
            return guard.Enabled(host, t.Private) && MatchExtra(Options(host, t.Private), request, context, host);
        }

        bool ShouldFilter(Tab t, string request, CoreWebView2WebResourceContext context, string sourcePage)
        {
            string host = Protection.Host(sourcePage);
            if (!guard.Enabled(host, t.Private)) return false;
            var item = Options(host, t.Private);
            return (item.ads != 0 && (guard.Block(request, sourcePage, t.Private) ||
                    YouTubeAdRequest(host, sourcePage, request, context))) ||
                   MatchExtra(item, request, context, host);
        }

        readonly HashSet<Task> cleanups = new HashSet<Task>();

        string ForgetOrigin(Tab t)
        {
            if (!Address.IsWeb(t.Url) || !Options(t).forget ||
                !guard.Enabled(Protection.Host(t.Url), t.Private)) return null;
            return new Uri(t.Url).GetLeftPart(UriPartial.Authority);
        }

        async void Forget(Tab t)
        {
            string origin = ForgetOrigin(t);
            if (origin == null) return;
            string host = Protection.Host(t.Url);
            if (tabs.Any(x => x != t && x.Private == t.Private && Protection.Host(x.Url) == host)) return;
            var task = ClearOrigin(origin, t.Private, false);
            cleanups.Add(task);
            try { await task; }
            finally { cleanups.Remove(task); }
        }

        async Task ForgetAllAsync()
        {
            var pending = new List<Task>(cleanups);
            var origins = new HashSet<string>();
            foreach (var tab in tabs)
            {
                string origin = ForgetOrigin(tab);
                if (origin != null && origins.Add((tab.Private ? "P" : "N") + origin))
                    pending.Add(ClearOrigin(origin, tab.Private, true));
            }
            await Task.WhenAll(pending);
        }

        async Task ClearOrigin(string origin, bool hidden, bool closing)
        {
            // A closing tab's controller is about to be disposed. Use a live
            // controller in its profile, creating a temporary one only if needed.
            if (!closing) await Task.Yield();
            if (IsDisposed) return;
            WebView2 temporary = null;
            try
            {
                var tab = tabs.FirstOrDefault(x => x.Private == hidden && x.Core != null);
                CoreWebView2 core = tab == null ? null : tab.Core;
                if (core == null)
                {
                    temporary = new WebView2 { Visible = false };
                    Controls.Add(temporary);
                    var opts = env.CreateCoreWebView2ControllerOptions();
                    opts.ProfileName = hidden ? "Private" : "Browser";
                    opts.IsInPrivateModeEnabled = hidden;
                    await temporary.EnsureCoreWebView2Async(env, opts);
                    core = temporary.CoreWebView2;
                }
                await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", json.Serialize(new {
                    origin, storageTypes = "cookies,local_storage,indexeddb,service_workers,cache_storage,file_systems"
                }));
            }
            catch (Exception) { if (!IsDisposed) Notify("WebX couldn’t clear all data for this site."); }
            finally { if (temporary != null) temporary.Dispose(); }
        }
    }
}
