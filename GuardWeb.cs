using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using WebContext=Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext;

namespace WebX
{
    sealed partial class Browser
    {
        sealed class PageFilter
        {
            public WebView2 View;
            public string Id,Url;
            public int Revision;
            public Task Pending;
            public GuardEngine.Page Rules;
        }

        static string RequestKind(WebContext context)
        {
            switch(context)
            {
                case WebContext.Image:return "image";
                case WebContext.Stylesheet:return "stylesheet";
                case WebContext.Script:return "script";
                case WebContext.Media:case WebContext.TextTrack:return "media";
                case WebContext.Font:return "font";
                case WebContext.XmlHttpRequest:case WebContext.Fetch:case WebContext.EventSource:return "xhr";
                case WebContext.Websocket:return "websocket";
                case WebContext.CspViolationReport:return "csp_report";
                case WebContext.Ping:return "ping";
                case WebContext.Document:return "document";
                default:return "other";
            }
        }

        static bool IsFrameRequest(CoreWebView2WebResourceRequest request)
        {
            var headers=request.Headers;
            if(!headers.Contains("Sec-Fetch-Dest"))return false;
            var destination=headers.GetHeader("Sec-Fetch-Dest");
            return destination=="iframe" || destination=="frame";
        }

        // Allow only same-resource query cleanup. Never forward a request
        // body, credentials or headers to another destination.
        internal static bool CanRewrite(string original,string replacement,string method)
        {
            if(replacement==null || method!="GET" || !Address.IsWeb(original) ||
                replacement.Length>=original.Length || original.Contains("#"))return false;
            int start=original.IndexOf('?');
            if(start<0)return false;
            if(replacement==original.Substring(0,start))return true;
            if(!replacement.StartsWith(original.Substring(0,start+1),StringComparison.Ordinal))return false;
            // Keep parameter values, ordering and duplicate keys intact.
            var keep=replacement.Substring(start+1).Split('&');
            int next=0;
            foreach(var part in original.Substring(start+1).Split('&'))
                if(part==keep[next] && ++next==keep.Length)return true;
            return false;
        }

        CoreWebView2WebResourceResponse LocalRedirect(string data)
        {
            if(String.IsNullOrEmpty(data)||!data.StartsWith("data:",StringComparison.OrdinalIgnoreCase))return null;
            int comma=data.IndexOf(',');
            if(comma<6 || comma>128)return null;
            var header=data.Substring(5,comma-5);
            var mime=header.Split(';')[0];
            if(!Regex.IsMatch(mime,@"^[\w.+-]+/[\w.+-]+$"))return null;
            try
            {
                var body=header.EndsWith(";base64",StringComparison.OrdinalIgnoreCase)
                    ? Convert.FromBase64String(data.Substring(comma+1))
                    : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(data.Substring(comma+1)));
                return env.CreateWebResourceResponse(new MemoryStream(body,false),200,"OK",
                    "Cache-Control: no-store\r\nAccess-Control-Allow-Origin: *\r\nContent-Type: "+mime+
                    "\r\nContent-Length: "+body.Length);
            }
            catch(FormatException){return null;}
        }

        // WebView2 has no NavigationStarting deferral. If a document arrives
        // while its early script is registering, wait before releasing it.
        static async void WaitForPageFilter(CoreWebView2Deferral deferral,Task ready)
        {
            try { await Task.WhenAny(ready,Task.Delay(1500)); }
            finally { try { deferral.Complete(); } catch(Exception){} }
        }

        bool FilterRequest(Tab tab,CoreWebView2WebResourceRequestedEventArgs e,string source)
        {
            var request=e.Request;
            string url=request.Uri;
            var kind=RequestKind(e.ResourceContext);
            if(kind=="document")
            {
                if(!IsFrameRequest(request))
                {
                    var pending=tab.Filter.Pending;
                    if(pending!=null && !pending.IsCompleted)WaitForPageFilter(e.GetDeferral(),pending);
                    return false; // Never replace a user navigation with an empty resource.
                }
                kind="subdocument";
            }
            var host=Protection.Host(source);
            if(!guard.Enabled(host,tab.Private))return false;
            var options=Options(host,tab.Private);
            GuardEngine.Decision match=null;
            if(options.ads!=0 && GuardEngine.Info.ok)
            {
                try { match=GuardEngine.Match(url,source,kind,request.Method); }
                catch(Exception) { /* A malformed result must never stop navigation. */ }
            }
            // YouTube gets first-party rule matching, including its player API
            // and video hosts. Only the broad fallback and query rewriting skip
            // signed playback URLs. Explicit engine blocks still take effect.
            if((match==null || !match.block) && YouTubePlayback(host,url,e.ResourceContext))return false;
            if(match!=null && match.exception && !match.block &&
                !MatchExtra(options,url,e.ResourceContext,host))
                return false;
            if((match==null||!match.block) && !ShouldFilter(tab,url,e.ResourceContext,source))
            {
                if(match!=null && CanRewrite(url,match.rewrite,request.Method))
                    try { request.Uri=match.rewrite; } catch(Exception) {}
                return false;
            }
            var redirect=match!=null && kind!="subdocument" ? LocalRedirect(match.redirect) : null;
            e.Response=redirect??env.CreateWebResourceResponse(null,403,"Blocked by WebX Guard",
                "Cache-Control: no-store\r\nContent-Length: 0");
            return true;
        }

        bool PageFiltering(Tab t,string url)
        {
            if(!GuardEngine.Info.ok || !Address.IsWeb(url))return false;
            var host=Protection.Host(url);
            var option=Options(host,t.Private);
            return guard.Enabled(host,t.Private) && option.ads!=0 && !option.scripts;
        }

        void QueuePageFilter(Tab tab,WebView2 view,string url)
        {
            tab.Filter.Pending=PreparePageFilter(tab,view,url);
        }
        async Task RefreshPageFilters(Tab owner)
        {
            var host=Protection.Host(owner.Url);
            // A YouTube exception also changes the allowed player origins on
            // other pages that can create an embedded player in this profile.
            bool playerOrigin=IsYouTubeHost(host);
            var pages=tabs.Where(p=>p.Private==owner.Private && p.Core!=null &&
                (playerOrigin || host==Protection.Host(p.Url))).ToArray();
            foreach(var tab in pages)
            {
                tab.Filter.Url=null;
                QueuePageFilter(tab,tab.View,tab.Url);
            }
            await Task.WhenAll(pages.Select(p=>p.Filter.Pending));
        }

        static readonly Lazy<string> cosmetics=new Lazy<string>(()=>{
            using(var reader=new StreamReader(Program.Asset("guard.cosmetics")))return reader.ReadToEnd();
        });

        async Task PreparePageFilter(Tab tab,WebView2 view,string url)
        {
            var slot=tab.Filter;
            if(slot.View==view && slot.Url==url && slot.Id!=null && PageFiltering(tab,url))return;
            int version=++slot.Revision;
            try
            {
                var core=view.CoreWebView2;
                string old=slot.View==view?slot.Id:null;
                bool applied=slot.View==view && slot.Rules!=null;
                slot.View=view;slot.Url=url;slot.Id=null;slot.Rules=null;
                if(old!=null)core.RemoveScriptToExecuteOnDocumentCreated(old);
                if(!PageFiltering(tab,url))
                {
                    if(!tab.Busy && applied)
                        await core.ExecuteScriptAsync("document.getElementById('webx-guard-style')?.dispatchEvent(new Event('webx-stop'))");
                    return;
                }
                var rules=GuardEngine.ForPage(url);
                if(rules==null)return;
                slot.Rules=rules;
                var doc=GuardEngine.Match(url,url,"document","GET");
                var policy=doc==null?"":doc.csp;
                var origin=PermissionOrigin(url);
                var body=rules.script;
                rules.script=null; // Only the selectors are needed after registration.
                if(!AllowSiteScriptlets(origin,Protection.Host(url)))body=null;
                if(String.IsNullOrEmpty(origin))return;
                // A registration survives navigation. Bind frame filters to
                // the embedder and keep general site rules in the top document.
                var script="(()=>{if(window!==top){\n"+PlayerScript(tab,origin)+"\nreturn;}"+
                    "if(location.origin!=="+json.Serialize(origin)+")return;\n";
                if(!String.IsNullOrEmpty(policy))
                    script+=@"const apply=()=>{if(!document.head)return false;const m=document.createElement('meta');
                        m.httpEquiv='Content-Security-Policy';m.content="+json.Serialize(policy)+@";
                        document.head.prepend(m);return true;};
                        if(!apply()){const pending=new MutationObserver(()=>{if(apply())pending.disconnect()});
                            pending.observe(document,{childList:true,subtree:true});}";
                if(!String.IsNullOrEmpty(body))
                    script+="\ntry{(()=>{const scriptletGlobals=Object.create(null);\n"+body+"\n})();}catch{}\n";
                script+="})();";
                var id=await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                if(view==tab.View && slot.Revision==version)slot.Id=id;
                else core.RemoveScriptToExecuteOnDocumentCreated(id);
            }
            catch(Exception){ /* A tab may be navigating or closing. */ }
        }

        // No WebMessage bridge or retained DOM data. Match a bounded sample
        // against the native generic index once at DOM ready and again on load.
        const string SampleSelectors=@"(()=>{
            const classes=new Set(),ids=new Set();
            let n=0;
            for(const node of document.getElementsByTagName('*')){
                if(++n>6000||classes.size+ids.size>2048)break;
                if(node.id&&node.id.length<=100)ids.add(node.id);
                for(const name of node.classList){
                    if(name.length<=100)classes.add(name);
                    if(classes.size>=2048)break;
                }
            }
            return [[...classes],[...ids]];
        })()";

        async void ApplyPageFilter(Tab tab,WebView2 view,ulong navigation)
        {
            var slot=tab.Filter;
            var rules=slot.Rules;
            if(rules==null || slot.View!=view || !PageFiltering(tab,tab.Url))return;
            var origin=PermissionOrigin(slot.Url);
            if(origin==null || origin!=PermissionOrigin(tab.Url))return;
            int version=slot.Revision;
            try
            {
                var core=view.CoreWebView2;
                string[] more=null;
                if(!rules.generichide)
                {
                    var sample=await core.ExecuteScriptAsync(SampleSelectors);
                    if(tab.View!=view||version!=slot.Revision||tab.Navigation!=navigation)return;
                    if(sample.Length<512000)
                    {
                        var items=json.Deserialize<string[][]>(sample);
                        if(items!=null && items.Length==2 && items.All(a=>a!=null && a.Length<=2100))
                            more=GuardEngine.Generic(items[0],items[1],rules.exceptions);
                    }
                }
                if((more==null || more.Length==0) && (rules.hide==null || rules.hide.Length==0) &&
                    (rules.procedural==null || rules.procedural.Length==0))return;
                string args=json.Serialize(new {origin,
                    hide=rules.hide,extra=more,actions=rules.procedural});
                await core.ExecuteScriptAsync(cosmetics.Value+"("+args+")");
            }
            catch(Exception) { /* Ignore a closed page or unusable selector sample. */ }
        }
    }
}
