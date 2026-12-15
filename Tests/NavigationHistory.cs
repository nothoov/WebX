using System;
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
            using(var limit=new System.Threading.Timer(_=>Environment.Exit(2),null,45000,-1))
            using(var browser=new Browser(null))
            {
                var handle=browser.Handle;
                browser.BeginInvoke((Action)(async ()=>{
                    try {await browser.CheckNavigation();result=0;}
                    catch(Exception ex){Console.Error.WriteLine(ex);}
                    finally {Application.ExitThread();}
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

        async Task<ContextMenuStrip> Entries(string direction)
        {
            var menu=activeContext=new ContextMenuStrip();
            FillNavigationHistory(new Command{field=direction,id=active.Id},menu,(text,key,enabled,action)=>{
                var item=new ToolStripMenuItem(text){Enabled=enabled,ShortcutKeyDisplayString=key};
                item.Click+=(s,e)=>action();
                menu.Items.Add(item);
            },()=>menu.Items.Add(new ToolStripSeparator()));
            for(int i=0;i<100 && !menu.Items[0].Enabled;i++)await Task.Delay(30);
            return menu;
        }

        static async Task CheckPosition(CoreWebView2 page,int n)
        {
            for(int i=0;i<100;i++)
            {
                if(await page.ExecuteScriptAsync("history.state==="+n)=="true")
                {
                    Check(true,"Jumped to original history entry "+n);
                    return;
                }
                await Task.Delay(30);
            }
            throw new Exception("Wrong history position");
        }

        async Task CheckNavigation()
        {
            var options=new CoreWebView2EnvironmentOptions{
                AdditionalBrowserArguments="--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env=await CoreWebView2Environment.CreateAsync(null,Program.Data,options);
            Check(String.Equals(env.UserDataFolder,Program.Data,StringComparison.OrdinalIgnoreCase),"Isolated navigation profile");
            var view=new WebView2();
            Controls.Add(view);
            var controller=env.CreateCoreWebView2ControllerOptions();
            controller.IsInPrivateModeEnabled=true;
            controller.ProfileName="Private";
            await view.EnsureCoreWebView2Async(env,controller);
            active=new Tab{Id=1,Ready=true,Private=true,View=view,Url="https://travel.test/index.html"};
            ready=true;
            var page=active.Core;
            var root=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"pages")).FullName;
            File.WriteAllText(Path.Combine(root,"index.html"),"<title>Tea &amp; coffee</title>");
            page.SetVirtualHostNameToFolderMapping("travel.test",root,CoreWebView2HostResourceAccessKind.DenyCors);
            var loaded=new TaskCompletionSource<bool>();
            page.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess);
            page.Navigate(active.Url);
            Check(await loaded.Task,"Local history page");
            // Repeated URLs must restore history.state, not start a new navigation.
            await page.ExecuteScriptAsync("history.replaceState(1,'');history.pushState(2,'');history.pushState(3,'')");
            using(var menu=await Entries("back"))
            {
                Check(menu.Items.Count==2 && menu.Items[0].Text=="Tea && coffee","Back lists only this private tab and escapes titles");
                menu.Items[1].PerformClick();
            }
            await CheckPosition(page,1);
            using(var menu=await Entries("forward"))
            {
                Check(menu.Items.Count==2,"Forward offers both later entries");
                menu.Items[1].PerformClick();
            }
            await CheckPosition(page,3);
            using(var menu=await Entries("back"))
            {
                active=new Tab{Id=2};
                menu.Items[0].PerformClick();
                await Task.Delay(150);
                Check(await page.ExecuteScriptAsync("history.state===3")=="true","Stale menu cannot navigate an inactive tab");
            }

            var gestures=File.ReadAllText(Path.Combine("UI","context.js"));
            Check(await page.ExecuteScriptAsync(@"(()=>{
                const prefs={},active={id:42},sent=[],send=(cmd,data)=>sent.push({cmd,...data});
                let pane='';
                document.body.innerHTML='<div id=toolbar><button id=back><svg></svg></button><button id=forward></button></div>';
                "+gestures+@"
                const click=target=>document.querySelector(target).dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}));
                click('#back svg'); click('#forward');
                pane='settings';click('#back');
                pane='';document.querySelector('#forward').disabled=true; click('#forward');
                return sent.length===2 && sent[0].field==='back' && sent[1].field==='forward' &&
                    sent.every(e=>e.cmd==='context' && e.id===42);
            })()")=="true","Both arrow menus target the active tab and skip disabled and settings controls");
        }
    }
}
