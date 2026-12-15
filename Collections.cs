using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace WebX
{
    sealed partial class Browser
    {
        // A saved page is sampled only while selected. No page can send a
        // privileged reading-list command, and private tabs never participate.
        async Task ReadProgress(Tab t,Command c)
        {
            if (privateWindow || t!=active || t.Private || preferences.noHistory ||
                t.Core==null || t.Busy || t.Url!=c.url || !Address.IsWeb(c.url)) return;
            var page=t.Core;
            var navigation=t.Navigation;
            string seek=c.field=="resume" && c.index>0 && c.index<100 ?
                "el.scrollTop=extent*"+c.index.ToString(CultureInfo.InvariantCulture)+"/100;" : "";
            try
            {
                var result=await page.ExecuteScriptAsync(
                    "(()=>{const el=document.querySelector('[data-webx-reader]')?.shadowRoot?.querySelector('dialog[open]')||document.scrollingElement;" +
                    "if(!el)return -1;const extent=el.scrollHeight-el.clientHeight;if(extent<=0)return -1;"+
                    seek+"return Math.min(100,Math.round(100*el.scrollTop/extent))})()");
                int percent;
                if (!Int32.TryParse(result,out percent) || percent<0 || percent>100 ||
                    !ready || WindowEnding || t!=active || t.Core!=page || t.Navigation!=navigation ||
                    t.Url!=c.url || preferences.noHistory) return;
                Send(new {kind="readingProgress",id=t.Id,url=c.url,percent});
            }
            catch (Exception) { /* The page can navigate or be suspended during a sample. */ }
        }

        static readonly Lazy<HttpClient> suggestionClient=new Lazy<HttpClient>(()=>
            new HttpClient(new HttpClientHandler {UseCookies=false,AllowAutoRedirect=false}) {
                Timeout=TimeSpan.FromSeconds(3),MaxResponseContentBufferSize=32768
            });
        CancellationTokenSource suggestionQuery;

        static bool Suggestible(string value)
        {
            return value!=null && value.Length>=3 && value.Length<=100 &&
                Regex.IsMatch(value,@"\A[\p{L}][\p{L}\p{M}\p{N} '\-]*\z") &&
                !Regex.IsMatch(value,@"\d{6}|^(?:localhost|intranet|https?|ftp|file|webx)$",RegexOptions.IgnoreCase);
        }

        async Task WebSuggest(Tab t,Command c)
        {
            if (suggestionQuery!=null)suggestionQuery.Cancel();
            if (privateWindow || t!=active || t.Private || !preferences.webSuggestions ||
                c.id!=t.Id || !Suggestible(c.value)) return;
            var request=new CancellationTokenSource();
            suggestionQuery=request;
            try
            {
                string endpoint="https://duckduckgo.com/ac/?type=list&q="+Uri.EscapeDataString(c.value);
                using (var response=await suggestionClient.Value.GetAsync(endpoint,request.Token))
                {
                    if (!response.IsSuccessStatusCode) return;
                    var payload=await response.Content.ReadAsStringAsync();
                    var list=new JavaScriptSerializer {MaxJsonLength=32768,RecursionLimit=5}.DeserializeObject(payload) as object[];
                    if (list==null || list.Length<2 || !String.Equals(list[0] as string,c.value,StringComparison.OrdinalIgnoreCase)) return;
                    var items=list[1] as object[];
                    if (items==null || request.IsCancellationRequested || !ready || WindowEnding ||
                        !preferences.webSuggestions || t!=active || t.Private) return;
                    // Treat results as plain search terms. Reject hostnames,
                    // paths, control characters and explicit site shortcuts.
                    var words=items.OfType<string>().Where(Suggestible).Where(q=>!q.Equals(c.value,StringComparison.OrdinalIgnoreCase))
                        .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
                    Send(new {kind="webSuggestions",id=t.Id,index=c.index,query=c.value,words});
                }
            }
            catch (Exception) { /* Local suggestions remain usable offline. */ }
            finally
            {
                if(suggestionQuery==request)suggestionQuery=null;
                request.Dispose();
            }
        }
    }
}
