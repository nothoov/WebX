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
            using(var timeout=new System.Threading.Timer(_=>Environment.Exit(2),null,45000,-1))
            using(var app=new Browser(null))
            {
                var handle=app.Handle;
                app.BeginInvoke((Action)(async ()=>{
                    try { await app.TestZoom(); result=0; }
                    catch(Exception e) { Console.Error.WriteLine(e); }
                    finally { Application.ExitThread(); }
                }));
                Application.Run();
            }
            return result;
        }

        async Task Expect(string condition,string name)
        {
            for(int i=0;i<50;i++)
            {
                if(await chrome.CoreWebView2.ExecuteScriptAsync(condition)=="true")
                {
                    Console.WriteLine("PASS "+name);
                    return;
                }
                await Task.Delay(40);
            }
            throw new Exception("Failed "+name);
        }

        async Task ZoomClick(int direction,int expected)
        {
            await chrome.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-zoom=\""+direction+"\"]').click()");
            await Expect("$('zoom')?.textContent==='"+expected+"%' && state.zoom==="+expected,
                (active.Core==null?"New tab":"Page")+" zoom label "+expected+"%");
            if(CurrentZoom(active)!=expected)throw new Exception("Zoom level differs from label");
        }

        async Task TestZoom()
        {
            var options=new CoreWebView2EnvironmentOptions {
                AdditionalBrowserArguments="--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env=await CoreWebView2Environment.CreateAsync(null,Program.Data,options);
            if(!String.Equals(env.UserDataFolder,Program.Data,StringComparison.OrdinalIgnoreCase))throw new Exception("Unexpected profile");
            guard=new Protection();
            Size=new Size(1330,850);
            await chrome.EnsureCoreWebView2Async(env);
            var ui=chrome.CoreWebView2;
            // The host only publishes browser state to the trusted interface URL.
            ui.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            ui.WebResourceRequested+=Serve;
            ui.WebMessageReceived+=(s,e)=>{
                if(e.Source!=Home)return;
                var command=json.Deserialize<Command>(e.WebMessageAsJson);
                if(command.cmd=="zoom" || command.cmd=="full")Later(()=>HandleCommand(command));
            };
            var loaded=new TaskCompletionSource<bool>();
            ui.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess);
            ui.Navigate(Home);
            if(!await loaded.Task)throw new Exception("Menu did not load");
            ready=true;
            var first=Add(null,false,true);
            await Expect("active.id===1","Initial tab");
            await ui.ExecuteScriptAsync("show('hub');window.before=$('address').getBoundingClientRect().width");
            await ZoomClick(1,110);
            await Expect("getComputedStyle($('start')).zoom==='1.1'&&$('address').getBoundingClientRect().width===before",
                "Home content changes without scaling the toolbar");
            KeysDown(chrome,new KeyEventArgs(Keys.Control|Keys.Oemplus));
            await Expect("$('zoom').textContent==='120%'","Ctrl+plus");
            Add(null,false,true);
            await Expect("active.id===2&&state.zoom===100","Second tab starts at 100%");
            SelectTab(first);
            await Expect("active.id===1&&state.zoom===120","Restored tab zoom");
            await ui.ExecuteScriptAsync("show('hub')");
            await ZoomClick(-1,110);
            await ZoomClick(0,100);
            await ui.ExecuteScriptAsync("$('start').dispatchEvent(new WheelEvent('wheel',{ctrlKey:true,deltaY:-75}))");
            await Expect("$('zoom').textContent==='110%'","New tab Ctrl+wheel");
            await ZoomClick(0,100);
            for(int i=0;i<12;i++)ChangeZoom(first,1);
            await Expect("state.zoom===200&&document.querySelector('[data-zoom=\"1\"]').disabled","New tab upper bound");
            for(int i=0;i<18;i++)ChangeZoom(first,-1);
            await Expect("state.zoom===50&&document.querySelector('[data-zoom=\"-1\"]').disabled","New tab lower bound");
            await ZoomClick(0,100);

            var view=new WebView2();
            Controls.Add(view);
            await view.EnsureCoreWebView2Async(env);
            view.CoreWebView2.Settings.IsWebMessageEnabled=false;
            first.View=view;
            first.Ready=true;
            first.Url="https://example.test/";
            Render();
            await Expect("active.url==='https://example.test/'","Website tab");
            // Leave the periodic refresh timer stopped. The button handler
            // itself must publish the new value, even when a website is idle.
            await ZoomClick(1,110);
            await ZoomClick(1,120);
            await ZoomClick(-1,110);
            await ZoomClick(0,100);
            KeysDown(view,new KeyEventArgs(Keys.Control|Keys.Subtract));
            await Expect("$('zoom').textContent==='90%'","Ctrl+numpad minus");
            KeysDown(view,new KeyEventArgs(Keys.Control|Keys.D0));
            await Expect("$('zoom').textContent==='100%'","Ctrl+0");
            await ui.ExecuteScriptAsync("document.querySelector('.zoomline [data-cmd=full]').click()");
            await Expect("state.full&&pane===''","Fullscreen closes the menu");
            KeysDown(view,new KeyEventArgs(Keys.F11));
            await Expect("!state.full","F11 restores window");
        }
    }
}
