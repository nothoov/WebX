using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    internal static class ExtensionTarget
    {
        static readonly Lazy<string> Script = new Lazy<string>(() => {
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("extension.target")))
                return reader.ReadToEnd();
        });

        const string ActionPage="webx-action.html";

        internal static async Task Bind(CoreWebView2 site,CoreWebView2 popup,string id,bool action=false)
        {
            if(!Regex.IsMatch(id,@"\A[a-p]{32}\z") || site.Profile.IsInPrivateModeEnabled ||
                site.Profile.ProfileName!="Browser" || popup.Profile.ProfileName!="Browser" ||
                popup.Profile.IsInPrivateModeEnabled) throw new InvalidOperationException();
            // WebView2 gives every controller its own extension window ID.
            // Capture the controller selected when the user clicked the icon.
            var json=new JavaScriptSerializer();
            var result=await site.CallDevToolsProtocolMethodAsync("Browser.getWindowForTarget","{}");
            var target=json.Deserialize<Dictionary<string,object>>(result);
            int window=(int)target["windowId"];
            if(window<0) throw new InvalidOperationException();
            await popup.AddScriptToExecuteOnDocumentCreatedAsync(Script.Value
                .Replace("/*window*/null",json.Serialize(window))
                .Replace("/*extension*/null",json.Serialize(id))
                .Replace("/*action*/false",action?"true":"false"));
        }

        // A disposable regular-profile view wakes the extension's own worker.
        // No website script, host messaging or temporary host permission.
        internal static async Task<string> Click(CoreWebView2 site,CoreWebView2 page,string id)
        {
            const string failed="WebX couldn’t run this extension’s toolbar action.";
            const string changed="The page changed. Click the extension again.";
            if(site==null || page==null || site==page || page.Settings.IsWebMessageEnabled ||
                page.Settings.AreHostObjectsAllowed)throw new InvalidOperationException();
            Uri source;
            if(!Uri.TryCreate(site.Source,UriKind.Absolute,out source) ||
                (source.Scheme!="http" && source.Scheme!="https"))return "Open a website first.";
            var url=ExtensionPackage.PageUrl(id,ActionPage);
            var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action cancel=()=>{
                result.TrySetResult(changed);
                loaded.TrySetResult(false);
            };
            EventHandler<CoreWebView2NavigationStartingEventArgs> leaving=(s,e)=>cancel();
            EventHandler<CoreWebView2SourceChangedEventArgs> sourceChanged=(s,e)=>cancel();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> ready=(s,e)=>loaded.TrySetResult(e.IsSuccess);
            EventHandler<object> title=(s,e)=>{
                if(page.Source!=url)return;
                switch(page.DocumentTitle)
                {
                    case "done": result.TrySetResult(""); break;
                    case "disabled": result.TrySetResult("This extension is disabled for this page."); break;
                    case "missing": result.TrySetResult("This extension has no supported toolbar action."); break;
                    case "failed": result.TrySetResult(failed); break;
                }
            };
            site.NavigationStarting+=leaving;
            site.SourceChanged+=sourceChanged;
            page.NavigationCompleted+=ready;
            page.DocumentTitleChanged+=title;
            try
            {
                await Bind(site,page,id,true);
                if(result.Task.IsCompleted || site.Source!=source.OriginalString)return changed;
                page.Navigate(url);
                var timeout=Task.Delay(8000);
                if(await Task.WhenAny(loaded.Task,timeout)!=loaded.Task || !await loaded.Task ||
                    page.Source!=url || result.Task.IsCompleted || site.Source!=source.OriginalString)
                    return result.Task.IsCompleted ? changed : failed;
                // Explicitly start once. Reloading the hidden page does not click again.
                await page.ExecuteScriptAsync("window.webxRunAction()");
                return await Task.WhenAny(result.Task,timeout)==result.Task ? await result.Task : failed;
            }
            finally
            {
                site.NavigationStarting-=leaving;
                site.SourceChanged-=sourceChanged;
                page.NavigationCompleted-=ready;
                page.DocumentTitleChanged-=title;
            }
        }

        // Only stage files in WebX's own freshly extracted copy. Keep the
        // original worker file and its relative import base intact.
        internal static void Prepare(ExtensionPackage package)
        {
            if(package.Links.archive==null)return;
            var json=new JavaScriptSerializer();
            var data=json.Deserialize<Dictionary<string,object>>(package.Manifest);
            object value;
            bool action=String.IsNullOrEmpty(package.Links.popup);
            if(action && (!data.TryGetValue("manifest_version",out value) || !Object.Equals(value,3) ||
                !data.TryGetValue("action",out value) || !(value is Dictionary<string,object>) ||
                File.Exists(Path.Combine(package.Folder,ActionPage)) || Directory.Exists(Path.Combine(package.Folder,ActionPage))))return;
            if(!data.TryGetValue("background",out value))return;
            var bg=value as Dictionary<string,object>;
            if(bg==null || !bg.TryGetValue("service_worker",out value))return;
            var worker=value as string;
            if(worker==null || !Regex.IsMatch(worker,@"\A/?(?:[a-zA-Z0-9_@-][a-zA-Z0-9_@.-]*/)*[a-zA-Z0-9_@.-]+\.m?js\z"))return;
            string relative=worker.TrimStart('/');
            string folder=Path.GetDirectoryName(Path.Combine(package.Folder,relative));
            string file=Path.GetFileName(relative);
            const string context="webx-tab-context.js", entry="webx-worker-entry.js";
            if(!File.Exists(Path.Combine(folder,file)) || File.Exists(Path.Combine(folder,context)) ||
                File.Exists(Path.Combine(folder,entry)))return;
            bool module=bg.TryGetValue("type",out value) && Object.Equals(value,"module");
            string start=module ? "import './"+context+"';\nimport './"+file+"';\n" :
                                  "importScripts('./"+context+"','./"+file+"');\n";
            using(var output=new StreamWriter(new FileStream(Path.Combine(folder,context),FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false)))
                output.Write(Script.Value.Replace("/*action*/false",action?"true":"false"));
            using(var output=new StreamWriter(new FileStream(Path.Combine(folder,entry),FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false)))
                output.Write(start);
            bg["service_worker"]=relative.Substring(0,relative.Length-file.Length)+entry;
            if(action)
            {
                using(var output=new StreamWriter(new FileStream(Path.Combine(package.Folder,ActionPage),FileMode.CreateNew,FileAccess.Write)))
                    output.Write("<!doctype html><meta charset='utf-8'><title>WebX</title>");
                package.Links.action=true;
            }
            package.Links.worker=worker;
            package.Manifest=json.Serialize(data);
            File.WriteAllText(Path.Combine(package.Folder,"manifest.json"),package.Manifest);
        }

        internal static string PublisherManifest(string manifest,string worker)
        {
            if(String.IsNullOrEmpty(worker))return manifest;
            var json=new JavaScriptSerializer();
            var data=json.Deserialize<Dictionary<string,object>>(manifest);
            var background=(Dictionary<string,object>)data["background"];
            background["service_worker"]=worker;
            return json.Serialize(data);
        }
    }
}
