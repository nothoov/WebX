// From Source, compile with csc /out:CleanLinkTests.exe Address.cs CleanLink.cs Tests\CleanLinkTests.cs
using System;

namespace WebX
{
    internal static class CleanLinkTests
    {
        private static int checks;

        private static void Check(string input, string expected)
        {
            string actual = CleanLink.Clean(input);
            if (actual != expected || (actual != null && CleanLink.Clean(actual) != actual))
                throw new Exception("Failed: " + input + " -> " + (actual ?? "<null>") + ", expected " + expected);
            checks++;
        }

        public static void Main()
        {
            const string path = "https://Example.org:8443/a%2Fb%20c";
            Check(path, path);
            Check(" example.org/news?utm_source=feed#title ", "https://example.org/news#title");
            Check("//example.org:8443/?GCLID=abc", "https://example.org:8443/");
            Check("http://localhost:8000/?fbclid=x&lang=en", "http://localhost:8000/?lang=en");
            Check("b\u00fccher.de/?utm_source=x", "https://b\u00fccher.de/");
            Check(path + "?utm_campaign=sale&msclkid=abc&FbClId&UTM_test=x#intro", path + "#intro");
            Check(path + "?%75tm_medium=abc&gcl%69d=1&q=x%26y&empty=&q=a+b#top", path + "?q=x%26y&empty=&q=a+b#top");
            Check(path + "?utm_x=1&next=https%3A%2F%2Fx.test%2F%3Futm_source%3Dabc&gclid=2",
                path + "?next=https%3A%2F%2Fx.test%2F%3Futm_source%3Dabc");
            Check(path + "?gclid=x&v=42&si=s&t=3&ref=x&source=x&id=0&token=a==&feature=b&tag=a&tag=b#?utm_x=2",
                path + "?v=42&si=s&t=3&ref=x&source=x&id=0&token=a==&feature=b&tag=a&tag=b#?utm_x=2");
            foreach (string suffix in new[] {
                "?", "#?utm_source=test", "?q=utm_source&paid_gclid=1&myutm_source=test",
                "?utm_campaign=x&X-Amz-Signature=abc%20def", "?X-Goog-Signature=secret&fbclid=x",
                "?%73ig=a+b%2Bc&gclid=x", "?Signature=xyz&msclkid=x", "?utm_medium=social&hmac=123",
                "?oauth_signature=abc&ttclid=x", "?x=1&&y&z=#section"
            }) Check(path + suffix, path + suffix);
            foreach (string invalid in new[] {
                null, "", " ", "what is WebX", "singleword", "/relative/path", "javascript:alert(1)",
                "javascript:123", "about:blank", "ftp://example.org/", "file:///C:/path",
                "https://name:pass@example.org/", "https://", "https://example .org"
            }) Check(invalid, null);
            Console.WriteLine("Passed {0} clean link checks.", checks);
        }
    }
}
