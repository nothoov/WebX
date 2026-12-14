using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        static readonly Lazy<string> resumeScript = new Lazy<string>(() => {
            using (var input = new StreamReader(Program.Asset("video.resume"))) return input.ReadToEnd();
        });
        const string VideoFunction = "window[Symbol.for('WebX.videoResume')]";
        const string ReadVideo = VideoFunction + "?.() ?? (document.querySelector('video') ? false : null)";
        const string StopVideo = VideoFunction + "?.stop?.()";
        const string LastVideo = "(()=>{const final=" + ReadVideo + ";" + StopVideo + ";return final})()";

        sealed class VideoSample
        {
            public string token {get;set;}
            public string key {get;set;}
            public double at {get;set;}
            public double duration {get;set;}
            public double start {get;set;}
            public bool ready {get;set;}
            public bool paused {get;set;}
            public bool ended {get;set;}
        }
        sealed class VideoReading
        {
            public VideoSample now {get;set;}
            public VideoSample old {get;set;}
        }
        sealed class VideoDocument
        {
            public CoreWebView2Frame Frame;
            public string Address, Token, File;
            public double Saved;
            public int Request;
            public bool Watching, Playing, Cleared, Armed;
        }
        sealed class VideoView
        {
            public Tab Tab;
            public WebView2 View;
            public VideoDocument Main = new VideoDocument();
            public readonly List<VideoDocument> Children = new List<VideoDocument>();
        }
        readonly Dictionary<WebView2,VideoView> videoViews = new Dictionary<WebView2,VideoView>();
        readonly HashSet<Task> closingVideos = new HashSet<Task>();
        Timer videoTimer;
        int videoGeneration;
        bool VideoEnabled { get { return !privateWindow && !preferences.noHistory && !preferences.noVideoResume; } }
        static string VideoFolder { get { return Path.Combine(Program.Data, "VideoPositions"); } }

        // Use a trusted browser origin as a namespace. An embedded site must
        // never be able to request another site's top-level watch history.
        static string VideoFile(string page, string origin, string key)
        {
            string scope = origin;
            if (page != null) scope = "frame\n" + new Uri(page).GetLeftPart(UriPartial.Authority) + "\n" + origin;
            else if (origin=="https://www.youtube.com" || origin=="https://youtube.com" ||
                     origin=="https://m.youtube.com" || origin=="https://music.youtube.com")
                scope = "https://youtube.com";
            using (var hash = SHA256.Create())
            {
                var bytes = hash.ComputeHash(Encoding.UTF8.GetBytes(scope + "\n" + key));
                return Path.Combine(VideoFolder, BitConverter.ToString(bytes).Replace("-","") + ".pos");
            }
        }
        static double ReadVideoPosition(string path, VideoSample sample)
        {
            if (!File.Exists(path)) return 0;
            using (var input = new BinaryReader(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)))
            {
                if (input.BaseStream.Length != 24) return 0;
                double at = input.ReadDouble(), duration = input.ReadDouble(), start = input.ReadDouble();
                // Reopening the same timestamped bookmark may resume. A new
                // timestamp from a shared link takes precedence.
                return (sample.start < 0 || sample.start == start) && Math.Abs(duration - sample.duration) <= 1 &&
                    at > 0 && at < sample.duration ? at : 0;
            }
        }
        static void SaveVideoPosition(VideoDocument doc, VideoSample sample, bool flush)
        {
            if (sample == null || sample.token != doc.Token || doc.File == null ||
                !(sample.at >= 0 && sample.at <= sample.duration && sample.duration < Double.PositiveInfinity)) return;
            double at = sample.ended ? 0 : sample.at;
            // An unchanged, paused copy of the video in another tab must not
            // overwrite newer progress. Rewinding to zero clears the bookmark.
            if (at == doc.Saved || (!flush && !sample.paused && !sample.ended && Math.Abs(at-doc.Saved)<8)) return;
            if (at == 0) TryDelete(doc.File);
            else
            {
                var folder = Directory.CreateDirectory(VideoFolder);
                var temp = Path.Combine(folder.FullName, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var output = new BinaryWriter(File.Create(temp)))
                    {
                        output.Write(at);
                        output.Write(sample.duration);
                        output.Write(sample.start);
                    }
                    if (File.Exists(doc.File)) File.Replace(temp,doc.File,null);
                    else
                    {
                        File.Move(temp,doc.File);
                        foreach (var stale in folder.GetFiles("*.pos").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(500))
                            TryDelete(stale.FullName);
                    }
                }
                finally { TryDelete(temp); }
            }
            doc.Saved = at;
        }

        // A navigation-start ExecuteScriptAsync may target the incoming page.
        // Arm a one-shot, read-only pagehide promise while this one is live.
        async Task<VideoReading> OutgoingVideo(CoreWebView2 core, string expression)
        {
            var result = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                json.Serialize(new {expression,returnByValue=true,awaitPromise=true}));
            if (result == null || result.Length > 48000) return null;
            var parsed = json.Deserialize<Dictionary<string,object>>(result);
            object remote, value;
            if (!parsed.TryGetValue("result",out remote) || !(remote is Dictionary<string,object>) ||
                !((Dictionary<string,object>)remote).TryGetValue("value",out value) || !(value is Dictionary<string,object>))
                return null;
            return json.ConvertToType<VideoReading>(value);
        }
        async void WatchVideoExit(VideoView state, VideoDocument doc, string guardOrigin)
        {
            int generation = videoGeneration;
            doc.Armed = true;
            try
            {
                var result = await OutgoingVideo(state.View.CoreWebView2,guardOrigin+VideoFunction+"?.onExit()");
                if (result == null || generation != videoGeneration || !VideoEnabled ||
                    doc.Cleared || state.Tab.Private || state.View != state.Tab.View) return;
                SaveVideoPosition(doc,result.old,true);
                SaveVideoPosition(doc,result.now,true);
            }
            catch(Exception) { /* The renderer can exit before pagehide. */ }
            finally { doc.Armed = false; }
        }
        async Task ReadVideoAsync(VideoView state, VideoDocument doc, bool flush, bool closing = false)
        {
            var view = state.View;
            if (!VideoEnabled || state.Tab.Private || view.IsDisposed || state.Tab.Sleeping ||
                (!flush && (finishing || state.Tab.View != view))) return;
            try
            {
                var core = view.CoreWebView2;
                string page = core.Source, address = doc.Frame == null ? page : doc.Address;
                if (!Address.IsWeb(page) || !Address.IsWeb(address) || core.IsSuspended) return;
                string origin = new Uri(address).GetLeftPart(UriPartial.Authority);
                string guardOrigin = "location.origin===" + json.Serialize(origin) + " && ";
                int request = ++doc.Request, generation = videoGeneration;
                Func<bool> stale = () => generation != videoGeneration || request != doc.Request ||
                    !VideoEnabled || state.Tab.Private || view.IsDisposed || (!flush && state.Tab.View != view);
                string data = await AudioScript(view,doc.Frame,guardOrigin+"("+(closing ? LastVideo : ReadVideo)+")");
                if (stale()) return;
                if (data == "false") data = await AudioScript(view,doc.Frame,guardOrigin+"("+resumeScript.Value+")");
                if (stale() || data == null || data.Length > 48000 || data == "false") return;
                var reading = json.Deserialize<VideoReading>(data);
                doc.Watching = reading != null;
                doc.Playing = reading != null && reading.now != null && !reading.now.paused;
                if (reading == null) return;
                if (!doc.Cleared) SaveVideoPosition(doc,reading.old,true);
                var sample = reading.now;
                if (sample == null || String.IsNullOrEmpty(sample.key) || sample.key.Length > 8192 ||
                    String.IsNullOrEmpty(sample.token) || sample.token.Length > 80 ||
                    !(sample.at >= 0 && sample.at <= sample.duration && sample.duration < Double.PositiveInfinity)) return;
                if (!flush && doc.Frame == null && !doc.Armed) WatchVideoExit(state,doc,guardOrigin);
                if (sample.token != doc.Token)
                {
                    if (!sample.ready && !flush && !sample.ended) return;
                    string file = VideoFile(doc.Frame == null ? null : page,origin,sample.key);
                    double at = flush || sample.ended ? 0 : ReadVideoPosition(file,sample);
                    // Bind the file before submitting a seek. A second probe or
                    // pagehide may arrive before the renderer acknowledges it.
                    doc.File = file;
                    doc.Token = sample.token;
                    doc.Saved = sample.ended ? -1 : at;
                    if (at > 0)
                    {
                        string seek = guardOrigin + VideoFunction + "?.(" + json.Serialize(sample.token) + "," + json.Serialize(at) + ")";
                        if (await AudioScript(view,doc.Frame,seek) == "false" && !stale()) doc.Token = null;
                        return;
                    }
                }
                // The user may clear history while a seek callback is in
                // flight. Regard the paused clock as a new baseline so that a
                // subsequent close cannot resurrect the deleted position.
                if (doc.Cleared && sample.paused) doc.Saved = sample.at;
                doc.Cleared = false;
                SaveVideoPosition(doc,sample,flush);
            }
            catch (Exception) { /* A frame, renderer or position file can disappear during a read. */ }
        }
        Task ReadVideos(VideoView state, bool flush, bool all, bool closing = false)
        {
            var reads = new List<Task> { ReadVideoAsync(state,state.Main,flush,closing) };
            foreach (var doc in state.Children.ToArray())
                if (all || doc.Watching) reads.Add(ReadVideoAsync(state,doc,flush,closing));
            return Task.WhenAll(reads);
        }
        async void ProbeVideo(VideoView state, bool all)
        {
            await ReadVideos(state,false,all);
        }
        void ConnectVideoResume(Tab tab, WebView2 view)
        {
            if (tab.Private || privateWindow) return;
            var state = new VideoView {Tab=tab,View=view};
            videoViews.Add(view,state);
            ConfigureVideoResume();
            var core = view.CoreWebView2;
            core.DOMContentLoaded += (s,e) => ProbeVideo(state,false);
            core.NavigationCompleted += (s,e) => ProbeVideo(state,false);
            core.SourceChanged += (s,e) => {
                if (e.IsNewDocument) state.Main = new VideoDocument();
                else ProbeVideo(state,false);
            };
            core.IsDocumentPlayingAudioChanged += (s,e) => ProbeVideo(state,true);
            core.ContainsFullScreenElementChanged += (s,e) => ProbeVideo(state,true);
            view.VisibleChanged += (s,e) => { if (tab.View==view) ProbeVideo(state,false); };
            EventHandler<CoreWebView2FrameCreatedEventArgs> created = null;
            created = (s,e) => {
                var doc = new VideoDocument {Frame=e.Frame};
                state.Children.Add(doc);
                doc.Frame.FrameCreated += created;
                doc.Frame.NavigationStarting += (sender,args) => {
                    doc.Request++;
                    doc.Token = doc.File = null;
                    doc.Address = Address.IsWeb(args.Uri) ? new Uri(args.Uri).GetLeftPart(UriPartial.Authority) : null;
                };
                doc.Frame.NavigationCompleted += async (sender,args) => {
                    if (args.IsSuccess) await ReadVideoAsync(state,doc,false);
                };
                doc.Frame.Destroyed += (sender,args) => state.Children.Remove(doc);
            };
            core.FrameCreated += created;
            view.Disposed += (s,e) => {
                videoViews.Remove(view);
                if (videoViews.Count == 0 && videoTimer != null) videoTimer.Stop();
            };
        }
        async void StopVideoTracking(WebView2 view, VideoDocument doc)
        {
            doc.Token = null;
            doc.Watching = doc.Playing = false;
            try { await AudioScript(view,doc.Frame,StopVideo); }
            catch (Exception) { /* The document may already be gone. */ }
        }
        void ConfigureVideoResume()
        {
            if (videoTimer == null && VideoEnabled && videoViews.Count > 0)
            {
                videoTimer = new Timer {Interval=1800};
                videoTimer.Tick += (s,e) => {
                    if (finishing) return;
                    foreach (var state in videoViews.Values.ToArray())
                        if (state.Tab == active || state.Tab == sideTab || state.Tab.Audio || state.Main.Playing ||
                            state.Children.Any(doc=>doc.Playing))
                            ProbeVideo(state,false);
                };
                Disposed += (s,e) => videoTimer.Dispose();
            }
            if (videoTimer == null) return;
            if (!VideoEnabled && videoTimer.Enabled)
            {
                videoGeneration++;
                foreach (var state in videoViews.Values.ToArray())
                {
                    StopVideoTracking(state.View,state.Main);
                    foreach (var doc in state.Children.ToArray())
                        if (doc.Watching) StopVideoTracking(state.View,doc);
                }
            }
            videoTimer.Enabled = VideoEnabled && videoViews.Count > 0;
        }
        void ClearVideoResume()
        {
            videoGeneration++;
            foreach (var state in videoViews.Values)
            {
                state.Main.Cleared = true;
                foreach (var doc in state.Children) doc.Cleared = true;
            }
            try
            {
                if (!Directory.Exists(VideoFolder)) return;
                foreach (var path in Directory.GetFiles(VideoFolder,"*.pos")) TryDelete(path);
                foreach (var path in Directory.GetFiles(VideoFolder,"*.tmp")) TryDelete(path);
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
        async Task SaveVideoBeforeSleepAsync(Tab tab)
        {
            VideoView state;
            if (tab.View == null || !videoViews.TryGetValue(tab.View,out state)) return;
            var task = ReadVideos(state,flush:true,all:true);
            if (!task.IsCompleted) await Task.WhenAny(task,Task.Delay(800));
        }
        async void CaptureBeforeNavigation(Tab tab)
        {
            await SaveVideoBeforeSleepAsync(tab);
        }
        async void ReleaseWithVideoResume(WebView2 view)
        {
            VideoView state;
            if (videoViews.TryGetValue(view,out state))
            {
                videoViews.Remove(view);
                var task = ReadVideos(state,flush:true,all:true,closing:true);
                if (!task.IsCompleted)
                {
                    closingVideos.Add(task);
                    view.Visible = false;
                    await Task.WhenAny(task,Task.Delay(800));
                    closingVideos.Remove(task);
                }
            }
            if (!IsDisposed) ReleasePage(view);
        }
        async Task FlushVideoResumeAsync()
        {
            var pending = new List<Task>(closingVideos);
            foreach (var state in videoViews.Values.ToArray())
                pending.Add(ReadVideos(state,flush:true,all:true,closing:true));
            var all = Task.WhenAll(pending);
            if (!all.IsCompleted) await Task.WhenAny(all,Task.Delay(1000));
        }
    }
}
