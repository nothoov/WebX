using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Manifest = System.Collections.Generic.Dictionary<string,object>;

namespace WebX
{
    internal static class ExtensionUpgrade
    {
        // https://developer.chrome.com/docs/extensions/reference/manifest/version
        static Version ParseVersion(string text)
        {
            if (String.IsNullOrEmpty(text) || text.Length > 23) throw Invalid();
            var fields = text.Split('.');
            if (fields.Length > 4) throw Invalid();
            var numbers = new ushort[4];
            for (int i = 0; i < fields.Length; i++)
            {
                if (!UInt16.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]) ||
                    fields[i] != numbers[i].ToString(CultureInfo.InvariantCulture)) throw Invalid();
            }
            if (numbers.All(n => n == 0)) throw Invalid();
            return new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        }

        internal static int CompareVersion(string candidate, string installed)
        {
            return ParseVersion(candidate).CompareTo(ParseVersion(installed));
        }

        static InvalidDataException Invalid()
        {
            return new InvalidDataException("Check the extension manifest and version number.");
        }

        // JavaScriptSerializer silently drops duplicate keys. Count separators
        // outside strings before and after parsing to catch ambiguous manifests.
        static int PropertyCount(string text)
        {
            bool quoted = false;
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted && c == '\\') i++;
                else if (c == '"') quoted = !quoted;
                else if (!quoted && c == ':')
                {
                    int end = i - 1;
                    while (end >= 0 && Char.IsWhiteSpace(text[end])) end--;
                    if (end < 0 || text[end] != '"') throw Invalid();
                    count++;
                }
                else if (!quoted && c == '\'') throw Invalid();
            }
            if (quoted) throw Invalid();
            return count;
        }

        static Manifest Parse(JavaScriptSerializer json, string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > json.MaxJsonLength) throw Invalid();
            var data = json.DeserializeObject(text) as Manifest;
            object version;
            if (data == null || !data.TryGetValue("manifest_version", out version) || !Object.Equals(version, 3) ||
                !data.TryGetValue("version", out version) || PropertyCount(text) != PropertyCount(json.Serialize(data)))
                throw Invalid();
            ParseVersion(version as string);
            object external;
            if (data.TryGetValue("externally_connectable", out external))
            {
                var settings = external as Manifest;
                if (settings == null) throw Invalid();
                Strings(settings, "matches");
                Strings(settings, "ids");
            }
            return data;
        }

        static object[] ArrayField(Manifest data, string key)
        {
            object value;
            if (!data.TryGetValue(key, out value)) return new object[0];
            if (!(value is object[])) throw Invalid();
            return (object[])value;
        }

        static HashSet<string> Strings(Manifest data, string key)
        {
            var values = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in ArrayField(data, key))
            {
                var value = item as string;
                if (String.IsNullOrWhiteSpace(value) || value.Any(Char.IsControl) || value.Trim() != value)
                    throw Invalid();
                values.Add(value);
            }
            return values;
        }

        // Keep each script's origins tied to its restrictions. Combining all
        // matches into one set would miss moving a host into MAIN or all frames.
        static Dictionary<string, HashSet<string>> ScriptAccess(JavaScriptSerializer json, Manifest data)
        {
            var result = new Dictionary<string, HashSet<string>>();
            foreach (var entry in ArrayField(data, "content_scripts"))
            {
                var script = entry as Manifest;
                if (script == null) throw Invalid();
                var matches = Strings(script, "matches");
                if (matches.Count == 0) throw Invalid();
                var scope = new SortedDictionary<string,object>(script, StringComparer.Ordinal);
                scope.Remove("matches");
                // A rebuilt bundle can have different file names. Keep the
                // distinction between injecting styles and executable code.
                scope["js"] = Strings(script, "js").Count != 0;
                scope["css"] = Strings(script, "css").Count != 0;
                if (!(bool)scope["js"] && !(bool)scope["css"]) throw Invalid();
                foreach (var key in new[] { "exclude_matches", "include_globs", "exclude_globs" })
                    if (script.ContainsKey(key)) scope[key] = Strings(script, key).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                foreach (var key in new[] { "all_frames", "match_about_blank", "match_origin_as_fallback" })
                    if (script.ContainsKey(key) && !(script[key] is bool)) throw Invalid();
                object value;
                if (script.TryGetValue("world", out value) && !new[] { "ISOLATED", "MAIN" }.Contains(value as string))
                    throw Invalid();
                if (script.TryGetValue("run_at", out value) &&
                    !new[] { "document_start", "document_end", "document_idle" }.Contains(value as string)) throw Invalid();
                string group = json.Serialize(scope);
                HashSet<string> hosts;
                if (result.TryGetValue(group, out hosts)) hosts.UnionWith(matches);
                else result.Add(group, matches);
            }
            return result;
        }

        internal static bool NeedsReview(string oldManifest, string newManifest)
        {
            try
            {
                var json = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 32 };
                var old = Parse(json, oldManifest);
                var next = Parse(json, newManifest);
                foreach (var key in new[] { "permissions", "optional_permissions", "host_permissions", "optional_host_permissions" })
                {
                    if (!Strings(next, key).IsSubsetOf(Strings(old, key))) return true;
                    old.Remove(key);
                    next.Remove(key);
                }
                var previous = ScriptAccess(json, old);
                foreach (var script in ScriptAccess(json, next))
                {
                    HashSet<string> hosts;
                    if (!previous.TryGetValue(script.Key, out hosts) || !script.Value.IsSubsetOf(hosts)) return true;
                }

                // Everything except known presentation fields and the grants
                // checked above must stay unchanged, including additions AND
                // removals to externally_connectable, CSP and future capabilities.
                foreach (var key in new[] { "content_scripts", "version", "version_name", "name", "short_name",
                    "description", "author", "homepage_url", "icons", "minimum_chrome_version" })
                {
                    old.Remove(key);
                    next.Remove(key);
                }
                if (old.Count != next.Count) return true;
                foreach (var field in next)
                {
                    object prior;
                    if (!old.TryGetValue(field.Key, out prior) || json.Serialize(field.Value) != json.Serialize(prior))
                        return true;
                }
                return false;
            }
            catch (Exception) { return true; } // Parse failures never grant silent installation.
        }
    }
}
