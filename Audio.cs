using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        sealed class AudioSession
        {
            public readonly HashSet<CoreWebView2Frame> Frames = new HashSet<CoreWebView2Frame>();
            public bool Started, Warned;
        }

        readonly ConditionalWeakTable<WebView2, AudioSession> sound = new ConditionalWeakTable<WebView2, AudioSession>();
        static readonly Lazy<string> booster = new Lazy<string>(() => {
            using (var reader = new StreamReader(Program.Asset("booster"))) return reader.ReadToEnd();
        });

        void ConnectAudio(Tab t, WebView2 view)
        {
            var core = view.CoreWebView2;
            var session = new AudioSession { Started = t.Gain != 100 };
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
            dirty = true;
            AudioSession session;
            var view = t.View;
            if (view == null || !sound.TryGetValue(view, out session)) return;
            if (t.Gain != 100) session.Started = true;
            ApplyGain(t, view, session, null);
            foreach (var frame in new List<CoreWebView2Frame>(session.Frames))
                ApplyGain(t, view, session, frame);
        }

        async void ApplyGain(Tab t, WebView2 view, AudioSession session, CoreWebView2Frame frame)
        {
            if (!session.Started || view != t.View || view.IsDisposed) return;
            int percent = t.Gain;
            try
            {
                string script = booster.Value + "(" + percent.ToString(CultureInfo.InvariantCulture) + ")";
                string result = frame == null ? await view.CoreWebView2.ExecuteScriptAsync(script)
                                              : await frame.ExecuteScriptAsync(script);
                if (session.Warned || percent == 100 || t.Gain != percent || t != active ||
                    view != t.View || IsDisposed || (result != "1" && result != "2")) return;
                session.Warned = true;
                Notify(result == "2" ? "Click the page to enable audio boost." :
                    "Some media on this page uses its own volume.");
            }
            catch (Exception) { /* A frame can navigate or disappear while the script is pending. */ }
        }
    }
}
