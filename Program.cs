using System.Text.Json.Nodes;
using System.Windows;
using Keys=System.Windows.Forms.Keys;
using MessageBox=System.Windows.MessageBox;
using Microsoft.Win32;

namespace NVBroadcastSwitcher;

static class Program {
    [STAThread]
    public static int Main(string[] args) {
        try {
            if(args.Contains("--self-test"))return SelfTest();
            string path=Settings.PathName;
            var list=args.ToList();
            int pos=list.IndexOf("--config");
            if(pos>=0){if(pos+1>=list.Count)throw new Exception("Missing configuration path.");path=list[pos+1];list.RemoveRange(pos,2);}
            var cfg=Settings.Load(path);
            if(list.Count==0){var app=new System.Windows.Application();
#pragma warning disable WPF0001
 app.ThemeMode=ThemeMode.System;
#pragma warning restore WPF0001
 app.Run(new MainWindow(cfg,path));return 0;}
            if(list.SequenceEqual(new[]{"--dependencies"})){Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(Dependencies.Check(),Settings.JsonOptions));return 0;}
            if(list.SequenceEqual(new[]{"--hotkey-preview"})){Console.WriteLine(PowerToysBridge.Preview(cfg.Hotkey));return 0;}
            bool dry=list.Remove("--dry-run");
            string? id=null;
            if(list.Count==2&&list[0]=="--apply")id=list[1];
            else if(list.Count!=1||list[0]!="--cycle")throw new Exception("Use --cycle or --apply <scene-id>, optionally --dry-run.");
            Console.WriteLine(Engine.Apply(cfg,id,dry));return 0;
        }catch(Exception ex){
            Console.Error.WriteLine(ex.Message);
            if(!args.Contains("--dry-run")&&!args.Contains("--self-test")&&!args.Contains("--dependencies")&&!args.Contains("--hotkey-preview")&&!args.Contains("--dependencies"))MessageBox.Show(ex.Message,"NVBroadcast Switcher",MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
    static int SelfTest() {
        var status=JsonNode.Parse("""{"activeProfile":"Desk","playbackDevice":"Speaker A","playbackCommunicationDevice":"Speaker A","recordingDevice":"Microphone (NVIDIA Broadcast)","recordingCommunicationDevice":"Microphone (NVIDIA Broadcast)"}""")!;
        var profiles=new[]{JsonNode.Parse("""{"name":"Desk","playbackDevice":"Speaker A","playbackCommunicationDevice":"Speaker A","recordingDevice":"Not set","recordingCommunicationDevice":"Not set"}""")!,JsonNode.Parse("""{"name":"Travel","playbackDevice":"Headset B","playbackCommunicationDevice":"Headset B","recordingDevice":"Microphone (NVIDIA Broadcast)","recordingCommunicationDevice":"Not set"}""")!};
        var mics=new[]{JsonNode.Parse("""{"name":"Mic A","id":"a","active":true}""")!,JsonNode.Parse("""{"name":"Mic B","id":"b","active":false}""")!};
        var sp=new[]{JsonNode.Parse("""{"name":"Speaker A","id":"s","active":true}""")!};
        var me=JsonNode.Parse("""{"studio_voice":{"enabled":true,"micProfile":"default"},"noise_removal":{"enabled":false},"room_echo_removal":{"enabled":false}}""")!;
        var se=JsonNode.Parse("""{"speaker_noise_removal":{"enabled":false},"speaker_echo_removal":{"enabled":false}}""")!;
        var v=new Inventory(status,profiles,["Speaker A","Headset B"],mics,sp,me,se);
        var a=new Scene{Name="Desk",Playback="Speaker A",BroadcastMic="Mic A",Effects=new(){{"studio_voice",true}}};
        var b=new Scene{Name="Headset",Playback="Headset B",BroadcastMic="Mic B",Effects=new(){{"studio_voice",false}}};
        var set=new Settings{Scenes=[a,b]};set.Validate();
        int count=0;
        void Check(bool ok,string name){if(!ok)throw new Exception("Test failed: "+name);count++;}
        void Reject(Action fn,string name){try{fn();}catch{count++;return;}throw new Exception("Expected rejection: "+name);}
        Check(Engine.Prepare(a,v).Matches,"matching scene");
        var p=Engine.Prepare(b,v);Check(p.NeedsSound&&p.NeedsBroadcast&&p.Effects.Count==1,"two device switch + Studio Voice");
        Check(Engine.Pick(set,v).Id==b.Id,"cycle next");
        Check(Engine.Prepare(new Scene{Name="Travel",SoundSwitchProfile="Travel"},v).NeedsSound,"named profile");
        Reject(()=>Engine.Prepare(new Scene{Playback="missing"},v),"missing device");
        Reject(()=>Engine.Prepare(b,v with{Playback=["Speaker A","Headset B","Another"]}),"more than two direct outputs");
        Reject(()=>Engine.Prepare(new Scene{BroadcastMic="Mic A"},v with{Mics=[mics[0],mics[0]]}),"ambiguous mic");
        Reject(()=>Engine.Prepare(new Scene{Effects=new(){{"noise_removal",true}}},v),"conflicting effect");
        Check(Engine.Prepare(new Scene{Effects=new(){{"noise_removal",true},{"studio_voice",false}}},v).Effects.Count==2,"explicit conflict resolution");
        Check(Engine.Prepare(new Scene(),v).Matches,"leave all unchanged");
        Reject(()=>new Settings{Scenes=[new Scene{SoundSwitchProfile="Travel",Playback="Headset B"}]}.Validate(),"exclusive SoundSwitch modes");
        Reject(()=>new Settings{Scenes=[a,a]}.Validate(),"duplicate IDs");
        var broken=JsonNode.Parse(status.ToJsonString())!;broken["recordingDevice"]="Other";
        Reject(()=>Engine.Prepare(b,v with{Status=broken}),"virtual microphone preserved");
        Check(MainWindow.ParseHotkey("Ctrl+Alt+F10").Key==(uint)Keys.F10,"custom hotkey parser");
        Reject(()=>MainWindow.ParseHotkey("F12"),"modifier required");
        var pkg=new Dependency("Example","Test","Not detected","",true,false,"Vendor.Example","https://example.invalid",new Version(2,3));
        Check(Dependencies.CatalogProblem("Found Example [Vendor.Example]\nVersion: 2.3.1",pkg)==null,"exact compatible WinGet package");
        Check(Dependencies.CatalogProblem("Found Example [Vendor.Example]\nVersion: 2.2.0",pkg)!=null,"old dependency refused");
        Check(Dependencies.CatalogProblem("Not found",pkg)!=null,"missing WinGet package refused");
        Check(Dependencies.ParseVersion("2.3.0.13104")?.Major==2,"vendor product version");
        Console.WriteLine($"{count} self-tests passed.");return 0;
    }
}
