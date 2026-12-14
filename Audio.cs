using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        sealed class AudioSession
        {
            public readonly HashSet<CoreWebView2Frame> Frames = new HashSet<CoreWebView2Frame>();
            public bool Started, Warned, Updating, TogglingPiP;
            public int Revision;
        }

        readonly ConditionalWeakTable<WebView2, AudioSession> sound = new ConditionalWeakTable<WebView2, AudioSession>();
        static readonly Lazy<string> booster = new Lazy<string>(() => {
            using (var reader = new StreamReader(Program.Asset("booster"))) return reader.ReadToEnd();
        });

        void ConnectAudio(Tab t, WebView2 view)
        {
            var core = view.CoreWebView2;
            var session = new AudioSession { Started = NeedsAudio(t) };
            sound.Add(view, session);
            core.DOMContentLoaded += (s,e) => {
                session.Warned = false;
                ApplyGain(t, view, session, null);
            };
            // A history restore may skip DOMContentLoaded.
            core.NavigationCompleted += (s,e) => ApplyGain(t, view, session, null);
            EventHandler<CoreWebView2FrameCreatedEventArgs> created = null;
            created = (s,e) => {
                var frame = e.Frame;
                if (view != t.View || !session.Frames.Add(frame)) return;
                frame.Destroyed += (sender,args) => session.Frames.Remove(frame);
                frame.FrameCreated += created;
                frame.DOMContentLoaded += (sender,args) => ApplyGain(t, view, session, frame);
                frame.NavigationCompleted += (sender,args) => ApplyGain(t, view, session, frame);
                ApplyGain(t, view, session, frame);
            };
            core.FrameCreated += created;
            view.Disposed += (s,e) => { session.Frames.Clear(); sound.Remove(view); };
        }

        void SetGain(Tab t, int percent)
        {
            if (t == null) return;
            t.Gain = Math.Max(0, Math.Min(300, percent));
            AudioChanged(t);
        }

        void SetDelay(Tab t, int milliseconds)
        {
            if (t == null) return;
            t.DelayMs = Math.Max(0, Math.Min(1000, milliseconds));
            AudioChanged(t);
        }

        void SetEqualizer(Tab t, bool enabled, int[] bands)
        {
            if (t == null || bands == null || bands.Length != 5) return;
            t.EqEnabled = enabled;
            t.Bands = Array.ConvertAll(bands, value => Math.Max(-12, Math.Min(12, value)));
            AudioChanged(t);
        }

        void ApplyAudioPreset(Tab t, Command c)
        {
            bool ok = t == active && t.Id == c.id && !t.Private && !privateWindow && !t.Busy && t.Core != null &&
                !String.IsNullOrEmpty(c.url) && c.url == PermissionOrigin(t.Url) && c.url == PermissionOrigin(t.Core.Source) &&
                c.gain >= 0 && c.gain <= 300 && c.delayMs >= 0 && c.delayMs <= 1000 &&
                c.bands != null && c.bands.Length == 5 && Array.TrueForAll(c.bands, db => db >= -12 && db <= 12);
            if (ok)
            {
                t.Gain = c.gain;
                t.DelayMs = c.delayMs;
                SetEqualizer(t, c.eqEnabled, c.bands);
            }
            Send(new { kind="audioApplied", id=t.Id, url=c.url, ok,
                gain=t.Gain, eqEnabled=t.EqEnabled, bands=t.Bands, delayMs=t.DelayMs });
        }

        static bool NeedsAudio(Tab t)
        {
            return t.Gain != 100 || t.DelayMs > 0 || (t.EqEnabled && Array.Exists(t.Bands, value => value != 0));
        }

        async void AudioChanged(Tab t)
        {
            dirty = true;
            AudioSession session;
            var view = t.View;
            if (view == null || !sound.TryGetValue(view, out session)) return;
            if (NeedsAudio(t)) session.Started = true;
            session.Revision++;
            if (!session.Started || session.Updating) return;

            // Send the first change immediately, then only the latest drag position.
            session.Updating = true;
            int sent;
            do {
                sent = session.Revision;
                ApplyGain(t, view, session, null);
                foreach (var frame in new List<CoreWebView2Frame>(session.Frames))
                    ApplyGain(t, view, session, frame);
                await Task.Delay(15);
            } while (sent != session.Revision && session.Started && view == t.View && !view.IsDisposed);
            session.Updating = false;
        }

        static Task<string> AudioScript(WebView2 view, CoreWebView2Frame frame, string script)
        {
            return frame == null ? view.CoreWebView2.ExecuteScriptAsync(script) : frame.ExecuteScriptAsync(script);
        }

        async void ApplyGain(Tab t, WebView2 view, AudioSession session, CoreWebView2Frame frame)
        {
            if (!session.Started || view != t.View || view.IsDisposed) return;
            int revision = session.Revision;
            ulong navigation = t.Navigation;
            try
            {
                string args = "(" + t.Gain.ToString(CultureInfo.InvariantCulture) + "," +
                    (t.EqEnabled ? json.Serialize(t.Bands) : "null") + "," +
                    t.DelayMs.ToString(CultureInfo.InvariantCulture) + ")";
                // During a drag only send the new numbers to each document.
                string result = await AudioScript(view, frame, "window[Symbol.for('WebX.mediaGain')]?." + args + " ?? -1");
                if (result == "-1" && session.Started && revision == session.Revision && NeedsAudio(t) &&
                    view == t.View && t.Navigation == navigation)
                    result = await AudioScript(view, frame, booster.Value + args);
                if (session.Warned || !NeedsAudio(t) || revision != session.Revision || t != active || navigation != t.Navigation ||
                    view != t.View || IsDisposed || (result != "1" && result != "2")) return;
                session.Warned = true;
                Notify(result == "2" ? "Click the page to enable audio controls." :
                    "Some players on this page don’t support audio adjustments.");
            }
            catch (Exception) { /* A frame can navigate or disappear while the script is pending. */ }
        }
    }
}
