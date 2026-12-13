// From Source, compile separately with csc /out:AddressTests.exe Address.cs Tests\AddressTests.cs
using System;

namespace WebX
{
    internal static class AddressTests
    {
        private static int checks;

        private static void Check(bool ok, string label)
        {
            checks++;
            if (!ok) throw new Exception("Failed: " + label);
        }

        private static void Resolve(string input, string expected, string provider = null)
        {
            string actual = Address.Resolve(input, provider);
            Check(actual == expected, input + " -> " + (actual ?? "<null>") + ", expected " + expected);
            if (actual != null) Check(Address.IsWeb(actual), "Invalid result for " + input);
        }

        public static void Main()
        {
            Resolve("  EXAMPLE.com ", "https://example.com/");
            Resolve("//example.com:8443?q=x#top", "https://example.com:8443/?q=x#top");
            Resolve("http://intranet/report 1", "http://intranet/report%201");
            Resolve("HTTPS://Example.org/a%2Fb?q=a+b%26c", "https://example.org/a%2Fb?q=a+b%26c");
            Resolve("localhost:8888/test", "http://localhost:8888/test");
            Resolve("127.0.0.1:3000", "http://127.0.0.1:3000/");
            Resolve("https://127.0.0.1:8080", "https://127.0.0.1:8080/");
            foreach (string input in new[] { "[::1]:8080", "::1", "https://[::1]/" })
                Check(new Uri(Address.Resolve(input, null)).IsLoopback, "IPv6 " + input);
            Check(new Uri(Address.Resolve("b\u00fccher.de", null)).IdnHost == "xn--bcher-kva.de", "IDN");
            Resolve("c# & c++", "https://www.google.com/search?q=c%23%20%26%20c%2B%2B");
            Resolve("3.14", "https://www.google.com/search?q=3.14");
            Resolve(".net", "https://www.google.com/search?q=.net");
            Resolve("\ud83c\udf0e", "https://www.google.com/search?q=%F0%9F%8C%8E");
            Resolve("hotels", "https://www.google.com/search?q=hotels", "Unknown");
            Resolve("caf\u00e9", "https://duckduckgo.com/?q=caf%C3%A9", "DuckDuckGo");
            Resolve("site:example.com hello", "https://www.bing.com/search?q=site%3Aexample.com%20hello", "bing");
            Resolve("? example.com", "https://www.google.com/search?q=example.com", "Google");
            foreach (string input in new[] {
                null, "", "  ", "?", "http://", "https://a b.com", "https://user:pwd@example.com",
                "https://@example.org", "javascript:alert(1)", "JavaScript:123", "file:///C:/x",
                @"C:\test", "data:text/html,x", "about:blank", "ftp://example.org", "mailto:a@example.org",
                "example.com:65536", "localhost:bad", "https://example.org:", "https://bad..test",
                "https://1.2.3.456", "https://example.org/\r\nx", "https://ex\u202eample.org",
                "https://example.org/\ud800", "\udfff"
            })
            {
                Resolve(input, null);
                Check(!Address.IsWeb(input), "Direct link " + input);
            }
            Check(!Address.IsWeb("example.com") && !Address.IsWeb("//example.org"), "Relative URL");
            Console.WriteLine("Passed {0} address checks.", checks);
        }
    }
}
