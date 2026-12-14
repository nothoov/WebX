// csc /codepage:65001 /r:System.Security.dll LoginVault.cs Tests\LoginVaultTests.cs
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace WebX
{
    internal static class LoginVaultTests
    {
        const string Site = "https://example.test";
        static int checks;

        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }

        static void Reject<T>(Action action, string message) where T : Exception
        {
            try { action(); }
            catch (T) { checks++; return; }
            throw new Exception(message);
        }

        static void Origins()
        {
            Check(LoginVault.OriginFor("HTTPS://EXAMPLE.test:443/path?a=1#part") == Site, "Default HTTPS port");
            Check(LoginVault.OriginFor(Site + ":8443/login") == Site + ":8443", "Non-default port");
            Check(LoginVault.OriginFor("https://sub.example.test/") != Site, "No subdomain sharing");
            Check(LoginVault.OriginFor("https://[::1]:444/") == "https://[::1]:444", "IPv6 port");
            Check(LoginVault.OriginFor("https://xn--bcher-kva.test/") == "https://xn--bcher-kva.test", "ASCII IDN");
            foreach (var bad in new[] {
                null, "", "example.test", "http://example.test", "file:///test", "https:///example.test",
                "https://@example.test", "https://u:p@example.test/", "https://example.test\\@other.test",
                "https://bücher.test", "https://%65xample.test", "https://127.1", "https://example.test:0",
                "https://example.test:65536", "https://example.test:\t443", "https://example.test\n"
            }) Check(LoginVault.OriginFor(bad) == null, "Ambiguous or invalid address accepted");
        }

        static void Store(string folder)
        {
            var vault = new LoginVault(folder);
            var other = new LoginVault(folder);
            string path = Path.Combine(folder, "Logins.dat");
            Check(vault.List().Length == 0 && !File.Exists(path), "Empty vault");
            const string name = "test-account@example.test", password = "  fictional-密碼-🔏  ";
            string first = vault.Save(null, Site + "/signin", name, password, true);
            var info = other.List().Single();
            Check(info.Id == first && info.Origin == Site && info.Username == name && info.AutoLogin, "Metadata");
            Check(!(info is LoginVault.Login) && info.GetType().GetField("Password") == null, "List exposed password");
            Check(other.Read(first).Password == password, "Round trip");
            string bytes = Encoding.UTF8.GetString(File.ReadAllBytes(path));
            Check(!bytes.Contains(name) && !bytes.Contains(password) && !bytes.Contains(Site), "Plaintext persisted");

            Reject<ArgumentException>(() => vault.Save(null, "http://example.test", name, password, false), "HTTP accepted");
            Reject<ArgumentException>(() => vault.Save(null, Site, "x\0y", password, false), "Control in username");
            Reject<ArgumentException>(() => vault.Save(null, Site, "", "", false), "Empty password");
            Reject<ArgumentException>(() => vault.Save(null, Site, "", null, false), "Missing password");
            Reject<ArgumentException>(() => vault.Save(null, Site, new string('a', 1025), password, false), "Long username");
            Reject<ArgumentException>(() => vault.Save(null, Site, "", new string('a', 4097), false), "Long password");
            Reject<InvalidOperationException>(() => vault.Save(null, Site, name, "other", false), "Duplicate account");

            string port = vault.Save("", Site + ":444", name, "elsewhere", true);
            Reject<ArgumentException>(() => vault.Save(port, Site, "moved", null, false), "Password moved across ports");
            string renamed = other.Save(port, Site + ":444", "renamed", null, true);
            Check(vault.Read(port) == null && vault.Read(renamed).Password == "elsewhere", "Retain password on edit");
            string second = other.Save(null, Site, "another", "second", true);
            var old = vault.List().Single(e => e.Username == name && e.Origin == Site);
            Check(old.Id != first && !old.AutoLogin && vault.Read(first) == null, "Default switch kept stale ID");
            Check(vault.Read(old.Id).Password == password && vault.Read(second).AutoLogin &&
                vault.Read(renamed).AutoLogin, "Default switch crossed ports or lost a password");
            string edited = vault.Save(second, Site, "another", "replacement", true);
            Check(edited != second && other.Read(second) == null && other.Read(edited).Password == "replacement", "Edit");
            Reject<InvalidOperationException>(() => other.Save(second, Site, "another", "stale", true), "Stale edit");
            Reject<InvalidOperationException>(() => other.Delete(second), "Stale delete");
            Reject<InvalidOperationException>(() => vault.Save(edited, Site, name, "oops", false), "Edit overwrote account");
            Check(other.Read(edited).Password == "replacement", "Failed edit changed vault");
            vault.Delete(edited);
            Check(other.Read(edited) == null && other.List().Length == 2, "Delete");

            byte[] saved = File.ReadAllBytes(path);
            saved[saved.Length - 1] ^= 1;
            File.WriteAllBytes(path, saved);
            Reject<CryptographicException>(() => vault.Save(null, Site, "new", "new", false), "Corrupt vault reset");
            Check(File.ReadAllBytes(path).SequenceEqual(saved), "Corrupt vault changed");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string link, string existing, IntPtr unused);

        static void Csv(string folder)
        {
            var vault = new LoginVault(folder);
            string csv = Path.Combine(folder, "selection.csv");
            string saved = vault.Save(null, Site, "saved", "old", true);
            const string header = "name,url,username,password,note\r\n";
            const string input = header +
                "Example,https://EXAMPLE.test:443/login,saved,do-not-overwrite,\r\n" +
                "Example,https://example.test/signin,\"case,敏\",\"  test,\"\"quoted\"\"  \",\"line 1\r\nline 2\"\r\n" +
                "Example,https://example.test/,\"case,敏\",duplicate,\r\n" +
                "Example,https://example.test/,\"CASE,敏\",different,\r\n" +
                "Example,https://sub.example.test/,,no-user,\r\n" +
                "Example,https://example.test:444/,saved,port,\r\n" +
                "Example,http://example.test/,other,http,\r\n" +
                "Example,https://user@example.test/,other,unsafe,\r\n" +
                "Example,https://example.test/,other,,\r\n" +
                "missing,field\r\n\r\n";
            File.WriteAllText(csv, input, new UTF8Encoding(true));
            var source = File.ReadAllBytes(csv);
            var plan = vault.Preview(csv);
            Check(plan.Count == 4 && plan.Duplicates == 2 && plan.Skipped == 4, "Preview counts");
            Check(vault.List().Length == 1 && source.SequenceEqual(File.ReadAllBytes(csv)), "Preview wrote data");
            Reject<ArgumentException>(() => new LoginVault(Path.Combine(folder, "other")).Import(plan), "Cross-vault plan");
            string race = new LoginVault(folder).Save(null, Site + ":444", "saved", "newest", false);
            File.WriteAllText(csv, header + "changed,https://changed.test/,other,changed,");
            Check(vault.Import(plan) == 3 && vault.Import(plan) == 0, "Snapshot merge");
            Check(vault.Read(saved).Password == "old" && vault.Read(saved).AutoLogin &&
                vault.Read(race).Password == "newest", "Import replaced saved login");
            var items = vault.List();
            Check(items.Length == 5 && items.Count(e => e.AutoLogin) == 1, "Imported automatic sign-in");
            Check(vault.Read(items.Single(e => e.Username == "case,敏").Id).Password == "  test,\"quoted\"  ",
                "Password punctuation or whitespace changed");
            Check(items.Any(e => e.Origin == "https://sub.example.test" && e.Username == ""), "Empty username");

            File.WriteAllText(csv, "password,username,URL\nexample,user,https://reordered.test", new UTF8Encoding(false));
            Check(vault.Preview(csv).Count == 1, "Reordered headers without BOM or trailing newline");
            foreach (string bad in new[] {
                "", "username,password", "url,username,URL,password", header + "a,b,c,\"unterminated,",
                header + "a,b,c,\"trailing\"data,", header + new string('x', 65537)
            })
            {
                File.WriteAllText(csv, bad);
                Reject<InvalidDataException>(() => vault.Preview(csv), "Malformed CSV accepted");
            }
            File.WriteAllBytes(csv, new byte[] { 0xff, 0x80 });
            Reject<DecoderFallbackException>(() => vault.Preview(csv), "Invalid UTF-8 accepted");
            Reject<InvalidDataException>(() => vault.Preview(Path.Combine(folder, "Logins.dat")), "Non-CSV accepted");
            File.WriteAllText(csv, header);
            string link = Path.Combine(folder, "link.csv");
            if (CreateHardLink(link, csv, IntPtr.Zero))
            {
                Reject<InvalidDataException>(() => vault.Preview(link), "Hard link followed");
                File.Delete(link);
            }
            using (var stream = File.OpenWrite(csv)) stream.SetLength(16 * 1024 * 1024 + 1);
            Reject<InvalidDataException>(() => vault.Preview(csv), "Oversized CSV accepted");
            Check(vault.List().Length == 5, "Rejected CSV changed saved logins");
        }

        static void ConcurrentWrites(string folder)
        {
            Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => {
                var vault = new LoginVault(folder);
                string id = vault.Save(null, Site, "user" + i, "test" + i, false);
                if (vault.Read(id).Password != "test" + i) throw new Exception("Concurrent read failed");
            });
            Check(new LoginVault(folder).List().Length == 24, "Lost updates");
            Check(Directory.GetFiles(folder, "*.tmp").Length == 0, "Temporary file left behind");
        }

        public static void Main()
        {
            Origins();
            foreach (var test in new Action<string>[] { Store, Csv, ConcurrentWrites })
            {
                string folder = Path.Combine(Path.GetTempPath(), "WebX-Vault-" + Guid.NewGuid().ToString("N"));
                try { test(folder); }
                finally
                {
                    if (Directory.Exists(folder))
                    {
                        foreach (string file in Directory.GetFiles(folder)) File.Delete(file);
                        Directory.Delete(folder);
                    }
                }
            }
            Console.WriteLine("Passed {0} login vault checks.", checks);
        }
    }
}
