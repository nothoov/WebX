using System;
using System.Collections.Generic;

namespace WebX
{
    internal static class WindowsDefaultsTests
    {
        // Capture only the proposed registry values. Do not change the test machine.
        public static void Main()
        {
            const string exe = @"C:\My Apps\WebX\WebX.exe";
            const string app = @"Software\Clients\StartMenuInternet\WebX";
            const string handler = @"Software\Classes\WebX.HTML";
            var values = new Dictionary<string,string>();
            WindowsDefaults.Register(exe, (key, name, value) => {
                if (!(key==app || key.StartsWith(app+@"\") || key==handler || key.StartsWith(handler+@"\") ||
                    (key==@"Software\RegisteredApplications" && name=="WebX")))
                    throw new Exception("Unexpected registry write: "+key);
                values.Add(key+"|"+name,value);
            });
            string open = "\""+exe+"\"";
            var expected = new Dictionary<string,string> {
                { @"Software\RegisteredApplications|WebX", app+@"\Capabilities" },
                { app+@"\Capabilities|ApplicationName", "WebX" },
                { app+@"\Capabilities\URLAssociations|http", "WebX.HTML" },
                { app+@"\Capabilities\URLAssociations|https", "WebX.HTML" },
                { app+@"\shell\open\command|", open },
                { handler+@"\shell\open\command|", open+" \"%1\"" },
                { handler+"|URL Protocol", "" },
                { handler+@"\DefaultIcon|", open+",0" }
            };
            foreach (var pair in expected)
                if (values[pair.Key]!=pair.Value) throw new Exception("Wrong registration for "+pair.Key);
            if (WindowsDefaults.SettingsUri!="ms-settings:defaultapps?registeredAppUser=WebX")
                throw new Exception("Incorrect settings address");
            Console.WriteLine("Windows defaults: {0} checks passed",expected.Count+1);
        }
    }
}
