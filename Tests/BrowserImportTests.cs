// csc /platform:x64 /define:IMPORT_TEST /r:System.Web.Extensions.dll Address.cs BrowserImport.cs Tests\BrowserImportTests.cs
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace WebX
{
    internal static class BrowserImportTests
    {
        [DllImport("winsqlite3.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int sqlite3_open16(string file,out IntPtr db);
        [DllImport("winsqlite3.dll")]
        static extern int sqlite3_exec(IntPtr db,byte[] sql,IntPtr callback,IntPtr context,IntPtr error);
        [DllImport("winsqlite3.dll")]
        static extern int sqlite3_close(IntPtr db);

        static int checks;
        static void Check(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }

        static void Fixture(string path,string sql)
        {
            IntPtr db;
            Check(sqlite3_open16(path,out db)==0,"Create fixture");
            try
            {
                var bytes=Encoding.UTF8.GetBytes(sql+"\0");
                Check(sqlite3_exec(db,bytes,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)==0,"Populate fixture");
            }
            finally { sqlite3_close(db); }
        }

        static object Link(string url,string name="")
        {
            return new { type="url", name, url };
        }

        static void Run(string root)
        {
            Check(BrowserImport.Sources(root).Length==0,"Missing root");
            var folder=Directory.CreateDirectory(Path.Combine(root,"Default")).FullName;
            var bookmarks=Path.Combine(folder,"Bookmarks");
            var history=Path.Combine(folder,"History");
            var json=new JavaScriptSerializer { MaxJsonLength=8000000 };
            var first=Link("https://example.test/one","First");
            var nested=new { type="folder", name="Daily news", children=new[] {
                first, Link("javascript:void(0)"), Link("file:///C:/test"), Link("https://user@host.test/"),
                Link("https://example.test/two","Two\npages")
            }};
            var roots=new {
                bookmark_bar=new { name="Toolbar", children=new object[] { first,nested } },
                other=new { children=new[] { Link("http://other.test/") } },
                synced=new { children=new[] { Link("https://mobile.test/") } }
            };
            File.WriteAllText(bookmarks,json.Serialize(new { roots }));
            Fixture(history,"CREATE TABLE urls(url TEXT,title TEXT,last_visit_time INTEGER,hidden INTEGER);" +
                "INSERT INTO urls VALUES('https://a.test/','Older',13344473600123456,0)," +
                "('https://a.test/','Newer',13344473600456789,0)," +
                "('https://b.test/','Zürich',13344473600789000,0)," +
                "('https://c.test/',NULL,13344473600789000,1)," +
                "('brave://settings/','Settings',13344473600789000,0)," +
                "('https://user@a.test/','Skip',13344473600789000,0)," +
                "('https://d.test/',NULL,0,0);");
            foreach (var name in new[] { "Profile 10","Profile 2","Profile 0","Profile 01","Guest Profile","System Profile" })
                File.Copy(bookmarks,Path.Combine(Directory.CreateDirectory(Path.Combine(root,name)).FullName,"Bookmarks"));
            var sources=BrowserImport.Sources(root);
            Check(sources.Select(s=>s.id).SequenceEqual(new[] { 0,2,10 }),"Profile selection or sort");
            Check(sources[0].history && sources[0].bookmarks && !sources[1].history && sources[1].bookmarks,"Availability");
            Check(BrowserImport.Read(root,-1,true,true).error!="","Invalid ID");
            Check(BrowserImport.Read(root,0,false,false).error!="","No selection");
            var before=File.ReadAllBytes(history);
            var saved=File.ReadAllBytes(bookmarks);
            var result=BrowserImport.Read(root,0,true,true);
            Check(result.error=="" && !result.truncated,"Combined import failed: "+result.error);
            Check(result.bookmarks.Count==4 && result.bookmarks[1].title=="Two pages" &&
                result.bookmarks[2].title=="other.test","Nested bookmarks, filtering or titles");
            Check(result.bookmarks[1].folder.SequenceEqual(new[]{"Toolbar","Daily news"}),"Nested bookmark path");
            Check(result.history.Count==2 && result.history[0].title=="Zürich" &&
                result.history[1].title=="Newer" && result.history[1].at==1700000000456L,"History order, filter or timestamp");
            Check(json.Serialize(result).Contains("\"at\":1700000000456"),"Shell history format");
            Check(before.SequenceEqual(File.ReadAllBytes(history)) && saved.SequenceEqual(File.ReadAllBytes(bookmarks)) &&
                Directory.GetFiles(folder).Length==2,"Import changed source files");
            using (File.Open(history,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite))
            {
                result=BrowserImport.Read(root,0,true,true);
                Check(result.error!="" && result.bookmarks.Count==0,"Partial import with history in use");
                Check(BrowserImport.Read(root,0,false,true).bookmarks.Count==4,"Bookmarks require unlocked history");
            }
            File.WriteAllText(history+"-wal","pending");
            Check(BrowserImport.Read(root,0,true,false).error!="","Pending history journal ignored");
            File.Delete(history+"-wal");
            File.WriteAllText(bookmarks,"{");
            Check(BrowserImport.Read(root,0,false,true).error!="","Broken bookmark file");
            Check(BrowserImport.Read(root,0,true,false).history.Count==2,"History requires bookmarks");
            var links=Enumerable.Range(0,3001).Select(n=>Link("https://example.test/"+n)).ToArray();
            File.WriteAllText(bookmarks,json.Serialize(new { roots=new { other=new { children=links } } }));
            Fixture(history,"WITH RECURSIVE seq(n) AS (VALUES(1) UNION ALL SELECT n+1 FROM seq WHERE n<10001) " +
                "INSERT INTO urls SELECT 'https://many.test/'||n,'Title',13344473600000000+n*1000,0 FROM seq;");
            result=BrowserImport.Read(root,0,true,true);
            Check(result.error=="" && result.truncated && result.history.Count==10000 &&
                result.bookmarks.Count==3000,"Import caps");
        }

        public static void Main()
        {
            var root=Path.Combine(Path.GetTempPath(),"WebX-Import-# %23 Ω-"+Guid.NewGuid().ToString("N"));
            try { Run(root); }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
            Console.WriteLine("Passed {0} browser import checks.",checks);
        }
    }
}
