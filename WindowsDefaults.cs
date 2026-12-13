using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WebX
{
    internal static class WindowsDefaults
    {
        public const string SettingsUri="ms-settings:defaultapps?registeredAppUser=WebX";
        // Query the effective handlers, including the user's Windows selection.
        // A portable copy at a different path may also be registered as WebX.
        [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int AssocQueryString(uint flags, uint type, string protocol, string verb,
            System.Text.StringBuilder result, ref uint size);

        public static bool? HandlesWebLinks(string protocol)
        {
            const uint protocolAssociation=0x1000, executable=2;
            uint size = 32768;
            var result = new System.Text.StringBuilder((int)size);
            if (AssocQueryString(protocolAssociation,executable,protocol,"open",result,ref size)!=0 || result.Length==0)
                return null;
            return String.Equals(result.ToString(), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
        }

        public static void Register()
        {
            Register(Application.ExecutablePath, (sub,name,val) => {
                using(var key=Registry.CurrentUser.CreateSubKey(sub)) key.SetValue(name,val);
            });
        }

        internal static void Register(string exe, Action<string,string,string> store)
        {
            const string app=@"Software\Clients\StartMenuInternet\WebX";
            const string prog=@"Software\Classes\WebX.HTML";
            string open="\""+exe+"\"";
            store(prog,"","WebX web address");
            store(prog,"URL Protocol","");
            store(prog+@"\DefaultIcon","",open+",0");
            store(prog+@"\shell\open\command","",open+" \"%1\"");
            store(app,"","WebX");
            store(app+@"\DefaultIcon","",open+",0");
            store(app+@"\shell\open\command","",open);
            store(app+@"\Capabilities","ApplicationName","WebX");
            store(app+@"\Capabilities","ApplicationDescription","Browse websites with WebX");
            store(app+@"\Capabilities","ApplicationIcon",open+",0");
            store(app+@"\Capabilities\URLAssociations","http","WebX.HTML");
            store(app+@"\Capabilities\URLAssociations","https","WebX.HTML");
            store(@"Software\RegisteredApplications","WebX",app+@"\Capabilities");
        }
    }
}
