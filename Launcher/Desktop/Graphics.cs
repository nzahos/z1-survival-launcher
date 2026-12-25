using System.Text.RegularExpressions;
using System.Globalization;
namespace Survival;
internal record SettingsCopy(long At,string Occasion,Dictionary<string,string> Values) {
    public override string ToString()=>DateTimeOffset.FromUnixTimeMilliseconds(At).LocalDateTime.ToString("MMM d, yyyy   h:mm:ss tt")+"     /     "+Occasion;
}
internal sealed class GraphicsStore(string ini,string home){
    internal static GraphicsStore Live=>new(Path.Combine(Files.Work,"UserOptions.ini"),Path.Combine(Files.State("solo"),"Graphics"));
    static readonly Dictionary<string,string[]> Keys=new(){
        ["Display"]="Mode WindowedWidth WindowedHeight FullscreenMode FullscreenRefresh Maximized FullscreenWidth FullscreenHeight HDPixelPlus".Split(' '),
        ["Rendering"]="EffectsQuality OverallQuality TextureQuality ShadowQuality FloraQuality RenderDistance UseDepthOfField Gamma MaximumFPS UseLod0a Smoothing SpeedTreeLOD ModelQuality FogShadowsEnable AO InteriorLighting VerticalFOV LightingQuality ParticleLOD".Split(' ')
    };
    static string? Section(string line) {
        if(line.StartsWith("\u00ef\u00bb\u00bf",StringComparison.Ordinal))line=line[3..];
        var match=Regex.Match(line,@"^\s*\[([^\]\r\n]+)\]");
        return match.Success?match.Groups[1].Value:null;
    }
    static bool Allowed(string section,string key,string value) {
        if(!Keys.TryGetValue(section,out var keys)||!keys.Contains(key))return false;
        if(key is "Mode" or "FullscreenMode")return Regex.IsMatch(value,@"\A[a-zA-Z]{1,30}\z");
        return Regex.IsMatch(value,@"\A-?\d{1,6}(\.\d{1,12})?\z")&&double.TryParse(value,CultureInfo.InvariantCulture,out _);
    }
    internal Dictionary<string,string> Current(){
        var result=new Dictionary<string,string>();
        if(!File.Exists(ini)||File.GetAttributes(ini).HasFlag(FileAttributes.ReparsePoint))return result;
        string section="";
        foreach(var line in File.ReadLines(ini,Encoding.Latin1)) {
            section=Section(line)??section;
            var pair=line.Split('=',2,StringSplitOptions.TrimEntries);
            if(pair.Length==2&&Allowed(section,pair[0],pair[1]))result[section+"."+pair[0]]=pair[1];
        }
        return result;
    }
    internal SettingsCopy Capture(string occasion) {
        var data=new SettingsCopy(Files.Now,occasion,Current());
        if(data.Values.Count>0)Files.Write(Path.Combine(home,data.At+"-"+Guid.NewGuid().ToString("N")+".json"),data);
        return data;
    }
    internal IEnumerable<SettingsCopy> History(){
        if(!Directory.Exists(home))yield break;
        foreach(string path in Directory.GetFiles(home,"*.json").OrderDescending().Take(100)){
            var row=Files.Read<SettingsCopy>(path);
            if(row?.Values?.Count>0&&row.At>0&&row.At<253402300799999)yield return row;
        }
    }
    internal static string LightingCheck(Dictionary<string,string> values) {
        // These three fields are switches. Preserve the client's quality
        // numbers without assuming that a larger value is always better.
        var fields=new (string Key,string Title)[]{("AO","Ambient occlusion"),("FogShadowsEnable","Fog shadows"),("InteriorLighting","Interior lighting")};
        var off=fields.Where(f=>values.GetValueOrDefault("Rendering."+f.Key)=="0").Select(f=>f.Title).ToArray();
        if(off.Length>0)return string.Join(" · ",off)+"   /   Off in the game settings";
        if(fields.All(f=>values.GetValueOrDefault("Rendering."+f.Key)=="1"))
            return "All three lighting switches are on. Quality levels show the saved game values.";
        return "Launch and exit once to check the lighting switches saved by the game.";
    }
    internal static string Diff(SettingsCopy? a,SettingsCopy b) {
        if(a==null)return "No earlier display settings.";
        var rows=a.Values.Keys.Union(b.Values.Keys).Where(k=>a.Values.GetValueOrDefault(k)!=b.Values.GetValueOrDefault(k))
            .Select(k=>k.Split('.').Last()+" "+a.Values.GetValueOrDefault(k,"–")+" → "+b.Values.GetValueOrDefault(k,"–")).ToArray();
        return rows.Length==0?"No changes to saved graphics settings.":string.Join(", ",rows);
    }
    internal void Restore(SettingsCopy snapshot) {
        if(Files.Running("H1Z1"))throw new IOException("Close the game before restoring graphics.");
        var values=snapshot.Values;
        foreach(var (field,value) in values) {
            string[] pair=field.Split('.');
            if(pair.Length!=2||!Allowed(pair[0],pair[1],value))throw new InvalidDataException("Unsupported graphics snapshot.");
        }
        if(values.Count==0||!File.Exists(ini)||File.GetAttributes(ini).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Expected saved graphics and the working UserOptions.ini.");
        // Preserve all non-display bytes, including voice devices and controls.
        var raw=File.ReadAllBytes(ini);
        string original=Encoding.Latin1.GetString(raw),nl=original.Contains("\r\n")?"\r\n":"\n";
        var output=new List<string>();var remaining=new Dictionary<string,string>(values);
        string section="";
        void Complete(){
            foreach(var item in remaining.Where(k=>k.Key.StartsWith(section+".",StringComparison.Ordinal)).ToArray()){
                output.Add(item.Key.Split('.')[1]+"="+item.Value);remaining.Remove(item.Key);
            }
        }
        foreach(string line in original.Split(nl)){
            if(Section(line) is string next){Complete();section=next;}
            var pair=line.Split('=',2,StringSplitOptions.TrimEntries);var key=section+"."+pair[0];
            if(pair.Length==2&&values.TryGetValue(key,out var v)){output.Add(pair[0]+"="+v);remaining.Remove(key);}
            else output.Add(line);
        }
        Complete();
        foreach(string missing in remaining.Keys.Select(k=>k.Split('.')[0]).Distinct().ToArray()){
            section=missing;output.Add("["+missing+"]");Complete();
        }
        Capture("Before restore");
        var tmp=ini+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,string.Join(nl,output),Encoding.Latin1);
        var staged=new GraphicsStore(tmp,home).Current();
        if(values.Any(k=>staged.GetValueOrDefault(k.Key)!=k.Value))throw new IOException("Graphics verification failed. No change was made.");
        if(Files.Running("H1Z1")||!File.ReadAllBytes(ini).SequenceEqual(raw))throw new IOException("Settings changed while restoring. Try again after exit.");
        File.Move(tmp,ini,true);Capture("Restored");
    }
}
internal sealed class GraphicsWindow:Shell {
    readonly GraphicsStore data=GraphicsStore.Live;
    readonly ListBox list=new(){Height=151};
    readonly TextBlock status=Text("",13,Muted),values=Text("",14,TextColor);
    readonly TextBlock diagnostic=Text("",12.5,Muted);
    readonly Button restore;
    public GraphicsWindow():base(666,646) {
        Title="H1Z1 Launcher   /   Graphics";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        restore=ButtonOf("Restore graphics",Restore,true);
        status.MaxHeight=66;status.MinHeight=56;status.TextTrimming=TextTrimming.CharacterEllipsis;
        var intro=Text("The server adds snow in December. Try /admin → F8 → World → Clear skies at current time, then Clear afternoon test. Restore live lighting when done.",13.5,Muted);
        list.SelectionChanged+=(_,_)=>Compare();
        SetBody(Gap(Stack(Text("Graphics and lighting",24,TextColor,true),Gap(intro,7,14),Card(Stack(LabelOf("Saved in UserOptions.ini"),Gap(values,6),Gap(diagnostic,7))),
            Gap(LabelOf("Your graphics history"),14,7),list,Gap(status,9,7),Across(ButtonOf("Close",Close),ButtonOf("Save current",Save),restore)),18,10,22,22));
        Refresh();
    }
    void Refresh(){
        var v=data.Current();
        string Value(string key)=>v.GetValueOrDefault(key,"—");
        string On(string key)=>Value("Rendering."+key) switch{"1"=>"On","0"=>"Off",_=>"—"};
        values.Text="Shadows  "+Value("Rendering.ShadowQuality")+"      Lighting  "+Value("Rendering.LightingQuality")+"      Textures  "+Value("Rendering.TextureQuality")+
            "\nAmbient occlusion  "+On("AO")+"      Fog shadows  "+On("FogShadowsEnable")+"      Interior lighting  "+On("InteriorLighting")+
            "\nDisplay  "+Value("Display.Mode")+"      Resolution scale  "+Value("Display.HDPixelPlus")+"      FPS limit  "+Value("Rendering.MaximumFPS");
        var check=GraphicsStore.LightingCheck(v);
        Note(diagnostic,check,check.EndsWith("Off in the game settings",StringComparison.Ordinal));
        list.ItemsSource=data.History().ToList();if(list.Items.Count>0)list.SelectedIndex=0;
        Compare();
    }
    void Compare(){
        restore.IsEnabled=list.SelectedItem is SettingsCopy&&!Files.Running("H1Z1");
        var previous=list.SelectedItem as SettingsCopy;
        var text=GraphicsStore.Diff(previous,new SettingsCopy(Files.Now,"Current",data.Current()));
        Note(status,previous==null?"Before and after each session, the launcher records only display and rendering settings.":text);
    }
    void Save(){try{var snap=data.Capture("Manual");Refresh();Note(status,snap.Values.Count>0?"Display and rendering settings saved.":"No graphics settings have been written yet.");}catch(Exception e){Note(status,e.Message,true);}}
    void Restore(){
        if(list.SelectedItem is not SettingsCopy copy)return;
        if(MessageBox.Show(this,"Restore display and rendering values from "+copy+"? Your current settings will be saved first.","H1Z1",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        try{data.Restore(copy);Refresh();Note(status,"Settings verified. Relaunch for the changes to take effect.");}
        catch(Exception e){Note(status,e.Message,true);}
    }
}
