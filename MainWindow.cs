using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Button=System.Windows.Controls.Button;
using TabControl=System.Windows.Controls.TabControl;
using Panel=System.Windows.Controls.Panel;
using TextBox=System.Windows.Controls.TextBox;
using ComboBox=System.Windows.Controls.ComboBox;
using ListBox=System.Windows.Controls.ListBox;
using MessageBox=System.Windows.MessageBox;
using Clipboard=System.Windows.Clipboard;
using Orientation=System.Windows.Controls.Orientation;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using VerticalAlignment=System.Windows.VerticalAlignment;
using Keys=System.Windows.Forms.Keys;
namespace NVBroadcastSwitcher;

sealed class MainWindow:Window {
    readonly Settings cfg;readonly string path;
    Inventory? inventory;Scene? editing;bool busy,selecting;
    readonly ListBox scenes=new(){BorderThickness=new Thickness(0),MinHeight=120};
    readonly TextBox sceneName=new(){MinHeight=34};
    readonly ComboBox ss=Combo(),output=Combo(),mic=Combo(),speaker=Combo(),voice=Combo();
    readonly Dictionary<string,ComboBox> effectControls=new();
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,FontSize=13};
    readonly TextBlock current=new(){TextWrapping=TextWrapping.Wrap,FontSize=13};
    readonly TextBox hotkey=new(){MinWidth=160,MinHeight=34};
    readonly TextBlock hotkeyStatus=new(){TextWrapping=TextWrapping.Wrap,FontSize=13};
    readonly StackPanel dependencyRows=new();
    readonly Button apply=Btn("Apply scene"),dry=Btn("Preview"),save=Btn("Save scene settings"),refresh=Btn("Refresh devices"),cycle=Btn("Next scene");
    readonly Button configureHotkey=Btn("Set PowerToys hotkey"),copyHotkey=Btn("Copy manual setup"),checkDeps=Btn("Recheck prerequisites");
    readonly StackPanel editor=new();readonly Button add=Btn("+ New scene"),remove=Btn("Remove");
    static ComboBox Combo()=>new(){MinHeight=34,HorizontalAlignment=HorizontalAlignment.Stretch};
    static Button Btn(string text)=>new(){Content=text,MinHeight=34,Padding=new Thickness(12,5,12,5),Margin=new Thickness(0,0,8,0)};
    static TextBlock Txt(string value,double size=14,bool strong=false)=>new(){Text=value,TextWrapping=TextWrapping.Wrap,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal};
    static TextBlock Caption(string value) {var t=Txt(value,13);t.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");return t;}
    static Border Card(UIElement content) {
        var b=new Border{CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Padding=new Thickness(16),Child=content,Margin=new Thickness(0,0,0,12)};
        b.SetResourceReference(Border.BackgroundProperty,"CardBackgroundFillColorDefaultBrush");
        b.SetResourceReference(Border.BorderBrushProperty,"CardStrokeColorDefaultBrush");
        return b;
    }
    static StackPanel Row(params UIElement[] nodes){var p=new StackPanel{Orientation=Orientation.Horizontal};foreach(var n in nodes)p.Children.Add(n);return p;}
    static void Gap(Panel panel,int h=8)=>panel.Children.Add(new Border{Height=h});
    static void SetName(DependencyObject c,string n)=>AutomationProperties.SetName(c,n);
    static Grid GridOf(params double[] columns){var g=new Grid();foreach(var w in columns)g.ColumnDefinitions.Add(new ColumnDefinition{Width=w<0?new GridLength(-w,GridUnitType.Star):new GridLength(w)});return g;}
    static void Put(Grid g,UIElement e,int col){Grid.SetColumn(e,col);g.Children.Add(e);}
    static ScrollViewer Scroll(UIElement c)=>new(){Content=c,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    public MainWindow(Settings settings,string file) {
        cfg=settings;path=file;Title="NVBroadcast Switcher";Icon=new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/app.ico"));Width=1000;Height=760;MinWidth=770;MinHeight=550;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");FontSize=14;
        var shell=new DockPanel{Margin=new Thickness(20)};Content=shell;
        var head=new StackPanel{Margin=new Thickness(0,0,0,16)};
        head.Children.Add(Txt("NVBroadcast Switcher",28,true));Gap(head,3);
        head.Children.Add(Caption("Audio scenes • PowerToys + SoundSwitch + NVIDIA Broadcast • Preview 0.2.0"));
        DockPanel.SetDock(head,Dock.Top);shell.Children.Add(head);
        var bottom=new Border{Margin=new Thickness(0,10,0,0),Padding=new Thickness(10,6,10,6),CornerRadius=new CornerRadius(4),Child=status};
        bottom.SetResourceReference(Border.BackgroundProperty,"CardBackgroundFillColorDefaultBrush");
        DockPanel.SetDock(bottom,Dock.Bottom);shell.Children.Add(bottom);
        var tabs=new TabControl();shell.Children.Add(tabs);
        SetName(tabs,"Application pages");
        var sceneTab=new TabItem{Header="Scenes",Content=BuildScenes()};
        var keyTab=new TabItem{Header="Hotkey",Content=BuildHotkey()};
        var depTab=new TabItem{Header="Dependencies",Content=BuildDeps()};
        tabs.Items.Add(sceneTab);tabs.Items.Add(keyTab);tabs.Items.Add(depTab);
        scenes.SelectionChanged+=(s,e)=>{if(selecting)return;CommitEditor();SelectEditor();};
        add.Click+=(s,e)=>{CommitEditor();var n=new Scene();cfg.Scenes.Add(n);ReloadList(n.Id);};
        remove.Click+=(s,e)=>{if(editing==null)return;if(MessageBox.Show(this,$"Remove '{editing.Name}' from this configuration?","Remove scene",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;cfg.Scenes.Remove(editing);editing=null;ReloadList(null);};
        save.Click+=(s,e)=>DoSave();
        refresh.Click+=async(s,e)=>await ReloadDevices();
        apply.Click+=async(s,e)=>await RunSelected(false,false);dry.Click+=async(s,e)=>await RunSelected(true,false);cycle.Click+=async(s,e)=>await RunSelected(false,true);
        configureHotkey.Click+=async(s,e)=>await ConfigurePowerToys();
        copyHotkey.Click+=(s,e)=>{try{Clipboard.SetText(PowerToysBridge.ManualInstructions(hotkey.Text));hotkeyStatus.Text="Setup instructions copied.";}catch(Exception ex){hotkeyStatus.Text=ex.Message;}};
        checkDeps.Click+=(s,e)=>RenderDeps();
        Loaded+=async(s,e)=>{if(TryFindResource("AccentButtonStyle") is Style accent)apply.Style=accent;RenderDeps();await ReloadDevices();};
        hotkey.Text=cfg.Hotkey;ReloadList(cfg.Scenes.FirstOrDefault()?.Id);
        status.Text="Preview changes before applying a scene. No audio changes at startup.";
    }
    UIElement BuildScenes() {
        var panel=new DockPanel{Margin=new Thickness(12)};
        var top=new Grid();top.ColumnDefinitions.Add(new ColumnDefinition());top.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var summary=new StackPanel();summary.Children.Add(Txt("Current audio",16,true));Gap(summary,3);summary.Children.Add(current);
        current.Text="Reading audio devices…";Put(top,summary,0);Put(top,refresh,1);refresh.VerticalAlignment=VerticalAlignment.Top;
        var currentCard=Card(top);DockPanel.SetDock(currentCard,Dock.Top);panel.Children.Add(currentCard);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
        footer.Children.Add(save);footer.Children.Add(dry);footer.Children.Add(cycle);footer.Children.Add(apply);DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        var body=GridOf(224,12,-1);panel.Children.Add(body);
        var nav=new DockPanel();var listTitle=Txt("Saved scenes",16,true);DockPanel.SetDock(listTitle,Dock.Top);nav.Children.Add(listTitle);
        var actions=Row(add,remove);actions.Margin=new Thickness(0,8,0,0);DockPanel.SetDock(actions,Dock.Bottom);nav.Children.Add(actions);SetName(scenes,"Saved scenes");nav.Children.Add(scenes);
        var navCard=Card(nav);navCard.Margin=new Thickness(0);Put(body,navCard,0);
        var details=Scroll(editor);Put(body,details,2);
        var deviceCard=new StackPanel();deviceCard.Children.Add(Txt("Scene details",18,true));Gap(deviceCard);Field(deviceCard,"Scene name",sceneName);editor.Children.Add(Card(deviceCard));
        var win=new StackPanel();win.Children.Add(Txt("Windows audio",18,true));win.Children.Add(Caption("Choose a SoundSwitch profile or a direct playback device."));Gap(win);
        Field(win,"SoundSwitch profile",ss);Field(win,"Direct playback",output);editor.Children.Add(Card(win));
        var broadcast=new StackPanel();broadcast.Children.Add(Txt("Broadcast devices",18,true));broadcast.Children.Add(Caption("Physical devices; leave unchanged when not part of the scene."));Gap(broadcast);
        Field(broadcast,"Microphone",mic);Field(broadcast,"Speaker",speaker);editor.Children.Add(Card(broadcast));
        var effects=new StackPanel();effects.Children.Add(Txt("Audio effects",18,true));effects.Children.Add(Caption("Keep leaves the effect as it is. On or Off changes it when the scene is applied."));Gap(effects);
        foreach(var (id,label) in new[]{("studio_voice","Studio Voice"),("noise_removal","Microphone noise removal"),("room_echo_removal","Room echo removal"),("speaker_noise_removal","Speaker noise removal"),("speaker_echo_removal","Speaker echo removal")}){
            var c=Combo();c.ItemsSource=new[]{"Keep","On","Off"};c.SelectedIndex=0;effectControls[id]=c;Field(effects,label,c);
            if(id=="studio_voice"){voice.ItemsSource=new[]{"Keep","default","bright","full","warm"};voice.SelectedIndex=0;Field(effects,"Studio Voice tone",voice);}
        }
        editor.Children.Add(Card(effects));return panel;
    }
    static void Field(StackPanel panel,string label,FrameworkElement control){
        var g=GridOf(-1,12,-1);g.Margin=new Thickness(0,0,0,8);
        var t=Txt(label);t.VerticalAlignment=VerticalAlignment.Center;Put(g,t,0);Put(g,control,2);SetName(control,label);panel.Children.Add(g);
    }
    UIElement BuildHotkey(){
        var p=new StackPanel{Margin=new Thickness(12)};p.Children.Add(Txt("PowerToys Keyboard Manager",22,true));Gap(p,4);
        p.Children.Add(Caption("PowerToys owns the global shortcut. NVBroadcast Switcher only applies the saved scene when it launches. No listener or startup service."));Gap(p,16);
        var card=new StackPanel();card.Children.Add(Txt("Cycle your saved scenes",18,true));Gap(card);Field(card,"Shortcut",hotkey);card.Children.Add(Caption("Example: Ctrl+Alt+F10. Choose a shortcut not used by SoundSwitch or another application."));Gap(card,12);
        card.Children.Add(Row(configureHotkey,copyHotkey));Gap(card);card.Children.Add(hotkeyStatus);p.Children.Add(Card(card));
        var note=new StackPanel();note.Children.Add(Txt("Existing remaps are protected",16,true));Gap(note,4);note.Children.Add(Caption("If the existing PowerToys profile cannot be exported without loss, the app stops and provides manual setup instructions. Enable Keyboard Manager in PowerToys yourself; the app never restarts PowerToys."));
        p.Children.Add(Card(note));return Scroll(p);
    }
    UIElement BuildDeps(){
        var p=new StackPanel{Margin=new Thickness(12)};var h=new Grid();h.ColumnDefinitions.Add(new ColumnDefinition());h.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        Put(h,Txt("Dependencies",22,true),0);Put(h,checkDeps,1);p.Children.Add(h);Gap(p,4);p.Children.Add(Caption("These tools do the real work. Check installation and running state, then install a missing prerequisite only if you choose."));Gap(p,16);p.Children.Add(dependencyRows);return Scroll(p);
    }
    void RenderDeps(){
        dependencyRows.Children.Clear();
        var items=Dependencies.Check();bool winget=items.Any(x=>x.Name=="WinGet"&&x.Ready);
        foreach(var item in items){
            var g=GridOf(-1,12,155);var body=new StackPanel();body.Children.Add(Txt(item.Name,18,true));body.Children.Add(Caption(item.Role));Gap(body,6);body.Children.Add(Txt(item.State,14,true));body.Children.Add(Caption(item.Detail));Put(g,body,0);
            var tools=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            if(item.Missing&&item.PackageId!=null&&winget){var install=Btn("Check / install");install.Margin=new Thickness(0,0,0,8);install.Click+=async(s,e)=>await InstallDependency(item,install);tools.Children.Add(install);}
            var website=Btn("Official website");website.Margin=new Thickness(0);website.Click+=(s,e)=>{try{Process.Start(new ProcessStartInfo(item.Website){UseShellExecute=true});}catch(Exception ex){status.Text=ex.Message;}};tools.Children.Add(website);
            Put(g,tools,2);dependencyRows.Children.Add(Card(g));
        }
    }
    async Task InstallDependency(Dependency item,Button button){
        if(busy)return;var ok=MessageBox.Show(this,$"Check the current WinGet catalog and install {item.Name} only if the exact package is available and still missing?\n\nVendor and Windows permission prompts remain interactive. No existing app will be upgraded.","Install missing dependency",MessageBoxButton.YesNo,MessageBoxImage.Question);
        if(ok!=MessageBoxResult.Yes)return;busy=true;button.IsEnabled=false;checkDeps.IsEnabled=false;
        try{status.Text=$"Checking {item.Name} package…";status.Text=await Task.Run(()=>Dependencies.InstallMissing(item));}
        catch(Exception ex){status.Text=ex.Message;MessageBox.Show(this,ex.Message,"Dependency setup",MessageBoxButton.OK,MessageBoxImage.Information);}
        finally{busy=false;checkDeps.IsEnabled=true;RenderDeps();}
    }
    static string Selected(ComboBox b)=>b.SelectedIndex<=0?"":b.SelectedItem?.ToString()??"";
    static void Fill(ComboBox b,IEnumerable<string> options,string selected){
        var list=new[]{"Keep current"}.Concat(options.Append(selected).Where(x=>x!="").Distinct()).ToList();
        b.ItemsSource=list;b.SelectedIndex=selected==""?0:list.IndexOf(selected);
    }
    void ReloadList(string? id){
        selecting=true;editing=null;scenes.ItemsSource=null;scenes.ItemsSource=cfg.Scenes.Select(s=>s.Name).ToList();
        scenes.SelectedIndex=cfg.Scenes.Count==0?-1:Math.Max(0,cfg.Scenes.FindIndex(s=>s.Id==id));selecting=false;SelectEditor();
    }
    void CommitEditor(){
        if(editing==null)return;editing.Name=sceneName.Text.Trim();editing.SoundSwitchProfile=Selected(ss);editing.Playback=Selected(output);
        editing.BroadcastMic=Selected(mic);editing.BroadcastSpeaker=Selected(speaker);editing.VoiceProfile=voice.SelectedItem?.ToString()??"Keep";
        foreach(var(id,box)in effectControls)editing.Effects[id]=box.SelectedIndex<=0?null:box.SelectedIndex==1;
    }
    void SelectEditor(){
        editing=scenes.SelectedIndex<0||scenes.SelectedIndex>=cfg.Scenes.Count?null:cfg.Scenes[scenes.SelectedIndex];var s=editing??new Scene{Name=""};sceneName.Text=s.Name;
        Fill(ss,inventory==null?[]:Engine.Names(inventory.Profiles),s.SoundSwitchProfile);Fill(output,inventory?.Playback??[],s.Playback);
        Fill(mic,inventory==null?[]:Engine.Names(inventory.Mics),s.BroadcastMic);Fill(speaker,inventory==null?[]:Engine.Names(inventory.Speakers),s.BroadcastSpeaker);
        foreach(var(id,box)in effectControls){var v=s.Effects.GetValueOrDefault(id);box.SelectedIndex=v==null?0:v==true?1:2;}
        voice.SelectedItem=s.VoiceProfile;editor.IsEnabled=editing!=null&&!busy;apply.IsEnabled=dry.IsEnabled=remove.IsEnabled=editing!=null&&!busy;
    }
    void SetBusy(bool b){
        busy=b;refresh.IsEnabled=save.IsEnabled=cycle.IsEnabled=add.IsEnabled=scenes.IsEnabled=configureHotkey.IsEnabled=checkDeps.IsEnabled=!b;
        editor.IsEnabled=apply.IsEnabled=dry.IsEnabled=remove.IsEnabled=!b&&editing!=null;
    }
    async Task ReloadDevices(){
        if(busy)return;CommitEditor();SetBusy(true);status.Text="Reading live device and effect state…";
        try{inventory=await Engine.Discover();current.Text=Engine.Current(inventory);status.Text="Devices ready. No audio changes made.";SelectEditor();}
        catch(Exception ex){current.Text="Live connection unavailable. See Dependencies.";status.Text=ex.Message;}
        finally{SetBusy(false);}
    }
    bool DoSave(){
        try{CommitEditor();cfg.Validate();cfg.Hotkey=PowerToysBridge.Canonical(hotkey.Text);var id=editing?.Id;cfg.Save(path);ReloadList(id);status.Text="Settings saved locally. No audio or PowerToys changes made.";return true;}
        catch(Exception ex){status.Text=ex.Message;return false;}
    }
    async Task RunSelected(bool preview,bool next){
        if(busy)return;CommitEditor();if(!next&&editing==null)return;SetBusy(true);string? id=next?null:editing?.Id;
        try{cfg.Validate();status.Text=preview?"Checking proposed changes…":"Applying scene…";var copy=System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(cfg))!;
            var result=await Task.Run(()=>Engine.Apply(copy,id,preview));status.Text=result;
            if(!preview){inventory=await Engine.Discover();current.Text=Engine.Current(inventory);}
        }catch(Exception ex){status.Text=ex.Message;MessageBox.Show(this,ex.Message,"NVBroadcast Switcher",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{SetBusy(false);}
    }
    async Task ConfigurePowerToys(){
        if(busy)return;
        try{string chord=PowerToysBridge.Canonical(hotkey.Text);string instructions=PowerToysBridge.ManualInstructions(chord);
            if(MessageBox.Show(this,$"Save the scene configuration and assign {chord} in PowerToys?\n\nExisting unrelated remaps are preserved. Complex profiles use manual setup.","Configure PowerToys",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            if(!DoSave())return;SetBusy(true);
            try{hotkeyStatus.Text=await Task.Run(()=>PowerToysBridge.Install(chord));status.Text=hotkeyStatus.Text;}
            catch(Exception ex){hotkeyStatus.Text=ex.Message;MessageBox.Show(this,ex.Message+"\n\n"+instructions,"Manual PowerToys setup",MessageBoxButton.OK,MessageBoxImage.Information);}
            finally{SetBusy(false);}
        }catch(Exception ex){hotkeyStatus.Text=ex.Message;}
    }
    public static (uint Mods,uint Key) ParseHotkey(string input){
        uint mods=0;var tokens=input.Split('+',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if(tokens.Length<2)throw new Exception("Use at least one modifier, e.g. Ctrl+Alt+F10.");
        foreach(var v in tokens[..^1])mods|=v.ToLowerInvariant() switch{"ctrl" or "control"=>2U,"alt"=>1U,"shift"=>4U,"win"=>8U,_=>throw new Exception("Unknown hotkey modifier.")};
        string end=tokens[^1].ToUpperInvariant();
        bool allowed=end.Length==1&&char.IsAsciiLetterOrDigit(end[0])||end.StartsWith("F")&&int.TryParse(end[1..],out int f)&&f>=1&&f<=24;
        if(!allowed)throw new Exception("Use a letter, digit, or F1–F24.");
        string key=end.Length==1&&char.IsDigit(end[0])?"D"+end:end;
        if(!Enum.TryParse<Keys>(key,true,out var k)||mods==0||k==Keys.F12)throw new Exception("Choose a valid, non-reserved hotkey.");
        return(mods|0x4000,(uint)k);
    }
}
