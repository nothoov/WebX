using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32.SafeHandles;

namespace WebX
{
    // The test entry point never shows a window. Its entire site, including the
    // attachment, is served from memory. The hostnames exercise origin checks only.
    sealed partial class Browser
    {
        const string Share="https://gofile.io/d/TEST0001";
        const string Item="11111111-1234-4321-8123-111111111111";
        const string Other="22222222-1234-4321-8123-222222222222";
        const string Target="https://store1.gofile.io/download/web/"+Item+"/unit.txt";
        const string Selection=Share+"#webx-file="+Item;
        readonly byte[] attachment=Encoding.ASCII.GetBytes(new string('x',12000));
        int attachments,pages;
        bool renamed;

        // Make the rows appear after initial navigation, as on a dynamic share page.
        const string Fixture=@"<!doctype html><title>Offline fixture</title>
            <template id='rows'>
                <div data-type='folder' data-id='33333333-1234-4321-8123-333333333333'>Subfolder</div>
                <div data-type='file' data-id='"+Other+@"'>
                    <button data-action='open-file'>other.txt</button><div>6 KB</div>
                    <button data-action='download' onclick=""location.href='/wrong-item'"">Download</button>
                </div>
                <div data-type='file' data-id='"+Item+@"'>
                    <button data-action='open-file'>unit.txt</button><div>12 KB</div>
                    <button data-action='download' onclick=""location.href='"+Target+@"'"">Download</button>
                </div>
            </template>
            <script>setTimeout(()=>document.body.append(document.querySelector('#rows').content),60)</script>";

        sealed class OfflineOnly : IWebRequestCreate
        {
            public WebRequest Create(Uri url) { throw new InvalidOperationException("Unexpected network request"); }
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,
            uint creation,uint flags,IntPtr template);
        static bool HasInternetZone(string path)
        {
            using(var zone=CreateFile(path+":Zone.Identifier",0x80000000,1,IntPtr.Zero,3,0,IntPtr.Zero))
            {
                if(zone.IsInvalid)return false;
                using(var input=new StreamReader(new FileStream(zone,FileAccess.Read)))
                    return input.ReadToEnd().Contains("ZoneId=3");
            }
        }
        [STAThread] static int Main()
        {
            Program.Data=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture")).FullName;
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",null);
            WebRequest.RegisterPrefix("http://",new OfflineOnly());
            WebRequest.RegisterPrefix("https://",new OfflineOnly());
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            int result=1;
            using(var timeout=new System.Threading.Timer(_=>Environment.Exit(2),null,60000,-1))
            using(var app=new Browser(null))
            {
                var handle=app.Handle;
                app.BeginInvoke((Action)(async ()=>{
                    try { await app.CheckShares(); result=0; }
                    catch(Exception ex){Console.Error.WriteLine(ex);}
                    finally{app.ready=false;app.DisposeDownloads();Application.ExitThread();}
                }));
                Application.Run();
            }
            return result;
        }
        partial void ConfigureGoFileView(CoreWebView2 core)
        {
            core.Profile.DefaultDownloadFolderPath=downloadFolder;
            core.WebResourceRequested+=(s,e)=>{
                if(e.Response!=null)return;
                var uri=e.Request.Uri;
                if(uri==Share)
                {
                    pages++;
                    string html=renamed?Fixture.Replace(">unit.txt</button>",">changed.txt</button>"):Fixture;
                    e.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                        200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                }
                else if(uri==Target)
                {
                    attachments++;
                    e.Response=env.CreateWebResourceResponse(new MemoryStream(attachment),200,"OK",
                        "Content-Type: application/octet-stream\r\nContent-Disposition: attachment; filename=\"unit.txt\"\r\n"+
                        "Content-Length: "+attachment.Length+"\r\nCache-Control: no-store");
                }
                else e.Response=env.CreateWebResourceResponse(null,404,"Not Found","");
            };
        }
        static void Check(bool success,string name)
        {
            if(!success)throw new Exception("Failed "+name);
            Console.WriteLine("Passed "+name);
        }
        static async Task WaitFor(Func<bool> test,string name)
        {
            for(int i=0;i<240 && !test();i++)await Task.Delay(50);
            Check(test(),name);
        }
        async Task CheckShares()
        {
            downloadFolder=preferences.folder=Directory.CreateDirectory(Path.Combine(Program.Data,"downloads")).FullName;
            guard=new Protection();
            var options=new CoreWebView2EnvironmentOptions{
                AdditionalBrowserArguments="--disable-background-networking --disable-sync --disable-component-update "+
                    "--no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env=await CoreWebView2Environment.CreateAsync(null,Program.Data,options);
            Check(String.Equals(env.UserDataFolder,Program.Data,StringComparison.OrdinalIgnoreCase),"isolated profile");
            await chrome.EnsureCoreWebView2Async(env);
            Add("",false,true);
            ready=true;
            var page=GoFilePage(new Uri(Share));
            Check(page!=null && page.AbsoluteUri==Share &&
                GoFilePage(new Uri("https://gofile.io.invalid/d/TEST0001"))==null &&
                GoFilePage(new Uri(Target))==null,"share URL recognition");

            var listing=await ReadGoFileShare(page,false,CancellationToken.None);
            Check(listing.state=="share" && listing.files.Length==2 &&
                listing.files.Any(f=>f.id==Item && f.name=="unit.txt" && f.displaySize=="12 KB") &&
                listing.files.Any(f=>f.id==Other && f.name=="other.txt"),"rendered names, sizes and file IDs");
            await CheckDownloadLinks(active,new Command{index=42,links=new[]{Share}});
            Check(pages>=2 && attachments==0,"metadata reads leave attachments untouched");
            DownloadCommand("enqueue",Selection+"\n"+Selection);
            Check(transfers.Count==1 && transfers[0].Direct.ShareId==Item && transfers[0].Direct.Name=="unit.txt" &&
                transfers[0].Status=="queued" && attachments==0,"selected file queued once without starting");

            var file=transfers[0];
            string existing=Path.Combine(downloadFolder,"unit.txt");
            File.WriteAllText(existing,"existing");
            DownloadCommand("startAll",null);
            DownloadCommand("pause",file.Id);
            await WaitFor(()=>file.Status=="paused" && file.Direct.Stop==null,"pause before attachment");
            Check(attachments==0,"no attachment while paused");
            DownloadCommand("resume",file.Id);
            await WaitFor(()=>!file.Pending,"finished native download");
            Check(file.Status=="done" && attachments==1 && file.Bytes==attachment.Length &&
                Path.GetDirectoryName(file.Path)==downloadFolder && File.ReadAllBytes(file.Path).SequenceEqual(attachment),
                "exact attachment bytes");
            Check(HasInternetZone(file.Path),"Internet zone on final file");
            Check(file.Path!=existing && File.ReadAllText(existing)=="existing","duplicate file name preserved");
            DownloadCommand("clear",null);
            await CheckDownloadLinks(active,new Command{index=43,links=new[]{Share}});
            DownloadCommand("enqueue",Selection);
            var canceled=transfers.Single();
            DownloadCommand("startAll",null);
            DownloadCommand("cancel",canceled.Id);
            await WaitFor(()=>canceled.Status=="canceled" && canceled.Direct.Stop==null,"cancel pending share");
            Check(attachments==1 && Directory.GetFiles(downloadFolder).Length==2,"cancel cleanup");
            DownloadCommand("clear",null);
            await CheckDownloadLinks(active,new Command{index=44,links=new[]{Share}});
            DownloadCommand("enqueue",Selection);
            var stale=transfers.Single();
            renamed=true;
            DownloadCommand("startAll",null);
            await WaitFor(()=>stale.Status=="failed","changed filename rejected before download");
            Check(attachments==1 && !File.Exists(stale.Direct.Partial),"no attachment for stale selection");
        }
    }
}
