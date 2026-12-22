using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Reflection;
[assembly:AssemblyTitle("乐乐 · ChatGPT 连接助手")]
[assembly:AssemblyDescription("Windows 桌面连接诊断和恢复工具")]
[assembly:AssemblyVersion("2.0.0.0")]
namespace Lele {
class Guard:Form {
    static readonly Color Ink=Color.FromArgb(22,47,55), Teal=Color.FromArgb(0,116,101), Muted=Color.FromArgb(76,100,109), Amber=Color.FromArgb(159,77,15);
    readonly NotifyIcon tray=new NotifyIcon();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=1000};
    readonly Label[] fields=new Label[6];
    readonly Label title,summary,bottom,group,plugin;
    readonly Button check,restart,details;
    readonly CheckBox auto;
    Tail tail=new Tail();
    int pid;
    DateTime born,nextScan,deadline,attempt,started=DateTime.UtcNow;
    bool busy=false,closing=false,showing=false;
    string note="";
    readonly string stamp=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LeleConnectionGuard","last-attempt.txt");
    Label Txt(string text,int x,int y,int w,int h,float pt,Color color,bool bold){
        var l=new Label{Bounds=new Rectangle(x,y,w,h),Text=text,Font=new Font("Microsoft YaHei UI",pt,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent};
        Controls.Add(l);return l;
    }
    Button Btn(string text,int x,int y,int w,bool primary){
        var b=new Button{Text=text,Bounds=new Rectangle(x,y,w,42),FlatStyle=FlatStyle.Flat,BackColor=primary?Teal:Color.White,ForeColor=primary?Color.White:Ink,Cursor=Cursors.Hand,Font=new Font("Microsoft YaHei UI",10f,FontStyle.Bold)};
        b.FlatAppearance.BorderColor=primary?Teal:Color.FromArgb(200,218,216); Controls.Add(b);return b;
    }
    Guard() {
        Text="乐乐  |  ChatGPT 连接助手";
        AutoScaleMode=AutoScaleMode.None;
        BackColor=Color.FromArgb(242,247,246);ClientSize=new Size(578,620);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Txt("乐乐   /   CHATGPT  连接助手",26,13,350,28,10,Teal,true);
        Txt("Windows    2.0",436,13,123,28,9,Muted,false);
        title=Txt("正在检查客户端",24,46,535,42,18,Ink,true);
        summary=Txt("正在读取本机连接记录…",27,89,528,50,10,Muted,false);
        string[] names={"桌面客户端","Codex 接口","远程会话","本地服务","本地执行器","近 30 分钟"};
        for(int i=0;i<6;i++){
            var left=Txt("    "+names[i],26,143+36*i,151,35,10,Muted,false);
            fields[i]=Txt("正在检查…",177,143+36*i,375,35,10,Ink,true);
            left.BackColor=fields[i].BackColor=Color.White;
        }
        auto=new CheckBox{Bounds=new Rectangle(28,370,520,28),Text="允许持续故障时尝试正常重启 ChatGPT",Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold),ForeColor=Ink,Checked=true};
        Controls.Add(auto);
        Txt("重启前倒计时 30 秒，半小时内至多一次。不会自动强制结束进程。",28,397,530,27,9,Muted,false);
        check=Btn("立即检测",26,440,120,true);restart=Btn("手动重启",288,440,130,false);var hide=Btn("收进托盘",427,440,125,false);
        details=Btn("诊断详情",155,440,124,false);details.Click+=delegate{if(!busy)Details();};
        bottom=Txt("仅在运行期间守护。关闭窗口即退出。",27,489,527,60,9,Muted,false);
        group=Txt("正在核对 OpenAI 自动组的测速设置…",27,551,530,30,9,Muted,false);
        plugin=Txt("正在检查额度插件路径…",27,579,530,29,9,Muted,false);
        check.Click+=async delegate{await Scan(true);};
        restart.Click+=delegate{Manual();};
        hide.Click+=delegate{Hide();};
        auto.CheckedChanged+=delegate{deadline=DateTime.MinValue;nextScan=DateTime.MinValue;note=auto.Checked?"已开启自动恢复。":"已暂停自动重启，仍会检测。";};
        tray.Icon=Icon;tray.Text="乐乐 · ChatGPT 连接助手";tray.DoubleClick+=delegate{Restore();};
        var menu=new ContextMenuStrip();menu.Items.Add("查看连接状态",null,delegate{Restore();});
        menu.Items.Add("退出助手",null,delegate{Close();});tray.ContextMenuStrip=menu;tray.Visible=true;
        Resize+=delegate{if(WindowState==FormWindowState.Minimized)Hide();};
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(closing&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();return;}timer.Stop();tray.Visible=false;tray.Dispose();};
        try{attempt=DateTime.FromBinary(long.Parse(File.ReadAllText(stamp)));}catch{}
        timer.Tick+=async delegate{
            if(busy||showing)return;
            var now=DateTime.UtcNow;
            if(deadline!=DateTime.MinValue&&now<deadline)Countdown();
            if(now>=nextScan||follow!=DateTime.MinValue&&now>=follow&&now>=hold||deadline!=DateTime.MinValue&&now>=deadline)await Scan(false);
        };
        Shown+=async delegate{timer.Start();await Scan(true);};
    }
    void Restore(){Show();WindowState=FormWindowState.Normal;Activate();}
    void Notice(string text){if(!IsDisposed)tray.ShowBalloonTip(7000,"ChatGPT 连接助手",text,ToolTipIcon.Info);}
    void SetActions(bool enabled){check.Enabled=restart.Enabled=enabled;details.Enabled=enabled&&lastReport.Length>0;check.Text=enabled?"立即检测":"检测中…";}
    void Row(int i,string value,bool warn){fields[i].Text=value;fields[i].ForeColor=warn?Amber:Ink;}
    void Header(string a,string b,bool warning){title.Text=a;summary.Text=b;title.ForeColor=warning?Amber:Teal;}
    void Countdown(){
        Header("准备正常重启 · "+Math.Max(0,(int)Math.Ceiling((deadline-DateTime.UtcNow).TotalSeconds))+" 秒","接口连续两次返回 401，客户端仍在报错。请保存草稿，取消下方勾选即可停止重启。",true);
    }

    Review review=new Review();
    History history=new History();
    Verify verify=new Verify();
    DateTime follow,hold;
    int failedRounds;
    string lastReport="";
    string Clock(DateTime t){return t.Year<2000?"无":t.ToLocalTime().ToString("HH:mm:ss");}
    string Report(){
        var h=history;var r=review;
        return "ChatGPT 连接助手 2.0   /   "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+
            "\r\n"+title.Text+"\r\n"+summary.Text+"\r\n\r\n"+
            "接口检测   "+Clock(r.when)+"   ·   无登录信息\r\n系统默认    "+Client.Result(r.system)+"\r\n本地 7897    "+Client.Result(r.via)+
            "\r\n\r\n最近 30 分钟   ·   "+(h.valid?"统计日志条目，可能重复":"未读到数据库，以下统计无效")+
            "\r\n403 记录    "+h.denied+" 条，含站点错误页 "+h.html+" 条   /   最后 "+Clock(h.last403)+
            "\r\n会话连接失败    "+h.ws+" 条   /   最后 "+Clock(h.lastWs)+
            "\r\n模型超时    "+h.timeout+" 条   /   最后 "+Clock(h.lastTimeout)+
            "\r\n插件启动失败    "+h.mcp+" 条   /   最新日志 "+Clock(h.latest)+
            "\r\n\r\n远程会话    "+fields[2].Text+"\r\n本地服务    "+fields[3].Text+"\r\n本地执行器    "+fields[4].Text+
            "\r\n\r\n与内置配置基准对照\r\n订阅增强    "+r.source+"\r\n生成配置    "+r.live+"\r\n域名规则    "+r.rules+
            "\r\nTUN 配置    "+(r.tun?"开启":"未确认")+"   /   7897 端口配置    "+(r.port?"一致":"未确认")+
            "\r\n额度插件源目录    "+r.original+"\r\n额度插件缓存    "+r.cached+
            "\r\n\r\n仅做只读诊断。401 表示匿名请求要求认证，不能证明账号或会话正常。403 无法单独判断账号是否被锁。路径有效不代表插件握手成功。";
    }
    void Details(){
        if(lastReport.Length==0)return;
        using(var f=new Form{Text="连接详情 · 只含诊断摘要",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(560,520),BackColor=BackColor,Icon=Icon,MinimizeBox=false}){
            string saved=lastReport;
            var body=new TextBox{Multiline=true,ReadOnly=true,Bounds=new Rectangle(12,12,536,444),Text=saved,BackColor=Color.White,ForeColor=Ink,Font=new Font("Microsoft YaHei UI",10),ScrollBars=ScrollBars.Vertical,Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right};
            var copy=new Button{Text="复制诊断摘要",Bounds=new Rectangle(350,466,198,40),BackColor=Teal,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,Anchor=AnchorStyles.Bottom|AnchorStyles.Right};
            copy.Click+=delegate{try{Clipboard.SetText(saved);copy.Text="已复制";}catch{body.Focus();body.SelectAll();copy.Text="请按 Ctrl + C";}};
            f.Controls.Add(body);f.Controls.Add(copy);f.Shown+=delegate{body.Select(0,0);copy.Focus();};
            showing=true;deadline=DateTime.MinValue;
            try{f.ShowDialog(this);}finally{showing=false;nextScan=DateTime.MinValue;}
        }
    }
    async Task Scan(bool manual) {
        if(busy||showing||IsDisposed)return;
        busy=true;SetActions(false);
        try{
            var now=DateTime.UtcNow;
            using(var proc=Client.Find()){
                int id=proc==null?0:proc.Id;
                if(id!=pid){
                    pid=id;born=id==0?now:proc.StartTime.ToUniversalTime();tail=new Tail();deadline=DateTime.MinValue;
                    verify=new Verify();review=new Review();follow=DateTime.MinValue;
                }
                restart.Text=id==0?"打开 ChatGPT":"手动重启";
                Row(0,id==0?"未检测到此版本客户端":"正在运行",id==0);
                if(id!=0)await Task.Run(()=>tail.Update(born));
                history=await Task.Run(()=>History.Read(History.FileName,DateTime.UtcNow));
                if(IsDisposed)return;
                var s=tail.state;
                bool fault=s.All.Any(x=>x.Fresh(now));
                bool repeat=follow!=DateTime.MinValue&&now>=follow;
                if(history.limit.AddMinutes(5)>hold)hold=history.limit.AddMinutes(5);
                bool checkNow=manual||review.when==DateTime.MinValue||repeat||deadline!=DateTime.MinValue&&now>=deadline||
                    ((fault||history.Alarms(now))&&(now-review.when).TotalSeconds>=60);
                if(now<hold)follow=hold;
                if(checkNow&&now>=hold){
                    Row(1,"正在检查系统和本地代理…",false);
                    var r=await Task.Run(()=>Review.Inspect());
                    if(IsDisposed)return;
                    var a=Task.Run(()=>Client.Probe(false));
                    var b=Task.Run(()=>r.port?Client.Probe(true):-5);
                    await Task.WhenAll(a,b);
                    r.system=a.Result;r.via=b.Result;r.when=DateTime.UtcNow;review=r;
                    if(r.system==429||r.via==429)hold=r.when.AddMinutes(5);
                    if(id!=0)await Task.Run(()=>tail.Update(born));
                    history=await Task.Run(()=>History.Read(History.FileName,DateTime.UtcNow));
                    if(IsDisposed)return;
                    now=DateTime.UtcNow;
                    if(proc!=null&&proc.HasExited){deadline=DateTime.MinValue;Header("客户端状态变化","稍后重新检测。",false);return;}
                    fault=s.All.Any(x=>x.Fresh(now));
                    verify.Record(now,r,history);
                    if(repeat)follow=DateTime.MinValue;
                    if(!r.Good){
                        failedRounds=manual?1:Math.Min(4,failedRounds+1);
                        follow=id!=0?now.AddSeconds(Math.Min(300,60*(1<<(failedRounds-1)))):DateTime.MinValue;
                        if(failedRounds==2&&!Visible)Notice("接口连续两次未通过，已暂停重启。双击托盘图标查看详情。");
                    }else{
                        failedRounds=0;
                        if(manual||verify.passes==1)follow=now.AddSeconds(60);
                    }
                    if(now<hold)follow=hold;
                }
                if(IsDisposed)return;
                if(history.Recent(now)||history.last403>=verify.first&&verify.passes!=0||!history.valid||history.stale)verify.passes=0;
                var cfg=review;
                Row(1,"系统 "+Short(cfg.system)+"    /    代理 "+Short(cfg.via)+"    ·    "+Clock(cfg.when),!cfg.Good);
                var list=new[]{s.remote,s.local,s.worker};
                for(int i=0;i<3;i++)Row(i+2,id==0?"等待启动":list[i].Label(now),list[i].Fresh(now));
                Row(5,history.Summary(),history.Alarms(now)||!history.valid||history.stale);
                group.Text="OpenAI 自动组    ·    "+cfg.routing+"      /      "+cfg.rules;
                group.ForeColor=cfg.ready?Muted:Amber;
                plugin.Text="GPT 娘    ·    源目录 "+cfg.original+"    /    缓存 "+cfg.cached;
                plugin.ForeColor=cfg.cached=="路径有效"&&(cfg.original=="路径有效"||cfg.original=="未配置")?Muted:Amber;
                bool ready=auto.Checked&&id!=0&&tail.readable&&cfg.ready&&cfg.Good&&history.valid&&!history.stale&&!history.Alarms(now)&&now>=hold&&
                    s.Eligible(now,verify.passes,attempt,born>started?born:started)&&proc.MainWindowHandle!=IntPtr.Zero;
                if(!ready)deadline=DateTime.MinValue;
                if(now<hold)Header("请求受到限制","暂停检测和自动重启，"+Clock(hold)+" 后再试。",true);
                else if(cfg.system==403||cfg.via==403)Header("接口请求被拒绝","收到 403，暂停自动重启。请查看详情中的两路结果和最近日志。单凭这个状态无法判断账号是否被锁。",true);
                else if(!cfg.Good)Header(cfg.system==401||cfg.via==401?"两条路径的结果不同":"接口连接未通过","系统："+Client.Result(cfg.system)+"。本地代理："+Client.Result(cfg.via)+"。请检查 Clash 运行状态及 TUN，暂不重启。",true);
                else if(history.Recent(now)||s.Denied(now))Header("近期仍有请求被拒绝","匿名探测已返回 401，客户端近期有拒绝或服务错误。请稍后重试原消息，暂不重启。",true);
                else if(!cfg.ready)Header("配置与内置基准有差异",cfg.source=="一致"&&cfg.live!="一致"?"订阅增强与基准一致，生成配置不同。请核对当前订阅是否已重新激活。":"查看详情确认测速设置及规则。订阅可能已更新，助手不会覆盖配置。",true);
                else if(id==0)Header("等待 ChatGPT 启动","可点击下方按钮打开桌面端。主动退出后不会擅自启动。",false);
                else if(!history.valid||history.stale||!tail.readable)Header("连接记录不足","未获取完整近期日志。保留手动重启，暂停自动重启。",true);
                else if(ready){
                    if(deadline==DateTime.MinValue){deadline=now.AddSeconds(30);Restore();Notice("连接持续异常，30 秒后尝试正常重启。取消勾选可停止。");}
                    if(now>=deadline){deadline=DateTime.MinValue;await Reopen(proc,false);return;}
                    Countdown();
                }
                else if(history.Alarms(now)||fault)Header(s.policy.Fresh(now)?"锁定模式检查异常":"等待客户端重连",!auto.Checked?"已暂停自动重启。":(now-attempt).TotalMinutes<30?"处于重启冷却期，继续观察。":(now-s.lastTask).TotalMinutes<5?"刚检测到任务启动，暂缓重启。":"匿名探测通过，仍有近期报错。请先重试消息，助手会继续检查。",true);
                else if(list.Any(x=>x.Failed))Header("等待新的连接记录","旧异常已过期，目前没有新记录确认恢复。若仍提示无法连接，可手动重启。",false);
                else if(verify.passes>=2)Header("上次两轮接口检查通过","两次检测间隔至少 60 秒，期间未发现新增的相关 403。若窗口仍有旧提示，请先重试消息。",false);
                else Header("接口已响应","匿名探测得到预期的 401。会话与本地工具的实际连接情况请看下方记录。",false);
                string due=follow>now?"   ·   "+Clock(follow)+" 复查":"";
                bottom.Text=(note==""?"关闭窗口即退出。详情可复制诊断摘要，不含原始日志。":note)+"\n最近检查  "+DateTime.Now.ToString("HH:mm:ss")+due+"   ·   "+(auto.Checked?"守护中":"仅检测");
                lastReport=Report();
            }
        }catch{deadline=DateTime.MinValue;if(!IsDisposed)Header("本轮检测未完成","无法读取进程或日志，暂不重启。稍后将重新检查。",true);}
        finally{busy=false;nextScan=DateTime.UtcNow.AddSeconds(15);if(!IsDisposed)SetActions(true);}
    }
    string Short(int n){return n>0?n.ToString():Client.Result(n);}
    async void Manual(){
        if(busy||showing)return;
        showing=true;deadline=DateTime.MinValue;
        try{
            using(var p=Client.Find()){
                if(p==null){Client.Launch();note="已请求系统启动 ChatGPT。";return;}
                if(MessageBox.Show(this,"请先保存草稿。重启会中断正在运行的任务。若正常关闭失败，将另行询问是否强制结束主进程。","现在重启 ChatGPT？",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.OK)await Reopen(p,true);
            }
        }catch{note="无法操作客户端，请从开始菜单打开 ChatGPT。";}
        finally{showing=false;nextScan=DateTime.MinValue;}
    }
    async Task Reopen(Process p,bool manual){
        if(!Client.Match(p))return;
        closing=true;auto.Enabled=false;SetActions(false);
        try {
            attempt=DateTime.UtcNow;
            try{Directory.CreateDirectory(Path.GetDirectoryName(stamp));File.WriteAllText(stamp,attempt.ToBinary().ToString());}catch{}
            Header("正在请求退出 ChatGPT","等待正常关闭，随后会重新打开。",false);
            bool sent=p.CloseMainWindow();
            if(sent)await Task.Run(()=>p.WaitForExit(10000));
            if(!p.HasExited&&manual&&Client.Match(p)&&MessageBox.Show(this,"客户端仍在后台。强制结束可能丢失未保存的内容、打断本地任务。要强制结束 ChatGPT 主进程并重新打开吗？","正常退出未完成",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                p.Kill();await Task.Run(()=>p.WaitForExit(6000));
            }
            if(p.HasExited){
                await Task.Delay(1200);Client.Launch();
                note="已请求重新启动，等待新日志确认连接。";
            }else{
                if(sent)Client.Launch();
                note="客户端仍在运行，未强制结束。若仍离线，可选“手动重启”。";
            }
            Header("等待重新检测",note,false);Notice(note);
        }catch{note="重启未完成，请从开始菜单打开 ChatGPT。";Header("操作未完成",note,true);Notice(note);}
        finally{closing=false;auto.Enabled=true;SetActions(true);}
    }
    [STAThread]static void Main(){
        bool first;
        using(var mutex=new Mutex(true,@"Local\LeleConnectionGuardV1",out first)){
            if(!first){MessageBox.Show("助手已运行，双击任务栏右下角的绿色闪电图标即可打开。","乐乐 · 连接助手");return;}
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Guard());
        }
    }
}
}
