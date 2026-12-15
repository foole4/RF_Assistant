using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.IO;
using System.Drawing;
using System.Windows.Forms;

sealed class StructureReader : IDisposable
{
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool ReadProcessMemory(IntPtr h,IntPtr a,byte[] b,nuint size,out nuint read);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    readonly IntPtr handle;
    public long Base {get;}
    public int Size {get;}
    public StructureReader(int pid,string module){
        using var p=Process.GetProcessById(pid);
        var m=p.Modules.Cast<ProcessModule>().FirstOrDefault(x=>x.ModuleName.Equals(module,StringComparison.OrdinalIgnoreCase))??throw new IOException("Module not found");
        Base=m.BaseAddress.ToInt64();Size=m.ModuleMemorySize;
        handle=OpenProcess(0x410,false,pid);if(handle==IntPtr.Zero)throw new IOException("OpenProcess failed");
    }
    public byte[]? Read(long address,int count){
        if(address<0x10000||count<=0)return null;
        var b=new byte[count];return ReadProcessMemory(handle,new IntPtr(address),b,(nuint)count,out var n)&&n==(nuint)count?b:null;
    }
    public long Ptr(long a)=>Read(a,4) is byte[] b?BitConverter.ToUInt32(b):0;
    public Dictionary<string,long> Roots(MemoryProfile p){
        var r=new Dictionary<string,long>();
        if(p.Position is {} pos)r["Position"]=Ptr(Base+pos.Root);
        if(p.Stats is {} st){var first=Ptr(Base+st.Root);r["Stats parent"]=first;r["Stats"]=first==0?0:Ptr(first+st.Chain);}
        return r;
    }
    // Only writable PE image sections; no external heaps or writes.
    public IEnumerable<(int rva,int size)> Sections(){
        var dos=Read(Base,64)??throw new IOException("DOS header unavailable");
        int pe=BitConverter.ToInt32(dos,60);
        if(pe<64||pe>Size-24)throw new IOException("Invalid PE header");
        var h=Read(Base+pe,24)??throw new IOException("PE header unavailable");
        if(BitConverter.ToUInt32(h,0)!=0x4550)throw new IOException("Invalid PE signature");
        int n=BitConverter.ToUInt16(h,6), opt=BitConverter.ToUInt16(h,20);
        if(n<1||n>96)throw new IOException("Invalid section count");
        var table=Read(Base+pe+24+opt,n*40)??throw new IOException("Section table unavailable");
        for(int i=0;i<n;i++){
            int o=i*40, size=BitConverter.ToInt32(table,o+8),rva=BitConverter.ToInt32(table,o+12);
            uint flags=BitConverter.ToUInt32(table,o+36);
            if((flags&0x80000000u)!=0&&rva>0&&rva<Size&&size>0)yield return(rva,Math.Min(size,Size-rva));
        }
    }
    public void Dispose()=>CloseHandle(handle);
}
sealed record ScanBlock(string Region,int Offset,byte[] Bytes);
sealed record ScanFrame(int Pid,long Base,Dictionary<string,long> Roots,List<ScanBlock> Blocks);
static class TargetDiscovery
{
    public static ScanFrame Capture(int pid,MemoryProfile profile){
        using var r=new StructureReader(pid,profile.Module);
        var roots=r.Roots(profile);var blocks=new List<ScanBlock>();
        foreach(var (start,length) in r.Sections()){
            for(int i=0;i<length;i+=4096){
                int count=Math.Min(4096,length-i);
                if(r.Read(r.Base+start+i,count) is {} data)blocks.Add(new("Module RVA",start+i,data));
            }
        }
        foreach(var (name,address) in roots)if(address!=0)
            for(int i=0;i<0x2000;i+=256)if(r.Read(address+i,256) is {} data)blocks.Add(new(name,i,data));
        return new(pid,r.Base,roots,blocks);
    }
    public static void Report(List<ScanFrame[]> steps,string path){
        if(steps.Count!=5)throw new InvalidOperationException("Five captures required");
        var maps=steps.Select(s=>s.ToDictionary(f=>f.Pid)).ToArray();
        var pids=steps[0].Select(f=>f.Pid).ToArray();
        var blockMaps=maps.Select(m=>m.ToDictionary(e=>e.Key,e=>e.Value.Blocks.ToDictionary(b=>(b.Region,b.Offset)))).ToArray();
        var output=new List<object>();
        int total=0;
        foreach(var block in steps[0][0].Blocks){
            var key=(block.Region,block.Offset);
            var data=new byte[5,4][];
            bool ok=true;
            for(int t=0;t<5;t++)for(int p=0;p<4;p++){
                if(blockMaps[t][pids[p]].TryGetValue(key,out var b))data[t,p]=b.Bytes;else ok=false;
            }
            if(!ok)continue;
            // Compare 1-, 2-, and 4-byte aligned fields; same region-relative location across clients.
            foreach(int width in new[]{1,2,4})for(int i=0;i+width<=block.Bytes.Length;i+=width){
                uint V(int t,int p)=>width==1?data[t,p][i]:width==2?BitConverter.ToUInt16(data[t,p],i):BitConverter.ToUInt32(data[t,p],i);
                bool valid=true;int distinct=0,zero=0;
                for(int p=0;p<4;p++){
                    if(Enumerable.Range(0,5).Any(t=>data[t,p].Length<i+width)){valid=false;break;}
                    uint n=V(0,p),a=V(1,p),b=V(2,p),n2=V(3,p),a2=V(4,p);
                    if(p==3){if(n!=a||n!=b||n!=n2||n!=a2)valid=false;}
                    else {if(n!=n2||a!=a2||n==a||n==b)valid=false;if(a!=b)distinct++;if(n==0)zero++;}
                    if(!valid)break;
                }
                if(!valid)continue;
                total++;
                if(output.Count<50000)output.Add(new{region=key.Region,offset=$"0x{key.Offset+i:X}",width,score=distinct*10+zero,distinctTargets=distinct,values=pids.Select((pid,p)=>new{pid,steps=Enumerable.Range(0,5).Select(t=>V(t,p)).ToArray()}).ToArray()});
            }
        }
        File.WriteAllText(path,JsonSerializer.Serialize(new{totalCandidates=total,exported=output.Count,scope="Writable module sections and first 0x2000 bytes of known roots; aligned fields; hypotheses only",candidates=output},new JsonSerializerOptions{WriteIndented=true}));
    }
}
sealed class StructureInspector : UserControl
{
    readonly Func<Snapshot[]> clients;
    readonly Func<MemoryProfile> profile;
    readonly ComboBox pid=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=120}, region=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=160};
    readonly NumericUpDown span=new(){Minimum=256,Maximum=32768,Increment=256,Value=8192,Width=100};
    readonly CheckBox changed=new(){Text="Only changed",AutoSize=true};
    readonly CheckBox live=new(){Text="Live",AutoSize=true,Checked=true};
    readonly DataGridView grid=new();
    readonly Label info=new(){AutoSize=true};
    readonly System.Windows.Forms.Timer timer=new(){Interval=500};
    byte[]? baseline;
    long lastAddress;
    string lastKey="";
    bool busy;
    public StructureInspector(Func<Snapshot[]> clients,Func<MemoryProfile> profile){
        this.clients=clients;this.profile=profile;Dock=DockStyle.Fill;BackColor=Color.FromArgb(17,23,34);ForeColor=Color.White;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(12)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));Controls.Add(layout);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};
        region.Items.AddRange(new object[]{"Position","Stats parent","Stats"});region.SelectedIndex=0;
        var reset=new Button{Text="Reset baseline",AutoSize=true};var export=new Button{Text="Export TSV",AutoSize=true};
        foreach(Control c in new Control[]{pid,region,span,live,changed,reset,export})bar.Controls.Add(c);
        layout.Controls.Add(bar,0,0);layout.Controls.Add(info,0,1);layout.Controls.Add(grid,0,2);
        grid.Dock=DockStyle.Fill;grid.ReadOnly=true;grid.AllowUserToAddRows=false;grid.RowHeadersVisible=false;grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        grid.BackgroundColor=BackColor;grid.DefaultCellStyle.BackColor=Color.FromArgb(28,38,54);grid.DefaultCellStyle.ForeColor=ForeColor;
        foreach(var n in new[]{"Offset","Address","Known field","Bytes","Int32","UInt32","Float32","CP1251 (4 bytes)","Baseline","Changed"})grid.Columns.Add(n,n);
        reset.Click+=(_,_)=>{baseline=null;RefreshData();};
        export.Click+=(_,_)=>{try{var dir=Path.Combine(Environment.CurrentDirectory,"logs","structures");Directory.CreateDirectory(dir);var f=Path.Combine(dir,DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".tsv");File.WriteAllLines(f,new[]{string.Join("\t",grid.Columns.Cast<DataGridViewColumn>().Select(c=>c.HeaderText))}.Concat(grid.Rows.Cast<DataGridViewRow>().Select(r=>string.Join("\t",r.Cells.Cast<DataGridViewCell>().Select(c=>c.Value)))));info.Text="Saved "+f;}catch(Exception ex){info.Text=ex.Message;}};
        timer.Tick+=(_,_)=>{if(Visible&&live.Checked)RefreshData();};
        pid.SelectedIndexChanged+=(_,_)=>RefreshData();region.SelectedIndexChanged+=(_,_)=>RefreshData();changed.CheckedChanged+=(_,_)=>RefreshData();span.ValueChanged+=(_,_)=>RefreshData();
        timer.Start();Disposed+=(_,_)=>timer.Dispose();
    }
    async void RefreshData(){
        if(busy||IsDisposed||!Visible)return;busy=true;
        try{
            var ids=clients().Select(s=>s.Pid).Order().ToArray();
            int selected=pid.SelectedItem is int old?old:0;
            if(!pid.Items.Cast<int>().SequenceEqual(ids)){pid.Items.Clear();pid.Items.AddRange(ids.Cast<object>().ToArray());pid.SelectedItem=ids.Contains(selected)?selected:ids.FirstOrDefault();}
            if(pid.SelectedItem is not int id)return;
            var p=profile();string name=region.Text;int count=(int)span.Value;
            var result=await Task.Run(()=>{
                using var reader=new StructureReader(id,p.Module);
                var roots=reader.Roots(p);if(!roots.TryGetValue(name,out long a)||a==0)throw new IOException("Root unavailable");
                var bytes=new byte[count];var readable=new bool[count];
                for(int i=0;i<count;i+=256){int n=Math.Min(256,count-i);if(reader.Read(a+i,n) is {} b){Array.Copy(b,0,bytes,i,n);Array.Fill(readable,true,i,n);}}
                return (a,bytes,readable);
            });
            if(IsDisposed)return;
            string key=$"{id}:{p.Version}:{name}:{count}";
            if(lastKey!=key||lastAddress!=result.a||baseline==null){baseline=(byte[])result.bytes.Clone();lastKey=key;lastAddress=result.a;}
            string Known(int o){
                if(name=="Position"&&p.Position is {} pp)return o==pp.X?"X":o==pp.Z?"Z":"";
                if(name=="Stats"&&p.Stats is {} st)return o==st.Hp?"HP":o==st.HpMax?"Max HP":o==st.Mp?"MP":o==st.MpMax?"Max MP":o==st.Sp?"SP":o==st.SpMax?"Max SP":"";
                if(name=="Stats parent"&&p.Stats is {} sp&&o==sp.Chain)return "Stats pointer";
                return "";
            }
            int scroll=grid.FirstDisplayedScrollingRowIndex;grid.SuspendLayout();grid.Rows.Clear();
            for(int i=0;i+4<=count;i+=4){
                if(!result.readable[i]||!result.readable[i+1]||!result.readable[i+2]||!result.readable[i+3]){if(!changed.Checked)grid.Rows.Add($"0x{i:X4}",$"0x{result.a+i:X8}",Known(i),"Unreadable");continue;}
                var b=result.bytes;bool diff=!b.AsSpan(i,4).SequenceEqual(baseline.AsSpan(i,4));if(changed.Checked&&!diff)continue;
                string txt=new string(System.Text.Encoding.GetEncoding(1251).GetString(b,i,4).Select(c=>char.IsControl(c)?'.':c).ToArray());
                int row=grid.Rows.Add($"0x{i:X4}",$"0x{result.a+i:X8}",Known(i),Convert.ToHexString(b.AsSpan(i,4)),BitConverter.ToInt32(b,i),BitConverter.ToUInt32(b,i),BitConverter.ToSingle(b,i).ToString("G9"),txt,Convert.ToHexString(baseline.AsSpan(i,4)),diff?"YES":"");
                if(diff)grid.Rows[row].DefaultCellStyle.BackColor=Color.FromArgb(70,65,27);
            }
            if(scroll>=0&&scroll<grid.Rows.Count)grid.FirstDisplayedScrollingRowIndex=scroll;
            grid.ResumeLayout();info.Text=$"PID {id} | {name} 0x{result.a:X8} | {count} bytes | {DateTime.Now:HH:mm:ss}";
        }catch(Exception ex){info.Text=ex.Message;}finally{busy=false;}
    }
}
