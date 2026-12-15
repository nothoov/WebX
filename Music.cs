using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        static readonly Lazy<string> MusicCode=new Lazy<string>(() => {
            using(var reader=new StreamReader(Program.Asset("music")))return reader.ReadToEnd();
        });

        sealed class Track
        {
            public int index {get;set;}
            public int score {get;set;}
            public string title {get;set;}
            public string artist {get;set;}
            public bool playing {get;set;}
            public double position {get;set;}
            public double duration {get;set;}
            public double volume {get;set;}
            public bool canSeek {get;set;}
            public bool canPlay {get;set;}
            public bool canVolume {get;set;}
            public bool canPrevious {get;set;}
            public bool canNext {get;set;}
            [System.Web.Script.Serialization.ScriptIgnore] public CoreWebView2Frame Frame;
            public ulong Navigation;
        }

        Tab musicTab;
        MusicWindow music;
        Track track;
        readonly Timer musicClock=new Timer {Interval=1000};
        int musicRevision;
        bool readingTrack, minimized, playerOnly, exitingWindow;
        Point? musicLocation;
        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        ToolStripItem trayPlayer,trayPlay,trayPrevious,trayNext;

        // Keep the source WebView alive for the independent player, including
        // while paused. Explicit Exit, system shutdown and private data cleanup
        // always go through the normal browser shutdown path.
        bool CanKeepPlayer()
        {
            return preferences.keepPlayer && !installedUpdate && music!=null && !music.IsDisposed && musicTab!=null &&
                musicTab.Core!=null && !privateWindow && !tabs.Any(t=>t.Private || ForgetOrigin(t)!=null);
        }

        bool KeepPlayerOnly()
        {
            // Hide the native page controllers before the parent form. Once the
            // form is hidden, changing a child's Visible flag may send no event.
            if(full)Fullscreen();
            // Moving focus to the other pane here would swap the split tabs.
            chrome.Focus();
            if(sideTab!=null && sideTab!=musicTab && sideTab.View!=null)sideTab.View.Visible=false;
            if(active!=null && active!=musicTab && active.View!=null)active.View.Visible=false;
            MinimizeToTray();
            if(Visible || tray==null || !tray.Visible){LayoutContent();return false;}
            playerOnly=true;
            music.BrowserVisibility(false,true);
            sleepTimer.Start();
            Later(()=>{if(playerOnly && !finishing)SleepIdle(false);});
            return true;
        }

        void ExitWebX()
        {
            if(finishing || exitingWindow || IsDisposed)return;
            if((!Visible || WindowState==FormWindowState.Minimized) && transfers.Any(t=>t.Pending))RestoreFromTray();
            exitingWindow=true;
            try {Close();}
            finally {exitingWindow=false;} // A download prompt can cancel closing.
        }

        void MinimizePlayer()
        {
            if(music==null || !music.Visible || !EnsureTray())return;
            music.Hide();
            musicClock.Stop();
            UpdateTray();
        }

        void ShowPlayer()
        {
            if(music==null){OpenMusic(false);return;}
            if(!music.Visible)
            {
                music.Show();
                musicClock.Start();
                ReadMusic();
            }
            music.Activate();
            UpdateTray();
        }

        void TrayClick()
        {
            if(music!=null && !music.Visible)ShowPlayer();
            else RestoreFromTray();
        }

        void UpdateTray()
        {
            if(tray==null || IsDisposed || finishing)return;
            bool hidden=music!=null && !music.Visible;
            tray.Visible=!Visible || hidden;
            tray.Text=hidden?"WebX · Show mini player":"WebX · Show browser";
            trayPlayer.Text=music==null?"Open music player":hidden?"Show mini player":"Minimize mini player";
            bool controls=track!=null && musicTab!=null && !musicTab.Private && track.Navigation==musicTab.Navigation;
            trayPlay.Visible=controls && track.canPlay;
            trayPlay.Text=controls && track.playing?"Pause":"Play";
            trayPrevious.Visible=controls && track.canPrevious;
            trayNext.Visible=controls && track.canNext;
        }

        // No metadata, URLs or tab titles are sent to the system tray.
        void MinimizeToTray()
        {
            if(!ready || finishing || IsDisposed)return;
            if(full)Fullscreen();
            if(WindowState!=FormWindowState.Minimized)WindowState=FormWindowState.Minimized;
            PlaceInTray();
        }

        bool EnsureTray()
        {
            if(!ready || finishing || IsDisposed)return false;
            try
            {
                if(tray==null)
                {
                    trayMenu=new ContextMenuStrip();
                    trayMenu.Items.Add("Show WebX",null,(s,e)=>RestoreFromTray());
                    trayPlayer=trayMenu.Items.Add("Open music player",null,(s,e)=>{
                        if(music!=null && music.Visible)MinimizePlayer();
                        else ShowPlayer();
                    });
                    trayPrevious=trayMenu.Items.Add("Previous track",null,(s,e)=>MusicCommand("previous",0));
                    trayPlay=trayMenu.Items.Add("Play",null,(s,e)=>MusicCommand("toggle",0));
                    trayNext=trayMenu.Items.Add("Next track",null,(s,e)=>MusicCommand("next",0));
                    trayMenu.Opening+=(s,e)=>{
                        UpdateTray();
                        if(music!=null && !music.Visible)ReadMusic();
                    };
                    trayMenu.Items.Add(new ToolStripSeparator());
                    trayMenu.Items.Add("Exit WebX",null,(s,e)=>ExitWebX());
                    tray=new NotifyIcon {Icon=Icon,Text="WebX",ContextMenuStrip=trayMenu};
                    tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left)TrayClick();};
                }
                tray.Visible=true;
                return tray.Visible;
            }
            catch(Exception){Notify("WebX couldn’t move to the system tray.");return false;}
        }

        void PlaceInTray()
        {
            if(!Visible || WindowState!=FormWindowState.Minimized || !EnsureTray())return;
            Hide();
            if(music!=null)music.BrowserVisibility(false,playerOnly);
            UpdateTray();
        }

        void RestoreFromTray()
        {
            if(IsDisposed || finishing)return;
            RestorePlayerTabs();
            if(!Visible)Show();
            if(WindowState==FormWindowState.Minimized)
                WindowState=wasMaximized ? FormWindowState.Maximized : FormWindowState.Normal;
            if(ready && resumeOnShow)ResumeVisibleTabs();
            UpdateTray();
            if(music!=null)music.BrowserVisibility(true);
            Activate();
        }

        void WindowPlaybackChanged(object sender,EventArgs e)
        {
            if(!ready || finishing || sizingPlayer)return;
            bool now=WindowState==FormWindowState.Minimized;
            if(minimized==now)return;
            minimized=now;
            if(!now)
            {
                RestorePlayerTabs();
                UpdateTray();
                if(music!=null)music.BrowserVisibility(true);
                return;
            }
            Later(()=>{
                if(!ready || finishing || WindowState!=FormWindowState.Minimized)return;
                if(preferences.miniOnMinimize && music==null)MusicOnMinimize();
                if(preferences.minimizeToTray)PlaceInTray();
                if(music!=null)music.BrowserVisibility(false,playerOnly);
            });
        }

        static bool MusicSite(Tab t)
        {
            var host=Protection.Host(t.Url);
            return host=="open.spotify.com" || host=="music.apple.com" || host.EndsWith(".music.apple.com",StringComparison.Ordinal) ||
                host=="youtube.com" || host.EndsWith(".youtube.com",StringComparison.Ordinal) ||
                host=="soundcloud.com" || host.EndsWith(".soundcloud.com",StringComparison.Ordinal);
        }

        async void MusicOnMinimize()
        {
            if(active==null || active.Private)return;
            var source=MusicSource(true);
            if(source!=null){OpenMusic(true);return;}
            // A quiet passage, muted output or a detached media player can
            // leave WebView2's audio indicator off. Probe once on minimize.
            var tab=active;
            if(!MusicSite(tab) || tab.Core==null)return;
            var nav=tab.Navigation;
            var found=await ReadTrack(tab,null);
            if(found!=null && found.playing && found.canPlay && !IsDisposed && !finishing &&
                tab==active && tab.Navigation==nav && music==null && minimized && preferences.miniOnMinimize)
                OpenMusic(true,tab);
        }

        Tab MusicSource(bool automatic)
        {
            if(active==null || (automatic && active.Private))return null;
            if(active.Audio && active.Core!=null)return active;
            if(musicTab!=null && musicTab.Private==active.Private)return musicTab;
            var audible=tabs.Where(t=>t.Private==active.Private && t.Audio && t.Core!=null)
                .OrderByDescending(t=>t.LastAudio).FirstOrDefault();
            return audible ?? (automatic || active.Core==null ? null : active);
        }

        void OpenMusic(bool automatic,Tab selected=null)
        {
            if(finishing || IsDisposed)return;
            var source=selected??MusicSource(automatic);
            if(source==null)
            {
                if(!automatic){RestoreFromTray();Notify("Play a song or video in a tab first.");}
                return;
            }
            if(source==musicTab && music!=null){ShowPlayer();return;}
            CloseMusic();
            musicTab=source;
            Wake(source);
            var window=new MusicWindow(Icon,MusicCommand,Screen.FromControl(this).WorkingArea,musicLocation);
            music=window;
            window.FormClosed+=(s,e)=>{
                musicLocation=window.Location;
                if(window!=music)return;
                musicClock.Stop();
                musicClock.Tick-=MusicTick;
                music=null;
                track=null;
                musicTab=null;
                musicRevision++;
                readingTrack=false;
                if(tabs.Contains(source) && !finishing && !IsDisposed)LowerTarget(source);
                if(ready && !finishing)
                {
                    UpdateTray();
                    if(playerOnly)Later(()=>{if(playerOnly && music==null)ExitWebX();});
                }
                dirty=true;
            };
            window.BrowserVisibility(Visible && WindowState!=FormWindowState.Minimized);
            window.Display(null,source,false);
            // This is deliberately an independent window. Owned forms are
            // automatically hidden by Windows when their owner is minimized.
            window.Show();
            UpdateTray();
            if(!automatic)window.Activate();
            musicClock.Tick+=MusicTick;
            musicClock.Start();
            dirty=true;
            ReadMusic();
        }

        void MusicTick(object sender,EventArgs e){if(music!=null && music.Visible)ReadMusic();}

        void CloseMusic(){if(music!=null)music.Close();}

        void DisposeMusic()
        {
            CloseMusic();
            musicClock.Dispose();
            if(tray!=null){tray.Visible=false;tray.Dispose();}
            if(trayMenu!=null)trayMenu.Dispose();
        }

        static Task<string> MusicScript(Tab t,CoreWebView2Frame frame,string action,int index,double value)
        {
            // The only inputs here come from the native player. No metadata
            // from the site is reinterpreted as script, markup or a URL.
            var script=MusicCode.Value+"('"+action+"',"+index.ToString(CultureInfo.InvariantCulture)+","+
                value.ToString("R",CultureInfo.InvariantCulture)+")";
            return frame==null?t.Core.ExecuteScriptAsync(script):frame.ExecuteScriptAsync(script);
        }

        async Task<Track> ReadTrack(Tab t,CoreWebView2Frame frame)
        {
            try
            {
                string data=await MusicScript(t,frame,"read",-1,0);
                if(data==null || data.Length>8192 || data=="null")return null;
                var result=json.Deserialize<Track>(data);
                if(result==null || (result.index<0 && result.index!=-2) ||
                    !(result.volume>=0 && result.volume<=1) || !(result.position>=0 && result.position<=1e9) ||
                    !(result.duration>=0 && result.duration<=1e9))return null;
                result.Frame=frame;
                return result;
            }
            catch(Exception){return null;}
        }

        // Only inspect frames at discovery or if the selected player vanished.
        // Poll one document while the control window is open, none when closed.
        async Task<Track> FindTrack(Tab source)
        {
            AudioSession session;
            var first=track==null ? null : track.Frame;
            var found=await ReadTrack(source,first);
            if(found!=null && (found.playing || (track!=null && !source.Audio)))return found;
            if(source.View==null || !sound.TryGetValue(source.View,out session))return found;
            var candidates=new List<Task<Track>>();
            if(first!=null)candidates.Add(ReadTrack(source,null));
            foreach(var frame in session.Frames.Where(f=>f!=first).Take(20))candidates.Add(ReadTrack(source,frame));
            var results=await Task.WhenAll(candidates);
            return results.Concat(new[]{found}).Where(x=>x!=null).OrderByDescending(x=>x.score).FirstOrDefault();
        }

        async void ReadMusic()
        {
            var t=musicTab;
            if(readingTrack || t==null || t.Core==null || finishing || IsDisposed)return;
            int revision=musicRevision;
            var navigation=t.Navigation;
            readingTrack=true;
            try
            {
                var result=await FindTrack(t);
                if(revision!=musicRevision || t!=musicTab || t.Navigation!=navigation || IsDisposed)return;
                track=result;
                if(result!=null)result.Navigation=navigation;
                musicClock.Interval=result==null?2500:result.playing?900:1400;
                music.Display(result,t,true);
                if(tray!=null && tray.Visible)UpdateTray();
            }
            catch(Exception){if(revision==musicRevision && music!=null)music.Hint("Unable to read this player");}
            finally{if(revision==musicRevision)readingTrack=false;}
        }

        async void MusicCommand(string action,double value)
        {
            var t=musicTab;
            var current=track;
            if(t==null || finishing || IsDisposed)return;
            switch(action)
            {
                case "minimize": MinimizePlayer();return;
                case "return":
                    RestoreFromTray();
                    if(manager && active==t)Shell("dismiss");
                    if(tabs.Contains(t))SelectTab(t);
                    CloseMusic();
                    return;
                case "tray":
                    if(!Visible || WindowState==FormWindowState.Minimized) RestoreFromTray();
                    else MinimizeToTray();
                    return;
                case "mute":
                    if(t.Core!=null){t.Core.IsMuted=!t.Core.IsMuted;t.Muted=t.Core.IsMuted;music.Display(current,t,true);}
                    return;
            }
            if(current==null || current.Navigation!=t.Navigation || t.Core==null)return;
            switch(action)
            {
                case "toggle": if(!current.canPlay)return; action=current.playing?"pause":"play"; break;
                case "next": if(!current.canNext)return; break;
                case "previous": if(!current.canPrevious)return; break;
                case "seek": if(!current.canSeek || !(value>=0 && value<=current.duration))return; break;
                case "volume": if(!current.canVolume || !(value>=0 && value<=1))return; break;
                default:return;
            }
            int revision=++musicRevision;
            readingTrack=true;
            try
            {
                var accepted=await MusicScript(t,current.Frame,action,current.index,value);
                if(revision!=musicRevision || t.Navigation!=current.Navigation)return;
                if(accepted!="true")music.Hint("Use the controls in the tab");
                else if(action=="volume" && value>0 && t.Muted)t.Core.IsMuted=false;
                await Task.Delay(100);
            }
            catch(Exception){if(revision==musicRevision && music!=null)music.Hint("Player changed. Try again.");}
            finally
            {
                if(revision==musicRevision){readingTrack=false;ReadMusic();}
            }
        }
    }
}
