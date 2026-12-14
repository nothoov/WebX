using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace WebX
{
    sealed partial class Browser
    {
        CancellationTokenSource linkChecks;
        int linkCheckId;
        void CancelLinkChecks(int? index=null)
        {
            if(index.HasValue && index.Value!=linkCheckId)return;
            if(linkChecks!=null)linkChecks.Cancel();
            reviewedShares.Clear();
            reviewOwner=null;
        }

        // Direct file checks use HEAD without page cookies. GoFile shares
        // follow a separate review path in a disposable guest page.
        sealed class LinkResult
        {
            public string state="unknown";
            public long size=-1;
            public ShareItem[] files;
        }
        static async Task<LinkResult> CheckDownloadLink(string link,CancellationToken cancellation)
        {
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(8000);
                var token=timeout.Token;
                try
                {
                    Uri url;
                    if(!Uri.TryCreate(link,UriKind.Absolute,out url))return new LinkResult{state="skipped"};
                    for(int i=0;i<=5;i++)
                    {
                        if(!ValidDirectUri(url) || url.IsLoopback || !url.IsDefaultPort)
                            return new LinkResult{state="skipped"};
                        token.ThrowIfCancellationRequested();
                        var dns=Dns.GetHostAddressesAsync(url.IdnHost);
                        if(await Task.WhenAny(dns,Task.Delay(-1,token))!=dns)return new LinkResult();
                        var addresses=await dns;
                        if(addresses.Length==0 || addresses.Any(ip=>!PublicAddress(ip)))
                            return new LinkResult{state="skipped"};
                        token.ThrowIfCancellationRequested();
                        var request=DirectRequest(url,1);
                        request.Method="HEAD";
                        using(token.Register(request.Abort))
                        using(var response=(HttpWebResponse)await request.GetResponseAsync())
                        {
                            int status=(int)response.StatusCode;
                            if(status>=300 && status<400)
                            {
                                Uri next;
                                if(!Uri.TryCreate(url,response.Headers["Location"],out next) ||
                                    (url.Scheme=="https" && next.Scheme!="https"))return new LinkResult{state="skipped"};
                                url=next;
                                continue;
                            }
                            if(status!=200)return new LinkResult();
                            if((response.ContentType??"").StartsWith("text/html",StringComparison.OrdinalIgnoreCase) &&
                                !(response.Headers["Content-Disposition"]??"").TrimStart().StartsWith("attachment",StringComparison.OrdinalIgnoreCase))
                                return new LinkResult{state="page"};
                            return new LinkResult{state="available",size=response.ContentLength};
                        }
                    }
                }
                catch(WebException e)
                {
                    using(var response=e.Response as HttpWebResponse)
                    {
                        if(response!=null && ((int)response.StatusCode==404 || (int)response.StatusCode==410))
                            return new LinkResult{state="missing"};
                    }
                }
                catch(Exception) { /* Timeouts, name resolution, unsupported HEAD and access restrictions are inconclusive. */ }
                return new LinkResult();
            }
        }
        async Task CheckDownloadLinks(Tab tab,Command command)
        {
            var links=command.links;
            if(links==null || links.Length==0 || links.Length>50 || links.Any(s=>s==null || s.Length>8192)
                || links.Sum(s=>s.Length)>65536)return;
            CancelLinkChecks();
            using(var checks=new CancellationTokenSource())
            {
                linkChecks=checks;
                linkCheckId=command.index;
                reviewOwner=tab;
                try
                {
                    // Keep requests bounded and update individual rows as soon as they finish.
                    int next=0;
                    Func<Task> worker=async ()=>{
                        while(next<links.Length && !checks.IsCancellationRequested && active==tab && !IsDisposed)
                        {
                            int pos=next++;
                            Uri original;
                            var page=Uri.TryCreate(links[pos],UriKind.Absolute,out original)?GoFilePage(original):null;
                            var result=page==null?await CheckDownloadLink(links[pos],checks.Token):
                                await ReadGoFileShare(page,tab.Private,checks.Token);
                            if(!IsDisposed && !checks.IsCancellationRequested && active==tab)
                            {
                                if(result.files!=null)foreach(var item in result.files)
                                    reviewedShares[page.AbsoluteUri+FileMarker+item.id]=item;
                                Send(new {kind="linkResult",id=tab.Id,index=command.index,pos,result});
                            }
                        }
                    };
                    await Task.WhenAll(Enumerable.Range(0,3).Select(i=>worker()));
                }
                finally { if(linkChecks==checks)linkChecks=null; }
            }
        }

        // Run only for the user's Find file links action. No network requests, player
        // inspection or page-to-host bridge. The page's answers are untrusted data.
        async Task FindFileLinks(Tab tab,int request)
        {
            if(tab!=active || tab.Core==null)return;
            var page=tab.Core;
            var navigation=tab.Navigation;
            const string find=@"(()=>{
                const found=new Set(), links=document.links;
                let length=0;
                for(let i=0;i<Math.min(links.length,8000);i++){
                    const a=links[i];
                    if(!a.getAttribute('href'))continue;
                    let u;
                    try{u=new URL(a.href)}catch{continue}
                    if(!/^https?:$/.test(u.protocol)||u.username||u.password)continue;
                    const share=/^(?:www\.)?gofile\.io$/i.test(u.host)&&/^\/d\/[a-z0-9-]{6,36}\/?$/i.test(u.pathname);
                    if(!share&&!a.hasAttribute('download')&&!/\.(?:zip|7z|rar|tar|gz|bz2|xz|iso|exe|msi|apk|dmg|deb|rpm|pdf|epub|docx?|xlsx?|pptx?|odt|rtf|txt|csv|json|xml|md|png|webp|gif|jpe?g|avif|svg|ico|bmp|mp3|wav|flac|ogg|m4a|webm|mkv|mov|mp4|avi|srt|vtt)$/i.test(u.pathname))continue;
                    u.hash='';
                    const url=u.href;
                    if(url.length>4096||found.has(url))continue;
                    if(length+url.length+1>64000||found.size>=200)break;
                    length+=url.length+1;
                    found.add(url);
                }
                return [...found];
            })()";
            string[] links=null;
            try {
                var data=await page.ExecuteScriptAsync(find);
                if(data!=null && data.Length<150000) {
                    var raw=json.Deserialize<string[]>(data);
                    if(raw!=null)links=raw.Take(200).Where(u=>u!=null && u.Length<=4096 && Address.IsWeb(u))
                        .Distinct(StringComparer.Ordinal).ToArray();
                }
            } catch(Exception) { /* Page closed, blocked scripts or invalid results. */ }
            if(IsDisposed || active!=tab)return;
            if(tab.Core!=page || navigation!=tab.Navigation)links=null;
            Send(new {kind="fileLinks",id=tab.Id,index=request,links});
        }
    }
}
