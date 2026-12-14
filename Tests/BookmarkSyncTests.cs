using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Item = WebX.BookmarkSync.Item;

namespace WebX
{
    internal static class BookmarkSyncTests
    {
        static int checks;
        static readonly Item[] Empty = new Item[0];

        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            checks++;
        }

        static void Reject(Action action, string reason)
        {
            try { action(); }
            catch (InvalidDataException) { checks++; return; }
            throw new Exception(reason);
        }

        static Item Link(string path, string title = "WebX")
        {
            return new Item { url = "https://example.test/" + path, title = title };
        }

        static void Run(string root)
        {
            string local = Path.Combine(root, "A");
            string folder = Directory.CreateDirectory(Path.Combine(root, "Shared Ω #1")).FullName;
            var a = new BookmarkSync(local);
            Check(!a.Connected && !Directory.Exists(local), "Disabled by default");
            var first = Link("Movie?v=1#chapter2", "A & B");
            var second = Link("movie?v=1#chapter2", "Two");
            var list = a.Connect(folder, new[] { first, first, second });
            Check(list.Length == 2 && list[0].title == first.title, "Deduplication and path case");
            var file = Directory.GetFiles(folder).Single();
            Check(!File.ReadAllText(file).Contains("folder"), "Shared file includes local path");
            var fresh = new BookmarkSync(Path.Combine(root, "Fresh"));
            Check(fresh.Connect(folder, Empty).Select(link => link.url).SequenceEqual(list.Select(link => link.url)),
                "First import changed bookmark order");
            a = new BookmarkSync(local);
            Check(a.Connected && a.Folder == folder, "Reopen existing connection");
            var b = new BookmarkSync(Path.Combine(root, "B"));
            var third = Link("third");
            var other = b.Connect(folder, new[] { third, Link("Movie?v=1#chapter2", "Other") });
            Check(other.Length == 3 && other[0].url == third.url &&
                other[1].title == first.title, "First merge preserves local order and existing name");
            Check(a.Sync(list).Length == 3 && a.Sync(list).Length == 3, "Concurrent stale window");
            list = a.Sync(list);
            list[0].title = "Renamed";
            list = a.Sync(list, true);
            other = b.Sync(other);
            Check(other[1].title == "Renamed", "Rename reaches other PC");
            list = a.Sync(new[] { list[0] }, true);
            other = b.Sync(other);
            Check(other.Length == 1 && other[0].title == "Renamed", "Deletion reaches other PC");
            Check(b.Sync(Empty).Length == 1, "Unexpected empty local data cleared every device");
            Check(b.Sync(Empty, true).Length == 0 && a.Sync(list).Length == 0, "Explicit last deletion");
            Check(!File.ReadAllText(file).Contains("example.test"), "Deleted URLs remain in current snapshot");
            list = a.Sync(new[] { second }, true);
            Check(list.Length == 1 && b.Sync(Empty).Length == 1, "Re-add deleted bookmark");
            var before = File.ReadAllBytes(file);
            a.Disconnect();
            Check(!new BookmarkSync(local).Connected && before.SequenceEqual(File.ReadAllBytes(file)),
                "Disconnect should only forget local configuration");
            int count = Directory.GetFiles(folder).Length;
            var settings = File.ReadAllText(Path.Combine(local, "BookmarkSync.json"));
            Check(!settings.Contains("example.test") && !settings.Contains("folder"), "Local sync data left behind");
            a = new BookmarkSync(local);
            Check(a.Connect(folder, Empty).Single().url == second.url, "Reconnect after disconnect");
            Check(Directory.GetFiles(folder).Length == count && new BookmarkSync(local).Connected,
                "Reconnecting a device created duplicate files");
            File.WriteAllText(Path.Combine(folder, "unrelated.json"), "not a bookmark file");
            Check(a.Sync(list).Length == 1, "Unrelated file broke sync");
            Directory.Move(folder, folder + ".offline");
            try { a.Sync(new[] { third }, true); throw new Exception("Missing folder silently recreated"); }
            catch (DirectoryNotFoundException) { checks++; }
            Directory.Move(folder + ".offline", folder);
            Check(a.Sync(list).Single().url == second.url, "Failed sync changed the baseline");
            Check(a.Sync(new[] { Link("new") }).Length == 2, "New local profile cleared previous links");
        }

        static void Concurrent(string root)
        {
            string x = Directory.CreateDirectory(Path.Combine(root, "X")).FullName;
            string y = Directory.CreateDirectory(Path.Combine(root, "Y")).FullName;
            var a = new BookmarkSync(Path.Combine(root, "C"));
            var b = new BookmarkSync(Path.Combine(root, "D"));
            var list = a.Connect(x, new[] { Link("same"), Link("other") });
            string one = Directory.GetFiles(x).Single();
            File.Copy(one, Path.Combine(y, Path.GetFileName(one)));
            var other = b.Connect(y, Empty);
            string two = Directory.GetFiles(y).Single(f => Path.GetFileName(f) != Path.GetFileName(one));
            list = a.Sync(new[] { Link("same", "Alpha"), Link("added-a") }, true);
            other = b.Sync(new[] { Link("same", "Beta"), Link("other", "Keep"), Link("added-b") }, true);
            File.Copy(one, Path.Combine(y, Path.GetFileName(one)), true);
            File.Copy(two, Path.Combine(x, Path.GetFileName(two)));
            list = a.Sync(list);
            other = b.Sync(other);
            Check(list.Length == 4 && other.Length == 4, "Offline additions or competing rename lost");
            Check(list.Single(l => l.url.EndsWith("same")).title ==
                other.Single(l => l.url.EndsWith("same")).title, "Concurrent rename diverged");
            Check(list.Single(l => l.url.EndsWith("other")).title == "Keep", "Delete won over concurrent edit");

            var c = new BookmarkSync(Path.Combine(root, "E"));
            var d = new BookmarkSync(Path.Combine(root, "F"));
            var folder = Directory.CreateDirectory(Path.Combine(root, "Both")).FullName;
            Parallel.Invoke(
                () => list = c.Connect(folder, new[] { Link("C") }),
                () => other = d.Connect(folder, new[] { Link("D") }));
            Check(c.Sync(list).Length == 2 && d.Sync(other).Length == 2, "Parallel writes lost links");
        }

        static void InvalidFiles(string root)
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "Input")).FullName;
            var a = new BookmarkSync(Path.Combine(root, "Invalid"));
            foreach (var url in new[] { "javascript:alert(1)", "data:text/html,", "file:///test",
                "https://user:pass@host/", "https://%40host.test/", "https://example.test/\n" })
                Reject(() => a.Connect(folder, new[] { new Item { url = url, title = "Unsafe" } }), "Unsafe link accepted");
            Reject(() => a.Connect(folder, new[] { Link("long", new string('a', 241)) }), "Long title");
            Reject(() => a.Connect(folder, Enumerable.Repeat(Link("many"), 10001).ToArray()), "Count cap");
            Check(!a.Connected && Directory.GetFiles(folder).Length == 0, "Rejected input was published");
            var links = a.Connect(folder, new[] { Link("safe") });
            string file = Directory.GetFiles(folder).Single();
            string valid = File.ReadAllText(file);
            foreach (var bad in new[] { "{", "null", "{}", valid.Replace("https:", "javascript:"),
                valid.Replace("https://", "https://user:pass@"), new string('x', 4 * 1024 * 1024 + 1) })
            {
                File.WriteAllText(file, bad);
                Reject(() => a.Sync(links), "Invalid shared file accepted");
                Check(File.ReadAllText(file) == bad, "Invalid shared file overwritten");
            }
            File.WriteAllText(file, valid);
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { a.Sync(links); throw new Exception("Shared file lock ignored"); }
                catch (IOException) { checks++; }
            }
            Check(a.Sync(links).Length == 1, "Valid file cannot recover");
        }

        public static void Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "WebX-Sync-" + Guid.NewGuid().ToString("N"));
            try { Run(root); Concurrent(root); InvalidFiles(root); }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            Console.WriteLine("Passed {0} bookmark sync checks.", checks);
        }
    }
}
