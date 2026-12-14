using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace WebX
{
    internal sealed class BookmarkSync
    {
        public sealed class Item
        {
            public string url { get; set; }
            public string title { get; set; }
        }

        // Every device writes its own file. Two PCs can publish while offline
        // without a cloud drive having to reconcile edits to the same file.
        sealed class Record
        {
            public int revision { get; set; }
            public Item link { get; set; }
            public string removed { get; set; }
        }

        sealed class Snapshot
        {
            public int version { get; set; }
            public Record[] bookmarks { get; set; }
        }

        sealed class Connection
        {
            public string folder { get; set; }
            public string device { get; set; }
            public string lastInput { get; set; }
            public Snapshot previous { get; set; }
        }

        const int MaxBytes = 4 * 1024 * 1024, FolderBytes = 8 * MaxBytes;
        const string Prefix = "WebX-Bookmarks-";
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly Regex Controls = new Regex(@"[\p{Cc}\p{Cf}]");
        static readonly Regex Digest = new Regex(@"\A[A-Za-z0-9+/]{43}=\z");
        static readonly Regex FileName = new Regex(@"\AWebX-Bookmarks-[0-9a-f]{32}\.json\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        readonly JavaScriptSerializer json = new JavaScriptSerializer {
            MaxJsonLength = MaxBytes + 65536, RecursionLimit = 8
        };
        readonly string settings;
        string device;
        Connection connection;

        public bool Connected { get { return connection != null; } }
        public string Folder { get { return Connected ? connection.folder : ""; } }

        public BookmarkSync(string dataFolder)
        {
            settings = Path.Combine(Path.GetFullPath(dataFolder), "BookmarkSync.json");
            if (!File.Exists(settings)) return;
            var saved = Parse<Connection>(Read(settings, MaxBytes + 65536));
            Guid id;
            if (!Guid.TryParseExact(saved.device, "N", out id)) throw Invalid();
            device = id.ToString("N");
            if (saved.folder == null && saved.previous == null) return;
            if (String.IsNullOrEmpty(saved.folder) || !Path.IsPathRooted(saved.folder) ||
                saved.previous == null) throw Invalid();
            connection = saved;
        }

        public Item[] Connect(string folder, Item[] local)
        {
            if (Connected) throw new InvalidOperationException("Disconnect the current folder first.");
            if (String.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))
                throw new InvalidDataException("Choose a folder for your bookmarks.");
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            return Merge(new Connection {
                folder = Path.GetFullPath(folder), device = device ?? Guid.NewGuid().ToString("N")
            }, local, false);
        }

        public Item[] Sync(Item[] local, bool userEdited = false)
        {
            if (!Connected) throw new InvalidOperationException("Choose a folder for bookmark sync.");
            return Merge(connection, local, userEdited);
        }

        public void Disconnect()
        {
            if (!Connected) return;
            // Reuse the same device file if this profile reconnects. Forget
            // the folder and the local merge history, retaining only a random ID.
            Write(settings, json.Serialize(new { device }));
            connection = null;
        }

        static string Hash(string value)
        {
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Utf8.GetBytes(value)));
        }

        static InvalidDataException Invalid()
        {
            return new InvalidDataException("A WebX bookmark file is unreadable or has invalid links. Check the sync folder.");
        }

        static InvalidDataException Limit()
        {
            return new InvalidDataException("Too many bookmarks or devices for this sync folder. Choose a smaller collection.");
        }

        static string Key(Item link)
        {
            if (link == null || String.IsNullOrEmpty(link.url) || link.url.Length > 32760 ||
                !Address.IsWeb(link.url) || Controls.IsMatch(link.url) ||
                String.IsNullOrWhiteSpace(link.title) || link.title.Length > 240 ||
                Controls.IsMatch(link.title)) throw Invalid();
            return Hash(link.url);
        }

        // Deletions retain only a URL digest. Revisions advance per URL, so
        // a PC with a fast clock cannot keep winning future edits. Concurrent
        // edits beat deletion and ties resolve identically on every device.
        static void Apply(Dictionary<string, Record> entries, string key, Record change)
        {
            Record old;
            if (!entries.TryGetValue(key, out old) || change.revision > old.revision ||
                (change.revision == old.revision && change.link != null &&
                 (old.link == null || String.CompareOrdinal(change.link.title, old.link.title) > 0)))
                entries[key] = change;
        }

        static void Include(Dictionary<string, Record> entries, List<string> order, Snapshot snapshot)
        {
            if (snapshot.version != 1 || snapshot.bookmarks == null) throw Invalid();
            var seen = new HashSet<string>();
            foreach (var record in snapshot.bookmarks)
            {
                if (record == null || record.revision < 1)
                    throw Invalid();
                string key;
                if (record.link == null)
                {
                    key = record.removed;
                    if (key == null || !Digest.IsMatch(key)) throw Invalid();
                }
                else
                {
                    if (record.removed != null) throw Invalid();
                    key = Key(record.link);
                }
                if (!seen.Add(key)) throw Invalid();
                if (!entries.ContainsKey(key)) order.Add(key);
                Apply(entries, key, record);
            }
        }

        Item[] Merge(Connection state, Item[] local, bool userEdited)
        {
            if (local == null) throw Invalid();
            if (local.Length > 10000) throw Limit();
            var order = new List<string>();
            var links = new Dictionary<string, Item>();
            foreach (var item in local)
            {
                string key = Key(item);
                if (links.ContainsKey(key)) continue;
                order.Add(key);
                links.Add(key, new Item { url = item.url, title = item.title });
            }
            string input = Hash(Serialize(local, MaxBytes));
            var previous = new Dictionary<string, Record>();
            if (state.previous != null) Include(previous, order, state.previous);
            var merged = new Dictionary<string, Record>(previous);

            string mine = Path.Combine(state.folder, Prefix + state.device + ".json");
            string current = null;
            int files = 0, bytes = 0;
            foreach (string file in Directory.EnumerateFiles(state.folder, Prefix + "*.json"))
            {
                if (!FileName.IsMatch(Path.GetFileName(file))) continue;
                if (++files > 64) throw Limit();
                string data = Read(file, MaxBytes);
                if (file.Equals(mine, StringComparison.OrdinalIgnoreCase)) current = data;
                else bytes += Utf8.GetByteCount(data);
                if (bytes > FolderBytes) throw Limit();
                Include(merged, order, Parse<Snapshot>(data));
            }
            if (files == 64 && current == null) throw Limit();

            // A window can retry before it applies our previous response.
            // Don't interpret an identical stale input as undoing that merge.
            if (userEdited || input != state.lastInput)
            {
                foreach (var entry in links)
                {
                    Record old;
                    if (!previous.TryGetValue(entry.Key, out old))
                    {
                        // The first connection imports existing names. A
                        // bookmark saved locally can revive a removed link.
                        if (merged.TryGetValue(entry.Key, out old) && old.link != null) continue;
                    }
                    if (old != null && old.link != null && old.link.title == entry.Value.title) continue;
                    Apply(merged, entry.Key, new Record {
                        link = entry.Value, revision = old == null ? 1 : checked(old.revision + 1)
                    });
                }
                // A fresh or temporarily unavailable local store might have
                // no links in common with the previous profile. In that case,
                // only delete existing bookmarks after an explicit edit.
                if (userEdited || previous.Any(e => e.Value.link != null && links.ContainsKey(e.Key)))
                    foreach (var entry in previous)
                        if (entry.Value.link != null && !links.ContainsKey(entry.Key))
                            Apply(merged, entry.Key, new Record {
                                removed = entry.Key, revision = checked(entry.Value.revision + 1)
                            });
            }

            var snapshot = new Snapshot { version = 1, bookmarks = order.Distinct().Select(k => merged[k]).ToArray() };
            var result = snapshot.bookmarks.Where(r => r.link != null)
                .Select(r => new Item { url = r.link.url, title = r.link.title }).ToArray();
            if (result.Length > 10000) throw Limit();
            var next = new Connection {
                device = state.device, folder = state.folder, previous = snapshot, lastInput = input
            };
            string shared = Serialize(snapshot, MaxBytes);
            string config = Serialize(next, MaxBytes + 65536);
            if (bytes + Utf8.GetByteCount(shared) > FolderBytes) throw Limit();
            if (current != shared) Write(mine, shared);
            if (state.previous == null || current != shared || state.lastInput != input ||
                Serialize(state, MaxBytes + 65536) != config)
                Write(settings, config);
            device = next.device;
            connection = next;
            return result;
        }

        static string Read(string path, int limit)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (stream.Length > limit) throw Limit();
                using (var reader = new StreamReader(stream, Utf8, false))
                {
                    try { return reader.ReadToEnd(); }
                    catch (DecoderFallbackException) { throw Invalid(); }
                }
            }
        }

        T Parse<T>(string data) where T : class
        {
            try
            {
                var value = json.Deserialize<T>(data);
                if (value == null) throw Invalid();
                return value;
            }
            catch (ArgumentException) { throw Invalid(); }
            catch (InvalidOperationException) { throw Invalid(); }
            catch (FormatException) { throw Invalid(); }
            catch (OverflowException) { throw Invalid(); }
        }

        string Serialize(object value, int limit)
        {
            string data;
            try { data = json.Serialize(value); }
            catch (InvalidOperationException) { throw Limit(); }
            if (Utf8.GetByteCount(data) > limit) throw Limit();
            return data;
        }

        static void Write(string path, string data)
        {
            string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (stream)
                using (var writer = new StreamWriter(stream, Utf8)) writer.Write(data);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
