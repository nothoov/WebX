using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace WebX
{
#if !IMPORT_TEST
    sealed partial class Browser
    {
        async Task ImportBrave(Command c)
        {
            if (privateWindow || active == null || active.Private) return;
            int generation = interfaceGeneration;
            string message = await Task.Run(() => {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"BraveSoftware\Brave-Browser\User Data");
                object reply;
                if (c.cmd == "importSources")
                {
                    try { reply = new { kind=c.cmd, sources=BrowserImport.Sources(root), error="" }; }
                    catch { reply = new { kind=c.cmd, sources=new object[0], error="WebX couldn’t list Brave profiles." }; }
                }
                else reply = BrowserImport.Read(root,c.id,c.history,c.bookmarks);
                return new JavaScriptSerializer { MaxJsonLength=8000000 }.Serialize(reply);
            });
            if (!ready || WindowEnding || active == null || generation != interfaceGeneration) return;
            if (active.Private) { Send(new { kind=c.cmd, id=c.id, error="Import canceled. Open a regular tab to try again." }); return; }
            PostInterface(message);
        }
    }
#endif

    internal static class BrowserImport
    {
        internal sealed class Source
        {
            public int id;
            public string label;
            public bool history, bookmarks;
        }

        internal class Bookmark { public string url, title; public string[] folder; }
        internal sealed class Visit : Bookmark { public long at; }
        internal sealed class Result
        {
            public string kind="browserImport", error="";
            public int id;
            public bool truncated;
            public List<Bookmark> bookmarks = new List<Bookmark>();
            public List<Visit> history = new List<Visit>();
        }

        static string Label(int id)
        {
            return id == 0 ? "Default" : "Profile " + id.ToString(CultureInfo.InvariantCulture);
        }

        static bool Plain(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }

        static bool Available(string file) { return File.Exists(file) && Plain(file); }

        internal static Source[] Sources(string root)
        {
            var profiles = new List<Source>();
            if (!Directory.Exists(root) || !Plain(root)) return profiles.ToArray();
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                string name = Path.GetFileName(folder);
                int id = 0;
                if (name != "Default" && (!name.StartsWith("Profile ",StringComparison.Ordinal) ||
                    !Int32.TryParse(name.Substring(8),NumberStyles.None,CultureInfo.InvariantCulture,out id) ||
                    name != Label(id))) continue;
                if (!Plain(folder)) continue;
                bool history = Available(Path.Combine(folder,"History"));
                bool bookmarks = Available(Path.Combine(folder,"Bookmarks"));
                if (history || bookmarks)
                    profiles.Add(new Source { id=id, label=name, history=history, bookmarks=bookmarks });
            }
            return profiles.OrderBy(p => p.id).ToArray();
        }

        internal static Result Read(string root, int id, bool history, bool bookmarks)
        {
            var result = new Result { id=id };
            if (!history && !bookmarks) { result.error="Choose bookmarks or history."; return result; }
            string error = "That Brave profile isn’t available. Choose another profile.";
            try
            {
                string folder = Path.Combine(root,Label(id));
                if (id < 0 || !Plain(root) || !Plain(folder)) throw new InvalidDataException();
                if (bookmarks)
                {
                    error = "WebX couldn’t read Brave bookmarks. Try importing a bookmarks HTML file.";
                    ReadBookmarks(Path.Combine(folder,"Bookmarks"),result);
                }
                if (history)
                {
                    error = "WebX couldn’t read Brave history. Close Brave and try again.";
                    ReadHistory(Path.Combine(folder,"History"),result);
                }
                return result;
            }
            catch { return new Result { id=id, error=error }; }
        }

        // Leave room in shell storage for existing data. Count the escaped JSON, including titles.
        static bool Fits(Bookmark item, int count, int limit, ref int space, Result result)
        {
            space -= new JavaScriptSerializer().Serialize(item).Length + 1;
            if (count < limit && space >= 0) return true;
            result.truncated = true;
            return false;
        }

        static readonly Regex Controls = new Regex(@"[\p{Cc}\p{Cf}]");
        static bool Valid(string url)
        {
            return url != null && url.Length <= 32760 && Address.IsWeb(url) && !Controls.IsMatch(url);
        }

        static string Title(string title, string url)
        {
            title = Controls.Replace(title ?? "", " ").Trim();
            if (title.Length == 0) return new Uri(url).Host;
            if (title.Length <= 240) return title;
            return title.Substring(0,Char.IsHighSurrogate(title[239]) ? 239 : 240);
        }

        static object Field(object node, string key)
        {
            var obj = node as Dictionary<string,object>;
            object value;
            return obj != null && obj.TryGetValue(key,out value) ? value : null;
        }

        static IEnumerable<Bookmark> Links(object node,string[] path)
        {
            if (Field(node,"type") as string == "url")
            {
                string url = Field(node,"url") as string;
                if (Valid(url)) yield return new Bookmark { url=url, title=Title(Field(node,"name") as string,url), folder=path };
                yield break;
            }
            var children = Field(node,"children") as object[];
            if (children == null) yield break;
            string name = Controls.Replace(Field(node,"name") as string ?? "", " ").Trim();
            if (name.Length > 0 && path.Length < 24)
            {
                if (name.Length > 96) name = name.Substring(0,Char.IsHighSurrogate(name[95]) ? 95 : 96);
                path = path.Concat(new[]{name}).ToArray();
            }
            foreach (var child in children)
                foreach (var link in Links(child,path)) yield return link;
        }

        static void ReadBookmarks(string path, Result result)
        {
            const int maxSize = 32 * 1024 * 1024;
            if (!Available(path)) throw new InvalidDataException();
            object roots;
            using (var file = File.OpenRead(path))
            using (var reader = new StreamReader(file,Encoding.UTF8))
            {
                if (file.Length > maxSize) throw new InvalidDataException();
                var json = new JavaScriptSerializer { MaxJsonLength=maxSize, RecursionLimit=256 };
                roots = Field(json.DeserializeObject(reader.ReadToEnd()),"roots");
            }
            if (!(roots is Dictionary<string,object>)) throw new InvalidDataException();
            int space = 1000000;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in new[] { "bookmark_bar", "other", "synced" })
                foreach (var link in Links(Field(roots,name),new string[0]))
                {
                    if (!seen.Add(link.url)) continue;
                    if (!Fits(link,result.bookmarks.Count,3000,ref space,result)) return;
                    result.bookmarks.Add(link);
                }
        }

        const int ReadOnly = 1, UriFilename = 0x40, Row = 100, Done = 101;
        const string SQLite = "winsqlite3.dll";
        [DllImport(SQLite)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(SQLite)] static extern int sqlite3_prepare_v2(IntPtr db, string sql, int size, out IntPtr statement, IntPtr tail);
        [DllImport(SQLite)] static extern int sqlite3_step(IntPtr statement);
        [DllImport(SQLite)] static extern IntPtr sqlite3_column_text16(IntPtr statement, int index);
        [DllImport(SQLite)] static extern int sqlite3_column_bytes16(IntPtr statement, int index);
        [DllImport(SQLite)] static extern long sqlite3_column_int64(IntPtr statement, int index);
        [DllImport(SQLite)] static extern int sqlite3_finalize(IntPtr statement);
        [DllImport(SQLite)] static extern int sqlite3_close(IntPtr db);

        static string Text(IntPtr statement, int index)
        {
            IntPtr value = sqlite3_column_text16(statement,index);
            return value == IntPtr.Zero ? "" : Marshal.PtrToStringUni(value,sqlite3_column_bytes16(statement,index) / 2);
        }

        static void ReadHistory(string path, Result result)
        {
            if (!Available(path)) throw new InvalidDataException();
            // Hold a read handle that excludes writers. Immutable SQLite opens cannot create
            // sidecars, but also ignore pending changes, so reject an unfinished transaction.
            using (File.OpenRead(path))
            {
                foreach (string suffix in new[] { "-wal", "-journal" })
                    if (File.Exists(path+suffix) && new FileInfo(path+suffix).Length > 0) throw new IOException();
                byte[] uri = Encoding.UTF8.GetBytes(new Uri(path).AbsoluteUri + "?mode=ro&immutable=1\0");
                IntPtr db = IntPtr.Zero, statement = IntPtr.Zero;
                try
                {
                    if (sqlite3_open_v2(uri,out db,ReadOnly | UriFilename,IntPtr.Zero) != 0) throw new IOException();
                    const string sql = "SELECT url, substr(title,1,240), last_visit_time FROM urls " +
                        "WHERE hidden=0 AND last_visit_time>11644473600000000 AND length(url)<=32760 " +
                        "AND (url LIKE 'https://%' OR url LIKE 'http://%') ORDER BY last_visit_time DESC LIMIT 20001";
                    if (sqlite3_prepare_v2(db,sql,-1,out statement,IntPtr.Zero) != 0) throw new InvalidDataException();
                    int status, rows=0, space=2500000;
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    while ((status = sqlite3_step(statement)) == Row)
                    {
                        if (++rows > 20000) { result.truncated=true; break; }
                        string url = Text(statement,0);
                        // Chromium stores microseconds since 1601. WebX uses Unix milliseconds.
                        long at = sqlite3_column_int64(statement,2) / 1000 - 11644473600000L;
                        if (at <= 0 || at > 253402300799999L || !Valid(url) || !seen.Add(url)) continue;
                        var visit = new Visit { url=url, title=Title(Text(statement,1),url), at=at };
                        if (!Fits(visit,result.history.Count,10000,ref space,result)) break;
                        result.history.Add(visit);
                    }
                    if (status != Row && status != Done) throw new InvalidDataException();
                }
                finally
                {
                    if (statement != IntPtr.Zero) sqlite3_finalize(statement);
                    if (db != IntPtr.Zero) sqlite3_close(db);
                }
            }
        }
    }
}
