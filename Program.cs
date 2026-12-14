using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyProduct("WebX")]
[assembly: AssemblyTitle("WebX")]
[assembly: AssemblyDescription("WebX Browser for Windows x64")]
[assembly: AssemblyInformationalVersion("0.2.11")]
[assembly: AssemblyVersion("0.2.11.0")]
[assembly: AssemblyFileVersion("0.2.11.0")]

namespace WebX
{
    static class Program
    {
        public static string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WebX");
        public static Stream Asset(string name) { return typeof(Program).Assembly.GetManifestResourceStream(name); }

        static byte[] Read(string name)
        {
            using (var data = Asset(name))
            using (var stream = new MemoryStream()) { data.CopyTo(stream); return stream.ToArray(); }
        }

        // Byte-array loads are not automatically shared by different requesting
        // assemblies. Both the host and WinForms must see the same Core types.
        static readonly Lazy<Assembly> core = new Lazy<Assembly>(
            () => Assembly.Load(Read("Microsoft.Web.WebView2.Core")));
        static readonly Lazy<Assembly> forms = new Lazy<Assembly>(
            () => Assembly.Load(Read("Microsoft.Web.WebView2.WinForms")));

        [STAThread] static void Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                var name = new AssemblyName(e.Name).Name;
                if (name == "Microsoft.Web.WebView2.Core") return core.Value;
                if (name == "Microsoft.Web.WebView2.WinForms") return forms.Value;
                return null;
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                string target = args.Length > 0 && Address.IsWeb(args[0]) ? args[0] : null;
                if (args.Length == 1 && target != null && ExternalLinks.TrySend(target)) return;
                var loader = Read("loader");
                var folder = Path.Combine(Data, "Runtime", "1.0.4370.26");
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, "WebView2Loader.dll");
                using (var hash = SHA256.Create())
                {
                    var expected = Convert.ToBase64String(hash.ComputeHash(loader));
                    if (!File.Exists(path) || Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(path))) != expected)
                    {
                        var temp = path + Guid.NewGuid().ToString("N");
                        File.WriteAllBytes(temp, loader);
                        if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
                    }
                }
                Run(folder, target);
            }
            catch (Exception e) { Failure(e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Run(string directory, string firstUrl)
        {
            CoreWebView2Environment.SetLoaderDllFolderPath(directory);
            Application.Run(new Browser(firstUrl));
        }
        public const int InvalidState = unchecked((int)0x8007139F);
        public static string StartupMessage(Exception e)
        {
            var cause = e.GetBaseException();
            if (cause.HResult == InvalidState)
                return "WebX couldn’t open this profile. Another WebX window may be using different startup settings.\n\n" +
                       "When you’re ready, save your work, close all WebX windows and reopen WebX.\n\nError 0x8007139F";
            if (e.GetType().Name == "WebView2RuntimeNotFoundException" || cause.GetType().Name == "WebView2RuntimeNotFoundException")
                return "WebX couldn’t find the Microsoft Edge WebView2 Runtime. Install it and reopen WebX.";
            return "WebX couldn’t start.\n\n" + cause.Message + "\n\nError 0x" + cause.HResult.ToString("X8");
        }
        public static void Failure(Exception e)
        {
            MessageBox.Show(StartupMessage(e), "WebX", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
