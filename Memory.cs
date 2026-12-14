using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        readonly Timer sleepTimer = new Timer { Interval = 2000 };
        int mode;

        void ConfigureMemory(int selected)
        {
            mode = Math.Max(0,Math.Min(2,selected));
            sleepTimer.Enabled = mode != 0;
            foreach (var t in tabs)
            {
                if (mode == 0 || t == active || t==sideTab) Wake(t);
                else LowerTarget(t);
            }
            dirty = true;
        }
        void LowerTarget(Tab t)
        {
            if (mode != 0 && t != active && t!=sideTab && t!=musicTab && t.Core != null)
                t.Core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
        }
        void Wake(Tab t)
        {
            if (t.Core != null)
            {
                if (t.Sleeping || t.Waiting || t.Core.IsSuspended) t.Core.Resume();
                t.Core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
            }
            t.Sleeping = false;
            t.HiddenAt = DateTime.UtcNow;
        }
        void Background(Tab t)
        {
            t.View.Visible = false;
            t.HiddenAt = DateTime.UtcNow;
            LowerTarget(t);
        }

        // Suspension is reversible. Do not discard the document, history or form state.
        async Task<bool> Sleep(Tab t, bool manual)
        {
            var view = t.View;
            if (t == active || t==sideTab || t==musicTab || t.Core == null || t.Audio || t.Busy || t.Downloading > 0 ||
                t.Waiting || t.Sleeping || view.Visible) return false;
            double idle = (DateTime.UtcNow - t.HiddenAt).TotalSeconds;
            if (!manual && (mode == 0 || idle < (mode == 1 ? 300 : 10))) return false;
            t.Waiting = true;
            try
            {
                await SaveVideoBeforeSleepAsync(t);
                if (view!=t.View || IsDisposed || t.Core==null || t==active || t==sideTab || t==musicTab ||
                    t.Audio || t.Busy || t.Downloading>0 || view.Visible) return false;
                bool accepted = await t.Core.TrySuspendAsync();
                if (view != t.View || IsDisposed) return false;
                if (t == active || t==sideTab || t==musicTab || t.Audio || t.Downloading > 0 || (!manual && mode == 0))
                {
                    Wake(t);
                    return false;
                }
                t.Sleeping = accepted && t.Core.IsSuspended;
                if (!t.Sleeping) t.HiddenAt = DateTime.UtcNow;
                dirty = true;
                return t.Sleeping;
            }
            catch (Exception) { t.HiddenAt = DateTime.UtcNow; return false; }
            finally { t.Waiting = false; }
        }
        async void SleepIdle(bool manual)
        {
            int count = 0;
            foreach (var t in tabs.ToArray())
            {
                if (IsDisposed) return;
                if (await Sleep(t,manual)) count++;
            }
            if (manual)
            {
                Render();
                Notify(count == 0 ? "No idle tabs are available" : count + (count==1 ? " tab asleep" : " tabs asleep"));
            }
        }
    }
}
