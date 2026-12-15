using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        [STAThread] static int Main()
        {
            string root=AppDomain.CurrentDomain.BaseDirectory;
            string name=new DirectoryInfo(root).Name;
            Guid id;
            if(!name.StartsWith("shell-",StringComparison.Ordinal) || !Guid.TryParseExact(name.Substring(6),"N",out id))
                throw new Exception("Run the test through ShellRecovery.ps1");
            Program.Data=Path.Combine(root,"test-data");
            string profile=Path.Combine(Program.Data,"Profile");
            if(Directory.Exists(Program.Data))throw new Exception("Expected a new test directory");
            Directory.CreateDirectory(Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",profile);
            Environment.SetEnvironmentVariable("WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER",null);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
                "--disable-background-networking --no-proxy-server --mute-audio --host-resolver-rules=\"MAP * ~NOTFOUND, EXCLUDE 127.0.0.1\"");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            int result=1;
            using(var timeout=new System.Threading.Timer(_=>Environment.Exit(2),null,85000,-1))
            using(var app=new Browser(null))
            {
                // No Shown event, external-link pipe, taskbar icon, or live profile.
                var handle=app.Handle;
                app.BeginInvoke((Action)(async ()=>{
                    try { await app.CheckShellRecovery(profile); result=0; }
                    catch(Exception error){ Console.Error.WriteLine(error); }
                    finally { Application.ExitThread(); }
                }));
                Application.Run();
            }
            return result;
        }

        static async Task AwaitState(Func<bool> condition,string message)
        {
            for(int i=0;i<300;i++)
            {
                if(condition())return;
                await Task.Delay(50);
            }
            throw new TimeoutException(message);
        }

        async Task AssertShell()
        {
            // Require an actual timer-driven state message after recovery.
            var host=chrome.CoreWebView2;
            await host.ExecuteScriptAsync("window.state=null");
            dirty=true;
            for(int i=0;i<80;i++)
            {
                await Task.Delay(50);
                if(await host.ExecuteScriptAsync("!!window.state && state.active==="+active.Id+
                    " && state.tabs.length==="+tabs.Count)=="true")return;
            }
            throw new Exception("The shell stopped receiving tab updates");
        }

        async Task FailTestProcess(string profile,CoreWebView2ProcessKind kind)
        {
            // Resolve a target only from this environment. Pin its process handle
            // and recheck membership before terminating it. Never enumerate system
            // processes or match another browser by executable name.
            string folder=Path.GetFullPath(env.UserDataFolder).TrimEnd('\\');
            if(!String.Equals(folder,profile,StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)
                throw new Exception("WebView2 did not isolate the test profile");
            var host=chrome.CoreWebView2;
            var processes=await env.GetProcessExtendedInfosAsync();
            var owned=processes.Single(p=>p.ProcessInfo.Kind==kind &&
                (kind==CoreWebView2ProcessKind.Browser ? p.ProcessInfo.ProcessId==host.BrowserProcessId :
                 kind==CoreWebView2ProcessKind.Renderer && p.AssociatedFrameInfos.Any(f=>f.FrameId==host.FrameId)));
            using(var process=Process.GetProcessById((int)owned.ProcessInfo.ProcessId))
            {
                var pinned=process.Handle;
                if(process.ProcessName!="msedgewebview2" || process.HasExited ||
                    !env.GetProcessInfos().Any(p=>p.ProcessId==process.Id && p.Kind==kind))
                    throw new Exception("Test process changed");
                dirty=true;
                process.Kill();
            }
        }

        static void ServeTestPages(TcpListener server)
        {
            byte[] reply=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<title>Fixture</title>");
            for(;;)try
            {
                using(var client=server.AcceptTcpClient())
                using(var stream=client.GetStream())
                using(var reader=new StreamReader(stream))
                {
                    client.ReceiveTimeout=2000;
                    while(!String.IsNullOrEmpty(reader.ReadLine())){}
                    stream.Write(reply,0,reply.Length);
                }
            }
            catch(IOException){}
            catch(SocketException){return;}
            catch(InvalidOperationException){return;}
        }

        async Task CheckShellRecovery(string profile)
        {
            Start(this,EventArgs.Empty);
            await AwaitState(()=>ready && active!=null,"Initial shell");
            await AssertShell();
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            var worker=Task.Run(()=>ServeTestPages(server));
            try
            {
                string root="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/";
                var selected=active;
                Go(selected,root+"active");
                Add(root+"other",false,false);
                Add(root+"private",true,false);
                await AwaitState(()=>tabs.All(t=>t.Ready && !t.Busy && t.Title=="Fixture"),"Loopback pages");
                var ids=tabs.Select(t=>t.Id).ToArray();
                var urls=tabs.Select(t=>t.Url).ToArray();
                var page=selected.Core;
                page.IsMuted=true;
                await AwaitState(()=>selected.Muted,"Initial tab mute");
                if(!await Sleep(tabs[1],true))throw new Exception("Could not suspend the second tab");
                var host=chrome.CoreWebView2;
                bool rendererExited=false;
                host.ProcessFailed+=(s,e)=>{if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)rendererExited=true;};
                await FailTestProcess(profile,CoreWebView2ProcessKind.Renderer);
                await AwaitState(()=>rendererExited && ready && chrome.CoreWebView2!=null,"Shell renderer recovery");
                await AssertShell();
                if(page!=selected.Core)throw new Exception("Shell failure replaced healthy pages");
                if(!tabs[1].Sleeping || !tabs[1].Core.IsSuspended)throw new Exception("Shell recovery woke a sleeping page");
                Console.WriteLine("PASS shell renderer recovery preserves page controllers and suspended tabs");

                var previous=chrome.CoreWebView2;
                await FailTestProcess(profile,CoreWebView2ProcessKind.Browser);
                await AwaitState(()=>ready && chrome.CoreWebView2!=null && chrome.CoreWebView2!=previous &&
                    active!=null && active.Core!=null && active.Core!=page && !active.Busy && active.Title=="Fixture",
                    "Browser process recovery");
                var second=tabs.Single(t=>t.Id==ids[1]);
                var hidden=tabs.Single(t=>t.Id==ids[2]);
                if(active.Id!=ids[0] || !tabs.Select(t=>t.Id).SequenceEqual(ids) ||
                    !tabs.Select(t=>t.Url).SequenceEqual(urls) || !second.Deferred || !hidden.Deferred || !hidden.Private ||
                    !active.Core.IsMuted)
                    throw new Exception("Tab state lost during recovery");
                await AssertShell();
                SelectTab(hidden);
                await AwaitState(()=>active==hidden && hidden.Core!=null && !hidden.Busy && hidden.Title=="Fixture",
                    "Private tab did not wake");
                if(!hidden.Core.Profile.IsInPrivateModeEnabled)throw new Exception("Wrong tab profile");
                await AssertShell();
                Console.WriteLine("PASS browser process recovery, tab URLs, selection, mute, private tab and timer updates");

                // Simulate another failure outside the retry window while WebX
                // is closed to the tray. Keep this test window invisible.
                lastEngineRecovery=DateTime.UtcNow.AddMinutes(-1);
                playerOnly=true;
                previous=chrome.CoreWebView2;
                await FailTestProcess(profile,CoreWebView2ProcessKind.Browser);
                await AwaitState(()=>ready && chrome.CoreWebView2!=null && chrome.CoreWebView2!=previous,
                    "Hidden window recovery");
                await AssertShell();
                if(!resumeOnShow || playerOnly || tabs.Any(t=>!t.Deferred || t.View!=null))
                    throw new Exception("Hidden recovery started an unrelated page");
                ResumeVisibleTabs();
                await AwaitState(()=>hidden.Core!=null && !hidden.Busy && hidden.Title=="Fixture","Restore from tray");
                if(resumeOnShow || active!=hidden || !hidden.Core.Profile.IsInPrivateModeEnabled)
                    throw new Exception("Hidden recovery lost the selected private page");
                Console.WriteLine("PASS hidden window waits to reopen pages until restored");
            }
            finally { server.Stop(); }
            await worker;
        }
    }
}
