using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using System.IO;

sealed class ExperimentWizard : UserControl
{
    readonly string[][] plan = [
        ["None","None","None","None"],
        ["A","A","B","None"],
        ["B","A","A","None"],
        ["None","None","None","None"],
        ["A","B","A","None"]
    ];
    readonly Func<Snapshot[]> clients;
    readonly DataGridView grid = new();
    readonly Label title = new(), status = new();
    readonly Button capture = new(){Text="Save step / Next",AutoSize=true};
    readonly Button start = new(){Text="Start experiment",AutoSize=true};
    readonly Button open = new(){Text="Open results",AutoSize=true};
    readonly string folder=Path.Combine(Environment.CurrentDirectory,"logs","experiments");
    int[] ids=[];
    int step;
    string? session;
    public ExperimentWizard(Func<Snapshot[]> clients)
    {
        this.clients=clients;
        Dock=DockStyle.Fill; BackColor=Color.FromArgb(17,23,34); ForeColor=Color.White;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(16)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,55));
        Controls.Add(layout);
        title.Text="TARGET EXPERIMENT | Manual observations";title.Dock=DockStyle.Fill;title.Font=new Font("Segoe UI",18,FontStyle.Bold);title.ForeColor=Color.MediumAquamarine;layout.Controls.Add(title,0,0);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};
        bar.Controls.Add(start);bar.Controls.Add(capture);bar.Controls.Add(open);layout.Controls.Add(bar,0,1);
        capture.Enabled=false;grid.Dock=DockStyle.Fill;grid.AllowUserToAddRows=false;grid.RowHeadersVisible=false;grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;grid.BackgroundColor=Color.FromArgb(28,38,54);grid.DefaultCellStyle.BackColor=BackColor;grid.DefaultCellStyle.ForeColor=ForeColor;
        foreach(var n in new[]{"Window","PID","Instruction","Observed target name","Observed target ID (if known)","Observed HP (optional)"})grid.Columns.Add(n,n);
        for(int i=0;i<3;i++)grid.Columns[i].ReadOnly=true;
        layout.Controls.Add(grid,0,2);status.Dock=DockStyle.Fill;status.Text="Start with four clients in one area. A and B must be distinct visible entities.";layout.Controls.Add(status,0,3);
        start.Click+=(_,_)=>Run(()=>Begin());capture.Click+=(_,_)=>Run(()=>Save());open.Click+=(_,_)=>Run(()=>{Directory.CreateDirectory(folder);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder){UseShellExecute=true});});
    }
    void Run(Action action){try{action();}catch(Exception e){status.Text=e.Message;}}
    void Begin(){
        var found=clients().OrderBy(x=>x.Pid).ToArray();
        if(found.Length!=4)throw new InvalidOperationException("Exactly four monitored clients required.");
        ids=found.Select(x=>x.Pid).ToArray();step=0;
        Directory.CreateDirectory(folder);session=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".jsonl");
        start.Enabled=false;capture.Enabled=true;ShowStep();
    }
    void ShowStep(){
        grid.Rows.Clear();title.Text=$"TARGET EXPERIMENT | Step {step+1}/{plan.Length}";
        for(int i=0;i<4;i++)grid.Rows.Add(i+1,ids[i],plan[step][i],plan[step][i]=="None"?"None":"",null,null);
        status.Text="Select the indicated targets manually, enter observed names and optional IDs, then save. Window 4 remains a control.";
    }
    void Save(){
        grid.EndEdit();
        var live=clients().ToDictionary(x=>x.Pid);
        if(ids.Any(id=>!live.ContainsKey(id)))throw new InvalidOperationException("A client disconnected. Restart Dashboard before a new experiment.");
        var rows=grid.Rows.Cast<DataGridViewRow>().Select((r,i)=>new{window=i+1,pid=ids[i],expected=plan[step][i],name=Convert.ToString(r.Cells[3].Value)?.Trim(),id=Convert.ToString(r.Cells[4].Value)?.Trim(),hp=Convert.ToString(r.Cells[5].Value)?.Trim(),telemetry=live[ids[i]]}).ToArray();
        if(rows.Any(r=>string.IsNullOrWhiteSpace(r.name)))throw new InvalidOperationException("Enter the observed target name for every client, or None.");
        File.AppendAllText(session!,JsonSerializer.Serialize(new{time=DateTimeOffset.Now,step=step+1,rows})+Environment.NewLine);
        step++;
        if(step<plan.Length){ShowStep();return;}
        capture.Enabled=false;start.Enabled=true;title.Text="TARGET EXPERIMENT | Complete";status.Text="Saved: "+session+" | Observations only; no automatic target discovery.";
    }
}
