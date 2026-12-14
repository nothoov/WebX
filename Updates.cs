using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        ReleasePackage offeredUpdate;
        CancellationTokenSource updateRequest;
        bool installedUpdate;
        void StopUpdates()
        {
            if(updateRequest!=null)updateRequest.Cancel();
        }

        static async Task<byte[]> FetchReleaseFile(string url,long limit,CancellationToken token)
        {
            using(var http=new HttpClient(new HttpClientHandler { UseCookies=false, AllowAutoRedirect=false })){
                http.DefaultRequestHeaders.UserAgent.ParseAdd("WebX/"+Application.ProductVersion);
                var next=new Uri(url);
                for(int redirects=0;redirects<4;redirects++){
                    using(var response=await http.GetAsync(next,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)){
                        if((int)response.StatusCode>=300 && (int)response.StatusCode<400){
                            var to=response.Headers.Location;
                            if(to==null || !to.IsAbsoluteUri || to.Scheme!="https" || !to.IsDefaultPort ||
                                to.UserInfo!="" || (to.Host!="release-assets.githubusercontent.com" &&
                                to.Host!="objects.githubusercontent.com"))throw new InvalidDataException();
                            next=to;
                            continue;
                        }
                        response.EnsureSuccessStatusCode();
                        if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException();
                        using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var cancel=token.Register(()=>stream.Dispose()))
                        using(var output=new MemoryStream()){
                            var buffer=new byte[65536];
                            int n;
                            while((n=await stream.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0){
                                if(output.Length+n>limit)throw new InvalidDataException();
                                output.Write(buffer,0,n);
                            }
                            return output.ToArray();
                        }
                    }
                }
            }
            throw new InvalidDataException();
        }

        async void WebXUpdate(string field)
        {
            if(updateRequest!=null || installedUpdate || active==null || active.Private ||
                (field!="auto" && field!="check" && field!="install"))return;
            bool install=field=="install";
            if(install && offeredUpdate==null)return;
            var request=new CancellationTokenSource(TimeSpan.FromSeconds(install?120:18));
            updateRequest=request;
            try {
                Send(new {kind="updateStatus",status=install?"downloading":"checking"});
                if(install){
                    var package=offeredUpdate;
                    var bytes=await FetchReleaseFile(package.Url,package.Size,request.Token);
                    if(IsDisposed || request.IsCancellationRequested)return;
                    // Keep the short file swap on the UI thread so closing cannot interrupt it.
                    package.Install(bytes,Application.ExecutablePath,Program.Data,Application.ProductVersion);
                    installedUpdate=true;
                    dirty=true;
                    Send(new {kind="updateStatus",status="installed",version=package.Label});
                } else {
                    var body=await FetchReleaseFile(ReleasePackage.Feed,1024*1024,request.Token);
                    if(IsDisposed || request.IsCancellationRequested)return;
                    offeredUpdate=ReleasePackage.Parse(System.Text.Encoding.UTF8.GetString(body),Application.ProductVersion);
                    Send(new {kind="updateStatus",status=offeredUpdate==null?"current":"available",
                        version=offeredUpdate==null?"":offeredUpdate.Label});
                }
            } catch (Exception) {
                if(!IsDisposed && ready)Send(new {kind="updateStatus",status=install?"installError":"error"});
            } finally {
                updateRequest=null;
                request.Dispose();
            }
        }
    }
}
