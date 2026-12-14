// From Source, compile separately with csc /out:GuardTests.exe Guard.cs Tests\GuardTests.cs
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace WebX
{
    internal static class GuardTests
    {
        private static int checks;

        private static void Check(bool ok, string label)
        {
            checks++;
            if (!ok) throw new Exception("Failed: " + label);
        }

        private static Guard Load(string text)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(text)))
            {
                var guard = new Guard(stream);
                Check(stream.CanRead, "Caller keeps ownership of the stream");
                return guard;
            }
        }

        public static void Main()
        {
            var guard = Load("\ufeff# header\r\n  ! comment\n \r\n EXAMPLE.test. \nexample.test\n" +
                "metrics.example.test\nwww.news.test\nb\u00fccher.de\nxn--bcher-kva.de\n" +
                "tracker.test\n127.0.0.1\n::1\n0.0.1\ntest\n" +
                "0.0.0.0 not-a-host.test\n*.invalid.test\nfoo..test\nhttps://url.test\n");
            Check(guard.Count == 9, "Unique normalized hosts, got " + guard.Count);
            const string outside = "https://unrelated.test/";
            foreach (string url in new[] {
                "http://example.test", "https://one.two.EXAMPLE.TEST.:823/path?q=a",
                "wss://tracker.test/x", "ws://ads.tracker.test", "https://xn--bcher-kva.de/",
                "https://b\u00fccher.de/", "https://www.news.test", "https://127.0.0.1:88",
                "https://[::1]", "https://unrelated.test@tracker.test", "https://foo.metrics.example.test"
            }) Check(guard.Blocks(url, outside), "Expected block " + url);
            foreach (string url in new[] {
                null, "", "://", "ftp://tracker.test", "file://tracker.test/path", "data:text/plain,tracker.test",
                "https://notexample.test", "https://tracker.test.bad.test", "https://example.test@other.test",
                "https://other.test/?next=https://tracker.test", "https://other.test/tracker.test",
                "https://not-a-host.test", "https://10.0.0.1/", "https://[::2]", "https://news.test/"
            }) Check(!guard.Blocks(url, outside), "Unexpected block " + url);
            foreach (string page in new[] {
                "https://example.test", "http://www.example.test:80", "https://STORE.EXAMPLE.test./",
                "https://shop.us.example.test:8443/p"
            }) {
                Check(!guard.Blocks("https://example.test", page), "Protected parent " + page);
                Check(!guard.Blocks("https://www.example.test", page), "Protected www " + page);
                Check(!guard.Blocks("https://cdn.example.test", page), "Shared parent " + page);
                Check(guard.Blocks("https://metrics.example.test", page), "Explicit tracker " + page);
            }
            Check(!guard.Blocks("https://www.news.test", "https://news.test"), "www equivalent");
            Check(!guard.Blocks("wss://metrics.example.test", "https://metrics.example.test"), "Same host");
            Check(!guard.Blocks("http://[::1]", "http://[0:0:0:0:0:0:0:1]"), "Same IP");
            Check(guard.Blocks("https://tracker.test", "https://nottracker.test"), "Lookalike page");
            Check(guard.Blocks("https://example.test", null), "Missing page");
            Check(!Load("").Blocks("https://example.test", outside), "Empty list");

            const string attribution = "cost=0.002025&external_id=fixture&creative_id=0&ad_campaign_id=42";
            foreach (string url in new[] {
                "https://amliterreno.cfd/test", "https://trk.CREDALIXY.COM./test",
                "https://new.test/path?" + attribution, "https://new.test/?source=12&" + attribution,
                "https://new.test/?AD_campaign_id=23&creative%5fid=0&external_id=abc&cost=1%2E25"
            }) Check(Guard.IsAdPopup(url), "Expected ad pop-up " + url);
            foreach (string url in new[] {
                null, "about:blank", "ftp://amliterreno.cfd/", "https://notamliterreno.cfd/",
                "https://credalixy.com.other.test/", "https://credalixy.com@other.test/",
                "https://login.test/oauth?client_id=app&redirect_uri=https%3A%2F%2Fcredalixy.com",
                "https://new.test/?" + attribution.Replace("cost=0.002025", "cost=unknown"),
                "https://new.test/?" + attribution.Replace("external_id=fixture", "external_id="),
                "https://new.test/?" + attribution.Replace("creative_id", "other_creative_id"),
                "https://new.test/?" + attribution.Replace("ad_campaign_id", "utm_campaign"),
                "https://new.test/#" + attribution, "https://new.test/?next=" + Uri.EscapeDataString(attribution)
            }) Check(!Guard.IsAdPopup(url), "Unexpected ad pop-up " + url);

            // Same length and same 32-bit FNV-1a hash (1321397091).
            var collision = Load("b66debf5.unit.test\n");
            Check(!collision.Blocks("https://b132cab6.unit.test/", outside), "Hash collision false positive");
            collision = Load("b66debf5.unit.test\nb132cab6.unit.test\nB132CAB6.UNIT.TEST\n");
            Check(collision.Count == 2, "Deduplicate only identical domains");
            Check(collision.Blocks("https://cdn.b132cab6.unit.test/", outside), "Colliding subdomain");

            var data = new StringBuilder();
            for (int i = 0; i < 200000; ++i) data.Append("ads").Append(i).Append(".unit.test\n");
            using (var stream = new MemoryStream(Encoding.ASCII.GetBytes(data.ToString())))
            {
                var timer = Stopwatch.StartNew();
                var large = new Guard(stream);
                timer.Stop();
                Check(large.Count == 200000, "Large list count");
                Check(large.Blocks("https://cdn.ads199999.unit.test/", outside), "Large list hit");
                Check(!large.Blocks("https://ads200000.unit.test", outside), "Large list miss");
                Console.WriteLine("Loaded {0} domains in {1} ms.", large.Count, timer.ElapsedMilliseconds);
            }
            Console.WriteLine("Passed {0} guard checks.", checks);
        }
    }
}
