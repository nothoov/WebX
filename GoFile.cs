using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        // A /d/ code identifies a web page. Only offer files actually shown on
        // that page. No credentials, API tokens or temporary file URLs are read.
        static Uri GoFilePage(Uri link)
        {
            if(!ValidDirectUri(link) || !link.IsDefaultPort ||
                (link.IdnHost!="gofile.io" && link.IdnHost!="www.gofile.io"))return null;
            var match=Regex.Match(link.AbsolutePath,@"^/[dD]/([A-Za-z0-9]{6,8}|[a-fA-F0-9-]{36})/?$");
            if(!match.Success)return null;
            string code=match.Groups[1].Value;
            Guid value;
            if(code.Length==36 && !Guid.TryParseExact(code,"D",out value))return null;
            return new Uri("https://gofile.io/d/"+code);
        }
        static bool GoFileAttachment(Uri link,string id)
        {
            if(String.IsNullOrEmpty(id) || !ValidDirectUri(link) || link.Scheme!="https" || !link.IsDefaultPort ||
                !link.IdnHost.EndsWith(".gofile.io",StringComparison.Ordinal))return false;
            return link.AbsolutePath.StartsWith("/download/web/"+id+"/",StringComparison.OrdinalIgnoreCase);
        }
        sealed class ShareItem
        {
            public string id { get;set; }
            public string name { get;set; }
            public string displaySize { get;set; }
        }
        const string FileMarker="#webx-file=";
        const string GoFilePageScript=@"(()=>{
            const files=[];
            for(const row of document.querySelectorAll('[data-type=file][data-id]')){
                const title=row.querySelector('button[data-action=open-file]');
                const button=row.querySelector('button[data-action=download]');
                if(!title||!button||button.disabled||!row.getClientRects().length)continue;
                const name=title.innerText.trim().split(/\r?\n/)[0].trim();
                const size=(row.innerText.match(/\b\d+(?:[.,]\d+)?\s*(?:[KMGTPE]i?)?B\b/gi)||[]).pop();
                if(!name||name.length>512||row.dataset.id.length!==36)continue;
                files.push({id:row.dataset.id,name,displaySize:size||''});
                if(files.length>=100)break;
            }
            return files;
        })()";
        readonly Dictionary<string,ShareItem> reviewedShares=new Dictionary<string,ShareItem>(StringComparer.Ordinal);
        Tab reviewOwner;
        readonly SemaphoreSlim shareReader=new SemaphoreSlim(1,1);
        partial void ConfigureGoFileView(CoreWebView2 core);

        sealed class GoFileView : IDisposable
        {
            public CoreWebView2Controller Controller;
            public CoreWebView2 Core { get { return Controller.CoreWebView2; } }
            public string Selected;
            public readonly TaskCompletionSource<bool> Started=new TaskCompletionSource<bool>();
            public Action<CoreWebView2DownloadStartingEventArgs> Accept;
            public void Dispose()
            {
                Accept=null;
                try { if(Controller!=null)Controller.Close(); } catch(Exception) {}
                Controller=null;
            }
        }

        async Task<ShareItem[]> LoadShare(GoFileView view,Uri page,bool hidden,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var options=env.CreateCoreWebView2ControllerOptions();
            options.ProfileName=hidden?"PrivateShares":"GuestShares";
            options.IsInPrivateModeEnabled=true;
            view.Controller=await env.CreateCoreWebView2ControllerAsync(Handle,options);
            token.ThrowIfCancellationRequested();
            view.Controller.IsVisible=false;
            view.Controller.Bounds=new Rectangle(0,0,1250,800);
            var core=view.Core;
            if(!core.Profile.IsInPrivateModeEnabled)throw new InvalidOperationException();
            core.IsMuted=true;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.IsWebMessageEnabled=false;
            core.Settings.AreDefaultScriptDialogsEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false;
            core.Settings.IsPasswordAutosaveEnabled=false;
            core.NewWindowRequested+=(s,e)=>e.Handled=true;
            core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
            core.PermissionRequested+=(s,e)=>{e.SavesInProfile=false;e.State=CoreWebView2PermissionState.Deny;};
            core.NavigationStarting+=(s,e)=>{
                Uri target;
                if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out target) ||
                   (target!=page && !GoFileAttachment(target,view.Selected)))e.Cancel=true;
            };
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested+=(s,e)=>{
                Uri u;
                if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out u) ||
                    !(ValidDirectUri(u) && u.Scheme=="https" && u.IsDefaultPort &&
                       (u.Host=="gofile.io" || u.Host=="api.gofile.io") &&
                       !u.AbsolutePath.StartsWith("/download/",StringComparison.OrdinalIgnoreCase) &&
                       e.ResourceContext!=CoreWebView2WebResourceContext.Media &&
                       e.ResourceContext!=CoreWebView2WebResourceContext.Image) &&
                    !GoFileAttachment(u,view.Selected))
                    e.Response=env.CreateWebResourceResponse(null,403,"Blocked","Content-Length: 0");
            };
            core.DownloadStarting+=(s,e)=>{
                Uri target;
                if(view.Accept==null || !Uri.TryCreate(e.DownloadOperation.Uri,UriKind.Absolute,out target)
                    || !GoFileAttachment(target,view.Selected)){e.Cancel=true;return;}
                try
                {
                    var accept=view.Accept;
                    view.Accept=null;
                    accept(e);
                    view.Started.TrySetResult(!e.Cancel);
                }
                catch(Exception){e.Cancel=true;view.Started.TrySetResult(false);}
            };
            ConfigureGoFileView(core);
            core.Navigate(page.AbsoluteUri);
            for(int attempt=0;attempt<48;attempt++)
            {
                await Task.Delay(250,token);
                if(core.Source!=page.AbsoluteUri)continue;
                var data=await core.ExecuteScriptAsync(GoFilePageScript);
                if(data==null || data.Length>180000 || core.Source!=page.AbsoluteUri)break;
                var rows=json.Deserialize<ShareItem[]>(data);
                if(rows==null || rows.Length==0)continue;
                var seen=new HashSet<string>();
                var list=new List<ShareItem>();
                foreach(var row in rows.Take(100))
                {
                    Guid id;
                    if(row==null || !Guid.TryParseExact(row.id,"D",out id) || !seen.Add(id.ToString()) ||
                        String.IsNullOrWhiteSpace(row.name) || row.name.Length>512)continue;
                    row.id=id.ToString();
                    row.name=new string(row.name.Where(c=>!Char.IsControl(c)).ToArray());
                    if(!Regex.IsMatch(row.displaySize??"",@"^\d{1,10}(?:[.,]\d{1,4})? *[KMGTPE]?i?B$",RegexOptions.IgnoreCase))
                        row.displaySize="";
                    list.Add(row);
                }
                return list.ToArray();
            }
            return new ShareItem[0];
        }

        async Task<LinkResult> ReadGoFileShare(Uri page,bool hidden,CancellationToken token)
        {
            var result=new LinkResult {state="share",files=new ShareItem[0]};
            if(page==null || GoFilePage(page)!=page)return result;
            try
            {
                await shareReader.WaitAsync(token);
                try
                {
                    using(var view=new GoFileView())result.files=await LoadShare(view,page,hidden,token);
                }
                finally {shareReader.Release();}
            }
            catch(Exception) { /* Offer Open page for restricted, expired or changed shares. */ }
            return result;
        }

        // Start is a separate user action. Reload the guest page, match both
        // file identity and name, and let the website initiate its own download.
        async void StartShare(Transfer file)
        {
            var data=file.Direct;
            var stop=new CancellationTokenSource();
            data.Stop=stop;
            file.Status="running";file.Detail="";file.Bytes=0;file.Total=-1;
            var view=new GoFileView();
            transferTimer.Start();
            try
            {
                var page=GoFilePage(data.Link);
                var rows=await LoadShare(view,page,file.Private,stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                var row=rows.SingleOrDefault(r=>r.id==data.ShareId && DownloadSafety.SafeName(r.name)==data.Name);
                if(row==null || view.Core.Source!=page.AbsoluteUri)throw new InvalidDataException();
                view.Selected=row.id;
                view.Accept=e=>{
                    if(stop.IsCancellationRequested || !file.Pending || IsDisposed || File.Exists(data.Partial) ||
                        !Directory.Exists(data.Folder)){e.Cancel=true;return;}
                    e.ResultFilePath=data.Partial;
                    e.Handled=true;
                    e.DownloadOperation.StateChanged+=TransferChanged;
                    file.Operation=e.DownloadOperation;
                    file.ShareView=view;
                };
                // Only the validated UUID is interpolated, never a server-supplied file name.
                var script=@"(()=>{const el=document.querySelector('[data-type=file][data-id="""+row.id+@"""] button[data-action=download]');
                    if(!el||el.disabled)return false;
                    el.click();return true;})()";
                // Navigation can interrupt the script before it returns a value.
                // In that case wait for the validated DownloadStarting event.
                var clicked=await view.Core.ExecuteScriptAsync(script);
                if(clicked=="false" && file.Operation==null)throw new InvalidDataException();
                if(await Task.WhenAny(view.Started.Task,Task.Delay(15000,stop.Token))!=view.Started.Task ||
                    !await view.Started.Task)throw new InvalidDataException();
            }
            catch(Exception)
            {
                if(!stop.IsCancellationRequested && file.Operation==null && file.Pending)
                {
                    file.Status="failed";
                    file.Detail="GoFile couldn’t start this file. Review the share or open its page.";
                }
            }
            finally
            {
                view.Accept=null;
                if(file.ShareView!=view)view.Dispose();
                data.Stop=null;
                stop.Dispose();
                if(!IsDisposed && !Disposing && transfers.Contains(file))RefreshDownloads();
            }
        }
    }
}
