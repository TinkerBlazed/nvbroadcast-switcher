using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace NVBroadcastSwitcher;

public sealed record Dependency(string Name,string Role,string State,string Detail,bool Missing,bool Ready,string? PackageId,string Website,Version? Minimum);

public static class Dependencies {
    static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Programs=>Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static string? First(params string[] paths)=>paths.FirstOrDefault(File.Exists);
    static bool Running(string name) {try{return Process.GetProcessesByName(name).Length>0;}catch{return false;}}
    static string VersionOf(string path) {try{return FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('+')[0]??"Version unknown";}catch{return "Version unknown";}}
    public static Version? ParseVersion(string? text) {
        var m=Regex.Match(text??"",@"\d+\.\d+(?:\.\d+){0,2}");
        return m.Success&&Version.TryParse(m.Value,out var v)?v:null;
    }
    static bool Registered(string name) {
        foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64})try {
            using var baseKey=RegistryKey.OpenBaseKey(hive,view);
            using var uninstall=baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if(uninstall==null)continue;
            foreach(var sub in uninstall.GetSubKeyNames()){
                using var key=uninstall.OpenSubKey(sub);var d=key?.GetValue("DisplayName") as string;
                if(d!=null&&(d.Equals(name,StringComparison.OrdinalIgnoreCase)||d.StartsWith(name+" ",StringComparison.OrdinalIgnoreCase)))return true;
            }
        }catch{}
        return false;
    }
    static bool KbmEnabled() {
        try { var p=Path.Combine(Local,"Microsoft","PowerToys","settings.json");
            return JsonNode.Parse(File.ReadAllText(p))?["enabled"]?["Keyboard Manager"]?.GetValue<bool>()==true;
        }catch{return false;}
    }
    public static string? WingetPath()=>First(Path.Combine(Local,"Microsoft","WindowsApps","winget.exe"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"winget.exe"));
    public static IReadOnlyList<Dependency> Check() {
        var list=new List<Dependency>();
        string? pt=First(Path.Combine(Local,"PowerToys","PowerToys.exe"),Path.Combine(Programs,"PowerToys","PowerToys.exe"));
        string? dsc=First(Path.Combine(Local,"PowerToys","PowerToys.DSC.exe"),Path.Combine(Programs,"PowerToys","PowerToys.DSC.exe"));
        if(pt==null&&dsc==null)list.Add(Missing("PowerToys","Owns the global shortcut","PowerToys","Microsoft.PowerToys","https://learn.microsoft.com/windows/powertoys/install",new Version(0,103)));
        else {
            bool active=Running("PowerToys"),enabled=KbmEnabled(),ready=active&&enabled;
            list.Add(new("PowerToys","Owns the global shortcut",ready?"Ready":"Installed", $"{VersionOf(pt??dsc!)} · {(active?(enabled?"Keyboard Manager enabled":"Enable Keyboard Manager in PowerToys"):"Open PowerToys")}. {(dsc==null?"Manual mapping only; DSC not found.":"DSC available.")}",false,ready,null,"https://learn.microsoft.com/windows/powertoys/keyboard-manager",null));
        }
        string? ss=null;try{ss=Engine.CliPath();}catch{}
        if(ss==null)list.Add(Missing("SoundSwitch","Controls Windows audio devices and profiles","SoundSwitch","AntoineAflalo.SoundSwitch","https://soundswitch.aaflalo.me/",new Version(7,5)));
        else {
            var v=VersionOf(ss);bool running=Running("SoundSwitch")&&ParseVersion(v) is Version sv&&sv>=new Version(7,5);
            list.Add(new("SoundSwitch","Controls Windows audio devices and profiles",running?"Ready":"Installed", $"{v} · {(running?"CLI available and app running":"Start SoundSwitch and verify a current CLI (tested 7.5+)")}.",false,running,null,"https://soundswitch.aaflalo.me/",null));
        }
        string? nv=First(Path.Combine(Programs,"NVIDIA Corporation","NVIDIA Broadcast","NVIDIA Broadcast.exe"));
        if(nv==null)list.Add(Missing("NVIDIA Broadcast","Controls physical audio devices and AI audio effects","NVIDIA Broadcast","Nvidia.Broadcast","https://www.nvidia.com/en-us/geforce/broadcasting/broadcast-app/",new Version(2,3)));
        else {
            string v=VersionOf(nv);bool supported=ParseVersion(v) is Version nvVer&&nvVer>=new Version(2,3);bool active=Running("NVIDIA Broadcast");
            bool config=File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"nvidia-broadcast","gateway.json"));
            bool ready=supported&&active&&config;
            list.Add(new("NVIDIA Broadcast","Controls physical audio devices and AI audio effects",ready?"Detected":"Installed", $"{v} · {(!supported?"Requires 2.3+ for local MCP":!active?"Open NVIDIA Broadcast":!config?"Wait for the MCP gateway":"Local gateway config present; refresh devices to check live connection")}.",false,ready,null,"https://www.nvidia.com/en-us/geforce/broadcasting/broadcast-app/",null));
        }
        bool wg=WingetPath()!=null;
        list.Add(new("WinGet","Optional installer for missing dependencies",wg?"Available":"Not detected",wg?"Installation requires an explicit choice; WinGet and vendor prompts remain visible.":"Use App Installer from Microsoft, or the vendor links above.",!wg,wg,null,"https://learn.microsoft.com/windows/package-manager/winget/",null));
        return list;
    }
    static Dependency Missing(string name,string role,string registry,string id,string website,Version min) {
        bool registered=Registered(registry);
        return new(name,role,registered?"Installed, not located":"Not detected",
            registered?"Installation is registered but required executable was not found in the supported path. Repair or locate it manually.":"Not detected in standard paths or matching installed-app records. WinGet availability and version will be checked before install.",
            !registered,false,registered?null:id,website,min);
    }
    public static string? CatalogProblem(string output,Dependency package) {
        if(package.PackageId==null||!output.Contains($"[{package.PackageId}]",StringComparison.OrdinalIgnoreCase))return "Exact WinGet package not available. Use the official vendor website.";
        var match=Regex.Match(output,@"(?im)^\s*Version:\s*(\d+\.\d+(?:\.\d+){0,2})");
        var version=match.Success?ParseVersion(match.Groups[1].Value):null;
        if(version==null||package.Minimum!=null&&version<package.Minimum)return "WinGet package version is unknown or too old for this integration. Use the official vendor website.";
        return null;
    }
    public static async Task<string> InstallMissing(Dependency item) {
        // Recheck local detection before any action; never install/upgrade an already detected dependency.
        var now=Check().Single(d=>d.Name==item.Name);
        if(!now.Missing||now.PackageId==null||now.PackageId!=item.PackageId)throw new Exception("This dependency is no longer confirmed missing, or needs manual setup.");
        var exe=WingetPath()??throw new Exception("WinGet is unavailable; use the vendor website.");
        var id=now.PackageId;
        if(id!="Microsoft.PowerToys"&&id!="AntoineAflalo.SoundSwitch"&&id!="Nvidia.Broadcast")throw new Exception("Package is not on the dependency allowlist.");
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in new[]{"show","--id",id,"--exact","--source","winget","--disable-interactivity"})info.ArgumentList.Add(a);
        using(var p=Process.Start(info)??throw new Exception("Could not launch WinGet.")){
            var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(20000))throw new Exception("WinGet catalog check timed out. No installation started.");
            var output=await stdout;_=await stderr;
            if(p.ExitCode!=0)throw new Exception("Exact WinGet package unavailable or source requires setup. No installation started; use the official vendor website.");
            var problem=CatalogProblem(output,now);if(problem!=null)throw new Exception(problem);
        }
        if(!Check().Single(d=>d.Name==item.Name).Missing)throw new Exception("The dependency is now detected. No installation started.");
        // Visible interactive installation: no auto-accept, no silent flag, no elevation bypass.
        var install=new ProcessStartInfo(exe){UseShellExecute=true,WindowStyle=ProcessWindowStyle.Normal};
        foreach(var a in new[]{"install","--id",id,"--exact","--source","winget","--interactive","--no-upgrade"})install.ArgumentList.Add(a);
        using var child=Process.Start(install)??throw new Exception("Could not launch WinGet installation.");
        await child.WaitForExitAsync();
        if(child.ExitCode!=0)throw new Exception($"WinGet finished with exit code {child.ExitCode}. Recheck prerequisites before retrying.");
        var after=Check().Single(x=>x.Name==now.Name);
        return $"{now.Name}: WinGet returned success; {after.State}. {after.Detail}";
    }
}
