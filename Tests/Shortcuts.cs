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
    static readonly List<string> queries=new List<string>();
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
                        if(cmd=="webSuggest"){
                            queries.Add((string)data["value"]);
                            page.PostWebMessageAsJson(json.Serialize(new {kind="webSuggestions",id=data["id"],
                                index=data["index"],query=data["value"],words=new[]{"volcanic islands"}}));
                        }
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
        await Collections();
    }

    static async Task Collections()
    {
        Check(await page.ExecuteScriptAsync(@"(()=>{
            const html='<DL><p><DT><H3>References</H3><DL><p><DT><H3>Space</H3><DL><p>'+
                '<DT><A HREF=https://space.test/>Orbit</A></DL><p></DL><p></DL><p>';
            const rows=readProfileFile(html,false).links;
            if(rows[0]?.folder?.join('/')!=='References/Space')return false;
            const data=readProfileFile(JSON.stringify({format:'WebX',version:1,bookmarks:rows}),true);
            return data.links[0].folder.join('/')==='References/Space';
        })()")=="true","HTML and WebX backups retain nested bookmark folders");
        Check(await page.ExecuteScriptAsync(@"(()=>{
            show('bookmarks');$('folder-new').click();
            const form=$('folder-tools').querySelector('form');
            form.querySelector('input').value='Travel';
            form.requestSubmit();
            const source=$('results').querySelector('[data-visit]');
            const dest=$('results').querySelector('.folder-row');
            if(!source||!dest)return false;
            const dataTransfer=new DataTransfer();
            for(const [target,type] of [[source,'dragstart'],[dest,'dragover'],[dest,'drop']])
                target.dispatchEvent(new DragEvent(type,{bubbles:true,cancelable:true,dataTransfer}));
            $('results').querySelector('.folder-row').click();
            if(!document.querySelector('[data-rename]')||bookmarks[0].folder[0]!=='Travel')return false;
            document.querySelector('[data-rename]').click();
            document.querySelector('.bookmark-edit input').value='Revised';
            document.querySelector('.bookmark-edit').requestSubmit();
            return read('bookmarks')[0].folder[0]==='Travel'&&bookmarks[0].title==='Revised';
        })()")=="true","Dragging to a folder and editing its bookmark preserve the path");
        Check(await page.ExecuteScriptAsync(@"(()=>{
            prefs.saveHistory=true;
            active={id:7,url:'https://post.test/',title:'Article'};
            show('reading');document.querySelector('.reading-add').click();
            return readingRows().length===1 && !!document.querySelector('.reading-items progress');
        })()")=="true","Manually saved article");
        page.PostWebMessageAsJson(json.Serialize(new {kind="readingProgress",id=7,url="https://post.test/",percent=37}));
        await Task.Delay(150);
        Check(await page.ExecuteScriptAsync(@"(()=>{
            if(readingRows()[0].percent!==37||document.querySelector('.reading-items progress').value!==37)return false;
            active={id:8,url:'https://private.test/',hidden:true};
            trackReading();show('reading');
            return !readingSample&&!document.querySelector('.reading-items')&&readingRows().length===1;
        })()")=="true","Reading progress and private tab isolation");
        Check(await page.ExecuteScriptAsync(@"(()=>{
            active={id:9,url:'https://post.test/'};show('');
            historyLog=[{title:'Frequent',url:'https://frequent.test/article?private=1',visits:8}];
            const input=$('url');
            input.focus();input.value='freq';
            input.dispatchEvent(new InputEvent('input',{inputType:'insertText'}));
            return input.value==='frequent.test' && input.selectionStart===4 && input.selectionEnd===13;
        })()")=="true","Inline completion selects the host suffix without copying a path or query");
        const string typeQuery="(()=>{const bar=$('url');bar.value='volcanic';bar.dispatchEvent(new InputEvent('input',{inputType:'insertText'}))})()";
        await page.ExecuteScriptAsync("prefs.webSuggestions=false;"+typeQuery);
        await Task.Delay(500);
        await page.ExecuteScriptAsync("prefs.webSuggestions=true;active.hidden=true;"+typeQuery);
        await Task.Delay(500);
        Check(queries.Count==0,"No search provider requests by default or in a private tab");
        await page.ExecuteScriptAsync("active.hidden=false;"+typeQuery);
        await Task.Delay(650);
        Check(queries.SequenceEqual(new[]{"volcanic"})&&
            await page.ExecuteScriptAsync("$('address-results').textContent.includes('volcanic islands')")=="true",
            "An opted-in search suggestion reaches the address list");
    }
}
