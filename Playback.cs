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
            public bool pip {get;set;}
            public bool canPip {get;set;}
            public long dropped {get;set;}
            public long total {get;set;}
            [System.Web.Script.Serialization.ScriptIgnore]
            public CoreWebView2Frame Frame;
        }

        async Task<string> VideoScript(Tab t, CoreWebView2Frame frame, int index, bool togglePiP = false)
        {
            var code = playbackScript.Value + "(" + index.ToString(CultureInfo.InvariantCulture) + (togglePiP ? ",true)" : ")");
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

        void TogglePiP(Tab t)
        {
            InspectPlayback(t, false, true);
        }

        // Query the page and child frames in parallel only on request.
        async void InspectPlayback(Tab t, bool resync, bool togglePiP = false)
        {
            AudioSession session;
            if (t != active || t.Core == null || !sound.TryGetValue(t.View, out session)) return;
            if (togglePiP && session.TogglingPiP) return;
            if (togglePiP) session.TogglingPiP = true;
            var view = t.View;
            ulong navigation = t.Navigation;
            Func<bool> stale = () => IsDisposed || active != t || view != t.View || t.Navigation != navigation;
            try
            {
                var requests = new List<Task<VideoStats>> { FindVideo(t, null) };
                foreach (var child in session.Frames.ToArray()) requests.Add(FindVideo(t, child));
                var results = await Task.WhenAll(requests);
                if (stale()) return;
                var video = results.Where(v => v != null).OrderByDescending(v => v.score).FirstOrDefault();
                if (togglePiP)
                {
                    if (video == null) { PlayerMessage("Start a video to use the mini-player."); return; }
                    bool wasOpen = video.pip;
                    if ((wasOpen || video.canPip) && await VideoScript(t, video.Frame, video.index, true) == "true")
                    {
                        // ExecuteScriptAsync returns before the browser finishes opening the window.
                        for (int wait = 60; wait <= 480; wait *= 2)
                        {
                            await Task.Delay(wait);
                            if (stale()) return;
                            var current = await FindVideo(t, video.Frame);
                            if (current != null && current.pip != wasOpen) { video = current; break; }
                        }
                    }
                    if (stale()) return;
                    if (video.pip == wasOpen) PlayerMessage(wasOpen ? "Close the mini-player from its window." :
                        "The mini-player is unavailable for this video.");
                }
                else if (resync)
                {
                    if (video == null || !video.playing) { PlayerMessage("Start a video to resync playback."); return; }
                    bool requested = await VideoScript(t,video.Frame,video.index) == "true";
                    if (stale()) return;
                    PlayerMessage(requested ? "Resync requested at the current position" : "This player cannot seek right now.");
                }
                Send(new {kind="playback", id=t.Id, video, adjusted=session.Started});
            }
            catch (Exception) { if (!stale()) PlayerMessage("Playback controls are unavailable."); }
            finally { if (togglePiP) session.TogglingPiP = false; }
        }

        void DirectAudio(Tab t)
        {
            if (t != active || t.Core == null || t.Busy) return;
            // A MediaElementAudioSourceNode remains bound for the life of the
            // element. A user-requested reload gives the player a clean graph.
            t.Gain = 100;
            t.EqEnabled = false;
            t.DelayMs = 0;
            AudioSession session;
            if (sound.TryGetValue(t.View, out session)) session.Started = false;
            Render();
            t.Core.Reload();
        }
    }
}
