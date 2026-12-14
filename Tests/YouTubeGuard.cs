using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Resource = Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext;

namespace WebX
{
    // A hidden, disposable profile and a synthetic document. Every request
    // is intercepted locally and external DNS resolution is disabled.
    sealed partial class Browser
    {
        [STAThread] static int Main()
        {
            Program.Data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixture");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", null);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            int result=1;
            using (var timeout=new System.Threading.Timer(_=>Environment.Exit(2),null,45000,-1))
            using (var app=new Browser(null))
            {
                var handle=app.Handle;
                app.BeginInvoke((Action)(async ()=>{
                    try { await app.CheckYouTube(); result=0; }
                    catch(Exception ex) { Console.Error.WriteLine(ex); }
                    finally { Application.ExitThread(); }
                }));
                Application.Run();
            }
            return result;
        }

        const string SwitchJson=@"{""videoDetails"":{""videoId"":""example1234""},""streamingData"":{""formats"":[{""itag"":18}]},""playerAds"":[{}],""adSlots"":[{}],""adPlacements"":[{}]}";
        const string Sample=@"<!doctype html>
            <div id=movie_player>
                <div class=video-ads><button class=ytp-skip-ad-button hidden disabled>Skip</button></div>
                <button id=other>Shop now</button>
                <video></video>
            </div>
            <ytd-ad-slot-renderer>Sponsored</ytd-ad-slot-renderer>
            <article>Normal content</article>
            <div id=shopping-timely-shelf>Shopping</div>
            <div class=ytSnackbarContainerHost>Experiencing interruptions?</div>
            <div id=publicidad>Generic</div>
            <script>
                const firstShorts=JSON.parse('{""entries"":[{""command"":{""reelWatchEndpoint"":{""adClientParams"":{""isAd"":true}}}},{""title"":""Normal""}]}');
                var ytInitialPlayerResponse={adPlacements:[{}],adSlots:[{}],playerAds:[{}],
                    videoDetails:{title:'Normal video'},streamingData:{formats:[{itag:22}]}};
                const firstRead=Object.keys(ytInitialPlayerResponse).sort().join(',');
                if(window!==top) parent.postMessage({fixture:firstRead},'*');
                const switchedPlayer='" + SwitchJson + @"';
                const intactVideo=p=>p?.videoDetails?.videoId==='example1234'&&p.streamingData.formats[0].itag===18
                    &&['playerAds','adSlots','adPlacements'].every(k=>!(k in p));
                const player=document.getElementById('movie_player'), skip=player.querySelector('button');
                const video=player.querySelector('video');
                let count=0,otherClicks=0;
                skip.onclick=()=>count++;
                document.getElementById('other').onclick=()=>otherClicks++;
                const hiddenAd=()=>getComputedStyle(document.querySelector('ytd-ad-slot-renderer')).display==='none';
            </script>";

        static void Expect(bool success,string label)
        {
            if (!success) throw new Exception("Failed "+label);
            Console.WriteLine("PASS "+label);
        }
        static async Task CheckPage(CoreWebView2 page,string label,string expression)
        {
            await Task.Delay(280);
            Expect(await page.ExecuteScriptAsync(expression)=="true",label);
        }
        async Task CheckYouTube()
        {
            const string host="www.youtube.com", site="https://www.youtube.com", ad=site+"/pagead/adview?x=1";
            downloadFolder=Directory.CreateDirectory(Path.Combine(Program.Data,"downloads")).FullName;
            guard=new Protection();
            var options=new CoreWebView2EnvironmentOptions {
                AdditionalBrowserArguments="--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env=await CoreWebView2Environment.CreateAsync(null,Program.Data,options);
            if(!String.Equals(env.UserDataFolder,Program.Data,StringComparison.OrdinalIgnoreCase)) throw new Exception("Unexpected profile");
            var view=new WebView2{Width=960,Height=600};
            Controls.Add(view);
            await view.EnsureCoreWebView2Async(env);
            var page=view.CoreWebView2;
            var tab=new Tab{ Id=1, Ready=true, View=view, Url=site+"/watch?v=sample" };
            tabs.Add(tab);
            active=tab;
            Connect(tab,view);
            await PreparePlayerFilter(tab,view);
            var engine=GuardEngine.Info;
            Console.WriteLine(json.Serialize(engine));
            Expect(engine.ok && engine.network>100000 && engine.cosmetic>30000 && engine.resources>80,"Embedded engine and lists loaded");
            var decision=GuardEngine.Match(site+"/pagead/adview?sample=1",tab.Url,"xhr","GET");
            Expect(decision!=null && decision.block,"Native request match");
            var playerDecision=GuardEngine.Match(site+"/youtubei/v1/player",tab.Url,"xhr","POST");
            Expect(playerDecision==null||!playerDecision.block,"Native player exception");
            Expect(CanRewrite(site+"/watch?v=x&t=abc",site+"/watch?v=x","GET") &&
                !CanRewrite(site+"/watch?v=x","https://example.com/watch","GET") &&
                !CanRewrite(site+"/watch?v=x&t=abc",site+"/watch?v=y","GET") &&
                !CanRewrite(site+"/watch?v=x",site+"/watch","POST"),"Same-resource GET cleanup only");
            Expect(AllowSiteScriptlets(site,host) && !AllowSiteScriptlets("http://"+host,host) &&
                !AllowSiteScriptlets(site+":8888",host) &&
                !AllowSiteScriptlets("https://sub.www.youtube.com","sub.www.youtube.com"),"YouTube scriptlet scope");
            Expect(YouTubePlayback(host,"https://r1.googlevideo.com/videoplayback?sig=012",Resource.Media) &&
                YouTubePlayback(host,site+"/api/timedtext?lang=en",Resource.Fetch) &&
                !YouTubePlayback(host,"https://r1.googlevideo.com.other.test/videoplayback",Resource.Media),
                "Only genuine media and caption paths skip broad fallback rules");
            await PreparePageFilter(tab,view,tab.Url);
            Expect(tab.Filter.Id!=null,"Early site scripts registered");
            page.WebResourceRequested+=(s,e)=>{
                if(e.Response!=null)return;
                var url=new Uri(e.Request.Uri);
                string body=Sample;
                if(url.AbsolutePath=="/youtubei/v1/player") body=SwitchJson;
                if(url.Query=="?fixture=1") body="[{\"playerResponse\":"+SwitchJson+",\"metadata\":{\"adSlots\":[77]}}]";
                if(url.Query=="?fixture=2") body=")]}'\n{\"playerResponse\":"+SwitchJson+",\"tracking\":\"kept\"}";
                if(url.Query=="?fixture=3") body="{\"playerResponse\":"+SwitchJson+",\"other\":true}";
                if(url.Query=="?fixture=4") body=json.Serialize(new {player=new {args=new {player_response=SwitchJson}}});
                e.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)),
                    200,"OK","Content-Type: "+(body==Sample?"text/html":"application/json")+"\r\nCache-Control: no-store\r\nAccess-Control-Allow-Origin: *");
            };
            var loaded=new TaskCompletionSource<bool>();
            page.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess);
            page.Navigate(tab.Url);
            Expect(await loaded.Task,"Local fixture loads");
            await CheckPage(page,"Native scriptlet ran before first page script",
                "firstShorts.entries.length===1 && firstShorts.entries[0].title==='Normal'");
            await CheckPage(page,"Native CSS hides a site-specific slot",
                "getComputedStyle(document.getElementById('shopping-timely-shelf')).display==='none'");
            await CheckPage(page,"Procedural filtering matches specific text",
                "getComputedStyle(document.querySelector('.ytSnackbarContainerHost')).display==='none'");
            await CheckPage(page,"Initial ad slots removed before first player read",
                "firstRead==='streamingData,videoDetails'&&ytInitialPlayerResponse.streamingData.formats[0].itag===22");
            await CheckPage(page,"Dynamic player JSON keeps the selected video and removes ad slots",
                "intactVideo(JSON.parse(switchedPlayer))");
            await CheckPage(page,"Unrelated JSON stays intact",
                "JSON.parse(JSON.stringify({adSlots:[42],videoDetails:{}})).adSlots[0]===42");
            await page.ExecuteScriptAsync("fetch('/youtubei/v1/player?prettyPrint=false').then(r=>r.json()).then(p=>window.switchData=p)");
            await CheckPage(page,"Dynamic player response keeps the selected video and removes ad slots",
                "intactVideo(window.switchData)");
            await page.ExecuteScriptAsync(@"const xhr=new XMLHttpRequest();
                xhr.open('GET','/youtubei/v1/player?prettyPrint=false');
                xhr.onload=()=>window.xhrPlayer=JSON.parse(xhr.responseText);
                xhr.send()");
            await CheckPage(page,"XHR keeps playback metadata","intactVideo(window.xhrPlayer)");
            await page.ExecuteScriptAsync(@"const nested='{""playerResponse"":'+switchedPlayer+',""other"":true}';
                const cached=JSON.parse('{""endpoint"":{""watchEndpoint"":{""unserializedPrefetchData"":'+nested+'}}}');
                const xhrRead=(url,type='')=>new Promise(resolve=>{
                    const req=new XMLHttpRequest();req.open('GET',url);req.responseType=type;
                    req.onload=()=>resolve(req.response);
                    req.send();
                });
                const markers=s=>/""(?:playerAds|adPlacements|adSlots)""\s*:\s*\[\{/.test(s);
                Promise.all([
                    fetch('/playlist?fixture=1').then(r=>r.text()),
                    fetch('/youtubei/v1/get_watch?fixture=2').then(r=>r.text()),
                    xhrRead('/watch?fixture=2'),
                    xhrRead('/playlist?fixture=3','json'),
                    xhrRead('/watch?fixture=4')
                ]).then(data=>window.routes=data)");
            await CheckPage(page,"Prefetched player cleaned before playback",
                "intactVideo(cached.endpoint.watchEndpoint.unserializedPrefetchData.playerResponse)");
            await page.ExecuteScriptAsync(@"var ytInitialData={playerResponse:{
                  adPlacements:[{}],adSlots:[{}],playerAds:[{}],captions:{track:'normal'},
                  playabilityStatus:{status:'OK'},streamingData:{formats:[{url:'signed'}]}}};
                const startRead=ytInitialData.playerResponse");
            await CheckPage(page,"Initial watch data keeps captions and playable formats",
                "!startRead.playerAds && !startRead.adPlacements && !startRead.adSlots && startRead.captions.track==='normal' && startRead.streamingData.formats[0].url==='signed'");
            await CheckPage(page,"Playlist fetch text preserves other metadata and removes only player ads",
                "!markers(routes[0]) && JSON.parse(routes[0])[0].metadata.adSlots[0]===77 && intactVideo(JSON.parse(routes[0])[0].playerResponse)");
            await CheckPage(page,"Prefixed get_watch and watch XHR preserve prefix and video data",
                @"routes.slice(1,3).every(s=>s.startsWith("")]}'\n"") && !markers(s) && JSON.parse(s.slice(5)).tracking==='kept')");
            await CheckPage(page,"Playlist JSON XHR pruned before first read",
                "intactVideo(routes[3].playerResponse)&&routes[3].other");
            await CheckPage(page,"Serialized player in a watch response is cleaned before parsing",
                "!routes[4].includes('adPlacements') && intactVideo(JSON.parse(JSON.parse(routes[4]).player.args.player_response))");
            await page.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
            Expect(!page.Settings.IsWebMessageEnabled,"Page cannot send host messages");
            await page.ExecuteScriptAsync("fetch('/pagead/adview?x=1').then(r=>window.adStatus=r.status)");
            await CheckPage(page,"Same-origin ad fetch intercepted","window.adStatus===403");
            Expect(tab.Hits==1,"Blocked request counted once");
            const string matched="https://r1.googlevideo.com/videoplayback?expire=1771000000&test=1";
            const string ordinary="https://r1.googlevideo.com/videoplayback?sig=fixture&test=1";
            var videoRule=GuardEngine.Match(matched,tab.Url,"xhr","GET");
            Expect(videoRule!=null && videoRule.block,"Quick Fixes identifies a specific playback request");
            await page.ExecuteScriptAsync("fetch('"+matched+"').catch(()=>{});fetch('"+ordinary+"').then(r=>window.ordinary=r.status)");
            await CheckPage(page,"Unmatched video request stays available","window.ordinary===200");
            Expect(tab.Hits==2,"Explicit engine rule reaches playback requests");
            await page.ExecuteScriptAsync("fetch('/youtubei/v1/player/ad_break?prettyPrint=false',{method:'POST'}).then(r=>window.breakStatus=r.status)");
            await CheckPage(page,"Dedicated mid-roll ad request blocked","window.breakStatus===403");
            Expect(YouTubeAdRequest(host,tab.Url,site+"/youtubei/v1/player/ad_break",Resource.Fetch) &&
                !YouTubeAdRequest(host,tab.Url,site+"/youtubei/v1/player?next=ad_break",Resource.Fetch),
                "Mid-roll fallback distinguishes an ad break from a playback query");
            Expect(!ShouldFilter(tab,ad,Resource.Media,tab.Url) && !ShouldFilter(tab,ad,Resource.Document,tab.Url),"Media and documents stay available");
            Expect(!ShouldFilter(tab,site+"/youtubei/v1/player?next=/pagead/ads",Resource.Fetch,tab.Url),"Player requests stay available");
            Expect(!YouTubeAdRequest(host,site,"https://www.youtube.com.other.test/pagead/ads",Resource.Image),"Lookalike host");
            await CheckPage(page,"Promoted slot hidden, ordinary content visible","hiddenAd()&&document.querySelector('article').offsetHeight>0");
            await page.ExecuteScriptAsync("skip.hidden=false;skip.disabled=false;");
            await CheckPage(page,"No skip outside an ad","count===0");
            await page.ExecuteScriptAsync("skip.hidden=true;player.classList.add('ad-showing');");
            await CheckPage(page,"Hidden skip ignored","count===0");
            await page.ExecuteScriptAsync("skip.disabled=true;skip.hidden=false;");
            await CheckPage(page,"Disabled skip ignored","count===0");
            await page.ExecuteScriptAsync("skip.disabled=false;");
            await CheckPage(page,"Visible Skip clicked","count===1");
            await page.ExecuteScriptAsync("skip.classList.add('updated');");
            await CheckPage(page,"Click once, leave media and other buttons alone",
                "count===1&&otherClicks===0&&video.playbackRate===1&&video.currentTime===0&&!video.muted&&video.paused");
            // The player can mount Skip outside the first ad module, replace it
            // during a break, or reveal it through CSS without a DOM mutation.
            await page.ExecuteScriptAsync(@"skip.hidden=true;
                const controls=document.createElement('div');
                controls.innerHTML='<button>Skip</button><a href=#><button class=ytp-skip-ad-button>Skip</button></a>'+
                    '<div role=link><button class=ytp-skip-ad-button>Skip</button></div>'+
                    '<form><button class=ytp-ad-skip-button-modern>Skip</button></form>';
                controls.onclick=e=>{e.preventDefault();otherClicks++};
                player.append(controls)");
            await CheckPage(page,"Ignore generic, linked and form controls","otherClicks===0&&count===1");
            await page.ExecuteScriptAsync(@"let skips=0;
                const mountSkip=(parent,markup)=>{
                    const holder=document.createElement('div');
                    holder.innerHTML=markup;
                    holder.firstChild.onclick=e=>{e.stopPropagation();skips++};
                    parent.append(holder);
                    return holder.firstChild;
                };
                const later=mountSkip(controls,'<button class=ytp-ad-skip-button-modern>Skip</button>')");
            await CheckPage(page,"Skip mounted in a sibling control layer","skips===1&&otherClicks===0");
            await page.ExecuteScriptAsync(@"later.remove();
                const modern=mountSkip(controls,'<div class=ytp-skip-ad-button role=button aria-disabled=true>Skip</div>')");
            await CheckPage(page,"ARIA-disabled Skip is ignored","skips===1");
            await page.ExecuteScriptAsync("modern.removeAttribute('aria-disabled')");
            await CheckPage(page,"Replacement Skip enabled during the same break","skips===2");
            await page.ExecuteScriptAsync(@"controls.remove();
                const style=document.createElement('style');document.head.append(style);
                style.sheet.insertRule('.delayed{opacity:0}');
                const replacement=document.createElement('div');
                replacement.id='movie_player';replacement.className='ad-interrupting';
                mountSkip(replacement,'<button class=delayed><span class=ytp-skip-ad-button__text>Skip</span></button>');
                player.replaceWith(replacement)");
            await CheckPage(page,"Invisible Skip on a replaced player is ignored","skips===2");
            await page.ExecuteScriptAsync("style.sheet.deleteRule(0)");
            await CheckPage(page,"Skip revealed by CSS on an interrupting ad","skips===3");
            await page.ExecuteScriptAsync("replacement.replaceWith(player);style.remove();player.classList.remove('ad-showing');skip.hidden=false");
            guard.Toggle(host,false);
            ApplyOptions(tab);
            await RefreshPlayerFilters(tab);
            await page.ExecuteScriptAsync("fetch('/pagead/adview?x=2').then(r=>window.adStatus=r.status)");
            await CheckPage(page,"Guard off allows request","window.adStatus===200");
            await page.ExecuteScriptAsync("fetch('"+matched+"').then(r=>window.disabledStatus=r.status)");
            await CheckPage(page,"Guard off bypasses playback rules","disabledStatus===200");
            await CheckPage(page,"Guard off leaves dynamic player JSON intact",
                "JSON.stringify(JSON.parse(switchedPlayer))===switchedPlayer");
            await CheckPage(page,"Guard off restores layout","!hiddenAd()");
            await CheckPage(page,"Guard off removes list CSS and procedural hiding",
                "document.getElementById('shopping-timely-shelf').offsetHeight>0 && document.querySelector('.ytSnackbarContainerHost').offsetHeight>0");
            await page.ExecuteScriptAsync("player.classList.remove('ad-showing');skip.replaceWith(skip.cloneNode(true));");
            await page.ExecuteScriptAsync("player.querySelector('button').onclick=()=>count++;player.classList.add('ad-showing');");
            await CheckPage(page,"Guard off removes observer","count===1");
            guard.Toggle(host,false);
            StoreOptions(host,false,new SiteOptions{ads=0});
            ApplyOptions(tab);
            await RefreshPlayerFilters(tab);
            Expect(!ShouldFilter(tab,ad,Resource.Fetch,tab.Url),"Allow ads respects site preference");
            await CheckPage(page,"Allow ads leaves page alone","count===1&&!hiddenAd()");
            loaded=new TaskCompletionSource<bool>();
            page.Reload();
            Expect(await loaded.Task,"Reload with ad exception");
            await CheckPage(page,"Allow ads keeps initial ad data",
                "firstRead==='adPlacements,adSlots,playerAds,streamingData,videoDetails'");
            await CheckPage(page,"Site exception disables scriptlets and cosmetics",
                "firstShorts.entries.length===2 && document.getElementById('shopping-timely-shelf').offsetHeight>0");
            await page.ExecuteScriptAsync("skip.disabled=false;skip.hidden=false;player.classList.add('ad-showing');");
            StoreOptions(host,false,new SiteOptions{ads=1});
            ApplyOptions(tab);
            await CheckPage(page,"Guard re-enabled live","count===1&&hiddenAd()");
            await RefreshPlayerFilters(tab);
            loaded=new TaskCompletionSource<bool>();
            page.Reload();
            Expect(await loaded.Task,"Reload with Guard re-enabled");
            await CheckPage(page,"Initial player and list filters run again after re-enabling Guard",
                "firstRead==='streamingData,videoDetails' && firstShorts.entries.length===1 && hiddenAd()");
            loaded=new TaskCompletionSource<bool>();
            page.Navigate("https://www.youtube.com.other.test/watch?v=example");
            Expect(await loaded.Task,"Unrelated domain loads");
            await CheckPage(page,"No YouTube filters on a lookalike domain",
                "firstShorts.entries.length===2 && firstRead.includes('adPlacements') && !hiddenAd()");
            loaded=new TaskCompletionSource<bool>();
            page.Navigate(site+"/watch?v=second");
            Expect(await loaded.Task,"Navigate back to YouTube in the same view");
            await CheckPage(page,"New origin registration precedes the first page script",
                "firstRead==='streamingData,videoDetails' && firstShorts.entries.length===1");

            const string parentHost="watch.example.test";
            const string mount=@"window.addEventListener('message',e=>{
                if(e.origin==='https://www.youtube.com') window.frameKeys=e.data.fixture;
            });const embed=document.createElement('iframe');embed.src='https://www.youtube.com/embed/fixture';document.body.append(embed)";
            loaded=new TaskCompletionSource<bool>();
            page.Navigate("https://"+parentHost+"/");
            Expect(await loaded.Task,"Independent embedder loaded");
            await page.ExecuteScriptAsync(mount);
            await CheckPage(page,"YouTube embed filters first read without touching the surrounding page",
                "window.frameKeys==='streamingData,videoDetails' && firstRead.includes('adPlacements')");
            StoreOptions(parentHost,false,new SiteOptions {ads=0});
            await RefreshPlayerFilters(tab);
            loaded=new TaskCompletionSource<bool>();
            page.Reload();
            Expect(await loaded.Task,"Reload embedding page with Allow ads");
            await page.ExecuteScriptAsync(mount);
            await CheckPage(page,"Allow ads on the embedding page leaves its player untouched",
                "window.frameKeys?.includes('adPlacements')");
            StoreOptions(parentHost,false,new SiteOptions {ads=1});
            StoreOptions(host,false,new SiteOptions {ads=0});
            await RefreshPlayerFilters(tab);
            loaded=new TaskCompletionSource<bool>();
            page.Reload();
            Expect(await loaded.Task,"Reload embedding page with YouTube exception");
            await page.ExecuteScriptAsync(mount);
            await CheckPage(page,"Allow ads on YouTube leaves its embedded player untouched",
                "window.frameKeys?.includes('adPlacements')");
        }
    }
}
