using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        static readonly string[] YouTubeHosts={"www.youtube.com","youtube.com","m.youtube.com"};
        static bool IsYouTubeHost(string host)
        {
            return Array.IndexOf(YouTubeHosts,host)>=0;
        }

        // The packaged privileged rules target only the desktop and TV
        // YouTube origins. List domain matches can include subdomains.
        static bool AllowSiteScriptlets(string origin,string host)
        {
            if(host!="youtube.com" && !host.EndsWith(".youtube.com",StringComparison.Ordinal))return true;
            return origin=="https://"+host && (IsYouTubeHost(host) || host=="music.youtube.com" || host=="tv.youtube.com");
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

        // Apply the player rule before YouTube reads the first response and
        // when it switches videos without a page load. No extra network reads,
        // buffering, stream rewrites or changes to the site's media controls.
        const string YouTubePlayerFilter=@"((origins)=>{
            if(window!==top||!origins.includes(location.origin))return;
            let enabled=true;
            document.addEventListener('webx-player-stop',()=>enabled=false);
            document.addEventListener('webx-player-start',()=>enabled=true);
            function clean(value,initial=false){
                if(!enabled||!value||typeof value!=='object')return value;
                try{
                    if(!initial&&(!Object.hasOwn(value,'streamingData')||
                        !Object.hasOwn(value,'videoDetails')||typeof value.videoDetails?.videoId!=='string'))return value;
                    for(const field of ['adPlacements','playerAds','adSlots']){
                        if(Array.isArray(value[field]))delete value[field];
                    }
                }catch{}
                return value;
            }
            const parse=JSON.parse, read=Response.prototype.json;
            JSON.parse=function parsePlayer(text,reviver){
                const result=Reflect.apply(parse,this,arguments);
                return typeof reviver==='function'?result:clean(result);
            };
            Response.prototype.json=function readPlayer(){
                const result=Reflect.apply(read,this,arguments);
                if(!enabled||this.url.split('?')[0]!==location.origin+'/youtubei/v1/player')return result;
                return result.then(value=>clean(value));
            };
            const key='ytInitialPlayerResponse';
            if(Object.getOwnPropertyDescriptor(window,key))return;
            let current;
            Object.defineProperty(window,key,{configurable:true,enumerable:true,
                get(){return current},
                set(value){current=clean(value,true)}
            });
        })";

        async Task PreparePlayerFilter(Tab tab,WebView2 view)
        {
            var core=view.CoreWebView2;
            int revision=++tab.PlayerFilterRevision;
            try
            {
                if(tab.PlayerFilter!=null)core.RemoveScriptToExecuteOnDocumentCreated(tab.PlayerFilter);
                tab.PlayerFilter=null;
                var origins=YouTubeHosts.Where(host=>guard.Enabled(host,tab.Private) &&
                    Options(host,tab.Private).ads!=0 && !Options(host,tab.Private).scripts)
                    .Select(host=>"https://"+host).ToArray();
                if(origins.Length==0)return;
                var id=await core.AddScriptToExecuteOnDocumentCreatedAsync(YouTubePlayerFilter+"("+json.Serialize(origins)+")");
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

            let player=null, module=null, clicked=null, timer=0;
            const showing=()=>player?.isConnected&&player.classList.contains('ad-showing');
            const selector='button.ytp-skip-ad-button,button.ytp-ad-skip-button,button.ytp-ad-skip-button-modern';
            const playerWatch=new MutationObserver(sync);
            const adWatch=new MutationObserver(schedule);
            function schedule(){
                if(!timer&&showing())timer=setTimeout(check,100);
            }
            function check(){
                timer=0;
                if(!showing()||document.hidden)return;
                for(const button of player.querySelectorAll(selector)){
                    if(button===clicked||button.disabled||button.form||button.closest('a,[hidden],[inert],[aria-disabled=true],[aria-hidden=true]'))continue;
                    if(button.checkVisibility&&!button.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}))continue;
                    const r=button.getBoundingClientRect();
                    if(!r.width||!r.height||!button.contains(document.elementFromPoint(r.left+r.width/2,r.top+r.height/2)))continue;
                    clicked=button;
                    button.click();
                    return;
                }
            }
            function sync(){
                const current=document.getElementById('movie_player');
                if(current!==player){
                    playerWatch.disconnect();
                    player=current; clicked=null;
                    if(player)playerWatch.observe(player,{attributes:true,attributeFilter:['class'],childList:true});
                }
                const next=showing()?(player.querySelector('.video-ads,.ytp-ad-module')||player):null;
                if(next!==module){
                    adWatch.disconnect();
                    module=next;
                    if(module)adWatch.observe(module,{childList:true,subtree:true,attributes:true,
                        attributeFilter:['hidden','disabled','aria-disabled','aria-hidden','class','style']});
                }
                if(!module){clicked=null;return}
                schedule();
            }
            // Rebind when a single-page navigation replaces the player. Listen
            // for media creation without observing the whole recommendations feed.
            const events=['yt-navigate-finish','yt-player-updated','loadedmetadata','visibilitychange'];
            for(const event of events)document.addEventListener(event,sync,true);
            css.addEventListener('webx-refresh',sync);
            css.addEventListener('webx-stop',()=>{
                clearTimeout(timer);
                playerWatch.disconnect();adWatch.disconnect();
                for(const event of events)document.removeEventListener(event,sync,true);
                css.remove();
            });
            sync();
        })";
    }
}
