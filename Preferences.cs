using System;
using System.IO;
using System.Globalization;
using System.Windows.Forms;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        public sealed class Preferences
        {
            public bool autofill {get;set;}
            public bool passwords {get;set;}
            public bool ask {get;set;}
            public bool light {get;set;}
            public bool strictDefault {get;set;}
            public bool noHistory {get;set;}
            public bool webSuggestions {get;set;}
            public bool noVideoResume {get;set;}
            public bool noExtensionUpdates {get;set;}
            public bool miniOnMinimize {get;set;}
            public bool minimizeToTray {get;set;}
            public bool keepPlayer {get;set;}
            public string language {get;set;}
            public string profile {get;set;}
            public bool gameMode {get;set;}
            public bool siteTheme {get;set;}
            public bool diagnostics {get;set;}
            public int pageZoom {get;set;}
            public string folder {get;set;}
            public Preferences() { pageZoom=100; keepPlayer=true; }
        }
        Preferences preferences=new Preferences();
        string profileLabel="";
        string DefaultDownloads;
        bool extensionsReady=true;
        readonly string softwareRendering = Path.Combine(Program.Data, "disable-gpu.flag");
        bool hardwareAcceleration = true, accelerationAtStartup = true;

        // This setting must be available before the interface WebView starts.
        // An absent flag leaves GPU and codec selection up to WebView2.
        void ReadAcceleration()
        {
            bool enabled = !File.Exists(softwareRendering);
            if (enabled == hardwareAcceleration) return;
            hardwareAcceleration = enabled;
            dirty = true;
        }

        void SetAcceleration(bool enabled)
        {
            try
            {
                if (enabled) File.Delete(softwareRendering);
                else File.WriteAllText(softwareRendering, "--disable-gpu");
                hardwareAcceleration = enabled;
            }
            catch (Exception)
            {
                ReadAcceleration();
                Notify("WebX couldn’t save the hardware acceleration setting.");
            }
            Render();
        }

        void SetPreferences(Preferences next)
        {
            if (next == null) return;
            if (!String.IsNullOrEmpty(next.language))
            {
                try { next.language=CultureInfo.GetCultureInfo(next.language).Name; }
                catch (CultureNotFoundException) { next.language=""; }
            }
            next.pageZoom=Math.Max(50,Math.Min(200,next.pageZoom));
            bool zoomChange = next.pageZoom!=preferences.pageZoom;
            if (next.folder != preferences.folder) downloadFolder = null;
            bool themeChanged = preferences.siteTheme != next.siteTheme;
            bool gamingChanged = preferences.gameMode != next.gameMode;
            preferences=next;
            if(gamingChanged) ConfigureMemory(mode);
            if(themeChanged)foreach(var page in tabs)ReadPageColor(page);
            ConfigureVideoResume();
            defaults.ads=next.strictDefault?2:1;
            profileLabel=String.IsNullOrWhiteSpace(next.profile)?"":next.profile+"   ·   ";
            foreach(var t in tabs) if(t.Core!=null) ApplyPrefs(t,zoomChange);
            dirty=true;
        }
        void ApplyPrefs(Tab t,bool zoom)
        {
            var core=t.Core;
            if(core==null)return;
            if(!t.Private)
            {
                core.Profile.IsGeneralAutofillEnabled=preferences.autofill;
                core.Profile.IsPasswordAutosaveEnabled=preferences.passwords;
            }
            if (zoom && !t.Sleeping) ApplySiteZoom(t);
            string folder=FolderName();
            if(!String.IsNullOrEmpty(folder)&&core.Profile.DefaultDownloadFolderPath!=folder)
                core.Profile.DefaultDownloadFolderPath=folder;
        }
        string FolderName()
        {
            // Avoid probing a network drive on every browser UI update.
            if (downloadFolder != null) return downloadFolder;
            if (DefaultDownloads == null) {
                var host = InterfaceCore();
                if (host == null) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
                DefaultDownloads = host.Profile.DefaultDownloadFolderPath;
            }
            downloadFolder = !String.IsNullOrEmpty(preferences.folder) && Directory.Exists(preferences.folder)
                ? preferences.folder : DefaultDownloads;
            return downloadFolder;
        }
        void ChooseDownloads()
        {
            using(var d=new FolderBrowserDialog { Description="Choose a WebX download folder", SelectedPath=FolderName() })
            {
                if(d.ShowDialog(this)==DialogResult.OK)
                {
                    downloadFolder = null;
                    Send(new {kind="folder",path=d.SelectedPath});
                }
            }
        }
        void AskDownload(CoreWebView2DownloadStartingEventArgs e, Action accepted)
        {
            if(!preferences.ask){ accepted(); return; }
            var deferral=e.GetDeferral();
            Later(()=>{
                try
                {
                    using(var d=new SaveFileDialog {
                        InitialDirectory=FolderName(), FileName=Path.GetFileName(e.ResultFilePath),
                        Title="Save download",OverwritePrompt=true,RestoreDirectory=true })
                    {
                        if(d.ShowDialog(this)==DialogResult.OK) {
                            e.ResultFilePath=d.FileName;
                            accepted();
                        }
                        else e.Cancel=true;
                    }
                }
                catch{e.Cancel=true;}
                finally{deferral.Complete();}
            });
        }
        void CheckDefaultBrowser()
        {
            Send(new {kind="defaultStatus", http=WindowsDefaults.HandlesWebLinks("http"), https=WindowsDefaults.HandlesWebLinks("https")});
        }

        // Only invoked by the explicit Settings action. Windows owns the final association choice.
        void RegisterForWindows()
        {
            WindowsDefaults.Register();
            try {
                Process.Start(new ProcessStartInfo(WindowsDefaults.SettingsUri){UseShellExecute=true});
            } catch (System.ComponentModel.Win32Exception) {
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps"){UseShellExecute=true});
            }
        }
    }
}
