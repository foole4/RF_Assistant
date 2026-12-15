using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.IO;

ApplicationConfiguration.Initialize();
Application.Run(new Dashboard());

sealed class Dashboard : Form
{
    readonly DataGridView grid = new();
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
        Text = "RF Assistant | Command Center"; Width=1180; Height=740; MinimumSize=new Size(850,500);
        BackColor=bg; ForeColor=Color.White; Font=new Font("Segoe UI",10);
        var layout=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=4, Padding=new Padding(18) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,65));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,65));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,35));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text="RF  /  ASSISTANT   •   LIVE TELEMETRY", Font=new Font("Segoe UI",22,FontStyle.Bold), ForeColor=accent, Dock=DockStyle.Fill },0,0);
        var bar=new FlowLayoutPanel { Dock=DockStyle.Fill };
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
        foreach(var col in new[]{"PID","X","Z","HP","MP","SP","Status"}) grid.Columns.Add(col,col);
        layout.Controls.Add(grid,0,2);
        log.Dock=DockStyle.Fill; log.Multiline=true; log.ReadOnly=true; log.ScrollBars=ScrollBars.Vertical; log.BackColor=panel; log.ForeColor=accent; log.Font=new Font("Consolas",10);
        layout.Controls.Add(log,0,3);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file,"time\tevent\tpid\tdetail\n",Encoding.UTF8);
        timer.Tick+=(_,_)=>Poll(); timer.Start();
        FormClosed+=(_,_)=>timer.Stop();
    }
    async void Poll()
    {
        if(busy)return; busy=true;
        try {
            var rows=await Task.Run(ReadAll);
            if(IsDisposed)return;
            var ids=rows.Select(r=>r.Pid).ToHashSet();
            foreach(var id in previous.Keys.Where(id=>!ids.Contains(id)).ToArray()){previous.Remove(id);Write("DISCONNECT",id,"Process not found");}
            grid.Rows.Clear();
            foreach(var r in rows){
                grid.Rows.Add(r.Pid,r.X,r.Z,r.Hp,r.Mp,r.Sp,r.Status);
                if(!previous.TryGetValue(r.Pid,out var old)||old!=r) {
                    Write("STATE",r.Pid,$"X={r.X} Z={r.Z} HP={r.Hp} MP={r.Mp} SP={r.Sp} {r.Status}");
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
    static List<Snapshot> ReadAll(){
        var list=new List<Snapshot>();
        foreach(var p in Process.GetProcesses())using(p){
            try{
                if(!p.ProcessName.Equals("RF_Online.bin",StringComparison.OrdinalIgnoreCase)&&!p.ProcessName.Equals("RF_Online",StringComparison.OrdinalIgnoreCase))continue;
                list.Add(Memory.Read(p));
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        return list.OrderBy(r=>r.Pid).ToList();
    }
}
record Snapshot(int Pid,int? X,int? Z,string Hp,string Mp,string Sp,string Status);
static class Memory
{
    [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool ReadProcessMemory(IntPtr h,IntPtr addr,byte[] buffer,nuint size,out nuint read);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    public static Snapshot Read(Process p){
        var h=OpenProcess(0x410,false,p.Id);
        if(h==IntPtr.Zero)return new(p.Id,null,null,"—","—","—","OpenProcess failed");
        try{
            long b=0;
            foreach(ProcessModule m in p.Modules)if(m.ModuleName.Equals("RF_Online.bin",StringComparison.OrdinalIgnoreCase)){b=m.BaseAddress.ToInt64();break;}
            if(b==0)return new(p.Id,null,null,"—","—","—","Module not found");
            int? I(long a){var bytes=new byte[4];return a>0&&ReadProcessMemory(h,new IntPtr(a),bytes,4,out var n)&&n==4?BitConverter.ToInt32(bytes):null;}
            long Ptr(long a)=>I(a) is int v?unchecked((uint)v):0;
            var pos=Ptr(b+0x1F3B6E4); var first=Ptr(b+0xC4C60);var stats=first==0?0:Ptr(first+0x58);
            string Pair(int max,int cur)=>stats==0?"—":$"{I(stats+cur)?.ToString()??"?"}/{I(stats+max)?.ToString()??"?"}";
            var x=pos==0?null:I(pos+0x624);var z=pos==0?null:I(pos+0x628);
            return new(p.Id,x,z,Pair(0x16F0,0x16F4),Pair(0x1700,0x1704),Pair(0x1710,0x1714),x.HasValue&&z.HasValue?"READ ONLY":"Pointer unavailable");
        }catch(Exception ex){return new(p.Id,null,null,"—","—","—",ex.Message);}finally{CloseHandle(h);}
    }
}
