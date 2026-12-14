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

        internal static async Task Bind(CoreWebView2 site,CoreWebView2 popup,string id)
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
                .Replace("/*extension*/null",json.Serialize(id)));
        }

        // Only stage files in WebX's own freshly extracted copy. Keep the
        // original worker file and its relative import base intact.
        internal static void Prepare(ExtensionPackage package)
        {
            if(package.Links.archive==null || String.IsNullOrEmpty(package.Links.popup))return;
            var json=new JavaScriptSerializer();
            var data=json.Deserialize<Dictionary<string,object>>(package.Manifest);
            object value;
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
                output.Write(Script.Value);
            using(var output=new StreamWriter(new FileStream(Path.Combine(folder,entry),FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false)))
                output.Write(start);
            bg["service_worker"]=relative.Substring(0,relative.Length-file.Length)+entry;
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
