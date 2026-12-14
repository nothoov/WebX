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
