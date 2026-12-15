using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        // A window holds its lease until it closes. Windows releases the handle
        // even on a crash, so other processes never have to guess from a PID.
        sealed class RecoveryFile : IDisposable
        {
            public readonly string Path;
            readonly FileStream lease;
            public string[] Links;
            public RecoveryFile(string path)
            {
                Path=path;
                lease=new FileStream(path+".live",FileMode.OpenOrCreate,FileAccess.ReadWrite,
                    FileShare.None,1,FileOptions.DeleteOnClose);
            }
            public void Dispose() { lease.Dispose(); }
            public void Delete()
            {
                TryDelete(Path);
                TryDelete(Path+".tmp");
            }
            public void Save(string[] links)
            {
                var plain=Encoding.UTF8.GetBytes(String.Join("\n",links));
                var data=ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser);
                var temp=Path+".tmp";
                try
                {
                    File.WriteAllBytes(temp,data);
                    if(File.Exists(Path))File.Replace(temp,Path,null);
                    else File.Move(temp,Path);
                }
                finally { TryDelete(temp); }
            }
            public string[] Read()
            {
                if(!File.Exists(Path)||new FileInfo(Path).Length>1024*1024)return new string[0];
                var data=ProtectedData.Unprotect(File.ReadAllBytes(Path),null,DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data).Split('\n')
                    .Where(s=>s.Length<8192&&Address.IsWeb(s)).Take(24).ToArray();
            }
        }

        static string RecoveryDirectory()
        {
            var custom=Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
            return String.IsNullOrWhiteSpace(custom)
                ? Path.Combine(Program.Data,"Recovery") : Path.Combine(custom,"WebX-Recovery");
        }
        readonly string recoveryFolder=RecoveryDirectory();
        readonly List<RecoveryFile> recoverable=new List<RecoveryFile>();
        RecoveryFile ownRecovery;
        string[] trackedLinks=new string[0];
        Timer recoveryTimer;
        bool recoveryEnabled, recoveryChecked;
        bool? recoveryNoHistory;

        static void TryDelete(string file)
        {
            try { File.Delete(file); }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
        string[] RecoveryPaths()
        {
            try
            {
                if(Directory.Exists(recoveryFolder))
                    return Directory.GetFiles(recoveryFolder,"*.tabs").Concat(
                            Directory.GetFiles(recoveryFolder,"*.tabs.tmp").Select(p=>p.Substring(0,p.Length-4)))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(p=>{Guid id; return Guid.TryParseExact(Path.GetFileNameWithoutExtension(p),"N",out id);})
                        .OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            return new string[0];
        }
        void ConfigureRecovery()
        {
            if(recoveryNoHistory==preferences.noHistory)return;
            recoveryNoHistory=preferences.noHistory;
            recoveryEnabled=!privateWindow&&!preferences.noHistory;
            if(preferences.noHistory) { ClearRecovery(); return; }
            if(!recoveryEnabled)return;
            if(recoveryTimer==null)
            {
                recoveryTimer=new Timer {Interval=350};
                recoveryTimer.Tick+=(s,e)=>SaveRecovery();
            }
            TrackRecovery();
        }
        string[] RegularLinks()
        {
            return tabs.Where(t=>!t.Private&&t.Url.Length>0&&t.Url.Length<8192)
                .Select(t=>t.Url).Take(24).ToArray();
        }
        void TrackRecovery()
        {
            if(!recoveryEnabled||!ready||finishing)return;
            var links=RegularLinks();
            if(links.SequenceEqual(trackedLinks))return;
            trackedLinks=links;
            // Coalesce changes such as redirects and restoring a group of tabs.
            if(links.Length==0) SaveRecovery();
            else recoveryTimer.Start();
        }
        void SaveRecovery()
        {
            if(recoveryTimer!=null)recoveryTimer.Stop();
            if(!recoveryEnabled||!ready||finishing)return;
            try
            {
                var urls=trackedLinks.Where(Address.IsWeb).ToArray();
                if(urls.Length==0) { if(ownRecovery!=null)ownRecovery.Delete(); return; }
                if(ownRecovery==null)
                {
                    Directory.CreateDirectory(recoveryFolder);
                    ownRecovery=new RecoveryFile(Path.Combine(recoveryFolder,Guid.NewGuid().ToString("N")+".tabs"));
                }
                ownRecovery.Save(urls);
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            catch(CryptographicException) {}
        }
        void CloseOffer(bool discard)
        {
            foreach(var file in recoverable)
            {
                if(discard)file.Delete();
                file.Dispose();
            }
            recoverable.Clear();
        }
        void ClearRecovery()
        {
            // History clearing is also relayed to the other open windows.
            ClearVideoResume();
            ClearRecent();
            if(recoveryTimer!=null)recoveryTimer.Stop();
            trackedLinks=recoveryEnabled?RegularLinks():new string[0];
            CloseOffer(true);
            if(ownRecovery!=null){ownRecovery.Delete();ownRecovery.Dispose();ownRecovery=null;}
            foreach(var path in RecoveryPaths()){TryDelete(path);TryDelete(path+".tmp");}
            Send(new {kind="recoveryCleared"});
        }
        void EndRecovery()
        {
            if(recoveryTimer!=null)recoveryTimer.Dispose();
            if(ownRecovery!=null){
                if (!restoringInterface) ownRecovery.Delete();
                ownRecovery.Dispose();
            }
            // Closing a new window before deciding should leave the offer intact.
            CloseOffer(false);
        }
        void ProbeRecovery()
        {
            bool live=false;
            int count=0;
            if(recoveryEnabled && !privateWindow && active!=null&&!active.Private&&active.Url==""&&tabs.Count==1)
            foreach(var path in RecoveryPaths())
            {
                RecoveryFile file;
                try {file=new RecoveryFile(path);}
                catch(IOException){live=true;continue;}
                catch(UnauthorizedAccessException){continue;}
                try
                {
                    TryDelete(path+".tmp");
                    file.Links=file.Read();
                    if(file.Links.Length==0){file.Delete();continue;}
                    if(count+file.Links.Length>24)break;
                    count+=file.Links.Length;
                    recoverable.Add(file);
                    file=null;
                }
                catch(CryptographicException){file.Delete();}
                catch(IOException){}
                catch(UnauthorizedAccessException){}
                finally {if(file!=null)file.Dispose();}
            }
            Send(new {kind="recoveryOffer",count,live,windows=recoverable.Count,
                hosts=recoverable.SelectMany(f=>f.Links).Select(Protection.Host).Distinct().Take(3).ToArray()});
        }
        void RecoveryCommand(string action)
        {
            if(action=="clear"){ClearRecovery();return;}
            if(action=="probe"&&!recoveryChecked)
            {
                recoveryChecked=true;
                ProbeRecovery();
                return;
            }
            if(recoverable.Count==0)return;
            if(action=="later"){CloseOffer(false);return;}
            if(action=="discard"){CloseOffer(true);return;}
            if(action!="restore"||!recoveryEnabled||active==null||active.Private||active.Url!=""||tabs.Count!=1)return;
            var links=recoverable.Where(f=>File.Exists(f.Path)).SelectMany(f=>f.Links).ToArray();
            if(links.Length>0)
            {
                HandleCommand(new Command{cmd="restore",links=links});
                TrackRecovery();
                SaveRecovery();
            }
            CloseOffer(true);
        }
    }
}
