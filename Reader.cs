using System;
using System.IO;

namespace WebX
{
    sealed partial class Browser
    {
        static readonly Lazy<string> ReaderScript = new Lazy<string>(() => {
            using (var reader = new StreamReader(Program.Asset("reader"))) return reader.ReadToEnd();
        });

        async void ToggleReader(Tab tab)
        {
            if (tab == null || tab != active || tab.Core == null || catalog || manager || !Address.IsWeb(tab.Url))
            {
                Notify("Open an article to use Reader view.");
                return;
            }
            var view = tab.View;
            var navigation = tab.Navigation;
            string result;
            try { result = await tab.Core.ExecuteScriptAsync(ReaderScript.Value); }
            catch (Exception) { result = null; }
            if (WindowEnding || tab != active || tab.View != view || tab.Navigation != navigation) return;
            if (result == "\"open\"" || result == "\"closed\"") view.Focus();
            else Notify(result == "\"empty\"" ? "No readable article found on this page." :
                "Reader view is unavailable on this page.");
        }
    }
}
