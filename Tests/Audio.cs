using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        [STAThread] static int Main()
        {
            Program.Data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixture");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", null);
            int result = 1;
            using (var timeout = new System.Threading.Timer(_ => Environment.Exit(2), null, 45000, -1))
            using (var app = new Browser(null))
            {
                var handle = app.Handle;
                app.BeginInvoke((Action)(async () => {
                    try { await app.TestAudio(); result = 0; }
                    catch (Exception ex) { Console.Error.WriteLine(ex); }
                    finally { Application.ExitThread(); }
                }));
                Application.Run();
            }
            return result;
        }

        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception("Failed " + label);
            Console.WriteLine("PASS " + label);
        }

        static async Task AwaitAudio(CoreWebView2 page, string expression, string label)
        {
            for (int i = 0; i < 100; i++)
            {
                if (await page.ExecuteScriptAsync(expression) == "true") { Check(true, label); return; }
                await Task.Delay(40);
            }
            throw new Exception("Failed " + label + " " + await page.ExecuteScriptAsync(
                "[window.signalResult, player.error?.message, player.readyState, readBands()]"));
        }

        async Task TestAudio()
        {
            var options = new CoreWebView2EnvironmentOptions {
                AdditionalBrowserArguments = "--mute-audio --autoplay-policy=no-user-gesture-required " +
                    "--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env = await CoreWebView2Environment.CreateAsync(null, Program.Data, options);
            if (!String.Equals(env.UserDataFolder, Program.Data, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Unexpected profile");
            var view = new WebView2();
            Controls.Add(view);
            await view.EnsureCoreWebView2Async(env);
            active = new Tab { Id=1, Ready=true, View=view };
            ConnectAudio(active, view);
            var page = active.Core;
            await page.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            page.Settings.IsWebMessageEnabled = false;
            var loaded = new TaskCompletionSource<bool>();
            page.NavigationCompleted += (s,e) => loaded.TrySetResult(e.IsSuccess);
            // Four seconds of silent 8-bit PCM, long enough for a real seek.
            var folder = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "site")).FullName;
            File.WriteAllText(Path.Combine(folder, "index.html"), @"<audio loop></audio><iframe srcdoc='<p>child</p>'></iframe>
                <script>
                    const key = Symbol.for('WebX.mediaGain'), player = document.querySelector('audio');
                    const nodes = [], readBands = () => nodes.slice(-5).map(f => f.gain.value).join(',');
                    window.AudioContext = class extends AudioContext {
                        createBiquadFilter() {
                            const f = super.createBiquadFilter();
                            nodes.push(f);
                            return f;
                        }
                    };
                    const header = atob('UklGRiR9AABXQVZFZm10IBAAAAABAAEAQB8AAEAfAAABAAgAZGF0YQB9AAA=');
                    player.src = 'data:audio/wav;base64,' + btoa(header + '\x80'.repeat(32000));
                    player.play().catch(e => window.signalResult=String(e));
                </script>");
            page.SetVirtualHostNameToFolderMapping("audio.test", folder, CoreWebView2HostResourceAccessKind.DenyCors);
            active.Url = "https://audio.test/index.html";
            page.Navigate(active.Url);
            Check(await loaded.Task, "Synthetic page");
            await AwaitAudio(page, "player.readyState > 0 && !player.paused && !window[key]", "Default audio remains direct");
            await TestMusicRouting(page);
            var signals = File.ReadAllText(Path.Combine("Tests", "AudioSignals.js"));
            await page.ExecuteScriptAsync(signals + "((window,document,AudioContext) => " + booster.Value +
                ").then(result => window.signalResult=result, e => window.signalResult=String(e))");
            await AwaitAudio(page, "window.signalResult === 'OK'", "Offline EQ response, boost, peaks, delay, reset, mute and unsupported sources");

            SetEqualizer(active, true, new int[2]);
            Check(!active.EqEnabled, "Wrong band count rejected");
            SetEqualizer(active, true, new int[5]);
            Check(!NeedsAudio(active), "Flat EQ needs no routing");
            SetEqualizer(active, true, new[] { 90, -90, 0, 1, 2 });
            Check(active.Bands[0] == 12 && active.Bands[1] == -12 && !NeedsAudio(new Tab()), "Band limits and fresh tab");
            await AwaitAudio(page, "window[key]?.connected(player) && typeof frames[0][key]==='function'",
                "EQ alone binds a player and reaches child frames");
            for (int i = -12; i <= 12; i++) SetEqualizer(active, true, new[] { i, -i, 1, 2, 3 });
            await AwaitAudio(page, "nodes.length===5 && readBands()==='12,-12,1,2,3' && !player.paused",
                "Rapid EQ updates reach the same five filters during playback");
            SetGain(active, 500);
            Check(active.Gain == 300, "Gain upper bound");
            SetGain(active, -5);
            Check(active.Gain == 0, "Gain lower bound");
            SetEqualizer(active, false, active.Bands);
            Check(active.Gain == 0 && active.Bands[1] == -12, "Turning EQ off preserves volume and bands");
            await AwaitAudio(page, "readBands()==='0,0,0,0,0' && !player.paused", "Live EQ bypass");

            var preset = new Command { id=active.Id, url="https://audio.test:8443", gain=125,
                eqEnabled=true, bands=active.Bands, delayMs=100 };
            ApplyAudioPreset(active, preset);
            Check(active.Gain == 0, "Reject preset from another origin");
            preset.url = "https://audio.test";
            active.Private = true;
            ApplyAudioPreset(active, preset);
            active.Private = false;
            Check(active.Gain == 0, "No preset application on private tabs");
            ApplyAudioPreset(active, preset);
            Check(active.Gain == 125 && active.EqEnabled && active.DelayMs == 100, "Apply one preset to the current origin");
            loaded = new TaskCompletionSource<bool>();
            DirectAudio(active);
            Check(await loaded.Task && !active.EqEnabled && active.Gain == 100 && active.DelayMs == 0 &&
                active.Bands[1] == -12, "Direct reload resets playback, retains EQ settings");
            await AwaitAudio(page, "player.readyState > 0 && !window[key]", "Direct reload removes processing");
            SetDelay(active, -5);
            Check(!NeedsAudio(active), "No negative delay");
            SetDelay(active, 1500);
            Check(active.DelayMs == 1000, "Delay capped at one second");
            await AwaitAudio(page, "window[key]?.connected(player) && !nodes.length", "Delay works without boost or EQ");
            SetDelay(active, 0);

            if (Environment.GetEnvironmentVariable("WEBX_TEST_PIP") == "1")
                await TestMiniPlayer(page);
            await TestPlayerOnlyMemory();
        }

        async Task<Tab> AddPlayerTestTab()
        {
            var view = new WebView2();
            Controls.Add(view);
            await view.EnsureCoreWebView2Async(env);
            view.Visible = false;
            var tab = new Tab { Id=tabs.Count+1, Ready=true, View=view };
            tabs.Add(tab);
            var loaded = new TaskCompletionSource<bool>();
            tab.Core.NavigationCompleted += (s,e) => loaded.TrySetResult(e.IsSuccess);
            tab.Core.NavigateToString("<title>Hidden tab</title>");
            if (await Task.WhenAny(loaded.Task, Task.Delay(4000)) != loaded.Task || !await loaded.Task)
                throw new Exception("Hidden player fixture did not load");
            return tab;
        }

        async Task TestPlayerOnlyMemory()
        {
            musicTab = active;
            tabs.Add(musicTab);
            active = await AddPlayerTestTab();
            sideTab = await AddPlayerTestTab();
            var asleep = await AddPlayerTestTab();
            var busy = await AddPlayerTestTab();
            var downloading = await AddPlayerTestTab();
            var background = await AddPlayerTestTab();
            active.Audio = true;
            busy.Busy = true;
            downloading.Downloading = 1;
            Check(await Sleep(asleep,true), "Already sleeping before player-only mode");
            Func<Tab,bool> sleeping = t => t.Sleeping && t.Core.IsSuspended &&
                t.Core.MemoryUsageTargetLevel == CoreWebView2MemoryUsageTargetLevel.Low;
            Func<Tab,bool> awake = t => !t.Sleeping && !t.Core.IsSuspended;

            foreach (int setting in new[] { 0, 1 })
            {
                mode = setting;
                playerOnly = true;
                SleepIdle(false);
                for (int i=0; i<125 && !(active.Sleeping && sideTab.Sleeping && background.Sleeping); i++)
                    await Task.Delay(40);
                Check(sleeping(active) && sleeping(sideTab) && sleeping(background),
                    "Player-only mode immediately suspends hidden tabs, memory setting " + mode);
                Check(awake(musicTab) && awake(busy) && awake(downloading),
                    "Player source, loading tabs and downloads stay awake");
                if (setting == 1)
                {
                    busy.Busy = false;
                    downloading.Downloading = 0;
                    SleepIdle(false);
                    for (int i=0; i<125 && !(busy.Sleeping && downloading.Sleeping); i++) await Task.Delay(40);
                    Check(sleeping(busy) && sleeping(downloading) && awake(musicTab),
                        "Tabs sleep after loading and downloads finish");
                }
                RestorePlayerTabs();
                Check(!playerOnly && awake(active) && awake(sideTab) && (mode!=0 || awake(background)),
                    "Restore visible tabs and honor memory setting " + mode);
                Check(sleepTimer.Enabled == (mode != 0) && sleepTimer.Interval == SleepCheckMs,
                    "Restore normal sleep schedule");
                Check(asleep.Sleeping && asleep.Core.IsSuspended, "Restore preserves previously sleeping tabs");
            }
        }

        async Task TestMusicRouting(CoreWebView2 page)
        {
            await page.ExecuteScriptAsync(@"navigator.mediaSession.metadata =
                new MediaMetadata({title:'  Synthetic   track ', artist:'WebX fixture'});");
            await AwaitAudio(page, "player.seekable.length > 0", "Audio has a seekable range");
            var main = await ReadTrack(active, null);
            Check(main != null && main.playing && main.index == 0 && main.canPlay && main.canSeek &&
                main.canVolume && main.duration == 4 && main.title == "Synthetic track" && main.artist == "WebX fixture",
                "Music reads media session metadata and player capabilities");
            Check(await MusicScript(active, null, "pause", main.index, 0) == "true" &&
                await MusicScript(active, null, "volume", main.index, 0.375) == "true" &&
                await MusicScript(active, null, "seek", main.index, 1.5) == "true", "Music accepts pause, volume and seek");
            await AwaitAudio(page, "player.paused && !player.seeking && Math.abs(player.currentTime-1.5)<.01",
                "Music seeks the paused player");
            Check(await MusicScript(active, null, "volume", main.index, 2) == "false" &&
                await MusicScript(active, null, "seek", main.index, 5) == "false", "Music rejects out-of-range controls");

            // The playing child must take precedence over the paused top document.
            await page.ExecuteScriptAsync(@"
                const embedded = frames[0].document.createElement('audio');
                frames[0].document.body.appendChild(embedded);
                embedded.title = 'Frame track';
                embedded.loop = true;
                embedded.src = player.src;
                embedded.play().catch(e => window.signalResult=String(e));");
            await AwaitAudio(page, "embedded.readyState > 0 && !embedded.paused", "Embedded audio playing");
            var child = await FindTrack(active);
            Check(child != null && child.Frame != null && child.playing && child.title == "Frame track",
                "Music finds the playing frame over a paused parent");
            Check(await MusicScript(active, child.Frame, "volume", child.index, 0.25) == "true" &&
                await MusicScript(active, child.Frame, "pause", child.index, 0) == "true" &&
                await page.ExecuteScriptAsync("embedded.paused && embedded.volume===.25") == "true",
                "Music controls the chosen frame");
            var paused = await ReadTrack(active, null);
            Check(paused != null && !paused.playing && paused.volume == 0.375 && Math.Abs(paused.position-1.5) < .01,
                "Frame commands preserve parent volume and position");
            TestPlayerWindow(paused);
            await page.ExecuteScriptAsync("embedded.remove(); navigator.mediaSession.metadata=null; player.volume=1");
            Check(await MusicScript(active, null, "play", main.index, 0) == "true", "Music resumes the parent");
            await AwaitAudio(page, "!player.paused && !window[key]", "Music playback stays direct");
        }

        void TestPlayerWindow(Track paused)
        {
            string command=null;
            Check(!CanKeepPlayer(),"No player means a normal exit");
            using(var window=new MusicWindow(Icon,(name,value)=>command=name,Screen.PrimaryScreen.WorkingArea,null))
            {
                music=window;
                musicTab=active;
                tabs.Add(active);
                window.Opacity=0;
                window.Display(paused,active,true);
                window.Show();
                Check(CanKeepPlayer(),"Keep a paused player on window close");
                window.BrowserVisibility(false,true);
                ((Button)window.Controls["minimize"]).PerformClick();
                Check(command=="minimize" && !window.IsDisposed,"Minimize player is independent of browser and close");
                Check(window.Controls["close"].AccessibleName.Contains("exit WebX"),"Last player explains exit");
                window.Hide();
                Check(CanKeepPlayer(),"Minimized player survives browser close");
                tabs.Add(new Tab{Private=true});
                Check(!CanKeepPlayer(),"A private tab prevents keeping this window running");
                tabs.RemoveAt(tabs.Count-1);
                preferences.keepPlayer=false;
                Check(!CanKeepPlayer(),"Respect close preference");
                preferences.keepPlayer=true;
                installedUpdate=true;
                Check(!CanKeepPlayer(),"Finish browser update on close");
                installedUpdate=false;
                music=null;
                musicTab=null;
                tabs.Remove(active);
            }
        }

        async Task TestMiniPlayer(CoreWebView2 page)
        {
            await page.ExecuteScriptAsync(@"
                const child = frames[0].document;
                const video = child.body.appendChild(child.createElement('video'));
                const canvas = document.createElement('canvas'), ctx = canvas.getContext('2d');
                ctx.fillStyle = '#324166';
                setInterval(() => ctx.fillRect(0,0,300,150), 50);
                video.srcObject = canvas.captureStream(20);
                video.muted = true;
                video.play()");
            await AwaitAudio(page, "video.videoWidth > 0 && !video.paused", "Synthetic video");
            AudioSession session;
            if (!sound.TryGetValue(active.View, out session)) throw new Exception("No session");
            foreach (bool open in new[] { true, false })
            {
                TogglePiP(active);
                while (session.TogglingPiP) await Task.Delay(20);
                Check(await page.ExecuteScriptAsync("child.pictureInPictureElement === video") ==
                    (open ? "true" : "false"), open ? "Native mini-player" : "Return video to tab");
            }
        }
    }
}
