using System;
using System.Linq;
using System.Threading.Tasks;

namespace WebX
{
    sealed partial class Browser
    {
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
                    if(!a.hasAttribute('download')&&!/\.(?:zip|7z|rar|tar|gz|bz2|xz|iso|exe|msi|apk|dmg|deb|rpm|pdf|epub|docx?|xlsx?|pptx?|odt|rtf|txt|csv|json|xml|md|png|webp|gif|jpe?g|avif|svg|ico|bmp|mp3|wav|flac|ogg|m4a|webm|mkv|mov|mp4|avi|srt|vtt)$/i.test(u.pathname))continue;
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
