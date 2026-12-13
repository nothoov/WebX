using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    // Rules and exceptions are local. Only explicit refreshes contact the list publisher.
    sealed class Protection
    {
        const string Source = "https://raw.githubusercontent.com/hagezi/dns-blocklists/main/wildcard/multi-onlydomains.txt";
        readonly string cache = Path.Combine(Program.Data, "normal.txt");
        readonly string exceptions = Path.Combine(Program.Data, "exceptions.txt");
        readonly HashSet<string> ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> privateIgnored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Guard rules;
        public bool Updating { get; private set; }
        public int Count { get { return rules.Count; } }

        public Protection()
        {
            if (File.Exists(exceptions)) ignored.UnionWith(File.ReadAllLines(exceptions));
            if (File.Exists(cache))
            {
                try { using (var stream = File.OpenRead(cache)) rules = new Guard(stream); }
                catch (IOException) { rules = null; }
            }
            if (rules == null || rules.Count < 50000)
                using (var stream = new GZipStream(Program.Asset("rules"), CompressionMode.Decompress))
                    rules = new Guard(stream);
        }

        public async Task Update()
        {
            if (Updating) return;
            Updating = true;
            try
            {
                using (var client = new HttpClient())
                {
                    client.MaxResponseContentBufferSize = 16000000;
                    client.Timeout = TimeSpan.FromSeconds(25);
                    var data = await client.GetByteArrayAsync(Source);
                    var next = await Task.Run(() => new Guard(new MemoryStream(data)));
                    if (next.Count < 50000 || !next.Blocks("https://google-analytics.com/", "https://example.org"))
                        throw new InvalidDataException();
                    string pending = cache + Guid.NewGuid().ToString("N");
                    File.WriteAllBytes(pending, data);
                    if (File.Exists(cache)) File.Replace(pending, cache, null); else File.Move(pending, cache);
                    rules = next;
                }
            }
            finally { Updating = false; }
        }

        public static string Host(string url)
        {
            Uri uri;
            return Uri.TryCreate(url, UriKind.Absolute, out uri) ? uri.IdnHost.TrimEnd('.') : "";
        }
        public bool Enabled(string host, bool isPrivate)
        {
            return !(isPrivate ? privateIgnored : ignored).Contains(host);
        }
        public void ResetPrivate() { privateIgnored.Clear(); }
        public void Toggle(string host, bool isPrivate)
        {
            if (host.Length == 0) return;
            var set = isPrivate ? privateIgnored : ignored;
            if (!set.Remove(host)) set.Add(host);
            if (!isPrivate) File.WriteAllLines(exceptions, ignored);
        }
        public bool Block(string request, string pageUrl, bool isPrivate)
        {
            return rules.Blocks(request, pageUrl) && Enabled(Host(pageUrl), isPrivate);
        }
    }
}
