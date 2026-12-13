using System;
using System.IO;

namespace WebX
{
    internal static class DownloadSafetyTests
    {
        static int checks;
        static void Test(string raw, string expected)
        {
            string result=DownloadSafety.SafeName(raw);
            if(result!=expected || Path.GetFileName(result)!=result || result.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new Exception("Unexpected download name: "+result);
            checks++;
        }
        public static void Main()
        {
            Test(null,"download.bin");
            Test("..","download.bin");
            Test(@"..\..\t.txt","_.._t.txt");
            Test(@"C:\test:file.txt","C__test_file.txt");
            Test("note\0.txt","note_.txt");
            Test("NUL.zip","_NUL.zip");
            Test("Com¹.log","_Com¹.log");
            Test(" image.webp... ","image.webp");
            Test("attachment\u202e.pdf","attachment_.pdf");
            Test("Project notes (2).pdf","Project notes (2).pdf");
            Test("a.Ps1 ","a.Ps1.download");
            Test("a.exe.","a.exe.download");
            Test("a.LnK","a.LnK.download");
            Test("Desktop.ini","Desktop.ini.download");
            Test(new string('x',170)+".zip",new string('x',128)+".zip");
            Console.WriteLine("Passed {0} download name checks.",checks);
        }
    }
}
