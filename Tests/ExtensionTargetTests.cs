using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    // No tabs permission, host_permissions, remote pages or host bridge.
    // The only content script matches the local fixture.
    sealed class ExtensionTargetTests : Form
    {
        static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Profile = Path.Combine(Root,"Profile");
        static readonly string SiteFolder = Path.Combine(Root,"SiteFolder");
        const string Url = "https://target.test/index.html";
        CoreWebView2Environment environment;

        [STAThread] static int Main()
        {
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Profile);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",null);
            Environment.SetEnvironmentVariable("WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER",null);
            int code = 1;
            using(var timer = new System.Threading.Timer(_=>Environment.Exit(2),null,60000,-1))
            using(var app = new ExtensionTargetTests())
            {
                var handle = app.Handle;
                app.BeginInvoke((Action)(async ()=>{
                    try { await app.Run(); code = 0; }
                    catch(Exception ex) { Console.Error.WriteLine(ex); }
                    finally { Application.ExitThread(); }
                }));
                Application.Run();
            }
            return code;
        }

        static void FileIn(ZipArchive zip,string name,string data)
        {
            using(var writer = new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false)))
                writer.Write(data);
        }

        // Each request has to find exactly one tab. An unscoped worker will
        // either see several active windows or find the wrong one.
        const string Find = @"
            async function find() {
                const tabs = chrome.tabs;
                const [p,c] = await Promise.all([
                    tabs.query({active:true,currentWindow:true}),
                    new Promise(resolve => tabs.query({active:true,lastFocusedWindow:true,windowType:'normal'},resolve))
                ]);
                if(p.length!==1 || c.length!==1 || p[0].id!==c[0].id) throw Error('ambiguous target');
                if(p[0].url || c[0].url) throw Error('unexpected URL access');
                return tabs.sendMessage(p[0].id,'marker');
            }";

        static ExtensionPackage Fixture(bool module)
        {
            var source = Path.Combine(Root,module?"module.zip":"classic.zip");
            using(var zip = ZipFile.Open(source,ZipArchiveMode.Create))
            {
                FileIn(zip,"manifest.json",@"{
                    ""manifest_version"":3, ""name"":""WebX target fixture"", ""version"":""1.0"",
                    ""action"":{""default_popup"":""popup.html""},
                    ""content_scripts"":[{""matches"":[""https://target.test/*""],""js"":[""mark.js""],""run_at"":""document_end""}],
                    ""background"":{""service_worker"":""scripts/main.js""" + (module ? ",\"type\":\"module\"" : "") + "}}");
                FileIn(zip,"mark.js",@"chrome.runtime.onMessage.addListener((request,sender,reply)=>{
                    if(request==='marker') reply(document.body.dataset.instance);
                });");
                FileIn(zip,"scripts/main.js",Find+@"
                    chrome.runtime.onMessage.addListener((request,sender,reply)=>{
                        if(request!=='worker') return;
                        find().then(reply,err=>reply(String(err)));
                        return true;
                    });");
                FileIn(zip,"popup.html","<!doctype html><script src='popup.js'></script>");
                FileIn(zip,"popup.js",Find+@"
                    (async()=>{
                        const viaPopup = await find();
                        const viaWorker = await chrome.runtime.sendMessage('worker');
                        const tab = await chrome.tabs.getCurrent();
                        const win = await chrome.windows.getCurrent();
                        if(tab.windowId!==win.id)throw Error('current window mismatch');
                        const viaCurrent = await chrome.tabs.sendMessage(tab.id,'marker');
                        window.result = [viaPopup,viaWorker,viaCurrent].join('/');
                    })().catch(error=>window.result=String(error));");
            }
            var package = ExtensionPackage.Prepare(source,true,Path.Combine(Root,"Managed"));
            ExtensionTarget.Prepare(package);
            if(package.Links.worker!="scripts/main.js")
                throw new Exception("Worker wasn't staged");
            return package;
        }

        async Task<WebView2> View(string name)
        {
            var view = new WebView2 {Visible=false,AllowExternalDrop=false};
            Controls.Add(view);
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.ProfileName = name;
            options.IsInPrivateModeEnabled = name=="Private";
            await view.EnsureCoreWebView2Async(environment,options);
            var core = view.CoreWebView2;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.SetVirtualHostNameToFolderMapping("target.test",SiteFolder,CoreWebView2HostResourceAccessKind.DenyCors);
            return view;
        }

        static async Task Navigate(CoreWebView2 page,string url)
        {
            var done = new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> loaded = (s,e)=>done.TrySetResult(e.IsSuccess);
            page.NavigationCompleted += loaded;
            try
            {
                page.Navigate(url);
                if(await Task.WhenAny(done.Task,Task.Delay(7000))!=done.Task || !await done.Task)
                    throw new Exception("Fixture page failed to load");
            }
            finally { page.NavigationCompleted -= loaded; }
        }

        async Task Check(CoreWebView2 site,string id,string expected)
        {
            using(var controller=await View("Browser"))
            {
                var popup = controller.CoreWebView2;
                await ExtensionTarget.Bind(site,popup,id);
                await Navigate(popup,ExtensionPackage.PageUrl(id,"popup.html"));
                string result = "null";
                for(int n=0;n<100 && result=="null";n++)
                {
                    await Task.Delay(50);
                    result = await popup.ExecuteScriptAsync("window.result");
                }
                if(result!="\""+expected+"/"+expected+"/"+expected+"\"")
                    throw new Exception("Expected "+expected+" in popup, worker and getCurrent. Received "+result);
                Console.WriteLine("PASS duplicate URL routing "+result);
            }
        }

        static async Task Reject(CoreWebView2 site,CoreWebView2 popup,string id)
        {
            try { await ExtensionTarget.Bind(site,popup,id); }
            catch(InvalidOperationException) { return; }
            throw new Exception("Unexpected binding outside the regular profile");
        }

        static ExtensionPackage ActionFixture(bool module)
        {
            var source=Path.Combine(Root,module?"clickModule.zip":"clickClassic.zip");
            using(var zip=ZipFile.Open(source,ZipArchiveMode.Create))
            {
                FileIn(zip,"manifest.json",@"{
                    ""manifest_version"":3,""name"":""Toolbar action"",""version"":""1.0"",""action"":{}," +
                    (module ? "\"permissions\":[\"activeTab\",\"scripting\"]," : "") + @"
                    ""content_scripts"":[{""matches"":[""https://target.test/*""],""js"":[""mark.js""],""run_at"":""document_end""}],
                    ""background"":{""service_worker"":""click.js""" + (module ? ",\"type\":\"module\"" : "") + "}}");
                FileIn(zip,"mark.js",@"chrome.runtime.onMessage.addListener((request,sender,reply)=>{
                    if(request==='click')document.body.dataset.clicks=(+document.body.dataset.clicks||0)+1;
                    reply(document.body.dataset.instance);
                });");
                FileIn(zip,"click.js",Find+@"
                    const action=chrome.action.onClicked;
                    const removed=tab=>chrome.tabs.sendMessage(tab.id,'click');
                    action.addListener(removed);
                    action.removeListener(removed);
                    const listener=async tab=>{
                        if(tab.url)throw Error('unexpected URL access');
                        // WebX cannot issue a browser-native activeTab grant.
                        if(chrome.runtime.getManifest().permissions?.includes('scripting')){
                            const options={target:{tabId:tab.id},func:()=>true};
                            const granted=await chrome.scripting.executeScript(options).then(()=>true,()=>false);
                            if(granted)throw Error('unexpected script grant');
                        }
                        const name=await chrome.tabs.sendMessage(tab.id,'click');
                        if(name!==await find())throw Error('wrong active tab');
                        await chrome.action.disable(tab.id);
                    };
                    action.addListener(listener);
                    action.addListener(listener);");
            }
            var package=ExtensionPackage.Prepare(source,true,Path.Combine(Root,"Managed"));
            ExtensionTarget.Prepare(package);
            if(!package.Links.action||package.Links.popup!=null)throw new Exception("Missing action metadata");
            return package;
        }

        async Task ActionCheck(CoreWebView2 site,string id,bool enabled)
        {
            using(var view=await View("Browser"))
            {
                string result=await ExtensionTarget.Click(site,view.CoreWebView2,id);
                if(enabled ? result!="" : !result.Contains("disabled"))throw new Exception("Action result "+result);
                if(await site.ExecuteScriptAsync("Number(document.body.dataset.clicks)")!="1")
                    throw new Exception("Action must run exactly once.");
            }
        }

        async Task NavigationCheck(CoreWebView2 site,string id)
        {
            using(var view=await View("Browser"))
            {
                var click=ExtensionTarget.Click(site,view.CoreWebView2,id);
                await Navigate(site,Url+"?other");
                if(!(await click).Contains("page changed"))throw new Exception("Click followed a navigation.");
                if(await site.ExecuteScriptAsync("document.body.dataset.clicks")!="null")
                    throw new Exception("New page received a stale click.");
            }
        }

        async Task Run()
        {
            Directory.CreateDirectory(SiteFolder);
            File.WriteAllText(Path.Combine(SiteFolder,"index.html"),"<!doctype html><title>Identical</title><body>Test</body>");
            var options = new CoreWebView2EnvironmentOptions {
                AreBrowserExtensionsEnabled=true,
                AdditionalBrowserArguments="--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            environment = await CoreWebView2Environment.CreateAsync(null,Profile,options);
            if(!String.Equals(environment.UserDataFolder,Profile,StringComparison.OrdinalIgnoreCase))
                throw new Exception("Unexpected user data folder");
            using(var regular=await View("Browser"))
            using(var ui=await View("Interface"))
            using(var hidden=await View("Private"))
            {
                var browser = regular.CoreWebView2;
                foreach(bool module in new[]{false,true})
                {
                    var package=Fixture(module);
                    var extension=await browser.Profile.AddBrowserExtensionAsync(package.Folder);
                    string id=extension.Id;
                    await Reject(ui.CoreWebView2,browser,id);
                    await Reject(browser,ui.CoreWebView2,id);
                    await Reject(hidden.CoreWebView2,browser,id);
                    await Reject(browser,hidden.CoreWebView2,id);
                    Console.WriteLine("PASS regular profile isolation, "+(module?"module":"classic")+" worker");
                    using(var first=await View("Browser"))
                    using(var second=await View("Browser"))
                    {
                        var a=first.CoreWebView2;
                        var b=second.CoreWebView2;
                        await Navigate(a,Url);
                        await Navigate(b,Url);
                        await a.ExecuteScriptAsync("document.body.dataset.instance='first'");
                        await b.ExecuteScriptAsync("document.body.dataset.instance='second'");
                        await Check(b,id,"second");
                        await Check(a,id,"first");
                    }
                    await extension.RemoveAsync();
                    var action=await browser.Profile.AddBrowserExtensionAsync(ActionFixture(module).Folder);
                    using(var first=await View("Browser"))
                    using(var second=await View("Browser"))
                    {
                        var a=first.CoreWebView2;
                        var b=second.CoreWebView2;
                        await Navigate(a,Url);
                        await Navigate(b,Url);
                        await a.ExecuteScriptAsync("document.body.dataset.instance='first'");
                        await b.ExecuteScriptAsync("document.body.dataset.instance='second'");
                        await ActionCheck(b,action.Id,true);
                        await ActionCheck(b,action.Id,false);
                        await NavigationCheck(a,action.Id);
                        await Navigate(a,Url);
                        await a.ExecuteScriptAsync("document.body.dataset.instance='first'");
                        await ActionCheck(a,action.Id,true);
                        Console.WriteLine("PASS click-only action, per-tab disable, navigation cancellation and restricted access");
                    }
                    await action.RemoveAsync();
                }
            }
        }
    }
}
