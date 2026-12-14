using System;
using System.Text.RegularExpressions;

namespace WebX
{
    internal sealed class PlaylistLink
    {
        public string Url, Id;
        public bool IsMix;

        public static PlaylistLink FromTarget(string link, string frame, string page)
        {
            if (!String.IsNullOrEmpty(link)) return Parse(link);
            return Parse(frame) ?? Parse(page);
        }

        static bool ValidId(string value)
        {
            return Regex.IsMatch(value, @"\A[A-Za-z0-9_-]{2,128}\z");
        }

        public static PlaylistLink Parse(string raw)
        {
            Uri uri;
            if (String.IsNullOrEmpty(raw) || raw.Length > 8192 || !Uri.TryCreate(raw, UriKind.Absolute, out uri) ||
                (uri.Scheme != "https" && uri.Scheme != "http") || !uri.IsDefaultPort ||
                !uri.IsWellFormedOriginalString() || uri.UserInfo != "" || raw.Contains("://@") ||
                Regex.IsMatch(raw, @"[\s\\]|%(?![0-9A-Fa-f]{2})")) return null;

            // Check the original route, before Uri can collapse relative path segments.
            int start = raw.IndexOf('/', uri.Scheme.Length + 3), end = raw.IndexOf('?');
            if (start < 0 || end <= start || uri.Query.Length < 2) return null;
            string route = raw.Substring(start + 1, end - start - 1);
            if (route.EndsWith("/", StringComparison.Ordinal)) route = route.Substring(0, route.Length - 1);
            var parts = route.Split('/');
            string seed = null;
            switch (uri.Host)
            {
                case "youtu.be":
                    if (!ValidId(route)) return null;
                    seed = route;
                    break;
                case "youtube-nocookie.com": case "www.youtube-nocookie.com":
                    if (parts[0] != "embed") return null;
                    goto case "youtube.com";
                case "youtube.com": case "www.youtube.com": case "m.youtube.com": case "music.youtube.com":
                    if (route == "playlist" || route == "watch") break;
                    if (parts.Length != 2 || (parts[0] != "shorts" && parts[0] != "embed") || !ValidId(parts[1])) return null;
                    if (route != "embed/videoseries") seed = parts[1];
                    break;
                default: return null;
            }

            string id = null;
            foreach (var field in uri.Query.Substring(1).Split('&'))
            {
                int eq = field.IndexOf('=');
                string key = Uri.UnescapeDataString(eq < 0 ? field : field.Substring(0, eq));
                if (key != "list" && key != "v") continue;
                if (eq < 0) return null;
                string value = Uri.UnescapeDataString(field.Substring(eq + 1));
                if (!ValidId(value)) return null;
                if (key == "list")
                {
                    if (id != null) return null;
                    id = value;
                }
                else
                {
                    if (seed != null) return null;
                    seed = value;
                }
            }
            if (id == null) return null;
            bool mix = id.StartsWith("RD", StringComparison.Ordinal);
            string path = mix && seed != null ? "watch?v=" + seed + "&list=" : "playlist?list=";
            return new PlaylistLink { Id = id, IsMix = mix, Url = "https://www.youtube.com/" + path + id };
        }
    }
}
