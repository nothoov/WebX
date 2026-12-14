using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    // Tests/NativeDownloads.ps1 -VideoResume. The first process exits via
    // normal FormClosing. The second process must recover from disk alone.
    sealed partial class Browser
    {
        [STAThread] static int Main(string[] args)
        {
            Program.Data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",null);
            bool first = args.Contains("--record");
            if (!first)
            {
                var command = new ProcessStartInfo(Application.ExecutablePath,"--record") {
                    UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true
                };
                using (var child = Process.Start(command))
                {
                    Console.Write(child.StandardOutput.ReadToEnd());
                    Console.Error.Write(child.StandardError.ReadToEnd());
                    child.WaitForExit();
                    if (child.ExitCode != 0) return child.ExitCode;
                }
            }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            int result = 1;
            using (var timeout = new System.Threading.Timer(_ => Environment.Exit(2),null,65000,-1))
            using (var app = new Browser(null))
            {
                var handle = app.Handle;
                app.FormClosed += (s,e) => Application.ExitThread();
                app.BeginInvoke((Action)(async () => {
                    try { await app.CheckVideoResume(first); result = 0; app.Close(); }
                    catch (Exception error) { Console.Error.WriteLine(error); Application.ExitThread(); }
                }));
                Application.Run();
            }
            return result;
        }

        // Eight blue frames, 48 seconds of seekable WebM. Generated offline
        // with ffmpeg -f lavfi -i color=c=blue:s=96x54:d=48:r=1/6 -an
        // -bitexact -c:v libvpx -g 1. No converter or network needed at test time.
        const string Clip =
            "GkXfo59ChoEBQveBAULygQRC84EIQoKEd2VibUKHgQJChYECGFOAZwEAAAAAAAScEU2bdLpNu4tTq4QVSalmU6yBoU27i1OrhBZUrmtTrIHGTb" +
            "uMU6uEElTDZ1OsggEjTbuMU6uEHFO7a1OsggQH7AEAAAAAAABZAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAVSalmoCrXsYMPQkBNgIRMYXZmV0GETGF2ZkSJiEDncAAAAAAAFl" +
            "Sua9iuAQAAAAAAAE/XgQFzxYgAAAAAAAAAAZyBACK1nIN1bmSIgQCGhVZfVlA4g4EBI+ODhQFloLwA4JCwgWC6gTaagQJVsIRVuYEBVe6BAOwB" +
            "AAAAAAAAAgAAElTDZ9Bzc81jwItjxYgAAAAAAAAAAWfImEWjh0VOQ09ERVJEh4tMYXZjIGxpYnZweGfIoUWjiERVUkFUSU9ORIeTMDA6MDA6ND" +
            "guMDAwMDAwMDAwAB9DtnXM54EAo8eBAACA8AMAnQEqYAA2AABHCIWFiJmEiAICAnWqA/gCBsEzBnTp06dOnTp06OD+/00S//xKp/Eqn8Sqf/Eq" +
            "n/0Yfww/hh/eEB9DtnXN54IXcKPHgQAAgPADAJ0BKmAANgAARwiFhYiZhIgCAgJ1qgP4AgbBMwZ06dOnTp06dOjg/v9NEv/8SqfxKp/Eqn/xKp" +
            "/9GH8MP4Yf3hAfQ7Z1zeeCLuCjx4EAAIDwAwCdASpgADYAAEcIhYWImYSIAgICdaoD+AIGwTMGdOnTp06dOnTo4P7/TRL//Eqn8SqfxKp/8Sqf" +
            "/Rh/DD+GH94QH0O2dc3ngkZQo8eBAACA8AMAnQEqYAA2AABHCIWFiJmEiAICAnWqA/gCBsEzBnTp06dOnTp06OD+/00S//xKp/Eqn8Sqf/Eqn/" +
            "0Yfww/hh/eEB9DtnXN54JdwKPHgQAAgPADAJ0BKmAANgAARwiFhYiZhIgCAgJ1qgP4AgbBMwZ06dOnTp06dOjg/v9NEv/8SqfxKp/Eqn/xKp/9" +
            "GH8MP4Yf3hAfQ7Z1zeeCdTCjx4EAAIDwAwCdASpgADYAAEcIhYWImYSIAgICdaoD+AIGwTMGdOnTp06dOnTo4P7/TRL//Eqn8SqfxKp/8Sqf/R" +
            "h/DD+GH94QH0O2dc3ngoygo8eBAACA8AMAnQEqYAA2AABHCIWFiJmEiAICAnWqA/gCBsEzBnTp06dOnTp06OD+/00S//xKp/Eqn8Sqf/Eqn/0Y" +
            "fww/hh/eEB9DtnXN54KkEKPHgQAAgPADAJ0BKmAANgAARwiFhYiZhIgCAgJ1qgP4AgbBMwZ06dOnTp06dOjg/v9NEv/8SqfxKp/Eqn/xKp/9GH" +
            "8MP4Yf3hAcU7trQI+7j7OBALeK94EB8YIBePCBA7uQs4IXcLeK94EB8YIByfCBBLuQs4Iu4LeK94EB8YICG/CBBLuQs4JGULeK94EB8YICbfCB" +
            "BLuQs4JdwLeK94EB8YICv/CBBLuQs4J1MLeK94EB8YIDEfCBBLuQs4KMoLeK94EB8YIDY/CBBLuQs4KkELeK94EB8YIDtfCBBA==";
        const string VideoSite = "https://www.youtube.com/watch?v=";
        const string First = "fixture_A01", Second = "fixture_B02";
        const string Movie = @"<!doctype html>
            <div id=movie_player>
              <video controls muted preload=auto width=480 height=270 src='data:video/webm;base64," + Clip + @"'></video>
            </div>
            <script>
                const v = document.querySelector('video'), p = document.querySelector('#movie_player');
                let id = new URL(location).searchParams.get('v'), live = false;
                p.getVideoData = () => ({video_id:id, isLive:live});
                if (location.search.includes('adtest')) p.className='ad-showing';
                if (location.search.includes('livetest')) live=true;
            </script>";
        static void Check(bool condition,string label)
        {
            if (!condition) throw new Exception("Failed " + label);
            Console.WriteLine("PASS " + label);
        }
        static async Task WaitVideo(CoreWebView2 page,string expression,string message)
        {
            for (int i=0; i<150; i++)
            {
                if (await page.ExecuteScriptAsync(expression)=="true") { Check(true,message); return; }
                await Task.Delay(40);
            }
            throw new Exception("Failed " + message + " " + await page.ExecuteScriptAsync(
                "[location.href,v?.currentTime,v?.duration,v?.readyState,v?.error?.message,v?.seeking,v?.currentSrc.length,v?.networkState,document.visibilityState]"));
        }
        async Task<Tab> OpenMovie(string url,bool hidden=false,Tab restored=null)
        {
            var view = new WebView2 {Width=800, Height=450};
            Controls.Add(view);
            var settings = env.CreateCoreWebView2ControllerOptions();
            settings.ProfileName = hidden ? "Private" : "Browser";
            settings.IsInPrivateModeEnabled = hidden;
            await view.EnsureCoreWebView2Async(env,settings);
            var core = view.CoreWebView2;
            await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            var tab = restored ?? Add(null,hidden,false);
            tab.Url=url;
            tab.Deferred=false;
            tab.View=view;
            tab.Ready=true;
            active = tab;
            ConnectVideoResume(tab,view);
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (s,e) => {
                var html = e.Request.Uri == "https://embed.test/" ?
                    "<iframe width=600 height=400 src='https://cinema.test/movie'></iframe>" : Movie;
                e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                    200,"OK","Content-Type: text/html\r\nCache-Control: no-store");
            };
            var loaded = new TaskCompletionSource<bool>();
            core.NavigationCompleted += (s,e) => loaded.TrySetResult(e.IsSuccess);
            core.Navigate(url);
            if (!(await loaded.Task)) throw new Exception("Failed local page load");
            return tab;
        }
        async Task CloseMovie(Tab tab)
        {
            tabs.Remove(tab);
            var view = tab.View;
            DropView(tab);
            for (int i=0; i<80 && !view.IsDisposed; i++) await Task.Delay(25);
            if (!view.IsDisposed) throw new Exception("Video view not released");
        }
        async Task CheckVideoResume(bool first)
        {
            var options = new CoreWebView2EnvironmentOptions {
                AdditionalBrowserArguments = "--mute-audio --autoplay-policy=no-user-gesture-required " +
                    "--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env = await CoreWebView2Environment.CreateAsync(null,Program.Data,options);
            if (!String.Equals(env.UserDataFolder,Program.Data,StringComparison.OrdinalIgnoreCase))
                throw new Exception("Unexpected profile");
            if (first)
            {
                var original = await OpenMovie(VideoSite+First+"&list=old&index=5&t=3s");
                await WaitVideo(original.Core,"v.readyState>=2 && v.seekable.length>0","Local WebM is seekable");
                await original.Core.ExecuteScriptAsync("v.currentTime=11.111");
                await SaveVideoBeforeSleepAsync(original);
                // No checkpoint tick or completed seek between this and Close.
                await original.Core.ExecuteScriptAsync("v.currentTime=27.123456");
                return;
            }

            var files = Directory.GetFiles(VideoFolder);
            Check(files.Length==1 && files[0].EndsWith(".pos") && Path.GetFileNameWithoutExtension(files[0]).Length==64 &&
                new FileInfo(files[0]).Length==24,"One hashed record with only three numeric values");
            active=Add(null,false,false);
            var playlist=VideoSite+First+"&list=new&index=2&si=other";
            var picked=PrepareSession(new[]{"https://first.test/",playlist,"https://third.test/"},1);
            Check(tabs.Count==3 && picked==tabs[1] && picked.Url==playlist,"Session selects the original middle tab with its complete playlist URL");
            var movie = await OpenMovie(picked.Url,restored:picked);
            Check(tabs[0].Deferred && tabs[2].Deferred && tabs[0].View==null && tabs[2].View==null,"Other tabs stay unloaded");
            var page = movie.Core;
            await WaitVideo(page,"Math.abs(v.currentTime-27.123456)<0.00001 && v.paused && !v.seeking",
                "Fresh process restores the final fractional time with changed playlist parameters");
            Check(!page.Settings.IsWebMessageEnabled && !page.Settings.AreHostObjectsAllowed,"No page bridge");
            preferences.noVideoResume = true;
            ConfigureVideoResume();
            await WaitVideo(page,"!window[Symbol.for('WebX.videoResume')]","Disabling removes listeners on loaded pages");
            await page.ExecuteScriptAsync("v.currentTime=4.5");
            await CloseMovie(movie);
            preferences.noVideoResume = false;
            ConfigureVideoResume();
            movie = await OpenMovie(VideoSite+First+"&t=3s");
            page = movie.Core;
            await WaitVideo(page,"Math.abs(v.currentTime-27.123456)<0.00001 && !v.seeking",
                "Same timestamp resumes and a disabled tab did not replace it");
            await page.ExecuteScriptAsync("v.currentTime=31.875123");
            await CloseMovie(movie);

            foreach (var marker in new[]{"adtest","livetest","t=14s"})
            {
                var ignored = await OpenMovie(VideoSite+First+"&"+marker);
                await WaitVideo(ignored.Core,"v.readyState>=2","Loaded " + marker);
                await ReadVideos(videoViews[ignored.View],false,true);
                Check(await ignored.Core.ExecuteScriptAsync("v.currentTime")=="0","No forced seek for "+marker);
                if (marker!="t=14s") await ignored.Core.ExecuteScriptAsync("v.currentTime=5.25");
                await CloseMovie(ignored);
            }
            foreach (var mode in new[]{"private","noHistory","disabled"})
            {
                preferences.noHistory = mode=="noHistory";
                preferences.noVideoResume = mode=="disabled";
                ConfigureVideoResume();
                var ignored = await OpenMovie(VideoSite+First,mode=="private");
                await WaitVideo(ignored.Core,"v.readyState>=2 && v.currentTime===0 && !window[Symbol.for('WebX.videoResume')]",
                    mode+" avoids injection and restore");
                await ignored.Core.ExecuteScriptAsync("v.currentTime=9.5");
                await CloseMovie(ignored);
            }
            preferences.noHistory = preferences.noVideoResume = false;
            ConfigureVideoResume();
            movie = await OpenMovie(VideoSite+First);
            page = movie.Core;
            await WaitVideo(page,"Math.abs(v.currentTime-31.875123)<0.00001 && !v.seeking",
                "Tab close persists exactly and excluded players cannot overwrite it");
            await page.ExecuteScriptAsync("history.pushState({},'', '/watch?v="+Second+"&list=test')");
            await ReadVideos(videoViews[movie.View],false,true);
            Check(Directory.GetFiles(VideoFolder).Length==1,"An old player cannot write a new playlist item's position");
            await page.ExecuteScriptAsync("id='"+Second+"'; v.currentTime=0");
            await WaitVideo(page,"!v.seeking && v.currentTime===0","Next item starts independently");
            await ReadVideos(videoViews[movie.View],false,true);
            await page.ExecuteScriptAsync("v.currentTime=14.829173");
            await SaveVideoBeforeSleepAsync(movie);
            await page.ExecuteScriptAsync("history.pushState({},'', '/watch?v="+First+"&list=test'); id='"+First+"'; v.currentTime=0");
            await WaitVideo(page,"Math.abs(v.currentTime-31.875123)<0.00001 && !v.seeking","Playlist SPA returns to first position");
            await page.ExecuteScriptAsync("v.currentTime=v.duration");
            await WaitVideo(page,"!v.seeking && v.currentTime===v.duration","Reached the end");
            await CloseMovie(movie);
            Check(Directory.GetFiles(VideoFolder).Length==1,"Finishing removes only the completed video");
            movie = await OpenMovie(VideoSite+Second);
            await WaitVideo(movie.Core,"Math.abs(v.currentTime-14.829173)<0.00001 && !v.seeking","Second position survived");
            ClearVideoResume();
            await CloseMovie(movie);
            Check(Directory.GetFiles(VideoFolder).Length==0,"History clear survives closing a paused tab");

            const string ordinary = "https://cinema.test/movie";
            movie = await OpenMovie(ordinary);
            await WaitVideo(movie.Core,"v.readyState>=2","Ordinary HTML video");
            await movie.Core.ExecuteScriptAsync("v.currentTime=22.761235");
            await CloseMovie(movie);
            movie = await OpenMovie(ordinary);
            await WaitVideo(movie.Core,"Math.abs(v.currentTime-22.761235)<0.00001","Ordinary HTML video resumes");
            await movie.Core.ExecuteScriptAsync("v.currentTime=28.482917");
            var loaded = new TaskCompletionSource<bool>();
            movie.Core.NavigationCompleted += (s,e) => loaded.TrySetResult(e.IsSuccess);
            await movie.Core.ExecuteScriptAsync("location.assign('/another')");
            Check(await loaded.Task,"Same tab navigated to a different movie");
            await WaitVideo(movie.Core,"v.readyState>=2 && v.currentTime===0","Different page starts at zero");
            await CloseMovie(movie);
            movie = await OpenMovie(ordinary);
            await WaitVideo(movie.Core,"Math.abs(v.currentTime-28.482917)<0.00001 && !v.seeking",
                "Renderer-initiated navigation captures the outgoing clock");
            var paused = movie;
            movie = await OpenMovie(ordinary);
            await WaitVideo(movie.Core,"Math.abs(v.currentTime-28.482917)<0.00001 && !v.seeking","Restored second copy");
            await movie.Core.ExecuteScriptAsync("v.play()");
            await WaitVideo(movie.Core,"!v.paused && v.currentTime>28.65","Real-time playback advanced");
            var interval = Stopwatch.StartNew();
            double before = json.Deserialize<double>(await movie.Core.ExecuteScriptAsync("v.currentTime"));
            await CloseMovie(movie);
            interval.Stop();
            await CloseMovie(paused);
            movie = await OpenMovie(ordinary);
            await WaitVideo(movie.Core,"v.currentTime>28.65 && !v.seeking","Closing an old paused copy did not roll back playback");
            double after = json.Deserialize<double>(await movie.Core.ExecuteScriptAsync("v.currentTime"));
            Check(after>=before && after-before<=interval.Elapsed.TotalSeconds+0.02,
                "Running clock captured within the tab-close interval");
            await CloseMovie(movie);

            for (int i=0; i<2; i++)
            {
                movie = await OpenMovie("https://embed.test/");
                var child = videoViews[movie.View].Children.Single().Frame;
                for (int j=0; j<120; j++)
                {
                    if (await child.ExecuteScriptAsync("v.readyState>=2 && Math.abs(v.currentTime-" +
                        (i==0?"0":"18.54321") + ")<0.00001")=="true") break;
                    await Task.Delay(40);
                }
                Check(await child.ExecuteScriptAsync("Math.abs(v.currentTime-"+(i==0?"0":"18.54321")+")<0.00001")=="true",
                    i==0 ? "Embed is isolated from direct watch history" : "Cross-origin embed resumes in its own context");
                if (i==0) await child.ExecuteScriptAsync("v.currentTime=18.54321");
                await CloseMovie(movie);
            }
        }
    }
}
