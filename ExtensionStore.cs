using System;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WebX
{
    internal static class ExtensionStore
    {
        const int MaxBytes = 128 * 1024 * 1024;
        static readonly Regex Listing = new Regex(@"\A/detail/(?:[^/]+/)?([a-p]{32})/?\z");

        internal static string ListingId(string url)
        {
            Uri uri;
            if (String.IsNullOrEmpty(url) || !url.StartsWith("https://chromewebstore.google.com/",StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(url,UriKind.Absolute,out uri) || uri.Host!="chromewebstore.google.com" ||
                uri.UserInfo!="" || !uri.IsDefaultPort) return null;
            var match=Listing.Match(uri.AbsolutePath);
            return match.Success ? match.Groups[1].Value : null;
        }

        internal static bool PackageHost(Uri uri)
        {
            return uri!=null && uri.IsAbsoluteUri && uri.Scheme=="https" && uri.IsDefaultPort &&
                uri.UserInfo=="" && (uri.Host=="clients2.googleusercontent.com" || uri.Host=="clients2.google.com");
        }

        internal static Uri PackageUri(string id,string runtime,string currentVersion)
        {
            Version version;
            if (id==null || !Regex.IsMatch(id,@"\A[a-p]{32}\z") || runtime==null ||
                !Version.TryParse(runtime.Split(' ')[0],out version))
                throw new InvalidDataException("WebX couldn’t identify this listing or browser version.");
            if(currentVersion!=null) ExtensionUpgrade.CompareVersion(currentVersion,"1"); // Validate before sending.
            var request="id="+id+(currentVersion==null ? "&installsource=ondemand" : "&v="+currentVersion)+"&uc";
            return new Uri("https://clients2.google.com/service/update2/crx?response=redirect&prodversion=" +
                version + "&acceptformat=crx3&x=" + Uri.EscapeDataString(request));
        }

        static async Task<bool> Download(string id,string runtime,string target,CancellationToken token,string currentVersion)
        {
            var next=PackageUri(id,runtime,currentVersion);
            using(var http = new HttpClient(new HttpClientHandler { UseCookies=false, AllowAutoRedirect=false }))
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("WebX/"+System.Windows.Forms.Application.ProductVersion);
                for(int n=0;n<4;n++)
                {
                    using(var response=await http.GetAsync(next,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
                    {
                        int status=(int)response.StatusCode;
                        if(status==204 && currentVersion!=null) return false;
                        if(status>=300 && status<400)
                        {
                            next=response.Headers.Location;
                            if(!PackageHost(next)) throw new InvalidDataException("The store sent an unexpected download address.");
                            continue;
                        }
                        if(status!=200) throw new InvalidDataException("The store didn’t offer a public package for this browser. Try a developer ZIP.");
                        if(response.Content.Headers.ContentLength>MaxBytes) throw new InvalidDataException("This extension exceeds 128 MB.");
                        using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var stop=token.Register(()=>input.Dispose()))
                        using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                        {
                            var buffer=new byte[65536];
                            int size;
                            while((size=await input.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0)
                            {
                                if(output.Length+size>MaxBytes) throw new InvalidDataException("This extension exceeds 128 MB.");
                                await output.WriteAsync(buffer,0,size,token).ConfigureAwait(false);
                            }
                        }
                        return true;
                    }
                }
            }
            throw new InvalidDataException("The extension download redirected too many times.");
        }

        internal static async Task<ExtensionPackage> Fetch(string id,string runtime,string root,CancellationToken token,string currentVersion=null)
        {
            Directory.CreateDirectory(root);
            var file=Path.Combine(root,Guid.NewGuid().ToString("N"));
            string crx=file+".crx", zip=file+".zip";
            try
            {
                bool available=await Download(id,runtime,crx,token,currentVersion).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(!available) return null;
                string key=StorePackage.Verify(crx,id,zip);
                token.ThrowIfCancellationRequested();
                return ExtensionPackage.Prepare(zip,true,root,key);
            }
            finally
            {
                foreach(string path in new[]{crx,zip})
                    try { File.Delete(path); }
                    catch(IOException) { }
                    catch(UnauthorizedAccessException) { }
            }
        }
    }
}
