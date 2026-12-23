using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NVBroadcastSwitcher;

public sealed class Scene {
    public string Id {get;set;}=Guid.NewGuid().ToString("N");
    public string Name {get;set;}="New scene";
    public string SoundSwitchProfile {get;set;}="";
    public string Playback {get;set;}="";
    public string BroadcastMic {get;set;}="";
    public string BroadcastSpeaker {get;set;}="";
    public Dictionary<string,bool?> Effects {get;set;}=new();
    public string VoiceProfile {get;set;}="Keep";
}
public sealed class Settings {
    public int Version {get;set;}=1;
    public string Hotkey {get;set;}="Ctrl+Alt+F10";
    public bool EnableHotkey {get;set;}
    public List<Scene> Scenes {get;set;}=[];
    public static string PathName=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NVBroadcastSwitcher","settings.json");
    public static Settings Load(string path) {
        if(!File.Exists(path))return new Settings();
        var s=JsonSerializer.Deserialize<Settings>(File.ReadAllText(path),JsonOptions)??throw new Exception("Invalid settings.");
        s.Validate();return s;
    }
    public void Validate() {
        if(Version!=1 || Scenes.Count>100)throw new Exception("Unsupported settings version or too many scenes.");
        if(Scenes.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=Scenes.Count)throw new Exception("Duplicate scene IDs.");
        foreach(var s in Scenes) {
            if(string.IsNullOrWhiteSpace(s.Name)||string.IsNullOrWhiteSpace(s.Id))throw new Exception("Scene name and ID are required.");
            if(s.SoundSwitchProfile!="" && s.Playback!="")throw new Exception($"{s.Name}: select a SoundSwitch profile OR a direct playback target, not both.");
            if(s.Effects.Keys.Any(k=>!Engine.EffectIds.Contains(k)))throw new Exception("Unknown audio effect.");
            if(!new[]{"Keep","default","bright","full","warm"}.Contains(s.VoiceProfile))throw new Exception("Invalid Studio Voice profile.");
            if(s.Effects.GetValueOrDefault("studio_voice")==true &&
              (s.Effects.GetValueOrDefault("noise_removal")==true||s.Effects.GetValueOrDefault("room_echo_removal")==true))throw new Exception("Studio Voice conflicts with mic noise and room echo removal.");
        }
    }
    public void Save(string path) {
        Validate();Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp=path+".tmp-"+Guid.NewGuid().ToString("N");File.WriteAllText(temp,JsonSerializer.Serialize(this,JsonOptions));
        File.Move(temp,path,true);
    }
    public static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true,PropertyNameCaseInsensitive=true};
}
public sealed record Inventory(JsonNode Status,JsonNode[] Profiles,string[] Playback,JsonNode[] Mics,JsonNode[] Speakers,JsonNode MicEffects,JsonNode SpeakerEffects);
public sealed record Plan(Scene Scene,JsonNode? SoundProfile,JsonNode? Mic,JsonNode? Speaker,JsonArray Effects,bool NeedsSound,bool NeedsBroadcast, bool Matches);

public static class Engine {
    public static readonly string[] EffectIds=["studio_voice","noise_removal","room_echo_removal","speaker_noise_removal","speaker_echo_removal"];
    const string Virtual="Microphone (NVIDIA Broadcast)";
    static string Text(JsonNode? n)=>n?.GetValue<string>()??"";
    static bool Flag(JsonNode? n)=>n?.GetValue<bool>()??false;
    static string Field(JsonNode? n,string name)=>Text(n?[name]);
    static JsonNode[] ArrayOf(JsonNode? n)=>n is JsonArray a?a.Where(x=>x!=null).Select(x=>x!).ToArray():[];
    public static string Name(JsonNode n)=>Field(n,"name");
    public static string[] Names(JsonNode[] a)=>a.Select(Name).Where(x=>x!="").Distinct().ToArray();
    public static string CliPath() {
        var options=new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"SoundSwitch","SoundSwitch.CLI.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","SoundSwitch","SoundSwitch.CLI.exe")};
        return options.FirstOrDefault(File.Exists)??throw new Exception("SoundSwitch CLI was not found in its standard installation locations.");
    }
    public static async Task<JsonNode> Sound(params string[] args) {
        var psi=new ProcessStartInfo(CliPath()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in args)psi.ArgumentList.Add(a);psi.ArgumentList.Add("--json");
        using var p=Process.Start(psi)??throw new Exception("Couldn't launch SoundSwitch CLI.");
        var o=p.StandardOutput.ReadToEndAsync();var e=p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));var json=await o;_=await e;
        if(p.ExitCode!=0)throw new Exception("SoundSwitch command failed. Check that SoundSwitch is running.");
        var r=JsonNode.Parse(json)??throw new Exception("SoundSwitch returned no response.");
        if(r is JsonObject obj && obj["error"]!=null)throw new Exception("SoundSwitch returned an error.");
        return r;
    }
    public static async Task<Inventory> Discover() {
        using var bc=new Broadcast();
        var sound=ReadSound();var br=ReadBroadcast(bc);
        await Task.WhenAll(sound,br);
        var (st,profiles,play)=await sound;var (mics,speakers,me,se)=await br;
        return new(st,profiles,play,mics,speakers,me,se);
    }
    static async Task<(JsonNode,JsonNode[],string[])> ReadSound() {
        var st=await Sound("status");var profiles=await Sound("profile","--list");var devices=await Sound("devices");
        return (st,ArrayOf(profiles),ArrayOf(devices["playbackDevices"]).Select(Text).ToArray());
    }
    static async Task<(JsonNode[],JsonNode[],JsonNode,JsonNode)> ReadBroadcast(Broadcast bc) {
        await bc.Connect();
        return(await bc.Devices("microphone"),await bc.Devices("speaker"),await bc.Effects("microphone"),await bc.Effects("speaker"));
    }
    public static string Current(Inventory inv)=>$"Playback: {Field(inv.Status,"playbackDevice")}\nBroadcast mic: {string.Join(", ",inv.Mics.Where(x=>Flag(x["active"])).Select(Name))}\nBroadcast speaker: {string.Join(", ",inv.Speakers.Where(x=>Flag(x["active"])).Select(Name))}";
    static JsonNode? Resolve(JsonNode[] nodes,string name,string kind) {
        if(name=="")return null;
        var m=nodes.Where(x=>Name(x)==name).ToArray();
        if(m.Length!=1)throw new Exception($"{kind} '{name}' is missing or ambiguous.");
        return m[0];
    }
    static bool IsSet(string s)=>s!="" && s!="Not set";
    static readonly string[] Roles=["playbackDevice","playbackCommunicationDevice","recordingDevice","recordingCommunicationDevice"];
    static bool ProfileMatches(JsonNode st,JsonNode p)=>Field(st,"activeProfile")==Name(p)&&Roles.All(role=>!IsSet(Field(p,role))||Field(st,role)==Field(p,role));
    static bool PairMatches(JsonNode st,string x)=>Field(st,"playbackDevice")==x && Field(st,"playbackCommunicationDevice")==x;
    public static Plan Prepare(Scene s,Inventory inv) {
        var named=Resolve(inv.Profiles,s.SoundSwitchProfile,"SoundSwitch profile");
        var mic=Resolve(inv.Mics,s.BroadcastMic,"Broadcast microphone");
        var speaker=Resolve(inv.Speakers,s.BroadcastSpeaker,"Broadcast speaker");
        bool sound=named!=null?!ProfileMatches(inv.Status,named):s.Playback!=""&&!PairMatches(inv.Status,s.Playback);
        if(s.Playback!="" && !inv.Playback.Contains(s.Playback))throw new Exception("Choose an exact playback device in SoundSwitch.");
        if(sound&&named==null) {
            if(inv.Playback.Length!=2 || inv.Playback.Distinct().Count()!=2 || !inv.Playback.Contains(Field(inv.Status,"playbackDevice")) || Field(inv.Status,"playbackDevice")==s.Playback)
                throw new Exception("Direct switching requires exactly two distinct SoundSwitch playback devices and a known alternate active output. For more devices, use named SoundSwitch profiles.");
        }
        bool micManaged=mic!=null||s.Effects.Any(x=>!x.Key.StartsWith("speaker_")&&x.Value.HasValue);
        if(micManaged){
            if(Field(inv.Status,"recordingDevice")!=Virtual||Field(inv.Status,"recordingCommunicationDevice")!=Virtual)
                throw new Exception("Set Windows default and communication microphones to NVIDIA Broadcast before managing its mic.");
            if(named!=null && new[]{"recordingDevice","recordingCommunicationDevice"}.Any(k=>IsSet(Field(named,k))&&Field(named,k)!=Virtual))
                throw new Exception("Selected SoundSwitch profile would replace the Broadcast virtual mic.");
        }
        var effects=new JsonArray();
        bool? Desired(string id)=>s.Effects.TryGetValue(id,out var v)?v:null;
        JsonNode? Existing(string id)=>(id.StartsWith("speaker_")?inv.SpeakerEffects:inv.MicEffects)[id];
        bool Enabled(string id)=>Desired(id)??Flag(Existing(id)?["enabled"]);
        if(s.Effects.Any(x=>x.Value.HasValue&&!x.Key.StartsWith("speaker_"))&&Enabled("studio_voice")&&(Enabled("noise_removal")||Enabled("room_echo_removal")))
            throw new Exception("Studio Voice conflicts with mic noise or room echo removal. Explicitly disable the conflicting effects in this scene or leave Studio Voice off.");
        foreach(var id in EffectIds.OrderBy(id=>Desired(id)==false?0:1)) {
            var target=Desired(id);if(!target.HasValue)continue;
            var prior=Existing(id);if(prior?["enabled"]==null)throw new Exception($"Effect {id} is unavailable on this GPU/version.");
            var deviceChange=id.StartsWith("speaker_")?speaker!=null&&!Flag(speaker["active"]):mic!=null&&!Flag(mic["active"]);
            var effect=new JsonObject{["effectId"]=id,["enabled"]=target.Value};
            bool paramChange=false;
            if(id=="studio_voice"&&target.Value) {
                string profile=s.VoiceProfile=="Keep"?Field(prior,"micProfile"):s.VoiceProfile;
                if(!new[]{"default","bright","full","warm"}.Contains(profile))throw new Exception("Studio Voice profile is unavailable.");
                paramChange=profile!=Field(prior,"micProfile");effect["params"]=new JsonObject{["micProfile"]=profile};
            }
            if(deviceChange||paramChange||Flag(prior["enabled"])!=target.Value)effects.Add(effect);
        }
        bool bc=mic!=null&&!Flag(mic["active"])||speaker!=null&&!Flag(speaker["active"])||effects.Count>0;
        return new(s,named,mic,speaker,effects,sound,bc,!sound&&!bc);
    }
    public static Scene Pick(Settings settings,Inventory inv) {
        if(settings.Scenes.Count==0)throw new Exception("Create a scene first.");
        int current=settings.Scenes.FindIndex(s=>{try{return Prepare(s,inv).Matches;}catch{return false;}});
        return settings.Scenes[(current+1)%settings.Scenes.Count];
    }
    public static string Describe(Plan p)=>$"{p.Scene.Name}: SoundSwitch {(p.NeedsSound?"change":"no change")}; Broadcast {(p.NeedsBroadcast?"change":"no change")}; effects {p.Effects.Count}.";
    // Cross-process lock shared by GUI, command-line and optional global hotkey. No spin/retry on uncertain writes.
    public static string Apply(Settings settings,string? id,bool dry) {
        using var mutex=new Mutex(false,@"Local\NVBroadcastSwitcher.SceneApply");
        bool locked=false;try {
            try{locked=mutex.WaitOne(0);}catch(AbandonedMutexException){locked=true;}
            if(!locked)throw new Exception("Another scene is being applied.");
            return ApplyCore(settings,id,dry).GetAwaiter().GetResult();
        }finally{if(locked)mutex.ReleaseMutex();}
    }
    static async Task<string> ApplyCore(Settings settings,string? id,bool dry) {
        settings.Validate();
        using var bc=new Broadcast();
        var sw=ReadSound();var br=ReadBroadcast(bc);await Task.WhenAll(sw,br);
        var (status,profiles,play)=await sw;var(mics,speakers,me,se)=await br;
        var inv=new Inventory(status,profiles,play,mics,speakers,me,se);
        var scene=id==null?Pick(settings,inv):settings.Scenes.SingleOrDefault(x=>x.Id==id)??throw new Exception("Scene not found.");
        var plan=Prepare(scene,inv);if(dry)return Describe(plan)+" (dry run; no changes)";
        var steps=new List<string>();
        try {
            if(plan.NeedsBroadcast) {
                await bc.CheckFileProcessing();
                if(plan.Mic!=null&&!Flag(plan.Mic["active"])) {await bc.SetDevice("microphone",plan.Mic);steps.Add("Broadcast mic");}
                if(plan.Speaker!=null&&!Flag(plan.Speaker["active"])) {await bc.SetDevice("speaker",plan.Speaker);steps.Add("Broadcast speaker");}
                if(plan.Effects.Count>0){await bc.SetEffects(plan.Effects);steps.Add("Broadcast effects");}
            }
            if(plan.NeedsSound) {
                if(plan.SoundProfile!=null)await Sound("profile","--name",Name(plan.SoundProfile));else await Sound("switch","--type","Playback");
                var actual=await Sound("status");
                if(plan.SoundProfile!=null?!ProfileMatches(actual,plan.SoundProfile):!PairMatches(actual,scene.Playback))throw new Exception("SoundSwitch did not confirm the intended Windows profile/device.");
                if((scene.BroadcastMic!=""||scene.Effects.Any(e=>!e.Key.StartsWith("speaker_")&&e.Value.HasValue))&&
                  (Field(actual,"recordingDevice")!=Virtual||Field(actual,"recordingCommunicationDevice")!=Virtual))throw new Exception("Windows no longer uses the Broadcast virtual mic.");
                steps.Add("SoundSwitch");
            }
        }catch(Exception ex){throw new Exception($"Scene interrupted. Confirmed steps: {(steps.Count==0?"none":string.Join(", ",steps))}. {ex.Message} Inspect current devices and effects before retrying; no automatic retry.");}
        return $"{scene.Name} applied"+(steps.Count==0?" (already matched).":". "+string.Join(", ",steps)+".");
    }
    sealed class Broadcast : IDisposable
    {
        readonly HttpClient http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(8) };
        Uri? uri; string? session, version; int seq;

        public async Task Connect()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "nvidia-broadcast", "gateway.json");
            var cfg = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(File.ReadAllText(path).Trim())))!;
            int port = cfg["port"]!.GetValue<int>();
            if (port < 18100 || port > 18109) throw new Exception("Unexpected Broadcast gateway port.");
            uri = new Uri($"http://127.0.0.1:{port}/gateway");
            var r = await Rpc("initialize", new JsonObject { ["protocolVersion"]="2025-03-26", ["capabilities"]=new JsonObject(), ["clientInfo"]=new JsonObject {["name"]="audio-setup-switcher",["version"]="2.0"} });
            if (Field(r["serverInfo"],"name") != "nvidia-broadcast") throw new Exception("Local gateway is not NVIDIA Broadcast.");
            version = Field(r,"protocolVersion");
            await Rpc("notifications/initialized", null, true);
        }
        async Task<JsonNode> Rpc(string method, JsonNode? param, bool notify = false)
        {
            int id = ++seq;
            var body = new JsonObject {["jsonrpc"]="2.0",["method"]=method};
            if (!notify) body["id"]=id;
            if (param != null) body["params"]=param;
            using var req = new HttpRequestMessage(HttpMethod.Post,uri);
            req.Headers.TryAddWithoutValidation("Accept","application/json, text/event-stream");
            if (session != null) req.Headers.TryAddWithoutValidation("Mcp-Session-Id",session);
            if (!string.IsNullOrEmpty(version)) req.Headers.TryAddWithoutValidation("MCP-Protocol-Version",version);
            req.Content = new StringContent(body.ToJsonString(),Encoding.UTF8,"application/json");
            using var res = await http.SendAsync(req);
            res.EnsureSuccessStatusCode();
            if (res.Headers.TryGetValues("Mcp-Session-Id",out var values)) session=values.FirstOrDefault();
            if (notify) return new JsonObject();
            var content = await res.Content.ReadAsStringAsync();
            JsonNode? obj = null;
            if (content.TrimStart().StartsWith("{")) obj=JsonNode.Parse(content);
            else foreach (var line in content.Split('\n'))
            {
                if (!line.StartsWith("data:")) continue;
                var parsed=JsonNode.Parse(line[5..].Trim());
                if (parsed?["id"]?.ToJsonString() == id.ToString()) { obj=parsed; break; }
            }
            if (obj == null) throw new Exception($"Broadcast returned no reply to {method}.");
            if (obj["error"] != null) throw new Exception("Broadcast: " + Field(obj["error"],"message"));
            return obj["result"] ?? throw new Exception("Broadcast returned no result.");
        }
        async Task<JsonNode> Tool(string name, JsonObject args)
        {
            var r = await Rpc("tools/call",new JsonObject {["name"]=name,["arguments"]=args});
            if (Flag(r["isError"])) throw new Exception($"Broadcast tool {name} failed.");
            if (r["structuredContent"] is JsonNode sc) return sc;
            foreach(var v in ArrayOf(r["content"])) if (Field(v,"type")=="text") return JsonNode.Parse(Field(v,"text"))!;
            throw new Exception("No readable Broadcast result.");
        }
        public async Task<JsonNode[]> Devices(string kind) =>
            ArrayOf((await Tool("list_devices",new JsonObject {["kind"]=kind}))[kind=="microphone"?"microphones":"speakers"]);
        public async Task<JsonNode> Effects(string kind) {
            var r=await Tool("get_broadcast_state",new JsonObject{["effectType"]=kind});
            return r[kind]??r;
        }
        public async Task CheckFileProcessing() {
            var r=await Tool("get_file_processing_jobs",new JsonObject{["_version"]=1,["status"]="in_progress",["limit"]=1});
            if(r["total"]==null || r["total"]!.GetValue<int>()!=0) throw new Exception("Broadcast is processing files. Wait until that finishes before applying a Live scene.");
        }
        public async Task SetDevice(string kind,JsonNode device) {
            string id=Field(device,"id");
            var r=await Tool("set_active_device",new JsonObject{["kind"]=kind,["deviceId"]=id});
            if(!Flag(r["success"]) || (r["deviceConfirmed"]!=null && !Flag(r["deviceConfirmed"])) ||
                (Field(r["device"],"id")!=id && Field(r["actual"],"id")!=id)) throw new Exception($"Broadcast did not confirm the {kind} change.");
        }
        public async Task SetEffects(JsonArray changes) {
            if(changes.Count==0)return;
            var expected=changes.Select(x=>(id:Field(x,"effectId"),enabled:Flag(x?["enabled"]),param:x?["params"])).ToArray();
            var r=await Tool("set_effects",new JsonObject{["effects"]=changes});
            if(!Flag(r["success"]) || ArrayOf(r["failed"]).Length!=0 || ArrayOf(r["skipped"]).Length!=0)
                throw new Exception("Broadcast did not apply every selected effect. Inspect Broadcast before retrying.");
            foreach(var e in expected) {
                string section=e.id.StartsWith("speaker_")?"speaker":"microphone";
                var effect=r["state"]?[section]?[e.id]??r["state"]?[e.id];
                if(effect?["enabled"]==null || Flag(effect["enabled"])!=e.enabled)throw new Exception($"Broadcast did not confirm {e.id}.");
                if(e.enabled && e.param is JsonObject p) foreach(var v in p)
                    if(effect[v.Key]?.ToJsonString()!=v.Value?.ToJsonString())throw new Exception($"Broadcast did not confirm {e.id} {v.Key}.");
            }
        }
        public void Dispose()=>http.Dispose();
    }
}
