using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;

sealed class ExperimentWizard : UserControl
{
    readonly string[][] plan = [
        ["None","None","None","None"],
        ["A","A","A","None"],
        ["B","B","B","None"],
        ["None","None","None","None"],
        ["A","A","A","None"]
    ];
    readonly Func<Snapshot[]> clients;
    readonly Func<MemoryProfile> loadProfile;
    MemoryProfile? scanProfile;
    readonly List<ScanFrame[]> frames=new();
    bool scanning;
    readonly Button abort=new(){Text="Отменить эксперимент",AutoSize=true,Enabled=false};
    readonly DataGridView grid = new();
    readonly Label title = new(), status = new();
    readonly Button capture = new(){Text="Save step / Next",AutoSize=true};
    readonly Button start = new(){Text="Start experiment",AutoSize=true};
    readonly Button open = new(){Text="Open results",AutoSize=true};
    readonly string folder=Path.Combine(Environment.CurrentDirectory,"logs","experiments");
    int[] ids=[];
    int step;
    int window;
    Form? guide;
    readonly Button focus = new(){Text="Открыть текущее окно",AutoSize=true};
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out RECT rect);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] struct RECT {public int Left,Top,Right,Bottom;}
    string Instruction(int i)=>plan[step][i] switch {"A"=>"Выбери местного монстра A. Запомни его для повторного выбора.","B"=>"Выбери другого местного монстра B.",_=>"Сними таргет. Не выбирай никого."};
    string? session;
    public ExperimentWizard(Func<Snapshot[]> clients,Func<MemoryProfile> loadProfile)
    {
        this.clients=clients;this.loadProfile=loadProfile;
        Dock=DockStyle.Fill; BackColor=Color.FromArgb(17,23,34); ForeColor=Color.White;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(16)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,55));
        Controls.Add(layout);
        title.Text="TARGET EXPERIMENT | Differential scan";title.Dock=DockStyle.Fill;title.Font=new Font("Segoe UI",18,FontStyle.Bold);title.ForeColor=Color.MediumAquamarine;layout.Controls.Add(title,0,0);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};
        bar.Controls.Add(start);bar.Controls.Add(abort);
        abort.Click+=(_,_)=>{if(scanning)return;guide?.Dispose();guide=null;frames.Clear();session=null;start.Enabled=true;abort.Enabled=false;capture.Enabled=false;focus.Enabled=false;status.Text="Эксперимент отменён";};bar.Controls.Add(focus);focus.Enabled=false;bar.Controls.Add(capture);bar.Controls.Add(open);layout.Controls.Add(bar,0,1);
        capture.Enabled=false;grid.Dock=DockStyle.Fill;grid.AllowUserToAddRows=false;grid.RowHeadersVisible=false;grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;grid.BackgroundColor=Color.FromArgb(28,38,54);grid.DefaultCellStyle.BackColor=BackColor;grid.DefaultCellStyle.ForeColor=ForeColor;
        foreach(var n in new[]{"Window","PID","Instruction","Observed target name","Observed target ID (if known)","Observed HP (optional)"})grid.Columns.Add(n,n);
        for(int i=0;i<3;i++)grid.Columns[i].ReadOnly=true;
        layout.Controls.Add(grid,0,2);status.Dock=DockStyle.Fill;status.Text="Четыре клиента могут быть в разных локациях. A и B выбираются отдельно в каждом окне.";
        focus.Click+=(_,_)=>Run(OpenCurrent);
        Disposed+=(_,_)=>guide?.Dispose();layout.Controls.Add(status,0,3);
        start.Click+=(_,_)=>Run(()=>Begin());capture.Click+=(_,_)=>Run(()=>Save());open.Click+=(_,_)=>Run(()=>{Directory.CreateDirectory(folder);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder){UseShellExecute=true});});
    }
    void Run(Action action){try{action();}catch(Exception e){status.Text=e.Message;}}
    void Begin(){
        var found=clients().OrderBy(x=>x.Pid).ToArray();
        if(found.Length!=4)throw new InvalidOperationException("Exactly four monitored clients required.");
        scanProfile=loadProfile();if(scanProfile.Version!="2.2.3.2")throw new InvalidOperationException("Select RF_2232 in Clients first.");
        frames.Clear();ids=found.Select(x=>x.Pid).ToArray();step=0;abort.Enabled=true;
        Directory.CreateDirectory(folder);session=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".jsonl");
        start.Enabled=false;capture.Enabled=true;focus.Enabled=true;ShowStep();
    }
    void ShowStep(){
        grid.Rows.Clear();title.Text=$"TARGET EXPERIMENT | Step {step+1}/{plan.Length}";
        for(int i=0;i<4;i++)grid.Rows.Add(i+1,ids[i],plan[step][i],plan[step][i]=="None"?"None":"",null,null);
        window=0;OpenCurrent();
    }
    void OpenCurrent(){
        if(session==null||step>=plan.Length)return;
        using var p=Process.GetProcessById(ids[window]);p.Refresh();
        var hwnd=p.MainWindowHandle;
        if(hwnd==IntPtr.Zero)throw new InvalidOperationException("У клиента нет доступного окна: "+ids[window]);
        guide?.Dispose();
        ShowWindowAsync(hwnd,9);
        SetForegroundWindow(hwnd);
        bool activated=GetForegroundWindow()==hwnd;
        var screen=Screen.FromHandle(hwnd).WorkingArea;
        var g=new Form{Text=$"RF | Шаг {step+1}/{plan.Length} — окно {window+1}/4",TopMost=true,StartPosition=FormStartPosition.Manual,Size=new Size(470,245),FormBorderStyle=FormBorderStyle.FixedToolWindow,BackColor=BackColor,ForeColor=ForeColor,ShowInTaskbar=false};
        g.Location=new Point(Math.Max(screen.Left,screen.Right-g.Width-12),screen.Top+12);
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
        var instruction=new Label{Text=Instruction(window)+(activated?"":"\nWindows не передала фокус: щёлкни игровое окно вручную."),AutoSize=false,Width=430,Height=65};
        var name=new TextBox{Width=420,Text=Convert.ToString(grid.Rows[window].Cells[3].Value)??""};
        var next=new Button{Text="Готово — следующее окно",AutoSize=true};
        var refocus=new Button{Text="Вернуть фокус игре",AutoSize=true};
        refocus.Click+=(_,_)=>{ShowWindowAsync(hwnd,9);SetForegroundWindow(hwnd);};
        next.Click+=(_,_)=>Run(()=>{
            if(string.IsNullOrWhiteSpace(name.Text)){instruction.Text="Введи имя выбранной цели (или None).";return;}
            grid.Rows[window].Cells[3].Value=name.Text.Trim();
            g.Close();guide=null;
            if(window<3){window++;OpenCurrent();}else{Save();}
        });
        panel.Controls.Add(instruction);panel.Controls.Add(new Label{Text="Имя цели (None — нет цели)",AutoSize=true});panel.Controls.Add(name);panel.Controls.Add(next);panel.Controls.Add(refocus);g.Controls.Add(panel);
        guide=g;g.Show();SetForegroundWindow(hwnd);
        status.Text=$"Шаг {step+1}: окно {window+1}, PID {ids[window]}. "+Instruction(window);
    }
    async void Save(){
        if(scanning||session==null||step>=plan.Length)return;
        try{
        grid.EndEdit();
        var live=clients().ToDictionary(x=>x.Pid);
        if(ids.Any(id=>!live.ContainsKey(id)))throw new InvalidOperationException("A client disconnected. Restart Dashboard before a new experiment.");
        var rows=grid.Rows.Cast<DataGridViewRow>().Select((r,i)=>new{window=i+1,pid=ids[i],expected=plan[step][i],name=Convert.ToString(r.Cells[3].Value)?.Trim(),id=Convert.ToString(r.Cells[4].Value)?.Trim(),hp=Convert.ToString(r.Cells[5].Value)?.Trim(),telemetry=live[ids[i]]}).ToArray();
        if(rows.Any(r=>string.IsNullOrWhiteSpace(r.name)))throw new InvalidOperationException("Enter the observed target name for every client, or None.");
        scanning=true;capture.Enabled=false;focus.Enabled=false;abort.Enabled=false;guide?.Dispose();guide=null;
        status.Text=$"Сканирование памяти: этап {step+1}/5. Не меняй цели и не двигайся.";
        var result=await Task.Run(()=>ids.Select(id=>TargetDiscovery.Capture(id,scanProfile!)).ToArray());
        if(IsDisposed)return;
        if(result.Any(f=>f.Blocks.Count==0))throw new IOException("No readable scan blocks in one or more clients");
        File.AppendAllText(session!,JsonSerializer.Serialize(new{time=DateTimeOffset.Now,step=step+1,rows,scan=result.Select(f=>new{f.Pid,f.Base,f.Roots,blocks=f.Blocks.Count,bytes=f.Blocks.Sum(b=>b.Bytes.Length)})})+Environment.NewLine);
        frames.Add(result);step++;
        if(step==plan.Length){status.Text="Сравнение пяти снимков...";var report=Path.ChangeExtension(session,"candidates.json");await Task.Run(()=>TargetDiscovery.Report(frames,report));frames.Clear();}
        scanning=false;abort.Enabled=step<plan.Length;capture.Enabled=step<plan.Length;focus.Enabled=step<plan.Length;
        if(step<plan.Length){ShowStep();return;}
        capture.Enabled=false;focus.Enabled=false;guide?.Dispose();guide=null;start.Enabled=true;title.Text="TARGET EXPERIMENT | Complete";status.Text="Готово: "+Path.ChangeExtension(session,"candidates.json");
        }catch(Exception ex){scanning=false;abort.Enabled=true;capture.Enabled=step<plan.Length;focus.Enabled=step<plan.Length;status.Text="Ошибка: "+ex.Message;}
        finally{scanning=false;}
    }
}
