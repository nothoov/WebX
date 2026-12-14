using System;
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
    // Built only by NativeDownloads.ps1. The hidden form never receives Shown,
    // so the normal startup, external link listener and recovery do not run.
    sealed partial class Browser
    {
        [STAThread] static int Main()
        {
            Program.Data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixture");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", null);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            int result = 1;
            using (var timeout = new System.Threading.Timer(_ => Environment.Exit(2), null, 60000, -1))
            using (var app = new Browser(null))
            {
                var handle = app.Handle;
                app.BeginInvoke((Action)(async () => {
                    try { await app.CheckNativeDownloads(); result = 0; }
                    catch (Exception ex) { Console.Error.WriteLine(ex); }
                    finally { app.DisposeDownloads(); Application.ExitThread(); }
                }));
                Application.Run();
            }
            return result;
        }

        async Task CheckNativeDownloads()
        {
            downloadFolder = Directory.CreateDirectory(Path.Combine(Program.Data, "downloads")).FullName;
            guard = new Protection();
            var options = new CoreWebView2EnvironmentOptions {
                AdditionalBrowserArguments = "--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND, EXCLUDE 127.0.0.1\""
            };
            env = await CoreWebView2Environment.CreateAsync(null, Program.Data, options);
            if (!String.Equals(env.UserDataFolder, Program.Data, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Unexpected profile");
            await CheckMediaMenu();
            await CheckPendingDownload();
            await CheckRetirement("home");
            await CheckRetirement("close");
            await CheckRetirement("private");
        }

        static async Task Expect(Func<bool> test, string message)
        {
            for (int i=0; i<200; i++) { if (test()) return; await Task.Delay(50); }
            throw new Exception(message);
        }

        static async Task<TcpClient> AcceptRequest(TcpListener server)
        {
            // Chromium can drop a speculative connection before sending a request.
            while (true)
            {
                var client = await server.AcceptTcpClientAsync();
                var reader = new StreamReader(client.GetStream());
                var request = await reader.ReadLineAsync();
                if (request==null) { client.Dispose(); continue; }
                while (!String.IsNullOrEmpty(await reader.ReadLineAsync())) {}
                return client;
            }
        }

        async Task CheckMediaMenu()
        {
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            try{
                var tab=Add("http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/video",false,true);
                using(var client=await AcceptRequest(server))
                using(var stream=client.GetStream()){
                    var page="<body style='margin:0'><video width=240 height=180></video>"+
                        "<script>document.oncontextmenu=e=>e.preventDefault()</script></body>";
                    var response=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\nContent-Length: "+page.Length+"\r\n\r\n"+page);
                    await stream.WriteAsync(response,0,response.Length);
                }
                await Expect(()=>!tab.Busy && tab.Core!=null,"Media fixture navigation");
                bool seen=false, playlist=false;
                tab.Core.ContextMenuRequested+=(s,e)=>{
                    e.Handled=true;
                    var first=e.MenuItems.FirstOrDefault();
                    seen=first!=null && first.Kind==CoreWebView2ContextMenuItemKind.Submenu &&
                        first.Children.Count==(playlist?5:2) && first.Children[0].Label.Contains("MP4") && first.Children[1].Label.Contains("MP3") &&
                        (!playlist || (first.Children[3].Label.Contains("Entire playlist as MP4") &&
                            first.Children[4].Label.Contains("Entire playlist as MP3")));
                };
                await tab.Core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
                await tab.Core.ExecuteScriptAsync("const player=document.querySelector('video');player.tabIndex=1;player.focus()");
                // The hidden controller may need an extra compositor frame before hit testing.
                for(int attempt=0;attempt<4 && !seen;attempt++){
                    await Task.Delay(280);
                    foreach(string type in new[]{"mousePressed","mouseReleased"})
                        await tab.Core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",json.Serialize(new {
                            type,x=25,y=25,button="right",buttons=type=="mousePressed"?2:0,clickCount=1}));
                    await Task.Delay(100);
                }
                await Expect(()=>seen,"Media menu missing");
                // Simulate a local video frame inside a playlist page, offline.
                tab.Url="https://www.youtube.com/watch?v=test&list=PL-test";
                playlist=true;
                seen=false;
                foreach(string type in new[]{"mousePressed","mouseReleased"})
                    await tab.Core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",json.Serialize(new {
                        type,x=25,y=25,button="right",buttons=type=="mousePressed"?2:0,clickCount=1}));
                await Expect(()=>seen,"Playlist MP4 and MP3 actions missing");
                tab.Url=tab.Core.Source;
                Remove(tab);
                Console.WriteLine("PASS native video context menu with individual and playlist MP4 and MP3 choices");
            }finally{server.Stop();}
        }

        async Task CheckPendingDownload()
        {
            // A pending browser decision can outlive the response body.
            // Hold a native deferral with harmless text and a real controller.
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            CoreWebView2Deferral decision=null;
            try
            {
                string url="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/pending";
                var tab=Add(url,false,true);
                using(var client=await AcceptRequest(server))
                using(var stream=client.GetStream())
                {
                    var core=tab.Core;
                    bool handled=true;
                    core.DownloadStarting+=(s,e)=>{ handled=e.Handled;decision=e.GetDeferral(); };
                    var reply=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n"+
                        "Content-Disposition: attachment; filename=\"review.html\"\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello");
                    await stream.WriteAsync(reply,0,reply.Length);
                    await Expect(()=>decision!=null && transfers.Any(f=>f.Owner==tab && f.Bytes==5),"Missing pending download");
                    var transfer=transfers.Single(f=>f.Owner==tab);
                    var op=transfer.Operation;
                    if(handled || op.State!=CoreWebView2DownloadState.InProgress || transfer.DisplayStatus!="finalizing")
                        throw new Exception("Active content hid the native dialog or finished early");
                    transfer.FinishingSince-=6*System.Diagnostics.Stopwatch.Frequency;
                    manager=true;
                    LayoutContent();
                    DownloadCommand("review",transfer.Id);
                    await Expect(()=>core.IsDefaultDownloadDialogOpen,"Native review dialog unavailable");
                    if(manager || transfer.DisplayStatus!="review" || !transfer.Pending || tab.Downloading!=1)
                        throw new Exception("Review lost the pending transfer");
                    core.CloseDefaultDownloadDialog();
                    var retained=tab.View;
                    ToHome(false);
                    await Expect(()=>core.Source=="about:blank" && !retained.IsDisposed,"Controller not retained");
                    DownloadCommand("review",transfer.Id);
                    await Expect(()=>core.IsDefaultDownloadDialogOpen,"No review after leaving the website");
                    core.CloseDefaultDownloadDialog();
                    decision.Complete();
                    decision=null;
                    await Expect(()=>transfer.Status=="done" && transfer.Operation==null,"Native completion missed");
                    if(op.State!=CoreWebView2DownloadState.Completed || transfer.Pending || !retained.IsDisposed ||
                        File.ReadAllText(Path.Combine(downloadFolder,"review.html"))!="hello")
                        throw new Exception("Incorrect native result");
                    Remove(tab);
                    Console.WriteLine("PASS all bytes received, review, then native completion");
                }
            }
            finally { if(decision!=null)decision.Complete();server.Stop(); }
        }

        async Task CheckRetirement(string scenario)
        {
            // Hold the body open across retirement instead of racing a timer.
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            try
            {
                string url = "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port + "/" + scenario;
                var tab = Add(url, scenario=="private", true);
                var view = tab.View;
                using (var client = await AcceptRequest(server))
                using (var stream = client.GetStream())
                {
                    string file = scenario+".txt";
                    const int size = 256*1024;
                    var header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n" +
                        "Content-Disposition: attachment; filename=\"" + file + "\"\r\nContent-Length: " + size +
                        "\r\nConnection: close\r\n\r\n");
                    var half = Encoding.ASCII.GetBytes(new string('x', size/2));
                    await stream.WriteAsync(header,0,header.Length);
                    await stream.WriteAsync(half,0,half.Length);
                    await Expect(()=>transfers.Any(f=>f.View==view && f.Bytes>0), "Download did not start");
                    var transfer = transfers.Single(f=>f.View==view);
                    bool blank=false, blocked=false;
                    view.CoreWebView2.NavigationStarting += (s,e) => {
                        if (e.Uri=="about:blank") blank=!e.Cancel;
                        else blocked=e.Cancel;
                    };
                    if (scenario=="close") Remove(tab); else ToHome(false);
                    await Expect(()=>blank && !view.IsDisposed && view.CoreWebView2.Source=="about:blank", "Page not retired");
                    view.CoreWebView2.Navigate(url+"/unexpected");
                    await Expect(()=>blocked, "Retired page allowed navigation");
                    if (scenario=="private")
                    {
                        ClearPrivateDownloads();
                        await Expect(()=>view.IsDisposed && !transfers.Any(f=>f.Private), "Private transfer leaked");
                    }
                    else
                    {
                        await stream.WriteAsync(half,0,half.Length);
                        await Expect(()=>transfer.Status=="done" && view.IsDisposed, "Download stalled or control leaked");
                        if (File.ReadAllText(Path.Combine(downloadFolder,file))!=new string('x',size))
                            throw new Exception("Incorrect file contents");
                    }
                    Console.WriteLine("PASS native download retirement - " + scenario);
                }
            }
            finally { server.Stop(); }
        }
    }
}
