using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        static readonly Lazy<string> CinemaScript=new Lazy<string>(()=>{
            using(var stream=new StreamReader(Program.Asset("cinema")))return stream.ReadToEnd();
        });

        void ExtraMenu(Tab tab,CoreWebView2ContextMenuRequestedEventArgs e)
        {
            var target=e.ContextMenuTarget;
            if(target.IsEditable || e.Handled || active!=tab)return;
            bool selection=target.HasSelection;
            var nav=tab.Navigation;
            var entry=env.CreateContextMenuItem(selection?"Translate selection…":"WebX page tools…",null,CoreWebView2ContextMenuItemKind.Command);
            entry.CustomItemSelected+=(s,args)=>Later(()=>{
                if(ready && !WindowEnding && tab==active && nav==tab.Navigation)
                {
                    if(full)Fullscreen();
                    Shell(selection?"translate":"studio");
                }
            });
            e.MenuItems.Add(entry);
        }

        async Task ExtraAction(Tab tab,Command c)
        {
            if(tab!=active || tab.Id!=c.id || WindowEnding)return;
            if(c.field=="sample"){await MeasurePerformance();return;}
            if(c.field=="report"){ExportReport();return;}
            if(c.field=="clearReports"){TryDelete(ReportPath);Notify("Removed local crash reports");return;}
            if(c.field=="retry"){
                if(!Address.IsWeb(tab.Url) || tab.ErrorText==null)return;
                string address=tab.Url;
                bool crashed=tab.PageCrashed;
                tab.ErrorText=null;tab.PageCrashed=false;
                if(crashed || tab.Core==null){DropView(tab);Go(tab,address);}
                else{LayoutContent();tab.Core.Navigate(address);}
                return;
            }
            var page=tab.Core;
            if(page==null || !Address.IsWeb(tab.Url) || tab.Busy || tab.ErrorText!=null)
            { Notify("Wait for a webpage to finish loading.");return; }
            if(c.field=="connection" || c.field=="clearOrigin"){await InspectSite(tab,c);return;}
            if(c.field=="region" || c.field=="entire" || c.field=="visible"){await CapturePage(tab,c.field);return;}
            var navigation=tab.Navigation;
            if(c.field=="cinema"){
                var result=await page.ExecuteScriptAsync(CinemaScript.Value);
                if(tab==active && tab.Core==page && tab.Navigation==navigation){
                    if(result=="\"open\"" || result=="\"closed\"")tab.View.Focus();
                    else Notify("Bring a video into view first.");
                }
                return;
            }
            if(c.field!="text" && c.field!="website")return;
            if(!Regex.IsMatch(c.value??"",@"\A[a-z]{2,3}(-[A-Z]{2})?\z") || c.url!=tab.Url)return;
            string link;
            if(c.field=="text"){
                string selected=json.Deserialize<string>(await page.ExecuteScriptAsync("String(window.getSelection()||'').trim().slice(0,3001)"));
                if(String.IsNullOrWhiteSpace(selected)){Notify("Select some text on the page first.");return;}
                if(selected.Length>3000){Notify("Select up to 3,000 characters to translate.");return;}
                link="https://translate.google.com/?sl=auto&tl="+c.value+"&op=translate&text="+Uri.EscapeDataString(selected);
            }
            else{
                Uri uri=new Uri(tab.Url);
                if(uri.IsLoopback || uri.UserInfo.Length!=0 || uri.HostNameType!=UriHostNameType.Dns ||
                    !uri.Host.Contains(".") || uri.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase))
                {Notify("Website translation requires a public page.");return;}
                link="https://translate.google.com/translate?sl=auto&tl="+c.value+"&u="+Uri.EscapeDataString(uri.GetLeftPart(UriPartial.Query));
            }
            if(link.Length>8191){Notify("The translation request is too long. Try a shorter selection.");return;}
            if(!WindowEnding && tab==active && tab.Core==page && tab.Navigation==navigation)Add(link,tab.Private,true);
        }

        static string ReportPath { get {return Path.Combine(Program.Data,"diagnostics.log");} }
        void RecordFailure(string kind,bool hidden)
        {
            if(hidden || privateWindow || !preferences.diagnostics)return;
            try
            {
                var list=File.Exists(ReportPath)?File.ReadAllLines(ReportPath):new string[0];
                File.WriteAllLines(ReportPath,list.Skip(Math.Max(0,list.Length-49)).Concat(new[]{
                    DateTime.UtcNow.ToString("u")+"  "+Application.ProductVersion+"  "+kind
                }));
            } catch(IOException){}catch(UnauthorizedAccessException){}
        }
        void ExportReport()
        {
            if(privateWindow || active.Private)return;
            using(var save=new SaveFileDialog{Title="Export local diagnostics",Filter="Text report|*.txt",DefaultExt="txt",RestoreDirectory=true,FileName="WebX diagnostics.txt"})
            {
                if(save.ShowDialog(this)!=DialogResult.OK)return;
                string log=File.Exists(ReportPath)?File.ReadAllText(ReportPath):"No recorded failures.";
                File.WriteAllText(save.FileName,"WebX "+Application.ProductVersion+"\r\nRuntime "+env.BrowserVersionString+
                    "\r\nHardware acceleration requested "+accelerationAtStartup+"\r\nExtensions available "+extensionsReady+
                    "\r\n\r\nLocal failure history (UTC)\r\n"+log);
                Notify("Saved diagnostic report");
            }
        }

        bool sampling;
        sealed class PerformanceSample
        {
            public long time=Stopwatch.GetTimestamp(), memory;
            public Dictionary<int,long> cpu=new Dictionary<int,long>();
            public Dictionary<string,long> gpu;
        }
        PerformanceSample prior;
        static PerformanceSample SystemSample(int[] ids)
        {
            var data=new PerformanceSample();
            foreach(int id in ids)
            {
                try
                {
                    using(var process=Process.GetProcessById(id))
                    {
                        data.cpu[id]=process.TotalProcessorTime.Ticks;
                        data.memory+=process.PrivateMemorySize64;
                    }
                }
                catch(Exception){ /* Some renderers can exit between samples. */ }
            }
            try
            {
                // GPU Engine running time counters are in 100 ns units. Restrict
                // them to this host and its WebView processes, never the desktop.
                var counters=new PerformanceCounterCategory("GPU Engine").ReadCategory()["Utilization Percentage"];
                if(counters!=null)
                {
                    data.gpu=new Dictionary<string,long>();
                    foreach(InstanceData counter in counters.Values){
                        string name=counter.InstanceName;
                        int id,end=name.IndexOf('_',4);
                        if(name.StartsWith("pid_") && end>4 && int.TryParse(name.Substring(4,end-4),out id) && ids.Contains(id))
                            data.gpu[name]=counter.RawValue;
                    }
                }
            }catch(Exception){data.gpu=null;}
            return data;
        }

        async Task MeasurePerformance()
        {
            if(sampling || WindowState==FormWindowState.Minimized)return;
            sampling=true;
            try
            {
                int host;
                using(var p=Process.GetCurrentProcess())host=p.Id;
                var ids=env.GetProcessInfos().Select(p=>(int)p.ProcessId).Concat(new[]{host}).Distinct().ToArray();
                int generation=interfaceGeneration;
                var sample=await Task.Run(()=>SystemSample(ids));
                if(WindowEnding || !ready || generation!=interfaceGeneration)return;
                var last=prior;
                prior=sample;
                double interval=last==null?0:(sample.time-last.time)/(double)Stopwatch.Frequency;
                double? cpu=null,gpu=null;
                if(interval>0 && interval<10)
                {
                    var elapsed=interval*TimeSpan.TicksPerSecond;
                    cpu=Math.Min(100,sample.cpu.Where(x=>last.cpu.ContainsKey(x.Key)).Sum(x=>Math.Max(0,x.Value-last.cpu[x.Key]))*100.0/elapsed/Environment.ProcessorCount);
                    if(last.gpu!=null && sample.gpu!=null && sample.gpu.Count>0)
                    {
                        var engines=sample.gpu.Where(x=>last.gpu.ContainsKey(x.Key))
                            .GroupBy(x=>x.Key.Substring(x.Key.IndexOf('_',4)))
                            .Select(g=>g.Sum(x=>Math.Max(0,x.Value-last.gpu[x.Key])));
                        gpu=Math.Min(100,engines.DefaultIfEmpty(0).Max()*100.0/elapsed);
                    }
                }
                Send(new {kind="performance",cpu,gpu,bytes=sample.memory,processes=sample.cpu.Count,
                    asleep=tabs.Count(t=>t.Sleeping || t.Deferred),total=tabs.Count,initial=interval<=0||interval>=10});
            }
            finally{sampling=false;}
        }
    }
}
