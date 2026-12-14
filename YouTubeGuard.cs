using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        static readonly string[] YouTubeHosts={
            "www.youtube.com","youtube.com","m.youtube.com","music.youtube.com","tv.youtube.com",
            "www.youtube-nocookie.com","youtube-nocookie.com"
        };
        static bool IsYouTubeHost(string host)
        {
            return Array.IndexOf(YouTubeHosts,host)>=0;
        }

        // Engine domain matches include subdomains. Limit player scriptlets
        // to the supported HTTPS origins and their standard ports.
        static bool AllowSiteScriptlets(string origin,string host)
        {
            if(host!="youtube.com" && !host.EndsWith(".youtube.com",StringComparison.Ordinal) &&
                host!="youtube-nocookie.com" && !host.EndsWith(".youtube-nocookie.com",StringComparison.Ordinal))return true;
            return origin=="https://"+host && IsYouTubeHost(host);
        }

        static bool YouTubePlayback(string host,string request,CoreWebView2WebResourceContext context)
        {
            if(!IsYouTubeHost(host) || (context!=CoreWebView2WebResourceContext.Media &&
                context!=CoreWebView2WebResourceContext.TextTrack && context!=CoreWebView2WebResourceContext.Fetch &&
                context!=CoreWebView2WebResourceContext.XmlHttpRequest))return false;
            Uri uri;
            if(!Uri.TryCreate(request,UriKind.Absolute,out uri) || uri.Scheme!="https" ||
                !uri.IsDefaultPort || uri.UserInfo.Length!=0)return false;
            if(uri.Host==host)return uri.AbsolutePath=="/youtubei/v1/player" || uri.AbsolutePath=="/api/timedtext";
            return uri.Host.EndsWith(".googlevideo.com",StringComparison.Ordinal) && uri.AbsolutePath=="/videoplayback";
        }

        static readonly Lazy<string> playerFilter=new Lazy<string>(() => {
            using(var file=new StreamReader(Program.Asset("guard.youtube")))return file.ReadToEnd();
        });

        // The top-level registration is ready before navigation. For embedded
        // players, bind a second registration to the approved parent origin.
        string PlayerScript(Tab tab,string embedder)
        {
            var origins=YouTubeHosts.Where(host=>guard.Enabled(host,tab.Private) &&
                Options(host,tab.Private).ads!=0 && !Options(host,tab.Private).scripts)
                .Select(host=>"https://"+host).ToArray();
            if(origins.Length==0)return "";
            return playerFilter.Value+"("+json.Serialize(origins)+","+json.Serialize(embedder)+");";
        }

        async Task PreparePlayerFilter(Tab tab,WebView2 view)
        {
            var core=view.CoreWebView2;
            int revision=++tab.PlayerFilterRevision;
            try
            {
                if(tab.PlayerFilter!=null)core.RemoveScriptToExecuteOnDocumentCreated(tab.PlayerFilter);
                tab.PlayerFilter=null;
                string script=PlayerScript(tab,null);
                if(script.Length==0)return;
                var id=await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                if(view==tab.View && revision==tab.PlayerFilterRevision)tab.PlayerFilter=id;
                else core.RemoveScriptToExecuteOnDocumentCreated(id);
            }
            catch(Exception) { /* The view may have closed during registration. */ }
        }

        async Task RefreshPlayerFilters(Tab tab)
        {
            if(IsYouTubeHost(Protection.Host(tab.Url)))
            {
                // Register the initial response handler before list scriptlets,
                // including in other tabs that may later navigate to YouTube.
                var profiles=tabs.Where(t=>t.Private==tab.Private && t.Core!=null).ToArray();
                await Task.WhenAll(profiles.Select(t=>PreparePlayerFilter(t,t.View)));
            }
            await RefreshPageFilters(tab);
        }

        // A domain list cannot separate an ad from the site itself. Match
        // explicit same-origin ad endpoints only, never documents, video
        // segments, captions, playback requests or URLs embedded in queries.
        static bool YouTubeAdRequest(string host, string page, string request, CoreWebView2WebResourceContext context)
        {
            if (!IsYouTubeHost(host)) return false;
            switch (context)
            {
                case CoreWebView2WebResourceContext.XmlHttpRequest:
                case CoreWebView2WebResourceContext.Fetch:
                case CoreWebView2WebResourceContext.Image:
                case CoreWebView2WebResourceContext.Ping:
                case CoreWebView2WebResourceContext.Script:
                    break;
                default: return false;
            }
            Uri url, origin;
            if (!Uri.TryCreate(request,UriKind.Absolute,out url) || url.Scheme!="https" || !url.IsDefaultPort ||
                url.Host!=host || url.UserInfo.Length!=0 || !Uri.TryCreate(page,UriKind.Absolute,out origin) ||
                origin.Scheme!="https" || !origin.IsDefaultPort || origin.Host!=host) return false;
            switch (url.AbsolutePath)
            {
                case "/pagead/ads":
                case "/pagead/adview":
                case "/pagead/interaction":
                case "/pagead/conversion":
                case "/pagead/viewthroughconversion":
                case "/youtubei/v1/player/ad_break":
                case "/api/stats/ads": return true;
                default: return false;
            }
        }

        async void UpdateYouTubeGuard(Tab tab)
        {
            string host=Protection.Host(tab.Url);
            if (!IsYouTubeHost(host) || tab.Core==null) return;
            var rules=Options(host,tab.Private);
            bool enabled=guard.Enabled(host,tab.Private) && rules.ads!=0 && !rules.scripts;
            try
            {
                await tab.Core.ExecuteScriptAsync(YouTubeGuardScript+"('"+host+"',"+(enabled?"true":"false")+")");
            }
            catch (Exception) { /* The tab may have navigated or closed. */ }
        }

        // Runs only in the top-level page. No media, player API, account,
        // cookie, storage or host-message access. Use YouTube's own visible
        // Skip button once available. Leave non-skippable playback alone.
        const string YouTubeGuardScript=@"((host,enabled)=>{
            if(window!==top||location.origin!=='https://'+host)return;
            document.dispatchEvent(new Event(enabled?'webx-player-start':'webx-player-stop'));
            const id='webx-youtube-guard', previous=document.getElementById(id);
            if(previous){
                previous.dispatchEvent(new Event(enabled?'webx-refresh':'webx-stop'));
                return;
            }
            if(!enabled)return;
            const css=document.createElement('style');
            css.id=id;
            css.textContent='ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,'+
                'ytd-promoted-sparkles-web-renderer,ytd-promoted-video-renderer,'+
                'ytd-display-ad-renderer,ytd-banner-promo-renderer,ytd-video-masthead-ad-v3-renderer,'+
                'ytd-action-companion-ad-renderer,ytd-companion-slot-renderer,'+
                'ytm-promoted-video-renderer,ytm-ad-slot-renderer,#masthead-ad,#player-ads{display:none!important}';
            (document.head||document.documentElement).append(css);

            let player=null, parent=null, ad=false, clicked=null, timer=0, deadline=0;
            const showing=()=>player?.isConnected&&player.matches('.ad-showing,.ad-interrupting');
            const selector=':is(button,div[role=button]):is(.ytp-skip-ad-button,.ytp-skip-ad-button-modern,'+
                '.ytp-ad-skip-button,.ytp-ad-skip-button-modern),'+
                'button:has(>.ytp-skip-ad-button__text,>.ytp-ad-skip-button-text)';
            const playerWatch=new MutationObserver(sync);
            const parentWatch=new MutationObserver(()=>{if(!player?.isConnected)sync()});
            const adWatch=new MutationObserver(schedule);
            function schedule(){
                if(!timer&&!document.hidden&&showing())timer=setTimeout(check,60);
            }
            function usable(button){
                if(button.disabled||button.form||button.closest('a,[role=link],form,[hidden],[inert],[disabled],[aria-disabled=true],[aria-hidden=true]')||
                    button.querySelector('a,button,input,[role=link]'))return false;
                return !button.checkVisibility||button.checkVisibility({checkOpacity:true,checkVisibilityCSS:true});
            }
            function check(){
                timer=0;
                if(!showing()||document.hidden)return;
                if(clicked&&player.contains(clicked)&&usable(clicked))return;
                clicked=null;
                for(const button of player.querySelectorAll(selector)){
                    if(!usable(button))continue;
                    const r=button.getBoundingClientRect();
                    if(!r.width||!r.height||!button.contains(document.elementFromPoint(r.left+r.width/2,r.top+r.height/2)))continue;
                    clicked=button;
                    button.click();
                    return;
                }
                // A fade-in or CSS countdown can expose Skip without a mutation.
                // Retry only at the start of an active, visible ad.
                if(performance.now()<deadline)timer=setTimeout(check,160);
            }
            function endAd(){
                clearTimeout(timer);
                adWatch.disconnect();
                if(ad)player.removeEventListener('timeupdate',schedule,true);
                timer=0;clicked=null;ad=false;
            }
            function sync(){
                const current=document.getElementById('movie_player')||
                    document.querySelector('ytd-player .html5-video-player,ytm-player .html5-video-player');
                if(current!==player){
                    endAd();
                    playerWatch.disconnect();
                    player=current;
                    if(player)playerWatch.observe(player,{attributes:true,attributeFilter:['class']});
                }
                const holder=player?.parentElement||(parent?.isConnected&&parent)||document.querySelector('ytd-player,ytm-player');
                if(parent!==holder){
                    parentWatch.disconnect();
                    parent=holder;
                    if(parent)parentWatch.observe(parent,{childList:true});
                }
                if(!showing()){endAd();return}
                if(!ad){
                    ad=true;
                    deadline=performance.now()+10000;
                    // Long countdowns also get a check when playback progresses.
                    player.addEventListener('timeupdate',schedule,true);
                    // Skip can be in a sibling control layer, separate from video-ads.
                    adWatch.observe(player,{childList:true,subtree:true,attributes:true,
                        attributeFilter:['hidden','disabled','aria-disabled','aria-hidden','class','style']});
                }
                schedule();
            }
            // Rebind when a single-page navigation replaces the player. Listen
            // for media creation without observing the whole recommendations feed.
            const events=['yt-navigate-finish','yt-player-updated','loadstart','loadedmetadata','visibilitychange'];
            for(const event of events)document.addEventListener(event,sync,true);
            css.addEventListener('webx-refresh',sync);
            css.addEventListener('webx-stop',()=>{
                endAd();
                playerWatch.disconnect();parentWatch.disconnect();
                for(const event of events)document.removeEventListener(event,sync,true);
                css.remove();
            });
            sync();
        })";
    }
}
