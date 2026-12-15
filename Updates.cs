using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WebX
{
    sealed partial class Browser
    {
        ReleasePackage offeredUpdate;
        CancellationTokenSource updateRequest;
        bool installedUpdate, preparingUpdate, updatesStopped;
        FileStream stagedUpdate;
        static string ExitConsent { get { return Path.Combine(Program.Data,"allow-update-on-exit.flag"); } }

        static bool LastBrowser()
        {
            if(Application.OpenForms.OfType<Browser>().Count(w=>!w.IsDisposed)>1)return false;
            using(var self=Process.GetCurrentProcess())
            {
                var others=Process.GetProcessesByName(self.ProcessName);
                try{return !others.Any(p=>p.Id!=self.Id);}
                finally{foreach(var p in others)p.Dispose();}
            }
        }
        void DiscardUpdate()
        {
            if(stagedUpdate!=null)stagedUpdate.Dispose();
            stagedUpdate=null;
        }
        void StopUpdates(CloseReason reason=CloseReason.None)
        {
            updatesStopped=true;
            if(updateRequest!=null)updateRequest.Cancel();
            try
            {
                // The checking window must be the last to exit. Never wait
                // for a download or restart on shutdown, logoff or a crash.
                if(stagedUpdate==null || reason!=CloseReason.UserClosing || restoringInterface ||
                    !File.Exists(ExitConsent) || !LastBrowser())return;
                stagedUpdate.Position=0;
                using(var bytes=new MemoryStream())
                {
                    stagedUpdate.CopyTo(bytes);
                    offeredUpdate.Install(bytes.ToArray(),Application.ExecutablePath,Program.DataRoot,
                        Application.ProductVersion,()=>UpdateRegistration(offeredUpdate.Label));
                }
            }
            catch(Exception){ /* Install rolls back on failure. The next daily check can retry. */ }
            finally{DiscardUpdate();}
        }

        void ExitUpdateSetting(string field)
        {
            try
            {
                if(field=="enableExit")File.WriteAllText(ExitConsent,"WebX");
                if(field=="disableExit")
                {
                    File.Delete(ExitConsent);
                    if(preparingUpdate && updateRequest!=null)updateRequest.Cancel();
                    if(stagedUpdate!=null || preparingUpdate)
                        Send(new {kind="updateStatus",status="available",version=offeredUpdate.Label});
                    DiscardUpdate();
                }
            }
            catch(IOException){Notify("WebX could not save the update setting.");}
            catch(UnauthorizedAccessException){Notify("Check your profile folder permissions.");}
            Send(new {kind="updateSetting",enabled=File.Exists(ExitConsent),staged=stagedUpdate!=null,
                version=offeredUpdate==null?"":offeredUpdate.Label});
        }

        async Task StageForExit(CancellationToken token)
        {
            preparingUpdate=true;
            var package=offeredUpdate;
            Send(new {kind="updateStatus",status="preparing",version=package.Label});
            var bytes=await FetchReleaseFile(package.Url,package.Size,token);
            token.ThrowIfCancellationRequested();
            package.Verify(bytes);
            if(updatesStopped || !File.Exists(ExitConsent))return;
            string temp=Path.Combine(Program.Data,"update-"+Guid.NewGuid().ToString("N")+".tmp");
            // Only this process can read the staged bytes. Windows removes
            // them on close, even if the window exits unexpectedly.
            var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,
                65536,FileOptions.Asynchronous|FileOptions.DeleteOnClose);
            try
            {
                await stream.WriteAsync(bytes,0,bytes.Length,token);
                token.ThrowIfCancellationRequested();
                if(updatesStopped || !File.Exists(ExitConsent))return;
                stagedUpdate=stream;
                Send(new {kind="updateStatus",status="staged",version=package.Label});
            }
            finally{if(stream!=stagedUpdate)stream.Dispose();}
        }

        static async Task<byte[]> FetchReleaseFile(string url,long limit,CancellationToken token)
        {
            using(var http=new HttpClient(new HttpClientHandler { UseCookies=false, AllowAutoRedirect=false })){
                http.DefaultRequestHeaders.UserAgent.ParseAdd("WebX/"+Application.ProductVersion);
                var next=new Uri(url);
                for(int redirects=0;redirects<4;redirects++){
                    using(var response=await http.GetAsync(next,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)){
                        if((int)response.StatusCode>=300 && (int)response.StatusCode<400){
                            var to=response.Headers.Location;
                            if(to==null || !to.IsAbsoluteUri || to.Scheme!="https" || !to.IsDefaultPort ||
                                to.UserInfo!="" || (to.Host!="release-assets.githubusercontent.com" &&
                                to.Host!="objects.githubusercontent.com"))throw new InvalidDataException();
                            next=to;
                            continue;
                        }
                        response.EnsureSuccessStatusCode();
                        if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException();
                        using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var cancel=token.Register(()=>stream.Dispose()))
                        using(var output=new MemoryStream()){
                            var buffer=new byte[65536];
                            int n;
                            while((n=await stream.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0){
                                if(output.Length+n>limit)throw new InvalidDataException();
                                output.Write(buffer,0,n);
                            }
                            return output.ToArray();
                        }
                    }
                }
            }
            throw new InvalidDataException();
        }

        static void UpdateRegistration(string version)
        {
            string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","WebX");
            if(!String.Equals(Application.ExecutablePath,Path.Combine(installed,"WebX.exe"),StringComparison.OrdinalIgnoreCase))return;
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WebX",true))
                if(key!=null && String.Equals(key.GetValue("InstallLocation") as string,installed,StringComparison.OrdinalIgnoreCase))
                    key.SetValue("DisplayVersion",version);
        }

        async void WebXUpdate(string field)
        {
            if(updatesStopped || active==null || active.Private)return;
            if(field=="exitSetting" || field=="enableExit" || field=="disableExit")
            {
                ExitUpdateSetting(field);
                return;
            }
            if(updateRequest!=null || installedUpdate || stagedUpdate!=null ||
                (field!="auto" && field!="check" && field!="install"))return;
            bool install=field=="install";
            if(install && offeredUpdate==null)return;
            var request=new CancellationTokenSource(TimeSpan.FromSeconds(install?120:18));
            updateRequest=request;
            try {
                Send(new {kind="updateStatus",status=install?"downloading":"checking"});
                if(install){
                    var package=offeredUpdate;
                    var bytes=await FetchReleaseFile(package.Url,package.Size,request.Token);
                    if(IsDisposed || request.IsCancellationRequested)return;
                    // Keep the short file swap on the UI thread so closing cannot interrupt it.
                    package.Install(bytes,Application.ExecutablePath,Program.DataRoot,Application.ProductVersion,()=>UpdateRegistration(package.Label));
                    installedUpdate=true;
                    dirty=true;
                    Send(new {kind="updateStatus",status="installed",version=package.Label});
                } else {
                    var body=await FetchReleaseFile(ReleasePackage.Feed,1024*1024,request.Token);
                    if(IsDisposed || request.IsCancellationRequested)return;
                    offeredUpdate=ReleasePackage.Parse(System.Text.Encoding.UTF8.GetString(body),Application.ProductVersion);
                    if(field=="auto" && offeredUpdate!=null && File.Exists(ExitConsent))
                    {
                        request.CancelAfter(TimeSpan.FromSeconds(120));
                        await StageForExit(request.Token);
                    }
                    else Send(new {kind="updateStatus",status=offeredUpdate==null?"current":"available",
                        version=offeredUpdate==null?"":offeredUpdate.Label});
                }
            } catch (Exception) {
                if(!IsDisposed && ready)Send(new {kind="updateStatus",
                    status=preparingUpdate?"available":install?"installError":"error"});
            } finally {
                preparingUpdate=false;
                updateRequest=null;
                request.Dispose();
            }
        }
    }
}
