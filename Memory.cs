using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        const int SleepCheckMs = 2000;
        readonly Timer sleepTimer = new Timer { Interval = SleepCheckMs };
        int mode;
        int playerSession;
        bool isBackground;
        bool Gaming { get {return preferences.gameMode && (isBackground || !Visible || WindowState==FormWindowState.Minimized);} }

        void ConfigureMemory(int selected)
        {
            mode = Math.Max(0,Math.Min(2,selected));
            sleepTimer.Enabled = mode != 0 || playerOnly || preferences.gameMode;
            foreach (var t in tabs)
            {
                if (t == musicTab || (!playerOnly && (mode == 0 || t == active || t==sideTab))) Wake(t);
                else LowerTarget(t);
            }
            dirty = true;
        }
        void LowerTarget(Tab t)
        {
            if ((playerOnly || (mode != 0 && t != active && t!=sideTab)) && t!=musicTab && t.Core != null)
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

        void RestorePlayerTabs()
        {
            if (!playerOnly) return;
            playerOnly = false;
            playerSession++;
            sleepTimer.Enabled = mode != 0 || preferences.gameMode;
            sleepTimer.Interval = SleepCheckMs;
            foreach (var t in tabs)
            {
                // Respect tabs that were already asleep before closing the window.
                if (t == active || t == sideTab || (mode == 0 && t.PlayerSleep)) Wake(t);
                t.PlayerSleep = false;
                t.RetrySleepAt = DateTime.MinValue;
            }
            dirty = true;
        }

        bool CanSuspend(Tab t, bool forPlayer)
        {
            if (IsDisposed || finishing || t == musicTab || t.Core == null || t.Busy ||
                t.Downloading > 0 || t.View.Visible || forPlayer != playerOnly) return false;
            return forPlayer ? !Visible && musicTab != null : t != active && t != sideTab && !t.Audio;
        }

        // Suspension is reversible. Do not discard the document, history or form state.
        async Task<bool> Sleep(Tab t, bool manual)
        {
            if (t.Waiting || t == musicTab || t.View == null) return false;
            var view = t.View;
            var navigation = t.Navigation;
            bool forPlayer = playerOnly;
            int session = playerSession;
            try
            {
                if (!CanSuspend(t,forPlayer)) return false;
                // Navigation can resume a hidden WebView without a tab switch.
                if (t.Sleeping && t.Core.IsSuspended) return false;
                t.Sleeping = false;
                if (forPlayer)
                {
                    if (DateTime.UtcNow < t.RetrySleepAt) return false;
                    t.PlayerSleep = true;
                    view.Visible = false;
                    LowerTarget(t);
                }
                else if (!manual && ((mode == 0 && !Gaming) || (DateTime.UtcNow - t.HiddenAt).TotalSeconds <
                    (Gaming ? 5 : mode == 1 ? 300 : 10))) return false;
                t.Waiting = true;
                await SaveVideoBeforeSleepAsync(t);
                if (view != t.View || session != playerSession || navigation != t.Navigation ||
                    !CanSuspend(t,forPlayer) || (!manual && !forPlayer && mode == 0 && !Gaming)) return false;
                bool accepted = await t.Core.TrySuspendAsync();
                if (view != t.View || IsDisposed || finishing) return false;
                if (session != playerSession || navigation != t.Navigation || !CanSuspend(t,forPlayer) ||
                    (!manual && !forPlayer && mode == 0 && !Gaming))
                {
                    Wake(t);
                    return false;
                }
                t.Sleeping = accepted && t.Core.IsSuspended;
                if (t.Sleeping) ClearTabPreview(t);
                if (!t.Sleeping) DelaySleepRetry(t,forPlayer);
                dirty = true;
                return t.Sleeping;
            }
            catch (Exception)
            {
                if (view == t.View && session == playerSession) DelaySleepRetry(t,forPlayer);
                return false;
            }
            finally { if (view == t.View) t.Waiting = false; }
        }
        static void DelaySleepRetry(Tab t, bool forPlayer)
        {
            t.HiddenAt = DateTime.UtcNow;
            if (forPlayer) t.RetrySleepAt = t.HiddenAt.AddSeconds(30);
        }
        async void SleepIdle(bool manual)
        {
            if (playerOnly)
            {
                // Let other tabs sleep while a slow page saves its playback position.
                int session = playerSession;
                await Task.WhenAll(tabs.ToArray().Select(t => Sleep(t,false)));
                // Once settled, check less often for pages that woke themselves.
                if (!IsDisposed && !finishing && playerOnly && session == playerSession)
                    sleepTimer.Interval = tabs.Any(t => t != musicTab && t.View != null && !t.Sleeping)
                        ? SleepCheckMs : 15000;
                return;
            }
            int count = 0;
            if (!manual && mode==0 && !Gaming) return;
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
