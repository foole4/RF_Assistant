using System.Text.Json;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.IO;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
ApplicationConfiguration.Initialize();
Application.Run(new Dashboard());

sealed class Dashboard : Form
{
    readonly DataGridView grid = new();
    readonly ComboBox profiles = new() { DropDownStyle=ComboBoxStyle.DropDownList, Width=145 };
    readonly CheckBox experimental = new() { Text="Experimental target", Checked=true, AutoSize=true, ForeColor=Color.White };
    readonly string profileDir = FindProfiles();
    static string FindProfiles() { for(var d=new DirectoryInfo(AppContext.BaseDirectory);d!=null;d=d.Parent) { var p=Path.Combine(d.FullName,"profiles");if(Directory.Exists(p))return p; } return Path.Combine(Environment.CurrentDirectory,"profiles"); }
    readonly Label status = new();
    readonly TextBox log = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    readonly Dictionary<int, Snapshot> previous = new();
    readonly string file = Path.Combine(AppContext.BaseDirectory, "logs", DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".tsv");
    readonly Color bg = Color.FromArgb(17,23,34), panel = Color.FromArgb(28,38,54), accent = Color.FromArgb(74,218,177);
    int ticks;
    bool busy;
    public Dashboard()
    {
        Text = "RF Assistant | Target Analyzer v0.5"; Width=1450; Height=740; MinimumSize=new Size(850,500);
        BackColor=bg; ForeColor=Color.White; Font=new Font("Segoe UI",10);
        var layout=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=4, Padding=new Padding(18) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,65));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,65));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,35));
        var tabs=new TabControl{Dock=DockStyle.Fill};
        var monitor=new TabPage("Clients"){BackColor=bg};
        var diagnostics=new TabPage("Diagnostics"){BackColor=bg};
        var structures=new TabPage("Structures"){BackColor=bg};
        tabs.TabPages.Add(monitor);tabs.TabPages.Add(diagnostics);tabs.TabPages.Add(structures);Controls.Add(tabs);
        structures.Controls.Add(new StructureInspector(()=>previous.Values.ToArray(),LoadProfile));
        monitor.Controls.Add(layout);diagnostics.Controls.Add(new ExperimentWizard(()=>previous.Values.ToArray(),LoadProfile));
        layout.Controls.Add(new Label { Text="RF  /  ASSISTANT   •   LIVE TELEMETRY", Font=new Font("Segoe UI",22,FontStyle.Bold), ForeColor=accent, Dock=DockStyle.Fill },0,0);
        var bar=new FlowLayoutPanel { Dock=DockStyle.Fill, WrapContents=false, AutoScroll=true };
        profiles.Items.AddRange(new object[]{"RF_2232","RF_415"}); profiles.SelectedIndex=0;
        bar.Controls.Add(profiles); bar.Controls.Add(experimental);
        foreach(var name in new[]{"Refresh","Pause / Resume","Open logs","Copy table","Mark WASD test"})
        {
            var b=new Button { Text=name, AutoSize=true, BackColor=panel, ForeColor=Color.White, FlatStyle=FlatStyle.Flat, Height=34 };
            b.Click += (_,_) => { try { switch(name) {
                case "Refresh": ticks=0; Poll(); break;
                case "Pause / Resume": timer.Enabled=!timer.Enabled; status.Text=timer.Enabled?"LIVE":"PAUSED"; break;
                case "Open logs": Process.Start(new ProcessStartInfo(Path.GetDirectoryName(file)!){UseShellExecute=true}); break;
                case "Copy table": Clipboard.SetText(string.Join(Environment.NewLine,grid.Rows.Cast<DataGridViewRow>().Select(r=>string.Join("\t",r.Cells.Cast<DataGridViewCell>().Select(c=>c.Value))))); break;
                case "Mark WASD test": Write("MARK",0,"Manual WASD observation started; no synthetic input"); break;
            }}catch(Exception ex){status.Text=ex.Message;} };
            bar.Controls.Add(b);
        }
        status.AutoSize=true; status.ForeColor=accent; status.Padding=new Padding(8); bar.Controls.Add(status);
        layout.Controls.Add(bar,0,1);
        grid.Dock=DockStyle.Fill; grid.BackgroundColor=panel; grid.BorderStyle=BorderStyle.None; grid.ReadOnly=true; grid.AllowUserToAddRows=false; grid.AllowUserToDeleteRows=false;
        grid.RowHeadersVisible=false; grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill; grid.EnableHeadersVisualStyles=false;
        grid.ColumnHeadersDefaultCellStyle.BackColor=panel; grid.ColumnHeadersDefaultCellStyle.ForeColor=accent; grid.DefaultCellStyle.BackColor=bg; grid.DefaultCellStyle.ForeColor=Color.White; grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(42,80,100);
        foreach(var col in new[]{"PID","X","Z","HP","MP","SP","Target","Target ID","Target HP","Alive raw","State raw","Pointer","Target status","Status"}) grid.Columns.Add(col,col);
        layout.Controls.Add(grid,0,2);
        log.Dock=DockStyle.Fill; log.Multiline=true; log.ReadOnly=true; log.ScrollBars=ScrollBars.Vertical; log.BackColor=panel; log.ForeColor=accent; log.Font=new Font("Consolas",10);
        layout.Controls.Add(log,0,3);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file,"time\tevent\tpid\tdetail\n",Encoding.UTF8);
        timer.Tick+=(_,_)=>Poll(); timer.Start();
        FormClosed+=(_,_)=>timer.Stop();
    }
    MemoryProfile LoadProfile()=>JsonSerializer.Deserialize<MemoryProfile>(File.ReadAllText(Path.Combine(profileDir,profiles.Text+".json")),new JsonSerializerOptions{PropertyNameCaseInsensitive=true}) ?? throw new InvalidDataException("Invalid profile");
    async void Poll()
    {
        if(busy)return; busy=true;
        try {
            var profile=LoadProfile();
            bool test=experimental.Checked;
            var rows=await Task.Run(()=>ReadAll(profile,test));
            if(IsDisposed)return;
            var ids=rows.Select(r=>r.Pid).ToHashSet();
            foreach(var id in previous.Keys.Where(id=>!ids.Contains(id)).ToArray()){previous.Remove(id);Write("DISCONNECT",id,"Process not found");}
            grid.Rows.Clear();
            foreach(var r in rows){
                grid.Rows.Add(r.Pid,r.X,r.Z,r.Hp,r.Mp,r.Sp,r.Target.Name,r.Target.Id,r.Target.Hp,r.Target.Alive,r.Target.State,r.Target.Pointer,r.Target.Status,r.Status);
                if(!previous.TryGetValue(r.Pid,out var old)||old!=r) {
                    Write("STATE",r.Pid,$"X={r.X} Z={r.Z} HP={r.Hp} MP={r.Mp} SP={r.Sp} profile={profile.Version} target={r.Target} {r.Status}");
                    previous[r.Pid]=r;
                }
            }
            status.Text=$"LIVE • {rows.Count} clients"; ticks++;
        }catch(Exception ex){status.Text=ex.Message;}finally{busy=false;}
    }
    void Write(string kind,int pid,string detail){
        var line=$"{DateTime.Now:O}\t{kind}\t{pid}\t{detail.Replace('\t',' ').Replace('\n',' ')}";
        File.AppendAllText(file,line+Environment.NewLine,Encoding.UTF8);
        if(log.TextLength>30000)log.Clear();
        log.AppendText(line+Environment.NewLine);
    }
    static List<Snapshot> ReadAll(MemoryProfile profile,bool test){
        var list=new List<Snapshot>();
        foreach(var p in Process.GetProcesses())using(p){
            try{
                if(!p.ProcessName.Equals("RF_Online.bin",StringComparison.OrdinalIgnoreCase)&&!p.ProcessName.Equals("RF_Online",StringComparison.OrdinalIgnoreCase))continue;
                list.Add(Memory.Read(p,profile,test));
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        return list.OrderBy(r=>r.Pid).ToList();
    }
}
record Snapshot(int Pid,int? X,int? Z,string Hp,string Mp,string Sp,string Status,TargetInfo Target);
record TargetInfo(string Name,int? Id,int? Hp,int? Alive,int? State,string Pointer,string Status) { public static TargetInfo Empty(string status,string pointer="—")=>new("—",null,null,null,null,pointer,status); }
record MemoryProfile(string Version,string Module,PositionProfile? Position,StatsProfile? Stats,TargetProfile? Target);
record PositionProfile(long Root,int X,int Z);
record StatsProfile(long Root,int Chain,int HpMax,int Hp,int MpMax,int Mp,int SpMax,int Sp);
record TargetProfile(long Root,int Hp,int Alive,int State,int Id,int Name,string Status);
static class Memory
{
    [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool ReadProcessMemory(IntPtr h,IntPtr addr,byte[] buffer,nuint size,out nuint read);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    public static Snapshot Read(Process p,MemoryProfile profile,bool test){
        var h=OpenProcess(0x410,false,p.Id);
        if(h==IntPtr.Zero)return new(p.Id,null,null,"—","—","—","OpenProcess failed",TargetInfo.Empty("Unavailable"));
        try{
            long b=0;
            foreach(ProcessModule m in p.Modules)if(m.ModuleName.Equals(profile.Module,StringComparison.OrdinalIgnoreCase)){b=m.BaseAddress.ToInt64();break;}
            if(b==0)return new(p.Id,null,null,"—","—","—","Module not found",TargetInfo.Empty("Unavailable"));
            int? I(long a){var bytes=new byte[4];return a>0&&ReadProcessMemory(h,new IntPtr(a),bytes,4,out var n)&&n==4?BitConverter.ToInt32(bytes):null;}
            long Ptr(long a)=>I(a) is int v?unchecked((uint)v):0;
            var pp=profile.Position; var st=profile.Stats;
            var pos=pp==null?0:Ptr(b+pp.Root); var first=st==null?0:Ptr(b+st.Root);var stats=first==0||st==null?0:Ptr(first+st.Chain);
            string Pair(int max,int cur)=>stats==0?"—":$"{I(stats+cur)?.ToString()??"?"}/{I(stats+max)?.ToString()??"?"}";
            var x=pos==0||pp==null?null:I(pos+pp.X);var z=pos==0||pp==null?null:I(pos+pp.Z);
            TargetInfo ReadTarget(){
                var t=profile.Target;
                if(!test||t==null)return TargetInfo.Empty("Disabled");
                var raw=I(b+t.Root);
                if(raw==null)return TargetInfo.Empty("Root unreadable");
                long a=unchecked((uint)raw.Value);
                if(a==0)return TargetInfo.Empty("Null pointer (unverified)");
                string hex=$"0x{a:X8}";
                var hp=I(a+t.Hp);var alive=I(a+t.Alive);var state=I(a+t.State);var id=I(a+t.Id);
                var np=Ptr(a+t.Name);var bytes=new byte[1];var nameBytes=new List<byte>();
                for(int j=0;np>=0x10000&&j<32;j++){
                    if(!ReadProcessMemory(h,new IntPtr(np+j),bytes,1,out var n)||n!=1){nameBytes.Clear();break;}
                    if(bytes[0]==0)break;
                    nameBytes.Add(bytes[0]);
                }
                string name=Encoding.GetEncoding(1251).GetString(nameBytes.ToArray()).Trim();
                bool plausible=name.Length>0&&name.Any(char.IsLetter)&&name.All(c=>!char.IsControl(c))&&id is >0&&hp is >=0 and <=100;
                if(!plausible)return new("?",id,hp,alive,state,hex,"Unverified / mismatch");
                return new(name,id,hp,alive,state,hex,"Experimental / verify visually");
            }
            return new(p.Id,x,z,st==null?"—":Pair(st.HpMax,st.Hp),st==null?"—":Pair(st.MpMax,st.Mp),st==null?"—":Pair(st.SpMax,st.Sp),x.HasValue&&z.HasValue?"READ ONLY":"Position unavailable",ReadTarget());
        }catch(Exception ex){return new(p.Id,null,null,"—","—","—",ex.Message,TargetInfo.Empty("Unavailable"));}finally{CloseHandle(h);}
    }
}
