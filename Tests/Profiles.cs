using System;
using System.IO;
using System.Linq;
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
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture");
            Program.Data=root;
            Directory.CreateDirectory(root);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",null);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
                "--disable-background-networking --no-proxy-server --mute-audio --host-resolver-rules=\"MAP * ~NOTFOUND\"");
            int result=1;
            using(var timeout=new System.Threading.Timer(_=>Environment.Exit(2),null,45000,-1))
            using(var browser=new Browser(null))
            {
                var handle=browser.Handle;
                browser.BeginInvoke((Action)(async ()=>{
                    try{await browser.CheckProfiles(root);result=0;}
                    catch(Exception error){Console.Error.WriteLine(error);}
                    finally{Application.ExitThread();}
                }));
                Application.Run();
            }
            return result;
        }

        static void Require(bool condition,string what)
        {
            if(!condition)throw new Exception("Failed "+what);
            Console.WriteLine("PASS "+what);
        }
        static bool Refused(Action run)
        {
            try{run();}
            catch(ArgumentException){return true;}
            catch(InvalidDataException){return true;}
            return false;
        }

        async Task CheckUI(string expression,string description)
        {
            for(int i=0;i<80;++i)
            {
                if(await chrome.CoreWebView2.ExecuteScriptAsync(expression)=="true")
                {
                    Require(true,description);
                    return;
                }
                await Task.Delay(50);
            }
            throw new Exception("Failed "+description);
        }
        async Task CheckProfileUI()
        {
            guard=new Protection();
            await OpenEnvironment(Path.Combine(Program.Data,"TestInterface"));
            ConnectInterface();
            await CheckUI("typeof prefs!=='undefined' && prefs.profileName==='Research' && !!active.id",
                "Selected profile name reaches the shell");
            var page=chrome.CoreWebView2;
            await page.ExecuteScriptAsync("show('settings')");
            await CheckUI("document.querySelectorAll('#wx-people bdi').length===3 && !document.getElementById('release-on-exit').disabled",
                "Settings list profiles and load automatic update status");
            await page.ExecuteScriptAsync("document.getElementById('release-on-exit').click()");
            await CheckUI("document.getElementById('release-on-exit').getAttribute('aria-checked')==='true'",
                "Update switch activates only after opt-in");
            await page.ExecuteScriptAsync("document.getElementById('release-on-exit').click();show('')");
            Program.AppSite="https://app.test";
            active.Url=Program.AppSite+"/inbox";
            Render();
            await CheckUI("document.body.classList.contains('wx-app') && document.querySelector('#wx-app-bar b').textContent==='https://app.test' && !document.getElementById('toolbar').offsetHeight",
                "Website app keeps its origin visible");
            active.Url="https://outside.test/";
            Render();
            await CheckUI("!document.body.classList.contains('wx-app') && document.getElementById('toolbar').offsetHeight>0",
                "Leaving the app restores regular browser controls");
            Program.AppSite=null;
            updates.Stop();
        }
        async Task CheckProfiles(string root)
        {
            var work=LocalProfiles.Create(root,"Work");
            var games=LocalProfiles.Create(root,"Games");
            var folder=LocalProfiles.ProfilePath(root,work);
            Require(LocalProfiles.Profiles(root).Count()==3 && LocalProfiles.ProfilePath(root,games)!=folder,"Independent profiles");
            Require(LocalProfiles.ProfilePath(root,"..")==null && Refused(()=>Program.SelectProfile(new[]{"--profile=../invalid"})) &&
                Program.Data==root,"An invalid ID never selects an arbitrary folder");
            Require(Refused(()=>LocalProfiles.Create(root," WORK ")),"Duplicate names rejected");
            LocalProfiles.Rename(folder,"Research");
            Require(LocalProfiles.Profiles(root).Single(p=>p.key==work).label=="Research","Persistent friendly profile name");
            Require(Program.SelectProfile(new[]{"--profile="+work})==null && Program.Data==folder &&
                Program.ProfileArgs=="--profile="+work+" " && Program.DataRoot==root && Program.Startup,"Startup retains selected profile");
            Require(Program.SelectProfile(new[]{"--profile="+games,"--private"})==null && !Program.Startup &&
                Program.Data==LocalProfiles.ProfilePath(root,games),"New private window uses the requested profile");
            string app=LocalProfiles.SaveApp(folder,"https://app.test/inbox?token=abc#x");
            Require(LocalProfiles.ReadApp(folder,app)=="https://app.test/inbox" &&
                LocalProfiles.SaveApp(folder,"https://app.test/inbox")==app,"App strips query and fragment and deduplicates");
            Require(LocalProfiles.ReadApp(root,app)==null && LocalProfiles.ReadApp(folder,"../invalid")==null &&
                Refused(()=>LocalProfiles.SaveApp(folder,"http://app.test/")) &&
                Refused(()=>LocalProfiles.SaveApp(folder,"https://abc:password@app.test/")),"App paths and origins validated");
            Require(Program.SelectProfile(new[]{"--profile="+work,"--app="+app})=="https://app.test/inbox" &&
                Program.AppSite=="https://app.test" && !Program.Startup,"Website app launch uses saved profile");
            LocalProfiles.RemoveApp(folder,app);
            Require(Refused(()=>Program.SelectProfile(new[]{"--profile="+work,"--app="+app})),"Removed apps cannot launch");
            Program.AppSite=null;
            active=Add(null,false,false);
            ExitUpdateSetting("enableExit");
            Require(File.Exists(ExitConsent),"Install on exit requires explicit consent");
            ExitUpdateSetting("disableExit");
            Require(!File.Exists(ExitConsent),"Install on exit consent can be revoked");
            string temp=Path.Combine(folder,"pending.tmp");
            stagedUpdate=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,4096,FileOptions.DeleteOnClose);
            StopUpdates(CloseReason.WindowsShutDown);
            Require(!File.Exists(temp) && stagedUpdate==null,"Windows shutdown discards staged downloads");
            using(var profile=new Browser(null))
            {
                var handle=profile.Handle;
                await profile.CheckProfileUI();
            }
            // No site requests. Exercise actual storage isolation for two
            // WebView2 contexts by setting a synthetic session cookie.
            using(var first=new WebView2())
            using(var second=new WebView2())
            {
                var a=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"Profile"));
                var b=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"Profile"));
                Require(a.UserDataFolder==Path.Combine(root,"Profile") && b.UserDataFolder==Path.Combine(folder,"Profile"),
                    "Only the two disposable data folders are in use");
                Controls.Add(first);
                Controls.Add(second);
                await first.EnsureCoreWebView2Async(a);
                await second.EnsureCoreWebView2Async(b);
                var store=first.CoreWebView2.CookieManager;
                store.AddOrUpdateCookie(store.CreateCookie("fixture","test","profiles.test","/"));
                Require((await store.GetCookiesAsync("https://profiles.test/")).Count==1 &&
                    (await second.CoreWebView2.CookieManager.GetCookiesAsync("https://profiles.test/")).Count==0,
                    "A sign-in cookie is not shared with the other browser profile");
            }
        }
    }
}
