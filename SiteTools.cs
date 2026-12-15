using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        readonly Dictionary<string,int> privateZoom = new Dictionary<string,int>();
        static readonly object zoomLock = new object();
        static Dictionary<string,int> siteZoom;
        static string ZoomFile { get { return Path.Combine(Program.Data,"site-zoom.dat"); } }

        Dictionary<string,int> SiteZoom(Tab tab)
        {
            if(tab.Private)return privateZoom;
            if(siteZoom==null)
            {
                try
                {
                    if(!preferences.noHistory && File.Exists(ZoomFile) && new FileInfo(ZoomFile).Length<262144)
                    {
                        var decrypted=ProtectedData.Unprotect(File.ReadAllBytes(ZoomFile),null,DataProtectionScope.CurrentUser);
                        siteZoom=json.Deserialize<Dictionary<string,int>>(Encoding.UTF8.GetString(decrypted));
                    }
                }
                catch(Exception) { /* A missing or unreadable preference uses the default. */ }
                if(siteZoom==null)siteZoom=new Dictionary<string,int>();
            }
            return siteZoom;
        }

        void ClearSiteZoom()
        {
            lock(zoomLock) { siteZoom=null; TryDelete(ZoomFile); }
        }

        void ApplySiteZoom(Tab tab)
        {
            if(tab.Core==null || tab.Sleeping)return;
            int scale=preferences.pageZoom;
            string origin=PermissionOrigin(tab.Url);
            int item;
            lock(zoomLock)
                if(origin!=null && SiteZoom(tab).TryGetValue(origin,out item) && item>=30 && item<=400)scale=item;
            tab.View.ZoomFactor=scale/100.0;
        }

        void SaveSiteZoom(Tab tab,int value)
        {
            string origin=PermissionOrigin(tab.Url);
            if(origin==null || (!tab.Private && preferences.noHistory))return;
            lock(zoomLock)
            {
                var map=SiteZoom(tab);
                if(value==preferences.pageZoom)map.Remove(origin);
                else
                {
                    if(map.Count>=256 && !map.ContainsKey(origin))map.Remove(map.Keys.First());
                    map[origin]=value;
                }
                if(!tab.Private)
                {
                    string tmp=ZoomFile+"."+Guid.NewGuid().ToString("N");
                    try
                    {
                        byte[] data=ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(map)),null,DataProtectionScope.CurrentUser);
                        File.WriteAllBytes(tmp,data);
                        if(File.Exists(ZoomFile))File.Replace(tmp,ZoomFile,null);else File.Move(tmp,ZoomFile);
                    }
                    catch(Exception){ TryDelete(tmp); Notify("Couldn’t save this zoom level."); }
                }
            }
            foreach(var other in tabs)
                if(other!=tab && other.Private==tab.Private && PermissionOrigin(other.Url)==origin)ApplySiteZoom(other);
        }

        async void ReadPageColor(Tab tab)
        {
            tab.Accent=null;
            if(!preferences.siteTheme || tab.Core==null || tab.Sleeping || tab.Busy)return;
            var view=tab.View;
            var navigation=tab.Navigation;
            try
            {
                var raw=await tab.Core.ExecuteScriptAsync(
                    "document.querySelector('meta[name=theme-color]')?.content?.trim().slice(0,8)");
                if(WindowEnding || tab.View!=view || tab.Navigation!=navigation || !preferences.siteTheme)return;
                string color=json.Deserialize<string>(raw);
                if(Regex.IsMatch(color??"", @"\A#[0-9a-fA-F]{6}\z")) { tab.Accent=color; dirty=true; }
            }
            catch(Exception) { /* The theme is optional. */ }
        }

        void ShowLoadFailure(Tab tab,CoreWebView2WebErrorStatus status)
        {
            switch(status.ToString())
            {
                case "HostNameNotResolved":tab.ErrorText="The website address couldn’t be found. Check the spelling or your connection.";break;
                case "Timeout":tab.ErrorText="The website took too long to respond.";break;
                case "CannotConnect":
                case "Disconnected":
                case "ServerUnreachable":
                case "ConnectionAborted":
                case "ConnectionReset":
                case "ConnectionFailed":
                    tab.ErrorText="WebX couldn’t reach this website. Check your connection and try again.";break;
                // Keep runtime certificate warnings, download responses and
                // user-cancelled navigations under the runtime's own control.
                default:return;
            }
            if(full && tab==active)SetFullscreen(false,true);
            if(sideTab==tab || active==tab)EndSplit();
            LayoutContent();
        }

        sealed class OriginUsage { public double usage {get;set;} }
        sealed class CertificateList { public string[] tableNames {get;set;} }

        async Task InspectSite(Tab tab,Command command)
        {
            var page=tab.Core;
            var origin=PermissionOrigin(tab.Url);
            var navigation=tab.Navigation;
            Func<bool> current=()=>ready && !WindowEnding && active==tab && tab.Core==page &&
                tab.Navigation==navigation && !tab.Busy && origin==command.url && origin==PermissionOrigin(page.Source);
            if(page==null || origin==null || !current())return;
            var args=json.Serialize(new {origin});
            if(command.field=="clearOrigin")
            {
                await page.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",json.Serialize(new {
                    origin,storageTypes="cookies,local_storage,indexeddb,service_workers,cache_storage,file_systems"
                }));
                if(!current())return;
                Notify("Cleared site storage. Reload to refresh this page.");
            }
            double usage=-1;
            int cookies=-1;
            string issuer=null, subject=null, expiry=null, fingerprint=null;
            try
            {
                var info=json.Deserialize<OriginUsage>(await page.CallDevToolsProtocolMethodAsync("Storage.getUsageAndQuota",args));
                usage=info.usage;
            }catch(Exception){}
            if(!current())return;
            try { cookies=(await page.CookieManager.GetCookiesAsync(origin+"/")).Count; }catch(Exception){}
            if(!current())return;
            if(origin.StartsWith("https://",StringComparison.Ordinal) && tab.ErrorText==null)
            {
                try
                {
                    var chain=json.Deserialize<CertificateList>(await page.CallDevToolsProtocolMethodAsync("Network.getCertificate",args));
                    if(chain.tableNames!=null && chain.tableNames.Length>0)
                    using(var cert=new X509Certificate2(Convert.FromBase64String(chain.tableNames[0])))
                    using(var sha=SHA256.Create())
                    {
                        subject=cert.GetNameInfo(X509NameType.SimpleName,false);
                        issuer=cert.GetNameInfo(X509NameType.SimpleName,true);
                        expiry=cert.NotAfter.ToString("d");
                        fingerprint=BitConverter.ToString(sha.ComputeHash(cert.RawData)).Replace("-",":");
                    }
                }catch(Exception){ /* No certificate is available for some cached pages. */ }
            }
            if(current())Send(new {kind="connection",id=tab.Id,origin,usage,cookies,issuer,subject,expiry,fingerprint});
        }
    }
}
