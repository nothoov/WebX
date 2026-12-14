using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace WebX
{
    internal sealed class LoginVault
    {
        internal class Entry
        {
            public readonly string Id, Origin, Username;
            public readonly bool AutoLogin;

            internal Entry(string id, string origin, string username, bool autoLogin)
            {
                Id = id;
                Origin = origin;
                Username = username;
                AutoLogin = autoLogin;
            }

            internal string Key { get { return Origin + "\0" + Username; } }
        }

        internal sealed class Login : Entry
        {
            public readonly string Password;

            internal Login(Entry entry, string password)
                : base(entry.Id, entry.Origin, entry.Username, entry.AutoLogin)
            {
                Password = password;
            }
        }

        internal sealed class ImportPlan
        {
            public readonly int Skipped, Duplicates, Count;
            internal readonly byte[] Snapshot;
            internal readonly string Destination;

            internal ImportPlan(string destination, byte[] snapshot, int count, int skipped, int duplicates)
            {
                Destination = destination;
                Snapshot = snapshot;
                Count = count;
                Skipped = skipped;
                Duplicates = duplicates;
            }
        }

        // Passwords stay separately protected when listing, merging or editing other accounts.
        sealed class Record
        {
            internal Entry Info;
            internal byte[] Secret;
        }

        const int MaxLogins = 10000, MaxCsv = 16 * 1024 * 1024, MaxVault = 32 * 1024 * 1024;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly byte[] VaultPurpose = Utf8.GetBytes("WebX.Logins.v1");
        static readonly byte[] SecretPurpose = Utf8.GetBytes("WebX.Password.v1");
        readonly string path;

        public LoginVault(string folder)
        {
            path = Path.Combine(Path.GetFullPath(folder), "Logins.dat");
        }

        public static string OriginFor(string url)
        {
            if (String.IsNullOrEmpty(url) || url.Length > 32768 ||
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (char c in url)
                if (Char.IsWhiteSpace(c) || Char.IsControl(c) || c == '\\') return null;

            int end = url.IndexOfAny(new[] { '/', '?', '#' }, 8);
            string authority = end < 0 ? url.Substring(8) : url.Substring(8, end - 8);
            // WebView2 serializes IDNs as ASCII. Reject ambiguous spellings instead of
            // mapping a Unicode hostname or an alternate numeric address to another site.
            foreach (char c in authority)
                if (c > 127 || c == '@' || c == '%') return null;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "https" ||
                uri.UserInfo.Length != 0 || uri.Port <= 0 ||
                (uri.HostNameType != UriHostNameType.Dns && uri.HostNameType != UriHostNameType.IPv4 &&
                 uri.HostNameType != UriHostNameType.IPv6)) return null;
            string host = uri.Host.ToLowerInvariant();
            if (uri.HostNameType == UriHostNameType.IPv6)
            {
                System.Net.IPAddress address;
                if (!System.Net.IPAddress.TryParse(uri.DnsSafeHost, out address)) return null;
                host = "[" + address + "]";
            }
            string port = ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
            string expected = host + (uri.IsDefaultPort ? "" : port);
            if (!String.Equals(authority, expected, StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(authority, host + port, StringComparison.OrdinalIgnoreCase)) return null;
            return "https://" + expected;
        }

        static bool ValidUser(string username)
        {
            return username != null && username.Length <= 1024 &&
                !username.Any(c => Char.IsControl(c) || Char.GetUnicodeCategory(c) == UnicodeCategory.Format);
        }

        static bool ValidPassword(string password)
        {
            return !String.IsNullOrEmpty(password) && password.Length <= 4096 &&
                password.IndexOfAny(new[] { '\0', '\r', '\n' }) < 0;
        }

        static byte[] Protect(byte[] data, byte[] purpose)
        {
            try { return ProtectedData.Protect(data, purpose, DataProtectionScope.CurrentUser); }
            finally { Array.Clear(data, 0, data.Length); }
        }

        static Record Create(string origin, string username, string password, bool autoLogin, Record previous = null)
        {
            if (password == null && (previous == null || previous.Info.Origin != origin))
                throw new ArgumentException("Enter a password for this site.");
            return new Record {
                Info = new Entry(Guid.NewGuid().ToString("N"), origin, username, autoLogin),
                Secret = password == null ? previous.Secret : Protect(Utf8.GetBytes(password), SecretPurpose)
            };
        }

        public Entry[] List()
        {
            return Load().Select(row => row.Info).ToArray();
        }

        public Login Read(string id)
        {
            var row = Load().Find(item => item.Info.Id == id);
            if (row == null) return null;
            byte[] clear = ProtectedData.Unprotect(row.Secret, SecretPurpose, DataProtectionScope.CurrentUser);
            try
            {
                string password = Utf8.GetString(clear);
                if (!ValidPassword(password)) throw new InvalidDataException();
                return new Login(row.Info, password);
            }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        public string Save(string id, string origin, string username, string password, bool autoLogin)
        {
            origin = OriginFor(origin);
            if (origin == null || !ValidUser(username) || (password != null && !ValidPassword(password)))
                throw new ArgumentException("Check the HTTPS address, username and password.");
            using (LockForWrite())
            {
                var rows = Load();
                var previous = String.IsNullOrEmpty(id) ? null : Remove(rows, id);
                var next = Create(origin, username, password, autoLogin, previous);
                if (rows.Count >= MaxLogins) throw new InvalidOperationException("The password manager is full.");
                foreach (var row in rows)
                {
                    var info = row.Info;
                    if (info.Origin != origin) continue;
                    if (info.Username == username) throw new InvalidOperationException("This account is already saved.");
                    // IDs identify a particular revision, including its automatic sign-in permission.
                    if (autoLogin && info.AutoLogin)
                        row.Info = new Entry(Guid.NewGuid().ToString("N"), origin, info.Username, false);
                }
                rows.Add(next);
                Write(rows);
                return next.Info.Id;
            }
        }

        static Record Remove(List<Record> rows, string id)
        {
            var current = rows.Find(row => row.Info.Id == id);
            if (current == null)
                throw new InvalidOperationException("This login changed. Refresh the list and try again.");
            rows.Remove(current);
            return current;
        }

        public void Delete(string id)
        {
            using (LockForWrite())
            {
                var rows = Load();
                Remove(rows, id);
                Write(rows);
            }
        }

        public ImportPlan Preview(string path)
        {
            if (!String.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a CSV file.");
            var keys = new HashSet<string>(List().Select(item => item.Key), StringComparer.Ordinal);
            var additions = new List<Record>();
            int skipped = 0, duplicates = 0;
            using (var file = OpenLocal(path, MaxCsv))
            using (var reader = new StreamReader(file, Utf8, false))
            {
                if (reader.Peek() == 0xfeff) reader.Read();
                string[] header = ReadRow(reader);
                if (header == null) throw new InvalidDataException();
                var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < header.Length; i++)
                {
                    string name = header[i].Trim();
                    if (name.Length == 0 || columns.ContainsKey(name)) throw new InvalidDataException();
                    columns.Add(name, i);
                }
                int url, user, secret;
                if (!columns.TryGetValue("url", out url) || !columns.TryGetValue("username", out user) ||
                    !columns.TryGetValue("password", out secret)) throw new InvalidDataException();
                string[] row;
                int records = 0;
                while ((row = ReadRow(reader)) != null)
                {
                    if (++records > 100000) throw new InvalidDataException();
                    if (row.Length == 1 && row[0] == "") continue;
                    if (row.Length != header.Length) { skipped++; continue; }
                    string origin = OriginFor(row[url]);
                    if (origin == null || !ValidUser(row[user]) || !ValidPassword(row[secret])) { skipped++; continue; }
                    string key = origin + "\0" + row[user];
                    if (keys.Contains(key)) { duplicates++; continue; }
                    if (keys.Count >= MaxLogins) { skipped++; continue; }
                    keys.Add(key);
                    additions.Add(Create(origin, row[user], row[secret], false));
                }
            }
            return new ImportPlan(this.path, Pack(additions), additions.Count, skipped, duplicates);
        }

        public int Import(ImportPlan plan)
        {
            if (plan == null || plan.Destination != path) throw new ArgumentException("Choose a new import file.");
            // Import only the reviewed snapshot. The CSV may have changed or been removed.
            var additions = Unpack(plan.Snapshot);
            using (LockForWrite())
            {
                var rows = Load();
                int before = rows.Count;
                var keys = new HashSet<string>(rows.Select(row => row.Info.Key), StringComparer.Ordinal);
                foreach (var row in additions)
                {
                    if (row.Info.AutoLogin) throw new InvalidDataException();
                    if (rows.Count >= MaxLogins || !keys.Add(row.Info.Key)) continue;
                    row.Info = new Entry(Guid.NewGuid().ToString("N"), row.Info.Origin, row.Info.Username, false);
                    rows.Add(row);
                }
                if (rows.Count != before) Write(rows);
                return rows.Count - before;
            }
        }

        // Preserve whitespace and escaped quotes. Notes can span physical lines.
        static string[] ReadRow(TextReader input)
        {
            if (input.Peek() < 0) return null;
            var fields = new List<string>();
            do
            {
                if (fields.Count == 32) throw new InvalidDataException();
                var value = new StringBuilder();
                bool quoted = input.Peek() == '"';
                if (quoted) input.Read();
                while (true)
                {
                    int c = input.Peek();
                    if (!quoted && (c < 0 || c == ',' || c == '\n' || c == '\r')) break;
                    if (c < 0) throw new InvalidDataException();
                    input.Read();
                    if (c == '"')
                    {
                        if (!quoted) throw new InvalidDataException();
                        if (input.Peek() != '"') break;
                        input.Read();
                    }
                    if (value.Length == 65536) throw new InvalidDataException();
                    value.Append((char)c);
                }
                fields.Add(value.ToString());
                int separator = input.Read();
                if (separator == '\r' && input.Peek() == '\n') input.Read();
                if (separator < 0 || separator == '\r' || separator == '\n') return fields.ToArray();
                if (separator != ',') throw new InvalidDataException();
            }
            while (true);
        }

        static byte[] Pack(List<Record> rows)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer, Utf8))
            {
                writer.Write(rows.Count);
                foreach (var row in rows)
                {
                    writer.Write(row.Info.Id);
                    writer.Write(row.Info.Origin);
                    writer.Write(row.Info.Username);
                    writer.Write(row.Info.AutoLogin);
                    writer.Write(row.Secret.Length);
                    writer.Write(row.Secret);
                    if (buffer.Length > MaxVault) throw new InvalidDataException();
                }
                byte[] data = Protect(buffer.ToArray(), VaultPurpose);
                if (data.Length > MaxVault) throw new InvalidDataException();
                return data;
            }
        }

        static List<Record> Unpack(byte[] data)
        {
            byte[] clear = ProtectedData.Unprotect(data, VaultPurpose, DataProtectionScope.CurrentUser);
            try
            {
                using (var reader = new BinaryReader(new MemoryStream(clear), Utf8))
                {
                    int count = reader.ReadInt32();
                    if (count < 0 || count > MaxLogins) throw new InvalidDataException();
                    var rows = new List<Record>(count);
                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    var accounts = new HashSet<string>(StringComparer.Ordinal);
                    var automatic = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < count; i++)
                    {
                        var info = new Entry(reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadBoolean());
                        int size = reader.ReadInt32();
                        Guid id;
                        if (!Guid.TryParseExact(info.Id, "N", out id) || !ids.Add(info.Id) ||
                            OriginFor(info.Origin) != info.Origin || !ValidUser(info.Username) ||
                            !accounts.Add(info.Key) || (info.AutoLogin && !automatic.Add(info.Origin)) ||
                            size <= 0 || size > 32768 || size > clear.Length - reader.BaseStream.Position)
                            throw new InvalidDataException();
                        rows.Add(new Record { Info = info, Secret = reader.ReadBytes(size) });
                    }
                    if (reader.BaseStream.Position != clear.Length) throw new InvalidDataException();
                    return rows;
                }
            }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        // Check the path from the drive down, before opening files or creating a folder.
        static void CheckFolder(string folder, bool create)
        {
            string root = Path.GetPathRoot(folder);
            if (root.Length != 3 || root[1] != ':' || folder.IndexOf(':', 2) >= 0) throw new IOException();
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) throw new IOException();
            string current = root;
            foreach (string part in folder.Substring(3).Split('\\'))
            {
                if (part.Length == 0) continue;
                current = Path.Combine(current, part);
                if (create && !Directory.Exists(current)) Directory.CreateDirectory(current);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HandleInfo
        {
            public FileAttributes Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint size, uint flags);

        static FileStream OpenLocal(string file, int limit, bool gate = false)
        {
            file = Path.GetFullPath(file);
            CheckFolder(Path.GetDirectoryName(file), gate);
            if (Path.GetFileName(file).Contains(":")) throw new IOException();
            FileMode mode = FileMode.Open;
            try
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException();
            }
            catch (FileNotFoundException)
            {
                if (!gate) throw;
                mode = FileMode.CreateNew;
            }
            var stream = gate ? new FileStream(file, mode, FileAccess.ReadWrite, FileShare.None)
                              : new FileStream(file, mode, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try
            {
                // Recheck the opened handle before reading, including hard links and
                // redirections introduced between path validation and opening the file.
                var final = new StringBuilder(file.Length + 5);
                HandleInfo info;
                if (!GetFileInformationByHandle(stream.SafeFileHandle, out info) || info.Links != 1 ||
                    GetFinalPathNameByHandle(stream.SafeFileHandle, final, (uint)final.Capacity, 0) != file.Length + 4 ||
                    !String.Equals(final.ToString(), @"\\?\" + file, StringComparison.OrdinalIgnoreCase) ||
                    !stream.CanSeek || stream.Length > limit) throw new InvalidDataException();
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }

        List<Record> Load()
        {
            try
            {
                using (var file = OpenLocal(path, MaxVault))
                using (var reader = new BinaryReader(file))
                    return Unpack(reader.ReadBytes((int)file.Length));
            }
            catch (FileNotFoundException) { return new List<Record>(); }
            catch (DirectoryNotFoundException) { return new List<Record>(); }
        }

        // The lock file stays empty. Its exclusive handle serializes read-modify-write
        // across windows and processes, even when an atomic replacement changes file IDs.
        FileStream LockForWrite()
        {
            for (int retry = 0; ; retry++)
            {
                try { return OpenLocal(path + ".lock", 0, true); }
                catch (IOException e)
                {
                    // A concurrent writer holds the handle (32) or just created the file (80).
                    int error = e.HResult & 0xffff;
                    if ((error != 32 && error != 80) || retry >= 200) throw;
                    Thread.Sleep(15);
                }
            }
        }

        void Write(List<Record> rows)
        {
            byte[] data = Pack(rows);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool created = false;
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    file.Write(data, 0, data.Length);
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (created && File.Exists(temp)) File.Delete(temp); }
        }
    }
}
