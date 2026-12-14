using System;
using System.IO;

namespace WebX
{
    internal static class ExtensionUpgradeTests
    {
        static int checks;
        static void Check(bool result, string title)
        {
            if (!result) throw new Exception("Extension update check failed: " + title);
            checks++;
        }

        static void InvalidVersion(string bad)
        {
            bool candidate = false, baseline = false;
            try { ExtensionUpgrade.CompareVersion(bad, "1"); } catch (InvalidDataException) { candidate = true; }
            try { ExtensionUpgrade.CompareVersion("1", bad); } catch (InvalidDataException) { baseline = true; }
            Check(candidate && baseline, "invalid version " + bad);
        }

        static string Manifest(string version, string fields)
        {
            return "{\"manifest_version\":3,\"name\":\"Test\",\"version\":\"" + version + "\"" +
                (fields == "" ? "" : "," + fields.Replace('\'','"')) + "}";
        }

        static bool Review(string before, string after)
        {
            return ExtensionUpgrade.NeedsReview(Manifest("1",before), Manifest("2",after));
        }

        static void Main()
        {
            Check(ExtensionUpgrade.CompareVersion("1","1.0.0.0") == 0,"trailing zero");
            Check(ExtensionUpgrade.CompareVersion("0.1","0.1.0.1") < 0,"fourth component");
            Check(ExtensionUpgrade.CompareVersion("1.10","1.9.65535.65535") > 0,"numeric ordering");
            Check(ExtensionUpgrade.CompareVersion("65535.65535.65535.65535","65535.65535.65535.65534") > 0,"largest version");
            foreach (string v in new[] { null, "", "0", "0.0.0.0", "0001", "1.02", "1.00", ".1","1.","1..2",
                "1.2.3.4.5", "65536", "0.1.65536", "1.-1", "+2", "1.2-beta", "1 2", " 2", "1\n", "2\0", "１" })
                InvalidVersion(v);

            Check(!Review("", ""),"version only");
            Check(!Review("'description':'A: test'","'description':'New','version_name':'beta'"),"description only");
            foreach (var key in new[] { "permissions", "host_permissions", "optional_permissions", "optional_host_permissions" })
            {
                string grant = "'" + key + "':";
                string a = key.Contains("host") ? "'https://example.test/*'" : "'tabs'";
                string b = key.Contains("host") ? "'<all_urls>'" : "'storage'";
                string one = grant + "[" + a + "]", both = grant + "[" + a + "," + b + "]";
                Check(Review(one,both), key + " added");
                Check(!Review(both,one), key + " reduced");
                Check(!Review(both,grant + "[" + b + "," + a + "]"), key + " reordered");
                Check(Review(one,grant + "[null]"), key + " malformed");
            }
            Check(Review("'optional_permissions':['storage']","'permissions':['storage']"),"promotion to required");
            const string script = "'content_scripts':[{'matches':['https://a.test/*','https://b.test/*'],'js':['a.js'],'all_frames':false}]";
            Check(!Review(script,script.Replace(",'https://b.test/*'","").Replace("a.js","bundle.2.js")),"narrower script");
            Check(!Review(script,""),"removed scripts");
            Check(Review(script,script.Replace("b.test","c.test")),"new script origin");
            Check(Review(script,script.Replace("false","true")),"subframes");
            Check(Review(script.Replace("'js'","'css'"),script),"CSS to JS");
            foreach (var flag in new[] { "'world':'MAIN'", "'run_at':'document_start'", "'match_about_blank':true",
                "'match_origin_as_fallback':true", "'include_globs':['*example*']", "'exclude_matches':['https://a.test/*']" })
                Check(Review(script.Replace("false}","false," + flag + "}"),script),"changed scope " + flag);
            const string pair = "'content_scripts':[{'matches':['https://a.test/*'],'js':['1.js']},{'matches':['https://b.test/*'],'js':['2.js'],'world':'MAIN'}]";
            Check(Review(pair,pair.Replace("a.test","c.test").Replace("b.test","a.test").Replace("c.test","b.test")),"origins swap worlds");

            foreach (var field in new[] { "'externally_connectable':{'matches':['https://example.test/*']}",
                "'content_security_policy':{'extension_pages':'script-src self'}",
                "'web_accessible_resources':[{'resources':['x'],'matches':['<all_urls>']}]",
                "'oauth2':{'client_id':'test','scopes':['a']}", "'unknown_future_capability':true" })
            {
                Check(!Review(field,field),"unchanged "+field);
                Check(Review("",field) && Review(field,""),"added or removed "+field);
            }
            foreach (var malformed in new[] {null, "{","[]","{}", Manifest("1","'permissions':null"),
                Manifest("1","permissions:[]"), Manifest("1","'externally_connectable':null"),
                Manifest("1","'externally_connectable':{'ids':[3]}"),
                Manifest("1",script.Replace("false}","false,'world':{}}")),
                Manifest("1",script.Replace("false}","false,'run_at':'unknown'}")),
                Manifest("0",""), Manifest("1","'permissions':[],'permissions':[]"), Manifest("1","'content_scripts':[{}]"),
                Manifest("1","'content_scripts':[{'matches':['<all_urls>'],'js':['a.js'],'all_frames':'true'}]"),
                Manifest("1","'optional_permissions':[{'tabs':true}]"), Manifest("1","").Replace(":3",":2")})
                Check(ExtensionUpgrade.NeedsReview(malformed,malformed),"malformed input");
            Console.WriteLine("Passed {0} extension upgrade checks.",checks);
        }
    }
}
