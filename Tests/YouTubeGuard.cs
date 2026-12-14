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
            <script>
                var ytInitialPlayerResponse={adPlacements:[{}],adSlots:[{}],playerAds:[{}],
                    videoDetails:{title:'Normal video'},streamingData:{formats:[{itag:22}]}};
                const firstRead=Object.keys(ytInitialPlayerResponse).sort().join(',');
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
            page.WebResourceRequested+=(s,e)=>{
                if(e.Response!=null)return;
                bool player=e.Request.Uri==site+"/youtubei/v1/player?prettyPrint=false";
                e.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(player?SwitchJson:Sample)),
                    200,"OK","Content-Type: "+(player?"application/json":"text/html")+"\r\nCache-Control: no-store");
            };
            var loaded=new TaskCompletionSource<bool>();
            page.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess);
            page.Navigate(tab.Url);
            Expect(await loaded.Task,"Local fixture loads");
            await CheckPage(page,"Initial ad slots removed before first player read",
                "firstRead==='streamingData,videoDetails'&&ytInitialPlayerResponse.streamingData.formats[0].itag===22");
            await CheckPage(page,"Dynamic player JSON keeps the selected video and removes ad slots",
                "intactVideo(JSON.parse(switchedPlayer))");
            await CheckPage(page,"Unrelated JSON stays intact",
                "JSON.parse(JSON.stringify({adSlots:[42],videoDetails:{}})).adSlots[0]===42");
            await page.ExecuteScriptAsync("fetch('/youtubei/v1/player?prettyPrint=false').then(r=>r.json()).then(p=>window.switchData=p)");
            await CheckPage(page,"Dynamic player response keeps the selected video and removes ad slots",
                "intactVideo(window.switchData)");
            await page.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
            Expect(!page.Settings.IsWebMessageEnabled,"Page cannot send host messages");
            await page.ExecuteScriptAsync("fetch('/pagead/adview?x=1').then(r=>window.adStatus=r.status)");
            await CheckPage(page,"Same-origin ad fetch intercepted","window.adStatus===403");
            Expect(tab.Hits==1,"Blocked request counted once");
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
            guard.Toggle(host,false);
            ApplyOptions(tab);
            await page.ExecuteScriptAsync("fetch('/pagead/adview?x=2').then(r=>window.adStatus=r.status)");
            await CheckPage(page,"Guard off allows request","window.adStatus===200");
            await CheckPage(page,"Guard off leaves dynamic player JSON intact",
                "JSON.stringify(JSON.parse(switchedPlayer))===switchedPlayer");
            await CheckPage(page,"Guard off restores layout","!hiddenAd()");
            await page.ExecuteScriptAsync("player.classList.remove('ad-showing');skip.replaceWith(skip.cloneNode(true));");
            await page.ExecuteScriptAsync("player.querySelector('button').onclick=()=>count++;player.classList.add('ad-showing');");
            await CheckPage(page,"Guard off removes observer","count===1");
            guard.Toggle(host,false);
            StoreOptions(host,false,new SiteOptions{ads=0});
            ApplyOptions(tab);
            Expect(!ShouldFilter(tab,ad,Resource.Fetch,tab.Url),"Allow ads respects site preference");
            await CheckPage(page,"Allow ads leaves page alone","count===1&&!hiddenAd()");
            await RefreshPlayerFilters(tab);
            loaded=new TaskCompletionSource<bool>();
            page.Reload();
            Expect(await loaded.Task,"Reload with ad exception");
            await CheckPage(page,"Allow ads keeps initial ad data",
                "firstRead==='adPlacements,adSlots,playerAds,streamingData,videoDetails'");
            await page.ExecuteScriptAsync("skip.disabled=false;skip.hidden=false;player.classList.add('ad-showing');");
            StoreOptions(host,false,new SiteOptions{ads=1});
            ApplyOptions(tab);
            await CheckPage(page,"Guard re-enabled live","count===1&&hiddenAd()");
        }
    }
}
