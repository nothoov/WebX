using System;
using System.Drawing;
using System.IO;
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
            if(!name.StartsWith("hover-",StringComparison.Ordinal) || !Guid.TryParseExact(name.Substring(6),"N",out id))
                throw new Exception("Run the test through TabPreview.ps1");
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
                    try { await app.CheckTabPreview(profile); result=0; }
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

        static void ServeTestPages(TcpListener server)
        {
            byte[] reply=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<title>Fixture</title><style>body{margin:0;background:#04f016}</style>");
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

        async Task CheckTabPreview(string profile)
        {
            // A real composited surface without a visible window or global listeners.
            Opacity=0;
            ShowInTaskbar=false;
            Show();
            Start(this,EventArgs.Empty);
            await AwaitState(()=>ready && active!=null,"Initial shell");
            if(env.UserDataFolder!=profile)throw new Exception("Expected temporary profile");
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            var worker=Task.Run(()=>ServeTestPages(server));
            try
            {
                string root="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/";
                var home=active;
                var page=Add(root+"page",false,true);
                await AwaitState(()=>Loaded(page),"First web page");
                await Task.Delay(1500);
                await CheckFrame("initial page");
                SelectTab(home);
                await Task.Delay(100);
                Hover(page);
                await Task.Delay(750);
                bool thumbnail=HasThumbnail();
                if(page.View.Visible || active!=home)throw new Exception("Hover activated a background page");
                HideTabCard();
                SelectTab(page);
                await CheckFrame("switch after a long hover");
                if(!thumbnail)throw new Exception("Missing thumbnail for previously visible page");
                Console.WriteLine("PASS thumbnail of a hidden page");

                foreach(int delay in new[]{0,50,260,450})
                {
                    SelectTab(home);
                    Hover(page);
                    await Task.Delay(delay);
                    HideTabCard();
                    SelectTab(page);
                    await CheckFrame("switch after "+delay+" ms");
                }
                Size=new Size(1020,720);
                await CheckFrame("resized page");
                Hover(page);
                await AwaitState(HasThumbnail,"Foreground thumbnail");
                HideTabCard();
                await CheckFrame("foreground preview");

                var background=Add(root+"other",false,false);
                var hidden=Add(root+"private",true,false);
                await AwaitState(()=>Loaded(background) && Loaded(hidden),"Background pages");
                Hover(hidden);
                if(tabCard!=null)throw new Exception("Private tab produced a preview");
                Hover(background);
                await Task.Delay(500);
                if(tabCard==null || HasThumbnail() || background.View.Visible)
                    throw new Exception("Expected a text card for a never-shown page");
                HideTabCard();
                Remove(background);
                await CheckFrame("closing an unvisited tab");
                SelectTab(home);
                if(!await Sleep(page,true))throw new Exception("Could not suspend tab");
                Hover(page);
                await Task.Delay(100);
                if(tabCard==null || HasThumbnail() || !page.Core.IsSuspended)
                    throw new Exception("Hover on a sleeping page");
                HideTabCard();
                Console.WriteLine("PASS private, background and sleeping pages");
                SelectTab(page);
                await CheckFrame("resume after hover");
                Hover(page);
                await AwaitState(HasThumbnail,"Thumbnail after waking");
                HideTabCard();
                SelectTab(home);
                await page.Core.ExecuteScriptAsync("history.pushState({},'next','/next')");
                await AwaitState(()=>page.Url==root+"next","Background navigation");
                Hover(page);
                await Task.Delay(150);
                if(tabCard==null || HasThumbnail())throw new Exception("Stale preview after navigation");
                HideTabCard();
                Console.WriteLine("PASS no stale preview after background navigation");
            }
            finally { server.Stop(); }
            await worker;
        }

        protected override void OnShown(EventArgs e) {}
        protected override bool ShowWithoutActivation { get {return true;} }
        static bool Loaded(Tab t) { return t.Ready && !t.Busy && t.Title=="Fixture"; }
        void Hover(Tab t) { TabTool(t,new Command{field="preview",x=250,y=32}); }
        bool HasThumbnail() { return tabCard!=null && tabCard.Height>tabCard.Width/3; }

        async Task CheckFrame(string name)
        {
            await Task.Delay(190);
            var bounds=new Rectangle(0,top,ClientSize.Width,ClientSize.Height-top);
            var js=await active.Core.ExecuteScriptAsync("[innerWidth,innerHeight,devicePixelRatio]");
            if(active.View.Bounds!=bounds || !active.View.Visible || active.View.ZoomFactor!=1)
                throw new Exception("Incorrect native bounds or zoom for "+name);
            var size=json.Deserialize<double[]>(js);
            if(Math.Abs(size[0]*size[2]-bounds.Width)>2 || Math.Abs(size[1]*size[2]-bounds.Height)>2)
                throw new Exception("Unexpected JS viewport "+js);

            // In v0.3 both native and JS bounds were correct while the actual
            // WebView2 surface stayed 278 x 139 after a hover and switch.
            using(var stream=new MemoryStream())
            {
                await active.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
                stream.Position=0;
                using(var frame=new Bitmap(stream))
                {
                    if(frame.Size!=bounds.Size || frame.GetPixel(frame.Width-5,frame.Height-5).G<200)
                        throw new Exception(name+" rendered "+frame.Size+" instead of "+bounds.Size);
                    Console.WriteLine("PASS "+name+" "+frame.Size);
                }
            }
        }
    }
}
