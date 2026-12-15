using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyProduct("WebX Setup")]
[assembly: AssemblyVersion("0.3.1.0")]
[assembly: AssemblyInformationalVersion("0.3.1")]

namespace WebXSetup
{
    internal static class Installer
    {
        const string RegistryPath=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WebX";
        static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","WebX");
        static readonly string App=Path.Combine(Folder,"WebX.exe");
        static readonly string RemoveTool=Path.Combine(Folder,"Uninstall.exe");
        static readonly string[] Names={@"Licenses\Components.txt",@"Licenses\normal.txt.gz","WebX.exe","Uninstall.exe"};
        static readonly StringComparison IgnoreCase=StringComparison.OrdinalIgnoreCase;
        static string Quote(string file){return "\""+file+"\"";}

        static void CheckLocation(string path)
        {
            var current=new FileInfo(Path.GetFullPath(path));
            if((File.Exists(path)||Directory.Exists(path)) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("WebX needs a regular installation folder.");
            for(DirectoryInfo parent=current.Directory;parent!=null;parent=parent.Parent)
                if(parent.Exists && (parent.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("WebX cannot install through a linked folder.");
        }

        static bool RegisteredHere()
        {
            using(var key=Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                return key!=null && String.Equals(key.GetValue("InstallLocation") as string,Folder,IgnoreCase) &&
                    String.Equals(key.GetValue("UninstallString") as string,Quote(RemoveTool),IgnoreCase);
            }
        }

        static void CheckTarget(bool uninstall)
        {
            CheckLocation(Folder);
            bool installed=RegisteredHere();
            if(uninstall && (!installed || !String.Equals(Application.ExecutablePath,RemoveTool,IgnoreCase)))
                throw new IOException("Use Installed apps in Windows Settings to remove your installed copy of WebX.");
            if(!installed && Directory.Exists(Folder) && Directory.EnumerateFileSystemEntries(Folder).Any())
                throw new IOException("The WebX folder contains another installation. Move that copy before installing here.");
            foreach(var name in Names)CheckLocation(Path.Combine(Folder,name));
            if(File.Exists(App))
            {
                var current=FileVersionInfo.GetVersionInfo(App);
                if(current.ProductName!="WebX")throw new IOException("The installed program has changed.");
                if(!uninstall && new Version(current.FileVersion)>Assembly.GetExecutingAssembly().GetName().Version)
                    throw new IOException("A newer version is installed. Download the latest WebX setup.");
                try { using(File.Open(App,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){} }
                catch(IOException){throw new IOException("Save your work and exit WebX, including the mini player, then try again.");}
            }
        }

        static bool Shortcut(Environment.SpecialFolder location,bool remove)
        {
            string path=Path.Combine(Environment.GetFolderPath(location),"WebX.lnk");
            if(remove && !File.Exists(path))return true;
            CheckLocation(path);
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=null;
            try
            {
                link=shell.CreateShortcut(path);
                if(File.Exists(path) && !String.Equals((string)link.TargetPath,App,IgnoreCase))return false;
                if(remove)File.Delete(path);
                else if(!File.Exists(path))
                {
                    link.TargetPath=App;
                    link.WorkingDirectory=Folder;
                    link.Description="WebX";
                    link.IconLocation=App+",0";
                    link.Save();
                }
                return true;
            }
            finally
            {
                if(link!=null)Marshal.FinalReleaseComObject((object)link);
                Marshal.FinalReleaseComObject((object)shell);
            }
        }

        static bool TryShortcut(Environment.SpecialFolder where,bool remove)
        {
            try {return Shortcut(where,remove);}
            catch(Exception){return false;}
        }

        static void RemoveEmpty(string folder)
        {
            try { Directory.Delete(folder,false); }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
        }

#if REMOVE
        static void UnregisterLinks()
        {
            const string client=@"Software\Clients\StartMenuInternet\WebX";
            const string handler=@"Software\Classes\WebX.HTML";
            using(var open=Registry.CurrentUser.OpenSubKey(client+@"\shell\open\command"))
                if(open==null || !String.Equals(open.GetValue(null) as string,Quote(App),IgnoreCase))return;
            using(var open=Registry.CurrentUser.OpenSubKey(handler+@"\shell\open\command"))
                if(open==null || !String.Equals(open.GetValue(null) as string,Quote(App)+" \"%1\"",IgnoreCase))return;
            using(var keys=Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications",true))
                if(keys!=null && String.Equals(keys.GetValue("WebX") as string,client+@"\Capabilities",IgnoreCase))
                    keys.DeleteValue("WebX",false);
            Registry.CurrentUser.DeleteSubKeyTree(handler,false);
            Registry.CurrentUser.DeleteSubKeyTree(client,false);
        }

        static string Run(bool ignored)
        {
            CheckTarget(true);
            // Move the running remover out of Programs. It remains a small,
            // inert temp file until Windows cleans this user's temp directory.
            var temp=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Temp");
            CheckLocation(temp);
            Directory.CreateDirectory(temp);
            string parked=Path.Combine(temp,"WebX-remover-"+Guid.NewGuid().ToString("N")+".exe");
            File.Move(RemoveTool,parked);
            try
            {
                File.Delete(App);
                foreach(string name in Names.Take(2))
                    if(File.Exists(Path.Combine(Folder,name))) File.Delete(Path.Combine(Folder,name));
                UnregisterLinks();
                Registry.CurrentUser.DeleteSubKeyTree(RegistryPath,false);
            }
            catch
            {
                if(!File.Exists(RemoveTool))File.Move(parked,RemoveTool);
                throw;
            }
            TryShortcut(Environment.SpecialFolder.Programs,true);
            TryShortcut(Environment.SpecialFolder.DesktopDirectory,true);
            RemoveEmpty(Path.Combine(Folder,"Licenses"));
            RemoveEmpty(Folder);
            return "WebX was removed. Your browser profiles and downloads are still on this PC.";
        }
#else
        static string Hash(Stream data)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");
        }

        static void InstallFiles(string folder,Action register)
        {
            var assembly=Assembly.GetExecutingAssembly();
            string[] checksums;
            using(var reader=new StreamReader(assembly.GetManifestResourceStream("hashes")))
                checksums=reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            Directory.CreateDirectory(Path.Combine(folder,"Licenses"));
            var targets=Names.Select(name=>Path.Combine(folder,name)).ToArray();
            var token="."+Guid.NewGuid().ToString("N");
            var stage=targets.Select(path=>path+token+".new").ToArray();
            var previous=targets.Select(path=>path+token+".old").ToArray();
            int copied=0;
            try
            {
                for(int i=0;i<Names.Length;i++)
                {
                    using(var source=assembly.GetManifestResourceStream("file"+i))
                    using(var file=new FileStream(stage[i],FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                    {
                        source.CopyTo(file);
                        file.Position=0;
                        if(Hash(file)!=checksums[i])throw new IOException("WebX setup is incomplete. Download a fresh copy.");
                    }
                }
                for(int i=0;i<Names.Length;i++)
                {
                    if(File.Exists(targets[i]))File.Replace(stage[i],targets[i],previous[i]);
                    else File.Move(stage[i],targets[i]);
                    copied++;
                }
                register();
            }
            catch
            {
                for(int i=copied-1;i>=0;i--)
                {
                    if(File.Exists(previous[i]))File.Replace(previous[i],targets[i],null);
                    else File.Delete(targets[i]);
                }
                throw;
            }
            finally
            {
                foreach(string temp in stage)if(File.Exists(temp))File.Delete(temp);
            }
            foreach(string old in previous)if(File.Exists(old))File.Delete(old);
        }

        static void Register()
        {
            using(var key=Registry.CurrentUser.CreateSubKey(RegistryPath))
            {
                key.SetValue("DisplayName","WebX");
                key.SetValue("InstallLocation",Folder);
                key.SetValue("DisplayIcon",Quote(App)+",0");
                key.SetValue("UninstallString",Quote(RemoveTool));
                key.SetValue("DisplayVersion",FileVersionInfo.GetVersionInfo(App).ProductVersion);
                key.SetValue("URLInfoAbout","https://github.com/nothoov/WebX");
                key.SetValue("HelpLink","https://discord.gg/89YeTh3zgB");
                key.SetValue("NoModify",1,RegistryValueKind.DWord);
                key.SetValue("NoRepair",1,RegistryValueKind.DWord);
            }
        }

        static string Run(bool desktop)
        {
            CheckTarget(false);
            InstallFiles(Folder,Register);
            bool menu=TryShortcut(Environment.SpecialFolder.Programs,false);
            bool shortcut=!desktop || TryShortcut(Environment.SpecialFolder.DesktopDirectory,false);
            return menu && shortcut ? "WebX is ready. Open it from the Start menu." :
                "WebX is installed. Some shortcuts could not be created. Open WebX.exe in the folder below.";
        }

        // Exercise the exact embedded payload with no Windows registration,
        // shortcut writes, network access or user profile access.
        static int TestPayload()
        {
            string root=Path.Combine(Path.GetTempPath(),"WebX-Setup-Test-"+Guid.NewGuid().ToString("N"));
            CheckLocation(root);
            Directory.CreateDirectory(root);
            try
            {
                InstallFiles(root,()=>{});
                if(FileVersionInfo.GetVersionInfo(Path.Combine(root,"WebX.exe")).ProductVersion!=Application.ProductVersion ||
                   FileVersionInfo.GetVersionInfo(Path.Combine(root,"Uninstall.exe")).ProductName!="WebX Setup")return 2;
                File.WriteAllText(Path.Combine(root,Names[0]),"original");
                try{InstallFiles(root,()=>{throw new IOException("Test registration failure");});return 3;}
                catch(IOException error){if(error.Message!="Test registration failure")throw;}
                if(File.ReadAllText(Path.Combine(root,Names[0]))!="original")return 4;
                return 0;
            }
            finally
            {
                foreach(string name in Names)File.Delete(Path.Combine(root,name));
                RemoveEmpty(Path.Combine(root,"Licenses"));
                RemoveEmpty(root);
            }
        }
#endif

        [STAThread]
        static int Main(string[] args)
        {
#if !REMOVE
            if(args.Length==1 && args[0]=="--test-payload")
            {
                try{return TestPayload();}
                catch(Exception){return 5;}
            }
#endif
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
#if REMOVE
            bool uninstall=true;
#else
            bool uninstall=false;
#endif
            using(var form=new Form())
            {
                form.Text=uninstall?"Remove WebX":"WebX Setup";
                form.Icon=new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("icon"));
                form.Font=new Font("Segoe UI",10);
                form.StartPosition=FormStartPosition.CenterScreen;
                form.FormBorderStyle=FormBorderStyle.FixedDialog;
                form.MaximizeBox=false;
                form.MinimizeBox=false;
                form.AutoScaleMode=AutoScaleMode.Dpi;
                form.AutoScaleDimensions=new SizeF(96,96);
                form.ClientSize=new Size(510,316);
                form.BackColor=Color.FromArgb(22,25,37);
                form.ForeColor=Color.WhiteSmoke;
                var logo=new PictureBox {Image=form.Icon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom};
                logo.SetBounds(26,24,42,42);
                var heading=new Label {Text=uninstall?"Remove WebX?":"Install WebX "+Application.ProductVersion,
                    Font=new Font("Segoe UI",17,FontStyle.Bold),AutoEllipsis=true};
                heading.SetBounds(79,28,406,40);
                var text=new Label { Text=uninstall ?
                    "Remove the program and its shortcuts for this Windows account. Your profiles, passwords, settings and downloads will be kept." :
                    "Install for this Windows account and add a Start menu shortcut. Your default browser stays the same." };
                text.SetBounds(28,82,453,58);
                var path=new TextBox {Text=Folder,ReadOnly=true,BorderStyle=BorderStyle.FixedSingle,
                    BackColor=Color.FromArgb(34,39,55),ForeColor=Color.WhiteSmoke,AccessibleName="Installation folder"};
                path.SetBounds(29,147,452,29);
                var desktop=new CheckBox {Text="Add a Desktop shortcut",Visible=!uninstall,FlatStyle=FlatStyle.Flat};
                desktop.SetBounds(28,185,446,31);
                var cancel=new Button {Text="Cancel",DialogResult=DialogResult.Cancel,FlatStyle=FlatStyle.Flat};
                cancel.SetBounds(245,250,105,39);
                var confirm=new Button {Text=uninstall?"Remove":"Install",FlatStyle=FlatStyle.Flat,
                    BackColor=Color.FromArgb(154,186,255),ForeColor=Color.FromArgb(14,21,41)};
                confirm.FlatAppearance.BorderSize=0;
                confirm.SetBounds(362,250,121,39);
                form.Controls.AddRange(new Control[]{logo,heading,text,path,desktop,cancel,confirm});
                form.AcceptButton=uninstall?cancel:confirm;
                form.CancelButton=cancel;
                confirm.Click+=(s,e)=>{
                    confirm.Enabled=false;
                    try
                    {
                        var result=Run(desktop.Checked);
                        heading.Text=uninstall?"WebX removed":"WebX installed";
                        text.Text=result;
                        desktop.Visible=false;
                        confirm.Visible=false;
                        cancel.Text="Finish";
                        form.AcceptButton=cancel;
                        cancel.Focus();
                    }
                    catch(Exception error)
                    {
                        MessageBox.Show(form,error.Message,form.Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        confirm.Enabled=true;
                    }
                };
                Application.Run(form);
                return 0;
            }
        }
    }
}
