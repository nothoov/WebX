using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// Run the real new-tab interface in an isolated WebView. Intercept host
// commands so shortcut clicks never launch a site or touch a user profile.
internal class Shortcuts
{
    static CoreWebView2 page;
    static readonly JavaScriptSerializer json=new JavaScriptSerializer();
    static readonly List<string> messages=new List<string>();
    static int failures;

    [STAThread] static int Main(string[] args)
    {
        string profile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"profile");
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",profile);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",null);
        int result=1;
        using(var timeout=new System.Threading.Timer(_=>Environment.Exit(2),null,45000,-1))
        using(var window=new Form())
        {
            var handle=window.Handle;
            window.BeginInvoke((Action)(async ()=>{
                try {
                    var options=new CoreWebView2EnvironmentOptions {
                        AdditionalBrowserArguments="--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
                    };
                    var env=await CoreWebView2Environment.CreateAsync(null,profile,options);
                    if(!String.Equals(env.UserDataFolder,profile,StringComparison.OrdinalIgnoreCase))throw new Exception("Unexpected profile");
                    var controller=await env.CreateCoreWebView2ControllerAsync(handle);
                    controller.Bounds=new Rectangle(0,0,1200,800);
                    page=controller.CoreWebView2;
                    page.SetVirtualHostNameToFolderMapping("shortcuts.test",args[0],CoreWebView2HostResourceAccessKind.DenyCors);
                    var loaded=new TaskCompletionSource<bool>();
                    page.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess);
                    page.WebMessageReceived+=(s,e)=>{
                        var data=json.Deserialize<Dictionary<string,object>>(e.WebMessageAsJson);
                        string cmd=data["cmd"] as string;
                        if(cmd=="navigate"||cmd=="newlink"||cmd=="backgroundLink")messages.Add(cmd+" "+data["url"]);
                    };
                    page.Navigate("https://shortcuts.test/index.html");
                    if(!await loaded.Task)throw new Exception("UI load failed");
                    await Test();
                    controller.Close();
                    if(failures==0)result=0;
                } catch(Exception e){ Console.Error.WriteLine(e); }
                finally { Application.ExitThread(); }
            }));
            Application.Run();
        }
        return result;
    }

    static void Check(bool ok,string name)
    {
        if(!ok)failures++;
        Console.WriteLine((ok?"PASS ":"FAIL ")+name);
    }

    static async Task Click(string selector,int modifiers=0,string button="left")
    {
        string code="(()=>{const r=document.querySelector("+json.Serialize(selector)+").getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()";
        var xy=json.Deserialize<double[]>(await page.ExecuteScriptAsync(code));
        if(xy==null)throw new Exception("Missing "+selector);
        foreach(string type in new[]{"mouseMoved","mousePressed","mouseReleased"})
            await page.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",json.Serialize(new {type,x=xy[0],y=xy[1],modifiers,button,clickCount=1}));
        await Task.Delay(50);
    }

    static async Task Key(string selector,string key,int keyCode)
    {
        await page.ExecuteScriptAsync("document.querySelector("+json.Serialize(selector)+").focus()");
        foreach(string type in new[]{"keyDown","keyUp"})
            await page.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",json.Serialize(new {
                type,key,code=keyCode==32?"Space":key,windowsVirtualKeyCode=keyCode,
                text=type=="keyUp"?"":keyCode==13?"\r":" "
            }));
        await Task.Delay(50);
    }

    static void Navigation(string name,string command,string url)
    {
        bool ok=messages.SequenceEqual(new[]{command+" "+url});
        Check(ok,ok?name:name+" received ["+String.Join(",",messages)+"]");
        messages.Clear();
    }

    static async Task Test()
    {
        await page.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
        await Task.Delay(300);
        string[] urls={"https://github.com/","https://www.youtube.com/","https://mail.google.com/","https://www.reddit.com/","https://open.spotify.com/"};
        for(int i=0;i<urls.Length;i++)
        {
            await Click("#shortcuts .quick:nth-child("+(i+1)+") .tile");
            Navigation("Icon "+(i+1),"navigate",urls[i]);
        }
        const string tile="#shortcuts .quick:first-child .tile";
        await Click("#shortcuts .caption");
        Navigation("Caption","navigate",urls[0]);
        await Click(tile,2);
        Navigation("Ctrl+click","backgroundLink",urls[0]);
        await Click(tile,0,"middle");
        Navigation("Middle click","backgroundLink",urls[0]);
        await Click(tile,8);
        Navigation("Shift+click","newlink",urls[0]);
        await Key(tile,"Enter",13);
        Navigation("Enter","navigate",urls[0]);
        await Key(tile," ",32);
        Navigation("Space","navigate",urls[0]);
        await Click("#shortcuts .edit");
        Check(messages.Count==0 && await page.ExecuteScriptAsync("pane==='shortcut'&&edit===0&&$('label').value==='GitHub'")=="true","Edit without navigation");
        await page.ExecuteScriptAsync("show('')");
        await Click("#shortcuts .added .tile");
        bool add=await page.ExecuteScriptAsync("pane==='shortcut'&&edit===-1&&$('label').value===''")=="true";
        Check(add,"Add icon");
        if(!add)return;
        await page.ExecuteScriptAsync("$('label').value='Demo';$('link').value='https://demo.test/'");
        await Click("#save");
        await Click("#shortcuts .quick:nth-child(6) .tile");
        Navigation("New shortcut","navigate","https://demo.test/");
        await page.ExecuteScriptAsync("edit=5;show('shortcut');$('label').value='Renamed'");
        Check(await page.ExecuteScriptAsync(@"(()=>{
            const original=Storage.prototype.setItem,name=prefs.profileName;
            Storage.prototype.setItem=()=>{throw Error('Quota')};
            try{
                saveLink();
                return pane==='shortcut'&&shortcuts[5][0]==='Demo'&&$('label').value==='Renamed'
                    &&!changePreferences({profileName:'Not saved'})&&prefs.profileName===name;
            }finally{Storage.prototype.setItem=original}
        })()")=="true","A failed save leaves the editor open and preferences intact");
        Check(await page.ExecuteScriptAsync(@"(()=>{
            save('shortcuts',shortcuts.slice().reverse());
            dispatchEvent(new StorageEvent('storage',{key:'shortcuts'}));
            saveLink();
            return shortcuts[0][0]==='Renamed'&&shortcuts[5][0]==='GitHub';
        })()")=="true","An edit follows its shortcut across a window reorder");
        Check(await page.ExecuteScriptAsync(@"(()=>{
            edit=0;show('shortcut');save('shortcuts',shortcuts.slice(1));
            dispatchEvent(new StorageEvent('storage',{key:'shortcuts'}));
            $('remove').click();
            return pane==='shortcut'&&$('error').textContent.includes('another window')
                &&shortcuts.length===5&&read('shortcuts',[]).length===5;
        })()")=="true","A stale remove cannot delete a different shortcut");
        Check(await page.ExecuteScriptAsync(@"(()=>{
            const data={history:Array.from({length:765},(_,n)=>({url:'https://example.test/'+n,title:'Example '+n,at:Date.now()-n})),
                bookmarks:[{url:'https://example.test/'},{url:'file:///ignored'}]};
            const a=mergeProfileData(data), b=mergeProfileData(data);
            show('history');
            const first=$('results').querySelectorAll('[data-visit]').length;
            $('more-results').click();
            const next=$('results').querySelectorAll('[data-visit]').length;
            $('filter').value='Example 759';$('filter').oninput();
            return a.pages===765 && a.links===1 && b.pages===0 && b.links===0 &&
                first===100 && next===200 && $('results').querySelectorAll('[data-visit]').length===1 &&
                forgetVisit(data.history[759].url) && read('importedHistory',[]).length===764;
        })()")=="true","Profile imports merge once, paginate, search older visits and remove imported pages");
        Check(await page.ExecuteScriptAsync(@"(()=>{
            prefs.saveHistory=false;historyLog=[];show('history');
            return $('results').textContent.includes('History is off');
        })()")=="true","An empty history with saving off explains how to enable it");
    }
}
