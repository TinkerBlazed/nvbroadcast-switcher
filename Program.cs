using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NVBroadcastSwitcher;

static class Program {
    [STAThread]
    public static int Main(string[] args) {
        ApplicationConfiguration.Initialize();
        try {
            if(args.Contains("--self-test"))return SelfTest();
            string path=Settings.PathName;
            var list=args.ToList();
            int pos=list.IndexOf("--config");
            if(pos>=0){if(pos+1>=list.Count)throw new Exception("Missing configuration path.");path=list[pos+1];list.RemoveRange(pos,2);}
            var cfg=Settings.Load(path);
            if(list.Count==0){Application.Run(new MainWindow(cfg,path));return 0;}
            bool dry=list.Remove("--dry-run");
            string? id=null;
            if(list.Count==2&&list[0]=="--apply")id=list[1];
            else if(list.Count!=1||list[0]!="--cycle")throw new Exception("Use --cycle or --apply <scene-id>, optionally --dry-run.");
            Console.WriteLine(Engine.Apply(cfg,id,dry));return 0;
        }catch(Exception ex){
            Console.Error.WriteLine(ex.Message);
            if(!args.Contains("--dry-run")&&!args.Contains("--self-test"))MessageBox.Show(ex.Message,"NVBroadcast Switcher",MessageBoxButtons.OK,MessageBoxIcon.Warning);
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
        Console.WriteLine($"{count} self-tests passed.");return 0;
    }
}

sealed class MainWindow:Form {
    readonly Settings cfg; readonly string path;
    Inventory? inventory; Scene? editing; bool busy;
    readonly ListBox scenes=new(){Dock=DockStyle.Fill,IntegralHeight=false};
    readonly TextBox sceneName=new(){Dock=DockStyle.Fill};
    readonly ComboBox ss=new(){Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly ComboBox output=new(){Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly ComboBox mic=new(){Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly ComboBox speaker=new(){Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly Dictionary<string,ComboBox> effectControls=new();
    readonly ComboBox voice=new(){Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly TextBox hotkey=new(){Width=115};
    readonly CheckBox nativeHotkey=new(){Text="Global hotkey while app is open",AutoSize=true};
    readonly Label status=new(){AutoSize=false,Dock=DockStyle.Fill};
    readonly Label current=new(){AutoSize=false,Dock=DockStyle.Fill};
    readonly Button apply=new(){Text="Apply scene",AutoSize=true};
    readonly Button dry=new(){Text="Preview changes",AutoSize=true};
    readonly Button save=new(){Text="Save settings",AutoSize=true};
    readonly Button refresh=new(){Text="Refresh devices",AutoSize=true};
    readonly Button cycle=new(){Text="Next scene",AutoSize=true};
    int registeredId=0;string registeredChord="";
    [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
    [DllImport("user32.dll",SetLastError=true)]static extern bool UnregisterHotKey(IntPtr h,int id);
    const int WmHotkey=0x312;
    public MainWindow(Settings settings,string file) {
        cfg=settings;path=file;Text="NVBroadcast Switcher | Preview 0.1";Size=new Size(950,730);MinimumSize=new Size(820,650);
        Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.Dpi;
        var shell=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=5};
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute,52));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,68));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,52));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,65));
        Controls.Add(shell);
        var header=new Label{Text="NVBroadcast Switcher   ·   Audio scenes",Font=new Font("Segoe UI Semibold",19),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};shell.Controls.Add(header,0,0);
        current.Text="Connect SoundSwitch and NVIDIA Broadcast, then refresh devices.";shell.Controls.Add(current,0,1);
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));shell.Controls.Add(body,0,2);
        var nav=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,Padding=new Padding(0,0,12,0)};nav.RowStyles.Add(new RowStyle(SizeType.Absolute,28));nav.RowStyles.Add(new RowStyle(SizeType.Percent,100));nav.RowStyles.Add(new RowStyle(SizeType.Absolute,42));body.Controls.Add(nav,0,0);
        nav.Controls.Add(new Label{Text="Saved scenes",Dock=DockStyle.Fill,Font=new Font(Font,FontStyle.Bold)},0,0);nav.Controls.Add(scenes,0,1);
        var navButtons=new FlowLayoutPanel{Dock=DockStyle.Fill};var add=new Button{Text="+ New",AutoSize=true};var remove=new Button{Text="Remove",AutoSize=true};navButtons.Controls.AddRange([add,remove]);nav.Controls.Add(navButtons,0,2);
        var fields=new TableLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,ColumnCount=2,Padding=new Padding(8)};fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,38));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,62));body.Controls.Add(fields,1,0);
        void Row(string title,Control c){int i=fields.RowCount++;fields.RowStyles.Add(new RowStyle(SizeType.Absolute,34));fields.Controls.Add(new Label{Text=title,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,i);fields.Controls.Add(c,1,i);}
        fields.RowCount=0;Row("Scene name",sceneName);Row("SoundSwitch profile",ss);Row("Direct playback (2-device)",output);Row("Broadcast microphone",mic);Row("Broadcast speaker",speaker);
        foreach(var pair in new[]{("studio_voice","Studio Voice"),("noise_removal","Mic noise removal"),("room_echo_removal","Room echo removal"),("speaker_noise_removal","Speaker noise removal"),("speaker_echo_removal","Speaker echo removal")}){
            var box=new ComboBox{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};box.Items.AddRange(["Keep","On","Off"]);box.SelectedIndex=0;effectControls[pair.Item1]=box;Row(pair.Item2,box);
            if(pair.Item1=="studio_voice"){voice.Items.AddRange(["Keep","default","bright","full","warm"]);voice.SelectedIndex=0;Row("Studio Voice tone",voice);}
        }
        var footer=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true};footer.Controls.AddRange([refresh,dry,apply,cycle,save]);shell.Controls.Add(footer,0,3);
        var lower=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2};lower.RowStyles.Add(new RowStyle(SizeType.Absolute,32));lower.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var hot=new FlowLayoutPanel{Dock=DockStyle.Fill};hot.Controls.AddRange([new Label{Text="Hotkey:",AutoSize=true,Margin=new Padding(0,7,4,0)},hotkey,nativeHotkey]);lower.Controls.Add(hot,0,0);
        status.Text="Preview: no audio changes until you choose Apply or activate a saved hotkey.";lower.Controls.Add(status,0,1);shell.Controls.Add(lower,0,4);
        hotkey.Text=cfg.Hotkey;nativeHotkey.Checked=cfg.EnableHotkey;
        scenes.SelectedIndexChanged+=(s,e)=>{CommitEditor();SelectEditor();};
        add.Click+=(s,e)=>{CommitEditor();var n=new Scene();cfg.Scenes.Add(n);ReloadList(n.Id);};
        remove.Click+=(s,e)=>{if(editing==null)return;if(MessageBox.Show($"Remove '{editing.Name}' from this configuration?","Remove scene",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;cfg.Scenes.Remove(editing);editing=null;ReloadList(null);};
        save.Click+=(s,e)=>DoSave();refresh.Click+=async(s,e)=>await ReloadDevices();apply.Click+=async(s,e)=>await RunSelected(false,false);dry.Click+=async(s,e)=>await RunSelected(true,false);cycle.Click+=async(s,e)=>await RunSelected(false,true);
        Shown+=async(s,e)=>{if(cfg.EnableHotkey)TryHotkey(cfg.Hotkey,true);await ReloadDevices();};
        FormClosed+=(s,e)=>{if(registeredId!=0)UnregisterHotKey(Handle,registeredId);};
        ReloadList(cfg.Scenes.FirstOrDefault()?.Id);ChooseTheme(this);
    }
    void ChooseTheme(Control c) {
        if(SystemInformation.HighContrast)return;
        bool dark=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) is int n&&n==0;
        if(!dark)return;
        void ApplyColors(Control x){x.BackColor=Color.FromArgb(30,30,30);x.ForeColor=Color.Gainsboro;
            if(x is TextBox or ComboBox or ListBox or Button)x.BackColor=Color.FromArgb(49,49,49);
            if(x is Button b){b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(85,85,85);}
            foreach(Control child in x.Controls)ApplyColors(child);}
        ApplyColors(c);
    }
    static string Selected(ComboBox b)=>b.SelectedIndex<=0?"":b.SelectedItem?.ToString()??"";
    static void Fill(ComboBox b,IEnumerable<string> options,string selected) {
        b.Items.Clear();b.Items.Add("Keep current");
        foreach(var s in options.Append(selected).Where(x=>x!="").Distinct())b.Items.Add(s);
        b.SelectedIndex=selected==""?0:b.Items.IndexOf(selected);
    }
    void ReloadList(string? id) {
        editing=null;scenes.Items.Clear();foreach(var s in cfg.Scenes)scenes.Items.Add(s.Name);
        if(cfg.Scenes.Count>0){int i=cfg.Scenes.FindIndex(s=>s.Id==id);scenes.SelectedIndex=Math.Max(0,i);}else SelectEditor();
    }
    void CommitEditor() {
        if(editing==null)return;editing.Name=sceneName.Text.Trim();editing.SoundSwitchProfile=Selected(ss);editing.Playback=Selected(output);
        editing.BroadcastMic=Selected(mic);editing.BroadcastSpeaker=Selected(speaker);editing.VoiceProfile=voice.SelectedItem?.ToString()??"Keep";
        foreach(var (id,box) in effectControls)editing.Effects[id]=box.SelectedIndex==0?null:box.SelectedIndex==1;
    }
    void SelectEditor() {
        editing=scenes.SelectedIndex<0||scenes.SelectedIndex>=cfg.Scenes.Count?null:cfg.Scenes[scenes.SelectedIndex];
        var s=editing??new Scene{Name=""};sceneName.Text=s.Name;
        Fill(ss,inventory==null?[]:Engine.Names(inventory.Profiles),s.SoundSwitchProfile);
        Fill(output,inventory?.Playback??[],s.Playback);
        Fill(mic,inventory==null?[]:Engine.Names(inventory.Mics),s.BroadcastMic);
        Fill(speaker,inventory==null?[]:Engine.Names(inventory.Speakers),s.BroadcastSpeaker);
        foreach(var (id,box) in effectControls){var v=s.Effects.GetValueOrDefault(id);box.SelectedIndex=v==null?0:v==true?1:2;}
        voice.SelectedIndex=Math.Max(0,voice.Items.IndexOf(s.VoiceProfile));
        apply.Enabled=dry.Enabled=editing!=null&&!busy;
    }
    async Task ReloadDevices() {
        if(busy)return;busy=true;status.Text="Reading live devices and effect capabilities...";refresh.Enabled=false;apply.Enabled=dry.Enabled=cycle.Enabled=false;
        CommitEditor();
        try {inventory=await Engine.Discover();current.Text=Engine.Current(inventory);status.Text="Devices ready. Changes are applied only when requested.";SelectEditor();}
        catch(Exception ex){status.Text=ex.Message;current.Text="Connection unavailable. Existing scene settings are retained.";}
        finally{busy=false;refresh.Enabled=true;apply.Enabled=dry.Enabled=editing!=null;cycle.Enabled=true;}
    }
    bool DoSave() {
        try{CommitEditor();cfg.Validate();ParseHotkey(hotkey.Text);if(!TryHotkey(hotkey.Text,nativeHotkey.Checked))return false;
            cfg.Hotkey=hotkey.Text.Trim();cfg.EnableHotkey=nativeHotkey.Checked;var id=editing?.Id;cfg.Save(path);ReloadList(id);status.Text="Saved locally. No audio changes applied.";return true;
        }catch(Exception ex){status.Text=ex.Message;return false;}
    }
    async Task RunSelected(bool preview,bool next) {
        if(busy)return;CommitEditor();
        if(!next&&editing==null)return;
        busy=true;refresh.Enabled=apply.Enabled=dry.Enabled=cycle.Enabled=save.Enabled=false;
        string? id=next?null:editing?.Id;
        try{cfg.Validate();status.Text=preview?"Checking proposed changes...":"Applying scene...";
            // Snapshot configuration before background request; UI input never mutates the active operation.
            var copy=System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(cfg))!;
            var result=await Task.Run(()=>Engine.Apply(copy,id,preview));status.Text=result;
            if(!preview){inventory=await Engine.Discover();current.Text=Engine.Current(inventory);}
        }catch(Exception ex){status.Text=ex.Message;MessageBox.Show(ex.Message,"NVBroadcast Switcher",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        finally{busy=false;refresh.Enabled=cycle.Enabled=save.Enabled=true;apply.Enabled=dry.Enabled=editing!=null;}
    }
    public static (uint Mods,uint Key) ParseHotkey(string input) {
        uint mods=0;string[] tokens=input.Split('+',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if(tokens.Length<2)throw new Exception("Use at least one modifier, e.g. Ctrl+Alt+F10.");
        foreach(var v in tokens[..^1])mods|=v.ToLowerInvariant() switch{"ctrl" or "control"=>2U,"alt"=>1U,"shift"=>4U,"win"=>8U,_=>throw new Exception("Unknown hotkey modifier.")};
        string end=tokens[^1].ToUpperInvariant();
        bool allowed=end.Length==1&&char.IsAsciiLetterOrDigit(end[0])||end.StartsWith("F")&&int.TryParse(end[1..],out int f)&&f>=1&&f<=24;
        if(!allowed)throw new Exception("Use a letter, digit, or F1–F24 as the main key.");
        string key=end.Length==1&&char.IsDigit(end[0])?"D"+end:end;
        if(!Enum.TryParse<Keys>(key,true,out var k)||mods==0)throw new Exception("Invalid hotkey.");
        if(k==Keys.F12)throw new Exception("Choose a non-reserved combination.");
        return(mods|0x4000,(uint)k);
    }
    bool TryHotkey(string chord,bool enable) {
        if(!enable){if(registeredId!=0)UnregisterHotKey(Handle,registeredId);registeredId=0;registeredChord="";return true;}
        try{
            var(mods,key)=ParseHotkey(chord);
            if(registeredId!=0&&registeredChord.Equals(chord,StringComparison.OrdinalIgnoreCase))return true;
            int next=registeredId==1?2:1;
            if(!RegisterHotKey(Handle,next,mods,key)){status.Text="Hotkey already in use or reserved. Choose another; existing binding was retained.";return false;}
            if(registeredId!=0)UnregisterHotKey(Handle,registeredId);registeredId=next;registeredChord=chord;return true;
        }catch(Exception ex){status.Text=ex.Message;return false;}
    }
    async Task RunSavedHotkey() {
        if(busy)return;busy=true;refresh.Enabled=apply.Enabled=dry.Enabled=cycle.Enabled=save.Enabled=false;
        try{var saved=Settings.Load(path);status.Text=await Task.Run(()=>Engine.Apply(saved,null,false));inventory=await Engine.Discover();current.Text=Engine.Current(inventory);}
        catch(Exception ex){status.Text=ex.Message;MessageBox.Show(ex.Message,"NVBroadcast Switcher",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        finally{busy=false;refresh.Enabled=cycle.Enabled=save.Enabled=true;apply.Enabled=dry.Enabled=editing!=null;}
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==WmHotkey&&registeredId!=0&&m.WParam.ToInt32()==registeredId){_=RunSavedHotkey();return;}
        base.WndProc(ref m);
    }
}
