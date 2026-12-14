using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        CancellationTokenSource extensionCheck;
        bool automaticExtensionCheck;

        // WebX windows use separate processes but share a regular profile.
        // Serialize installation, removal and enable/disable only during writes.
        static FileStream ExtensionChange()
        {
            Directory.CreateDirectory(ExtensionRoot);
            return new FileStream(Path.Combine(ExtensionRoot,"changes.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }

        bool CanCheckExtensions()
        {
            return RegularWindow() && extensionsReady && !finishing &&
                (!automaticExtensionCheck || (!full && !preferences.noExtensionUpdates));
        }

        async void CheckExtensionUpdates(string action,string requested)
        {
            if(action=="cancel")
            {
                if(extensionCheck!=null && automaticExtensionCheck)extensionCheck.Cancel();
                return;
            }
            if(action!="auto" && action!="check" && action!="review")return;
            if(extensionCheck!=null)return;
            automaticExtensionCheck=action=="auto";
            if(!CanCheckExtensions())
            {
                Send(new {kind="extensionCheck",action,paused=true});
                return;
            }
            if(!Directory.Exists(ExtensionRoot))
            {
                Send(new {kind="extensionCheck",action,checkedCount=0});
                return;
            }
            extensionCheck=new CancellationTokenSource();
            int checkedCount=0, updated=0, review=0, failed=0;
            bool paused=false;
            Send(new {kind="extensionCheck",action,busy=true});
            using(var temporary=new WebView2 {Visible=false,AllowExternalDrop=false})
            try
            {
                using(var gate=new FileStream(Path.Combine(ExtensionRoot,"updates.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                {
                    Controls.Add(temporary);
                    var options=env.CreateCoreWebView2ControllerOptions();
                    options.ProfileName="Browser";
                    await temporary.EnsureCoreWebView2Async(env,options);
                    var profile=temporary.CoreWebView2.Profile;
                    if(profile.IsInPrivateModeEnabled || profile.ProfileName!="Browser")throw new InvalidOperationException();
                    var installed=await profile.GetBrowserExtensionsAsync();
                    foreach(var item in installed.Where(ManagedExtension))
                    {
                        if(!CanCheckExtensions() || extensionCheck.IsCancellationRequested){paused=true;break;}
                        if(!item.IsEnabled || (action=="review" && item.Id!=requested))continue;
                        var previous=ExtensionPackage.Read(ExtensionRoot,item.Id);
                        if(!previous.store)continue;
                        checkedCount++;
                        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(extensionCheck.Token))
                        {
                            timeout.CancelAfter(TimeSpan.FromSeconds(90));
                            try
                            {
                                var result=await UpdateStoreExtension(profile,item.Id,previous,action=="review",timeout.Token);
                                if(result=="updated")updated++;
                                if(result=="review")review++;
                            }
                            catch(Exception)
                            {
                                if(!CanCheckExtensions() || extensionCheck.IsCancellationRequested){paused=true;break;}
                                failed++;
                            }
                        }
                    }
                }
            }
            catch(Exception) { failed++; }
            finally
            {
                extensionCheck.Dispose();
                extensionCheck=null;
                if(!IsDisposed && !finishing)
                {
                    Send(new {kind="extensionCheck",action,paused,checkedCount,updated,review,failed});
                    if(RegularWindow() && !extensionsBusy)Extensions("list",null,0,0,0);
                }
            }
        }

        string ClearWithdrawnReview(string id,ExtensionPackage.Pages previous)
        {
            if(!String.IsNullOrEmpty(previous.reviewVersion) && CanCheckExtensions())
            using(var change=ExtensionChange())
            {
                var live=ExtensionPackage.Read(ExtensionRoot,id);
                if(live.archive==previous.archive && live.reviewVersion==previous.reviewVersion)
                {
                    live.reviewVersion=null;
                    ExtensionPackage.Remember(ExtensionRoot,id,live);
                }
            }
            return "current";
        }

        async Task<string> UpdateStoreExtension(CoreWebView2Profile profile,string id,
            ExtensionPackage.Pages previous,bool review, CancellationToken token)
        {
            if(!previous.store || !Regex.IsMatch(previous.archive??"",@"\A[a-f0-9]{32}\z"))throw new InvalidDataException();
            string oldFolder=Path.Combine(ExtensionRoot,previous.archive);
            string path=Path.Combine(oldFolder,"manifest.json");
            if(new FileInfo(path).Length>1024*1024 || (File.GetAttributes(oldFolder)&FileAttributes.ReparsePoint)!=0 ||
                (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
            string oldManifest=ExtensionTarget.PublisherManifest(File.ReadAllText(path),previous.worker);
            // Re-stage older store copies once from the signed source if they
            // predate popup targeting or action-only worker support.
            bool migrate=String.IsNullOrEmpty(previous.popup) ? previous.targetVersion<2 : !previous.contextReady;
            var next=await ExtensionStore.Fetch(id,env.BrowserVersionString,ExtensionRoot,token,migrate?null:previous.version);
            if(next==null)return ClearWithdrawnReview(id,previous);
            bool keep=false;
            try
            {
                token.ThrowIfCancellationRequested();
                int version=ExtensionUpgrade.CompareVersion(next.Links.version,previous.version);
                if(version<0 || (version==0 && !migrate))return ClearWithdrawnReview(id,previous);
                bool needsReview=ExtensionUpgrade.NeedsReview(oldManifest,next.Manifest);
                if(!CanCheckExtensions())throw new OperationCanceledException();
                if(needsReview && review)
                {
                    string details=ExtensionSummary("Chrome Web Store · "+id,next);
                    if(!TrustExtension(details,true,true,true))
                        return "review";
                    needsReview=false;
                }
                if(!needsReview)ExtensionTarget.Prepare(next);
                next.Links.contextReady=true;
                next.Links.targetVersion=2;
                using(var change=ExtensionChange())
                {
                    // Never re-enable a disabled extension, undo removal or
                    // overwrite a manual install that happened during the fetch.
                    var installed=await profile.GetBrowserExtensionsAsync();
                    var live=ExtensionPackage.Read(ExtensionRoot,id);
                    token.ThrowIfCancellationRequested();
                    if(!CanCheckExtensions())throw new OperationCanceledException();
                    if(!installed.Any(x=>x.Id==id && x.IsEnabled) || !live.store || live.archive!=previous.archive)
                        return "changed";
                    if(needsReview)
                    {
                        live.reviewVersion=next.Links.version;
                        ExtensionPackage.Remember(ExtensionRoot,id,live);
                        return "review";
                    }
                    var added=await profile.AddBrowserExtensionAsync(next.Folder);
                    if(added.Id!=id)
                    {
                        await added.RemoveAsync();
                        throw new InvalidDataException();
                    }
                    keep=true;
                    Exception failure=null;
                    try
                    {
                        if(!added.IsEnabled)throw new InvalidOperationException();
                        ExtensionPackage.Remember(ExtensionRoot,id,next.Links);
                    }
                    catch(Exception error){failure=error;}
                    if(failure!=null)
                    {
                        // If metadata could not be committed, restore the last
                        // working copy before discarding the new directory.
                        await profile.AddBrowserExtensionAsync(oldFolder);
                        keep=false;
                        throw new IOException("Couldn’t save the extension update.",failure);
                    }
                    return "updated";
                }
            }
            finally { if(!keep)ExtensionPackage.DeleteCopy(ExtensionRoot,next.Links); }
        }
    }
}
