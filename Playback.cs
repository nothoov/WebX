using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        static readonly Lazy<string> playbackScript = new Lazy<string>(() => {
            using (var reader = new StreamReader(Program.Asset("playback"))) return reader.ReadToEnd();
        });

        public sealed class VideoStats
        {
            public int index {get;set;}
            public int score {get;set;}
            public int width {get;set;}
            public int height {get;set;}
            public bool playing {get;set;}
            public bool routed {get;set;}
            public long dropped {get;set;}
            public long total {get;set;}
            [System.Web.Script.Serialization.ScriptIgnore]
            public CoreWebView2Frame Frame;
        }

        async Task<string> VideoScript(Tab t, CoreWebView2Frame frame, int index)
        {
            var code = playbackScript.Value + "(" + index.ToString(CultureInfo.InvariantCulture) + ")";
            return frame == null ? await t.Core.ExecuteScriptAsync(code) : await frame.ExecuteScriptAsync(code);
        }

        async Task<VideoStats> FindVideo(Tab t, CoreWebView2Frame frame)
        {
            try
            {
                string data = await VideoScript(t, frame, -1);
                if (data == null || data.Length > 512 || data == "null") return null;
                var video = json.Deserialize<VideoStats>(data);
                if (video == null || video.index < 0 || video.width < 1 || video.height < 1) return null;
                video.Frame = frame;
                return video;
            }
            catch (Exception) { return null; } // A frame may navigate while the panel is opening.
        }

        void PlayerMessage(string text)
        {
            if (!full) { Notify(text); return; }
            hint.Text = text;
            hint.Show(); hint.BringToFront();
            fullTimer.Stop(); fullTimer.Start();
        }

        // Query only when asked. Keep priority on playing videos and query child
        // frames in parallel so embedded players are supported without polling.
        async void InspectPlayback(Tab t, bool resync)
        {
            AudioSession session;
            if (t != active || t.Core == null || !sound.TryGetValue(t.View, out session)) return;
            var view = t.View;
            ulong navigation = t.Navigation;
            try
            {
                var requests = new List<Task<VideoStats>> { FindVideo(t, null) };
                foreach (var child in session.Frames.ToArray()) requests.Add(FindVideo(t, child));
                var results = await Task.WhenAll(requests);
                if (IsDisposed || active != t || view != t.View || t.Navigation != navigation) return;
                var video = results.Where(v => v != null).OrderByDescending(v => v.score).FirstOrDefault();
                if (resync)
                {
                    if (video == null || !video.playing) { PlayerMessage("Start a video to resync playback."); return; }
                    bool requested = await VideoScript(t,video.Frame,video.index) == "true";
                    if (IsDisposed || active != t || view != t.View || t.Navigation != navigation) return;
                    PlayerMessage(requested ? "Resync requested at the current position" : "This player cannot seek right now.");
                }
                Send(new {kind="playback", id=t.Id, video, adjusted=session.Started});
            }
            catch (Exception) { if (!IsDisposed && active == t) PlayerMessage("Playback controls are unavailable."); }
        }

        void DirectAudio(Tab t)
        {
            if (t != active || t.Core == null || t.Busy) return;
            // A MediaElementAudioSourceNode remains bound for the life of the
            // element. A user-requested reload gives the player a clean graph.
            t.Gain = 100;
            AudioSession session;
            if (sound.TryGetValue(t.View, out session)) session.Started = false;
            Render();
            t.Core.Reload();
        }
    }
}
