using System;
using System.IO;
using System.Globalization;
using System.Windows.Forms;
using System.Diagnostics;
using Microsoft.Win32;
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
            public bool strictDefault {get;set;}
            public bool noHistory {get;set;}
            public string language {get;set;}
            public string profile {get;set;}
            public int pageZoom {get;set;}
            public string folder {get;set;}
            public Preferences() { pageZoom=100; }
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
            preferences=next;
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
            if (zoom && !t.Sleeping) t.View.ZoomFactor=preferences.pageZoom/100.0;
            string folder=FolderName();
            if(!String.IsNullOrEmpty(folder)&&core.Profile.DefaultDownloadFolderPath!=folder)
                core.Profile.DefaultDownloadFolderPath=folder;
        }
        string FolderName()
        {
            // Avoid probing a network drive on every browser UI update.
            if (downloadFolder != null) return downloadFolder;
            if (DefaultDownloads == null) DefaultDownloads = chrome.CoreWebView2.Profile.DefaultDownloadFolderPath;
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
        void AskDownload(CoreWebView2DownloadStartingEventArgs e)
        {
            if(!preferences.ask)return;
            var deferral=e.GetDeferral();
            Later(()=>{
                try
                {
                    using(var d=new SaveFileDialog {
                        InitialDirectory=FolderName(), FileName=Path.GetFileName(e.ResultFilePath),
                        Title="Save download",OverwritePrompt=true,RestoreDirectory=true })
                    {
                        if(d.ShowDialog(this)==DialogResult.OK)e.ResultFilePath=d.FileName;
                        else e.Cancel=true;
                    }
                }
                catch{e.Cancel=true;}
                finally{deferral.Complete();}
            });
        }
        // Only invoked by the Windows options button. Windows owns the final association choice.
        void RegisterForWindows()
        {
            string exe=Application.ExecutablePath;
            const string app=@"Software\Clients\StartMenuInternet\WebX";
            const string prog=@"Software\Classes\WebX.HTML";
            Action<string,string,string> store=(sub,name,val)=>{
                using(var key=Registry.CurrentUser.CreateSubKey(sub)) key.SetValue(name,val);
            };
            string open="\""+exe+"\"";
            store(prog,"","WebX web address");
            store(prog,"URL Protocol","");
            store(prog+@"\DefaultIcon","",open+",0");
            store(prog+@"\shell\open\command","",open+" \"%1\"");
            store(app,"","WebX");
            store(app+@"\DefaultIcon","",open+",0");
            store(app+@"\shell\open\command","",open);
            store(app+@"\Capabilities","ApplicationName","WebX");
            store(app+@"\Capabilities","ApplicationDescription","Browse websites with WebX");
            store(app+@"\Capabilities","ApplicationIcon",open+",0");
            store(app+@"\Capabilities\URLAssociations","http","WebX.HTML");
            store(app+@"\Capabilities\URLAssociations","https","WebX.HTML");
            store(@"Software\RegisteredApplications","WebX",app+@"\Capabilities");
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=WebX"){UseShellExecute=true});
        }
    }
}
