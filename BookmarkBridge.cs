using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        string PickBookmarkFolder()
        {
            using (var picker = new FolderBrowserDialog {
                Description = "Choose a private folder that syncs across your computers."
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return null;
                string folder = picker.SelectedPath;
                string question = "Connect to this folder?\r\n\r\n" + folder +
                    "\r\n\r\nWebX will merge your bookmarks with this folder. Edits and deletions sync too." +
                    " This includes bookmarks saved in private windows.\r\n\r\n" +
                    "Anyone with folder access can read bookmark titles and full URLs, including any private links," +
                    " and can change your bookmarks. Use a folder only you control." +
                    "\r\n\r\nPasswords, browsing history and tabs stay on this device.";
                return MessageBox.Show(this, question, "Bookmark sync", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes ? folder : null;
            }
        }

        async Task SyncBookmarks(Command command)
        {
            if (!RegularWindow())
            {
                Send(new { kind = "bookmarkSync", skipped = true });
                return;
            }
            var action = command.field;
            var folder = action == "connect" ? PickBookmarkFolder() : null;
            if (folder == null && action == "connect") action = "status";
            if (IsDisposed) return;
            string error = "", path = null;
            BookmarkSync.Item[] items = null;
            try
            {
                await Task.Run(() => {
                    // A separate process hosts each regular window.
                    using (var gate = new Mutex(false, @"Local\WebX.BookmarkSync"))
                    {
                        try { if (!gate.WaitOne(5000)) throw new IOException(); }
                        catch (AbandonedMutexException) { /* We now own the lock. */ }
                        try
                        {
                            var sync = new BookmarkSync(Program.Data);
                            try
                            {
                                if (action == "disconnect") sync.Disconnect();
                                else if (command.items != null)
                                {
                                    if (action == "connect" && !sync.Connected) items = sync.Connect(folder, command.items);
                                    else if (action == "sync" && sync.Connected)
                                        items = sync.Sync(command.items, command.bookmarks);
                                }
                            }
                            finally { path = sync.Connected ? sync.Folder : ""; }
                        }
                        finally { gate.ReleaseMutex(); }
                    }
                });
            }
            catch (InvalidDataException ex) { error = ex.Message; }
            catch (Exception) { error = "Can’t access the sync folder. Check that it’s available and writable."; }
            if (!IsDisposed) Send(new { kind = "bookmarkSync", path, error, items });
        }
    }
}
