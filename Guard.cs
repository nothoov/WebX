using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace WebX
{
    // A hostname list. The caller handles document requests and site exceptions.
    internal sealed class Guard
    {
        // Pack length-prefixed ASCII names into 64 KiB pages. A slot stores a
        // byte offset, with zero reserved for an empty slot. Every hit is checked
        // against the full name, so hash collisions cannot block unrelated sites.
        private readonly List<byte[]> pages = new List<byte[]> { new byte[65536] };
        private int[] slots = new int[256];
        private int next = 1;
        public int Count { get; private set; }

        public Guard(Stream list)
        {
            if (list == null) throw new ArgumentNullException("list");
            var idn = new IdnMapping();
            using (var reader = new StreamReader(list, Encoding.UTF8, true, 65536, true))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string host = line.Trim().TrimEnd('.');
                    if (host.Length == 0 || host[0] == '#' || host[0] == '!') continue;
                    if (host.IndexOf(':') >= 0)
                    {
                        IPAddress ip;
                        if (IPAddress.TryParse(host, out ip)) Add(ip.ToString());
                        continue;
                    }
                    for (int i = 0; i < host.Length; i++)
                    {
                        if (host[i] < 128) continue;
                        try { host = idn.GetAscii(host).TrimEnd('.'); }
                        catch (ArgumentException) { host = ""; }
                        break;
                    }
                    if (ValidName(host)) Add(host);
                }
            }
        }

        private static char Lower(char c)
        {
            return c >= 'A' && c <= 'Z' ? (char)(c + 32) : c;
        }

        private const uint Seed = 2166136261;
        private static uint Mix(uint hash, int c)
        {
            return unchecked((hash ^ (uint)c) * 16777619);
        }

        private int Find(string name, int start)
        {
            uint hash = Seed;
            for (int i = start; i < name.Length; i++) hash = Mix(hash, Lower(name[i]));
            int mask = slots.Length - 1;
            int slot = (int)(hash & (uint)mask);
            while (slots[slot] != 0)
            {
                int offset = slots[slot];
                byte[] page = pages[offset >> 16];
                int pos = offset & 65535;
                if (page[pos++] == name.Length - start)
                {
                    int i = start;
                    while (i < name.Length && page[pos++] == Lower(name[i])) i++;
                    if (i == name.Length) break;
                }
                slot = (slot + 1) & mask;
            }
            return slot;
        }

        private void Add(string name)
        {
            if (Count * 10 >= slots.Length * 7) Grow();
            int slot = Find(name, 0);
            if (slots[slot] != 0) return;
            if (next + name.Length >= 65536)
            {
                pages.Add(new byte[65536]);
                next = 0;
            }
            int index = pages.Count - 1;
            slots[slot] = (index << 16) | next;
            byte[] page = pages[index];
            page[next++] = (byte)name.Length;
            foreach (char c in name) page[next++] = (byte)Lower(c);
            Count++;
        }

        private void Grow()
        {
            int[] larger = new int[slots.Length * 2];
            int mask = larger.Length - 1;
            foreach (int offset in slots)
            {
                if (offset == 0) continue;
                byte[] page = pages[offset >> 16];
                int pos = offset & 65535;
                int end = pos + 1 + page[pos];
                uint hash = Seed;
                for (int i = pos + 1; i < end; i++) hash = Mix(hash, page[i]);
                int slot = (int)(hash & (uint)mask);
                while (larger[slot] != 0) slot = (slot + 1) & mask;
                larger[slot] = offset;
            }
            slots = larger;
        }

        private static bool ValidName(string host)
        {
            if (host.Length == 0 || host.Length > 253) return false;
            int length = 0;
            foreach (char c in host)
            {
                if (c == '.')
                {
                    if (length == 0) return false;
                    length = 0;
                    continue;
                }
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' ||
                      c == '-' || c == '_') || ++length > 63) return false;
            }
            return length != 0;
        }

        private static string Host(string url, out bool numeric)
        {
            numeric = false;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return null;
            switch (uri.Scheme)
            {
                case "http": case "https": case "ws": case "wss": break;
                default: return null;
            }
            if (uri.HostNameType == UriHostNameType.IPv6)
            {
                IPAddress ip;
                numeric = true;
                return IPAddress.TryParse(uri.IdnHost, out ip) ? ip.ToString() : null;
            }
            numeric = uri.HostNameType == UriHostNameType.IPv4;
            try { return uri.IdnHost.TrimEnd('.'); }
            catch (UriFormatException) { return null; }
        }

        // Only for new windows and their redirects. A campaign token in a
        // fragment, a nested return URL or a single analytics tag is not a match.
        internal static bool IsAdPopup(string destination)
        {
            Uri uri;
            if (!Uri.TryCreate(destination, UriKind.Absolute, out uri) ||
                (uri.Scheme != "http" && uri.Scheme != "https")) return false;
            string host;
            try { host = uri.IdnHost.TrimEnd('.'); }
            catch (UriFormatException) { return false; }
            if (host == "amliterreno.cfd" || host == "credalixy.com" ||
                host.EndsWith(".amliterreno.cfd", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".credalixy.com", StringComparison.OrdinalIgnoreCase)) return true;
            if (uri.Query.Length == 0) return false;
            bool cost = false, external = false, creative = false, campaign = false;
            foreach (var field in uri.Query.Substring(1).Split('&'))
            {
                int eq = field.IndexOf('=');
                if (eq < 1 || eq == field.Length - 1) continue;
                switch (Uri.UnescapeDataString(field.Substring(0, eq)).ToLowerInvariant())
                {
                    case "external_id": external = true; break;
                    case "creative_id": creative = true; break;
                    case "ad_campaign_id": campaign = true; break;
                    case "cost":
                        decimal price;
                        cost |= Decimal.TryParse(Uri.UnescapeDataString(field.Substring(eq + 1)),
                            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out price);
                        break;
                }
            }
            return cost && external && creative && campaign;
        }

        public bool Blocks(string requestUrl, string pageUrl)
        {
            bool numeric;
            string candidate = Host(requestUrl, out numeric);
            if (String.IsNullOrEmpty(candidate)) return false;
            int start = 0;
            while (true)
            {
                if (slots[Find(candidate, start)] != 0)
                {
                    if (start != 0) candidate = candidate.Substring(start);
                    // A listed parent shared by the page is exempt. A more specific
                    // rule for a tracking subdomain can still match independently.
                    bool pageNumeric;
                    string page = Host(pageUrl, out pageNumeric);
                    if (String.IsNullOrEmpty(page)) return true;
                    if (numeric || pageNumeric)
                        return !String.Equals(candidate, page, StringComparison.OrdinalIgnoreCase);
                    if (candidate.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                        candidate = candidate.Substring(4);
                    return !String.Equals(candidate, page, StringComparison.OrdinalIgnoreCase) &&
                           !page.EndsWith("." + candidate, StringComparison.OrdinalIgnoreCase);
                }
                if (numeric) return false;
                int dot = candidate.IndexOf('.', start);
                // Never treat the final label (e.g. "com") as a wildcard.
                if (dot < 0 || candidate.IndexOf('.', dot + 1) < 0) return false;
                start = dot + 1;
            }
        }
    }
}
