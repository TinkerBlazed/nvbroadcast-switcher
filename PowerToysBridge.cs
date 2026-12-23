using System.IO;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows.Forms;

namespace NVBroadcastSwitcher;

// A deliberately conservative PowerToys adapter. DSC replaces the whole profile; never attempt
// an automatic update unless every existing raw entry is representable without loss.
static class PowerToysBridge {
    static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string DscPath()=>new[]{
        Path.Combine(Local,"PowerToys","PowerToys.DSC.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"PowerToys","PowerToys.DSC.exe")}.FirstOrDefault(File.Exists)??throw new Exception("PowerToys DSC not found. Use Keyboard Manager's Remap a shortcut page manually.");
    static string Text(JsonNode? n)=>n?.GetValue<string>()??"";
    static int Int(JsonNode? n)=>n?.GetValue<int>()??-1;
    static bool True(JsonNode? n)=>n?.GetValue<bool>()==true;
    static JsonArray Arr(JsonNode? n)=>n as JsonArray??throw new Exception("Unrecognized PowerToys remap profile; use manual setup.");
    static string Execute(params string[] args) {
        var info=new ProcessStartInfo(DscPath()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in args)info.ArgumentList.Add(a);
        using var p=Process.Start(info)??throw new Exception("Could not launch PowerToys DSC.");
        var o=p.StandardOutput.ReadToEndAsync();var e=p.StandardError.ReadToEndAsync();
        if(!p.WaitForExit(10000))throw new Exception("PowerToys DSC timed out; inspect Keyboard Manager before retrying.");
        var result=o.GetAwaiter().GetResult();_=e.GetAwaiter().GetResult();
        if(p.ExitCode!=0)throw new Exception("PowerToys DSC failed. No automatic retry; check Keyboard Manager.");
        return result;
    }
    static JsonObject ReadProfile()=>JsonNode.Parse(Execute("get","--resource","profile","--module","KeyboardManager"))?["profile"] as JsonObject??throw new Exception("PowerToys profile unavailable.");
    public static string AppPath=>Path.Combine(AppContext.BaseDirectory,"NVBroadcastSwitcher.exe");
    public static string Canonical(string chord) {
        var (mods,key)=MainWindow.ParseHotkey(chord);
        var parts=new List<string>();
        if((mods&2)!=0)parts.Add("Ctrl");if((mods&1)!=0)parts.Add("Alt");if((mods&4)!=0)parts.Add("Shift");if((mods&8)!=0)parts.Add("Win");
        var k=((Keys)key).ToString();if(k.Length==2&&k[0]=='D'&&char.IsDigit(k[1]))k=k[1..];parts.Add(k);return string.Join("+",parts);
    }
    static string RawChord(string value) {
        var codes=value.Split(';').Select(x=>int.Parse(x)).ToArray();
        if(codes.Length<2)throw new Exception("Unsupported shortcut.");
        var mods=codes[..^1];
        if(mods.Any(x=>x is not(16 or 17 or 18 or 91 or 92)))throw new Exception("A sided or unknown modifier is present. Use manual setup.");
        var pieces=mods.Select(x=>x switch{16=>"Shift",17=>"Ctrl",18=>"Alt",91 or 92=>"Win",_=>throw new Exception("Unsupported modifier")}).ToList();
        var key=(Keys)codes[^1];var k=key.ToString();if(k.Length==2&&k[0]=='D'&&char.IsDigit(k[1]))k=k[1..];pieces.Add(k);
        return Canonical(string.Join("+",pieces));
    }
    public static string ManualInstructions(string chord) =>
        $"PowerToys → Keyboard Manager → Remap a shortcut → Add shortcut.\r\nShortcut: {Canonical(chord)}\r\nAction: Open app\r\nApp: {AppPath}\r\nArguments: --cycle\r\nStart in: {AppContext.BaseDirectory}\r\nRun as: Normal user\r\nIf already running: Start another\r\nWindow: Hidden\r\nExact match: On\r\nDo not assign the same chord to SoundSwitch or another app.";
    static bool Owns(JsonNode? shortcut)=>string.Equals(Text(shortcut?["runProgram"]?["filePath"]),AppPath,StringComparison.OrdinalIgnoreCase)&&Text(shortcut?["runProgram"]?["args"])=="--cycle";
    static (string RawPath,string Raw,JsonObject Original,JsonObject Desired) Plan(string chord) {
        var key=Canonical(chord);
        if(!File.Exists(AppPath))throw new Exception("Could not find the NVBroadcast Switcher executable.");
        var dir=Path.Combine(Local,"Microsoft","PowerToys","Keyboard Manager");
        var settings=JsonNode.Parse(File.ReadAllText(Path.Combine(dir,"settings.json")));
        if(Text(settings?["properties"]?["activeConfiguration"]?["value"])!="default")throw new Exception("Custom PowerToys profile detected; use manual setup to preserve it.");
        var rawPath=Path.Combine(dir,"default.json");string raw=File.ReadAllText(rawPath);var root=JsonNode.Parse(raw)!;
        if(root is not JsonObject ro||ro.Count!=4||Arr(root["remapKeys"]?["inProcess"]).Count!=0||Arr(root["remapKeysToText"]?["inProcess"]).Count!=0||
           Arr(root["remapShortcuts"]?["appSpecific"]).Count!=0||Arr(root["remapShortcutsToText"]?["global"]).Count!=0||Arr(root["remapShortcutsToText"]?["appSpecific"]).Count!=0)
            throw new Exception("Existing key, text or application-specific remaps must be preserved. Configure this shortcut manually.");
        var originals=Arr(root["remapShortcuts"]?["global"]);var profile=ReadProfile();
        var shortcuts=Arr(profile["shortcuts"]);
        if(Arr(profile["keys"]).Count!=0||shortcuts.Count!=originals.Count)throw new Exception("PowerToys export does not match raw remap counts. Use manual setup.");
        var rawNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] allowed=["originalKeys","secondKeyOfChord","unicodeText","runProgramFilePath","runProgramArgs","runProgramStartInDir","runProgramElevationLevel","runProgramAlreadyRunningAction","runProgramStartWindowType","exactMatch","operationType","EditShortcutItem","IsRunProgram","IsOpenURI","IsOpenUriOrIsRunProgram","HasChord"];
        foreach(var item in originals) {
            if(item is not JsonObject x||x.Any(k=>!allowed.Contains(k.Key))||Int(x["secondKeyOfChord"])!=0||Int(x["operationType"])!=1||!True(x["IsRunProgram"])||True(x["IsOpenURI"])||True(x["HasChord"])||
                Int(x["runProgramElevationLevel"])!=0||Int(x["runProgramAlreadyRunningAction"])!=1||Int(x["runProgramStartWindowType"])!=1||!True(x["exactMatch"])||
                Text(x["unicodeText"])!="*Unsupported*"||x["EditShortcutItem"] is not JsonObject {Count:0})
                throw new Exception("An existing shortcut has a different action or options. Use manual setup rather than rewriting it.");
            string rawKey=RawChord(Text(x["originalKeys"]));
            if(!rawNames.Add(rawKey))throw new Exception("Duplicate existing shortcut.");
            var matches=shortcuts.Where(y=>Canonical(Text(y?["from"]))==rawKey).ToArray();
            if(matches.Length!=1)throw new Exception("Shortcut export cannot be reconciled.");
            var y=matches[0]!;
            if(y is not JsonObject yo||yo.Any(k=>k.Key is not("from" or "exactMatch" or "runProgram"))||!True(y["exactMatch"])||y["runProgram"] is not JsonObject r||
              r.Any(k=>k.Key is not("filePath" or "args" or "startInDir" or "elevation" or "ifRunning" or "windowStyle"))||
              Text(r["filePath"])!=Text(x["runProgramFilePath"])||Text(r["args"])!=Text(x["runProgramArgs"])||Text(r["startInDir"])!=Text(x["runProgramStartInDir"])||
              (Text(r["elevation"])!=""&&Text(r["elevation"])!="normal")||Text(r["ifRunning"])!="startAnother"||Text(r["windowStyle"])!="hidden")
                throw new Exception("PowerToys shortcut export is not lossless. Use manual setup.");
        }
        var own=shortcuts.Where(Owns).ToArray();if(own.Length>1)throw new Exception("Multiple mappings already target this app. Use manual setup.");
        if(shortcuts.Any(x=>!Owns(x)&&Canonical(Text(x?["from"]))==key))throw new Exception($"{key} already belongs to another PowerToys shortcut. Pick another or edit it manually.");
        var desired=(JsonObject)profile.DeepClone();var updated=Arr(desired["shortcuts"]);
        for(int i=updated.Count-1;i>=0;i--)if(Owns(updated[i]))updated.RemoveAt(i);
        updated.Add(new JsonObject{["from"]=key,["exactMatch"]=true,["runProgram"]=new JsonObject{["filePath"]=AppPath,["args"]="--cycle",["startInDir"]=AppContext.BaseDirectory,["ifRunning"]="startAnother",["windowStyle"]="hidden"}});
        return(rawPath,raw,profile,desired);
    }
    public static string Preview(string chord) {
        var p=Plan(chord);return $"PowerToys dry run: {Canonical(chord)} → --cycle. Existing unrelated shortcuts preserved; {Arr(p.Original["shortcuts"]).Count} currently saved. No settings changed.";
    }
    public static string Install(string chord) {
        var p=Plan(chord);var json=new JsonObject{["profile"]=p.Desired.DeepClone()}.ToJsonString();
        Execute("test","--resource","profile","--module","KeyboardManager","--input",json);
        if(File.ReadAllText(p.RawPath)!=p.Raw||!JsonNode.DeepEquals(ReadProfile(),p.Original))throw new Exception("PowerToys changed during planning. No settings written; reopen and review.");
        var response=Execute("set","--resource","profile","--module","KeyboardManager","--input",json);
        var saved=ReadProfile();if(!JsonNode.DeepEquals(saved,p.Desired))throw new Exception("PowerToys readback differed. Inspect existing mappings before retrying.");
        return response.Contains("Could not signal",StringComparison.OrdinalIgnoreCase)?"Shortcut saved. Keyboard Manager may need enabling or reloading manually.":"PowerToys shortcut saved and verified. Keyboard Manager must be enabled.";
    }
}
