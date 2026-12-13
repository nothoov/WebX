using System;
using System.Collections.Generic;

namespace WebX
{
    internal static class CleanLink
    {
        // Keep ambiguous names such as ref, source, id, si, and feature.
        private static readonly HashSet<string> Tracking = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "gclid", "gclsrc", "dclid", "gbraid", "wbraid", "gad_source", "gad_campaignid",
            "srsltid", "_ga", "_gl", "fbclid", "msclkid", "ttclid", "twclid", "yclid",
            "li_fat_id", "igshid", "rdt_cid", "mc_cid", "mc_eid", "_hsenc", "_hsmi"
        };

        private static readonly HashSet<string> Signed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "signature", "sig", "sign", "hmac", "oauth_signature", "key-pair-id",
            "awsaccesskeyid", "googleaccessid", "hdnts", "hdnea", "x-amz-credential",
            "x-goog-credential"
        };

        public static string Clean(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            string url = raw.Trim();
            if (!Address.IsWeb(url))
            {
                // The address bar can display a host without its HTTPS prefix.
                if (url.StartsWith("//", StringComparison.Ordinal)) url = url.Substring(2);
                url = "https://" + url;
                if (!Address.IsWeb(url)) return null;
                var uri = new Uri(url);
                if (uri.HostNameType == UriHostNameType.Dns && !uri.IdnHost.TrimEnd('.').Contains(".") &&
                    !uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return null;
            }

            int query = url.IndexOf('?');
            int end = url.IndexOf('#');
            if (end < 0) end = url.Length;
            if (query < 0 || query >= end) return url;

            // Decode names only. Re-encoding the query can change repeated fields,
            // signed URLs, literal plus signs, nested links, or escaped delimiters.
            string[] fields = url.Substring(query + 1, end - query - 1).Split('&');
            var keep = new List<string>(fields.Length);
            foreach (string field in fields)
            {
                int equals = field.IndexOf('=');
                string key = equals < 0 ? field : field.Substring(0, equals);
                if (key.IndexOf('%') >= 0)
                {
                    try { key = Uri.UnescapeDataString(key); }
                    catch (UriFormatException) { return url; }
                }
                if (Signed.Contains(key) || key.EndsWith("-signature", StringComparison.OrdinalIgnoreCase))
                    return url;
                if (!Tracking.Contains(key) && !key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase))
                    keep.Add(field);
            }
            if (keep.Count == fields.Length) return url;
            string remaining = String.Join("&", keep);
            return url.Substring(0, query) + (remaining.Length == 0 ? "" : "?" + remaining) + url.Substring(end);
        }
    }
}
