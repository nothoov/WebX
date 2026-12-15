using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        [STAThread] static int Main()
        {
            Program.Data=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",null);
            int result=1;
            using(var timer=new System.Threading.Timer(_=>Environment.Exit(2),null,55000,-1))
            using(var app=new Browser(null))
            {
                var handle=app.Handle;
                app.BeginInvoke((Action)(async ()=>{
                    try{await app.CheckBrowserTools();result=0;}
                    catch(Exception e){Console.Error.WriteLine(e);}
                    finally{Application.ExitThread();}
                }));
                Application.Run();
            }
            return result;
        }

        static void Check(bool ok,string message)
        {
            if(!ok)throw new Exception(message);
            Console.WriteLine("PASS "+message);
        }

        async Task CheckBrowserTools()
        {
            var opts=new CoreWebView2EnvironmentOptions {
                AdditionalBrowserArguments="--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env=await CoreWebView2Environment.CreateAsync(null,Program.Data,opts);
            Check(env.UserDataFolder==Program.Data,"isolated test profile");
            string root=Path.Combine(Program.Data,"fixture");
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root,"index.html"),@"<!doctype html>
                <meta name=theme-color content='#305fc0'><title>Tools</title>
                <style>body{height:2500px}video{width:500px;height:310px;background:teal}</style>
                <video></video><p>Some article text</p>");
            // Capture requires a composited surface even for an offline fixture.
            using(var surface=new TestSurface {Opacity=0,ShowInTaskbar=false,Width=940,Height=630})
            {
            var view=new WebView2 {Width=900,Height=570};
            surface.Controls.Add(view);
            surface.Show();
            await view.EnsureCoreWebView2Async(env);
            var page=view.CoreWebView2;
            page.SetVirtualHostNameToFolderMapping("tools.test",root,CoreWebView2HostResourceAccessKind.DenyCors);
            var readyPage=new TaskCompletionSource<bool>();
            page.NavigationCompleted+=(s,e)=>readyPage.TrySetResult(e.IsSuccess);
            page.Navigate("https://tools.test/index.html");
            Check(await readyPage.Task,"loaded local website");
            active=new Tab{Id=1,View=view,Ready=true,Url=page.Source};
            tabs.Add(active);
            preferences.siteTheme=true;
            ReadPageColor(active);
            for(int i=0;i<50 && active.Accent==null;i++)await Task.Delay(50);
            Check(active.Accent=="#305fc0","theme accent from the page");
            Check(await page.ExecuteScriptAsync(CinemaScript.Value)=="\"open\"","Cinema opened over local video");
            Check(await page.ExecuteScriptAsync("document.querySelector('[data-webx-cinema]').shadowRoot.querySelectorAll('div').length")== "4","four masks leave the video clear");
            Check(await page.ExecuteScriptAsync(CinemaScript.Value)=="\"closed\"","Cinema toggle removes masks");
            using(var a=new MemoryStream(await CapturePixels(page,false)))
            using(var b=new MemoryStream(await CapturePixels(page,true)))
            using(var visible=new Bitmap(a))
            using(var entire=new Bitmap(b))
                Check(visible.Width>0 && entire.Height>visible.Height && entire.Height>=2500,"visible and full-page PNG capture");
            SaveSiteZoom(active,130);
            Check(File.Exists(ZoomFile) && !File.ReadAllText(ZoomFile).Contains("tools.test"),"zoom file protects saved origins");
            siteZoom=null;
            ApplySiteZoom(active);
            Check(CurrentZoom(active)==130,"zoom restored after fresh read");
            active.Private=true;
            ApplySiteZoom(active);
            Check(CurrentZoom(active)==100,"private zoom starts independently");
            SaveSiteZoom(active,150);
            active.Private=false;
            ApplySiteZoom(active);
            Check(CurrentZoom(active)==130,"private zoom does not change the regular setting");
            ClearSiteZoom();
            Check(!File.Exists(ZoomFile),"history clear removes saved zoom");
            ShowLoadFailure(active,CoreWebView2WebErrorStatus.HostNameNotResolved);
            Check(active.ErrorText!=null,"unreachable site error");
            active.ErrorText=null;
            ShowLoadFailure(active,CoreWebView2WebErrorStatus.OperationCanceled);
            Check(active.ErrorText==null,"cancelled navigation leaves the page alone");
            RecordFailure("test",false);
            preferences.diagnostics=true;
            RecordFailure("test",true);
            Check(!File.Exists(ReportPath),"disabled and private diagnostics write nothing");
            for(int i=0;i<55;i++)RecordFailure("test",false);
            Check(File.ReadAllLines(ReportPath).Length==50 && !File.ReadAllText(ReportPath).Contains("tools.test"),"local crash report cap and privacy");
            preferences.gameMode=true;
            ConfigureMemory(0);
            Check(Gaming && sleepTimer.Enabled,"gaming mode checks idle tabs while hidden");
            preferences.gameMode=false;
            ConfigureMemory(0);
            Check(!Gaming && !sleepTimer.Enabled,"gaming mode restores disabled sleep setting");
            sleepTimer.Dispose();
            }
        }
        sealed class TestSurface : Form
        {
            protected override bool ShowWithoutActivation { get {return true;} }
        }
    }
}
