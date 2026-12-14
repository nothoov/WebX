using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace WebX
{
    internal static class DownloadSafety
    {
        const RegexOptions IgnoreCase=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        static readonly Regex Reserved=new Regex(@"^(CON(IN\$|OUT\$)?|PRN|AUX|NUL|CLOCK\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)",IgnoreCase);
        static readonly Regex Active=new Regex(@"\.(exe|bat|cmd|msi|msp|mst|com|scr|cpl|msc|dll|sys|pif|lnk|url|scf|hta|htm|html|mht|svg|js|jse|vbs|vbe|wsf|wsh|reg|ps1|psm1|psd1|inf|ins|chm|application|appref-ms|appx|msix|msixbundle|appinstaller|jar|sct|gadget|settingscontent-ms|library-ms|search-ms|theme|themepack|diagcab|rdp|shb|shs|wsc|iso|img|vhdx?)$",IgnoreCase);

        public static bool IsActiveContent(string name)
        {
            return Active.IsMatch(name) || name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase) ||
                name.Equals("autorun.inf",StringComparison.OrdinalIgnoreCase);
        }

        public static string SafeName(string name)
        {
            // Treat server-provided names as plain text. Never accept directories or streams.
            name=Regex.Replace(name??"", @"[<>:""/\\|?*\p{Cc}\p{Cf}]", "_").Trim().Trim(' ','.');
            if(name.Length==0)return "download.bin";
            if(Reserved.IsMatch(name))name="_"+name;
            if(name.Length>132){
                var ext=Path.GetExtension(name);
                if(ext.Length>20)ext=".bin";
                int n=132-ext.Length;
                if(char.IsHighSurrogate(name[n-1]))n--;
                name=name.Substring(0,n).TrimEnd(' ','.')+ext;
            }
            if(IsActiveContent(name))name+=".download";
            return name;
        }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,
            uint creation,uint flags,IntPtr template);

        // The batch client writes the Internet zone before promoting its own partial file.
        public static void MarkInternet(string absolutePath)
        {
            if(!Path.IsPathRooted(absolutePath) || (File.GetAttributes(absolutePath)&
                (FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)throw new IOException("Invalid download path.");
            using(var handle=CreateFile(absolutePath+":Zone.Identifier",0x40000000,1,IntPtr.Zero,2,0,IntPtr.Zero)){
                if(handle.IsInvalid)throw new IOException("Save to a folder that supports Windows Internet zone information.");
                using(var file=new FileStream(handle,FileAccess.Write)){
                    var zone=Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n");
                    file.Write(zone,0,zone.Length);
                }
            }
        }
    }
}
