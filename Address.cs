using System;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace WebX
{
    internal static class Address
    {
        private static readonly char[] Separators = { '/', '?', '#' };
        private static readonly char[] Dots = { '.', '\u3002', '\uff0e', '\uff61' };
        private static readonly Regex InvalidText = new Regex(
            @"[\p{Cc}\\]|[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]");
        private static readonly Regex Scheme = new Regex(@"^[a-zA-Z][a-zA-Z0-9+.-]*\s*:");
        private static readonly Regex SearchOperator = new Regex(
            @"^(site|filetype|intitle|inurl|intext|related|define|before|after):",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Remote links must pass validation without the address bar's search fallback.
        public static bool IsWeb(string url)
        {
            Uri parsed;
            return TryWeb(url, out parsed);
        }

        private static bool TryWeb(string url, out Uri parsed)
        {
            parsed = null;
            if (String.IsNullOrEmpty(url) || url.Length > 65519 || InvalidText.IsMatch(url))
                return false;
            int start = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 8 :
                        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 7 : 0;
            if (start == 0) return false;
            int end = url.IndexOfAny(Separators, start);
            string authority = url.Substring(start, (end < 0 ? url.Length : end) - start);
            if (authority.Length == 0 || Regex.IsMatch(authority, @"[\s@%\p{Cf}]|:$") ||
                !Uri.TryCreate(url, UriKind.Absolute, out parsed)) return false;
            if (parsed.HostNameType == UriHostNameType.IPv4 || parsed.HostNameType == UriHostNameType.IPv6)
                return true;
            if (parsed.HostNameType != UriHostNameType.Dns) return false;
            try
            {
                string host = parsed.IdnHost;
                return host.Length <= 254 && Uri.CheckHostName(host) == UriHostNameType.Dns &&
                    !Regex.IsMatch(host, @"(^|\.)[0-9]+\.?$");
            }
            catch (UriFormatException) { return false; }
        }

        public static string Resolve(string input, string provider)
        {
            if (String.IsNullOrWhiteSpace(input)) return null;
            string text = input.Trim();
            if (text.Length > 32760 || InvalidText.IsMatch(text)) return null;
            if (text[0] == '?') return Search(text.Substring(1).TrimStart(), provider);
            if (SearchOperator.IsMatch(text)) return Search(text, provider);

            bool explicitUrl = text.StartsWith("//", StringComparison.Ordinal) ||
                text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
            if (text.StartsWith("//", StringComparison.Ordinal)) text = "https:" + text;
            if (!explicitUrl)
            {
                IPAddress ip;
                if (text[0] != '[' && IPAddress.TryParse(text, out ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
                    text = "[" + ip + "]";

                int end = text.IndexOfAny(Separators);
                string authority = end < 0 ? text : text.Substring(0, end);
                bool local = Regex.IsMatch(authority, @"^(?:.*\.)?localhost(?::|$)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                bool dotted = authority.IndexOfAny(Dots) > 0;
                if (Scheme.IsMatch(text) && !local && !(dotted && Regex.IsMatch(authority, @":[0-9]+$")))
                    return null;
                // .NET also interprets decimal numbers such as 3.14 as IPv4 addresses.
                if (Regex.IsMatch(authority, @"\s|^[0-9]+(?:\.[0-9]+){1,2}$") ||
                    (!local && !dotted && !authority.StartsWith("[", StringComparison.Ordinal)))
                    return Search(text, provider);

                // Local development servers and numeric addresses frequently use plain HTTP.
                bool numeric = text[0] == '[' || Regex.IsMatch(authority, @"^[0-9.]+(?::[0-9]+)?$");
                text = (local || numeric ? "http://" : "https://") + text;
            }

            Uri parsed;
            if (!TryWeb(text, out parsed)) return null;
            // Preserve escaped path delimiters and signed query strings for Chromium.
            int path = text.IndexOfAny(Separators, parsed.Scheme.Length + 3);
            string tail = path < 0 ? "" : text.Substring(path).Replace(" ", "%20");
            if (!tail.StartsWith("/", StringComparison.Ordinal)) tail = "/" + tail;
            return parsed.GetLeftPart(UriPartial.Authority) + tail;
        }

        private static string Search(string query, string provider)
        {
            if (query.Length == 0) return null;
            string prefix = "https://www.google.com/search?q=";
            if (String.Equals(provider, "DuckDuckGo", StringComparison.OrdinalIgnoreCase))
                prefix = "https://duckduckgo.com/?q=";
            else if (String.Equals(provider, "Bing", StringComparison.OrdinalIgnoreCase))
                prefix = "https://www.bing.com/search?q=";
            try
            {
                string url = prefix + Uri.EscapeDataString(query);
                return url.Length <= 65519 ? url : null;
            }
            catch (UriFormatException) { return null; }
        }
    }
}
