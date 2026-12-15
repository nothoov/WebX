using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        bool closingWindow, restoringInterface, replacingEngine, resumeOnShow;
        int interfaceGeneration;
        DateTime lastEngineRecovery;

        bool WindowEnding
        {
            get { return closingWindow || finishing || Disposing || IsDisposed; }
        }

        void CreateInterface()
        {
            chrome = new WebView2 { Dock=DockStyle.Fill, DefaultBackgroundColor=BackColor, AllowExternalDrop=false };
            chrome.KeyDown += KeysDown;
            Controls.Add(chrome);
            chrome.SendToBack();
        }

        // WebView2 can detach its controller before ProcessFailed reaches us.
        // A live WinForms control and a previous ready message aren't enough.
        CoreWebView2 InterfaceCore()
        {
            if (WindowEnding) return null;
            try
            {
                if (!chrome.IsDisposed && !chrome.Disposing)
                {
                    var host = chrome.CoreWebView2;
                    if (host != null) return host;
                }
            }
            catch (InvalidOperationException) {}
            catch (COMException) {}
            if (ready) InterfaceLost(true);
            return null;
        }

        void PostInterface(string message)
        {
            if (!ready) return;
            var host = InterfaceCore();
            if (host == null) return;
            try
            {
                if (host.Source == Home) host.PostWebMessageAsJson(message);
            }
            catch (InvalidOperationException) { InterfaceLost(true); }
            catch (COMException) { InterfaceLost(true); }
        }

        void InterfaceLost(bool wholeEngine)
        {
            if (WindowEnding || (restoringInterface && (!wholeEngine || replacingEngine))) return;
            // One browser exit can notify every tab and the environment. A
            // browser exit supersedes a pending renderer-only reload.
            RecordFailure(wholeEngine?"browser engine":"interface renderer", privateWindow || (active != null && active.Private));
            int generation = ++interfaceGeneration;
            restoringInterface = true;
            replacingEngine = wholeEngine;
            if (ready) { TrackRecovery(); SaveRecovery(); }
            ready = false;
            dirty = true;
            updates.Stop();
            sleepTimer.Stop();
            musicClock.Stop();
            Later(() => RestoreInterface(generation,wholeEngine));
        }

        async void RestoreInterface(int generation,bool wholeEngine)
        {
            if (WindowEnding || generation != interfaceGeneration) return;
            try
            {
                DismissContext();
                HideSuggestions();
                if (wholeEngine)
                {
                    if (DateTime.UtcNow - lastEngineRecovery < TimeSpan.FromSeconds(30))
                    {
                        OfferInterfaceRetry();
                        return;
                    }
                    lastEngineRecovery = DateTime.UtcNow;
                    ReplaceFailedViews();
                    await OpenEnvironment(Path.Combine(Program.Data,"Profile"));
                    if (WindowEnding || generation != interfaceGeneration) return;
                    ConnectInterface();
                }
                else
                {
                    var host = InterfaceCore();
                    if (host == null) { InterfaceLost(true); return; }
                    host.Reload();
                }
                // Navigation alone doesn't mean the interface is accepting messages.
                await Task.Delay(15000);
                if (ready || WindowEnding || generation != interfaceGeneration) return;
            }
            catch (Exception)
            {
                if (WindowEnding || generation != interfaceGeneration) return;
            }
            if (wholeEngine) OfferInterfaceRetry();
            else InterfaceLost(true);
        }

        void OfferInterfaceRetry()
        {
            var result = MessageBox.Show(this,
                "WebX couldn’t restore the browser window. Retry to reload the interface or cancel to close this window.",
                "WebX",MessageBoxButtons.RetryCancel,MessageBoxIcon.Warning);
            if (WindowEnding || ready) return;
            if (result != DialogResult.Retry)
            {
                Close();
                if (WindowEnding) return;
            }
            lastEngineRecovery = DateTime.MinValue;
            replacingEngine = false;
            InterfaceLost(true);
        }

        void ReplaceFailedViews()
        {
            // The browser process owned all the controllers. Keep the logical
            // tabs in memory, including their private flags, and retire only the
            // transfers that physically depended on a lost controller.
            foreach (var file in transfers.Where(f=>f.Operation!=null).ToArray())
            {
                file.Status = "failed";
                file.Detail = "Interrupted when the browser engine stopped";
                DetachTransfer(file);
            }
            foreach (var tab in tabs)
            {
                ClearTabPreview(tab);
                var view = tab.View;
                tab.View = null;
                tab.Ready = tab.Audio = tab.Busy = tab.Waiting = tab.Sleeping = tab.PlayerSleep = false;
                tab.Downloading = 0;
                tab.Deferred = Address.IsWeb(tab.Url);
                if (view != null) view.Dispose();
            }
            // If the window was closed to the tray, don't start a different
            // page (or its audio) behind the user's back.
            resumeOnShow = playerOnly || (tray != null && !Visible);
            playerOnly = false;
            playerSession++;
            sleepTimer.Interval = SleepCheckMs;
            CloseMusic();
            UpdateTray();
            if (full) SetFullscreen(false,true);
            var previous = chrome;
            CreateInterface();
            previous.Dispose();
        }

        void ResumeVisibleTabs()
        {
            resumeOnShow = false;
            if (active != null && active.Deferred) SelectTab(active);
            if (sideTab != null && sideTab.Deferred)
            {
                sideTab.Deferred = false;
                Go(sideTab,sideTab.Url);
            }
        }

        void InterfaceReady(int memory)
        {
            if (WindowEnding || ready || InterfaceCore()==null) return;
            bool restored = restoringInterface;
            bool reload = replacingEngine;
            restoringInterface = replacingEngine = false;
            ready = true;
            updates.Start();
            if (restored)
            {
                catalog = manager = false;
                if (music != null && music.Visible) musicClock.Start();
            }
            // Reloading only the interface must not wake manually suspended tabs.
            if (restored && !reload && mode == memory) sleepTimer.Enabled = mode != 0 || playerOnly || preferences.gameMode;
            else ConfigureMemory(memory);
            if (active == null) Add(launch,false,true);
            else
            {
                if (reload && (!resumeOnShow || Visible)) ResumeVisibleTabs();
                LayoutContent();
                Render();
            }
            if (restored) Notify(reload ? "WebX recovered. Other tabs will load when selected." : "WebX interface restored.");
        }
    }
}
