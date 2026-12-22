using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Lele {
class Channel {
    internal DateTime ok, bad, blocked;
    internal string error = "";
    readonly List<DateTime> recent=new List<DateTime>();
    internal bool Failed {get{return bad>ok;}}
    internal void Up(DateTime t) {
        if(t>ok) { ok=t; recent.RemoveAll(x=>x<=ok); }
    }
    internal void Down(DateTime t,string reason) {
        if(t<=ok)return;
        if(reason=="401"||reason=="403"||reason=="429"||reason=="服务端错误") if(t>blocked)blocked=t;
        if(t>bad){bad=t;error=reason;}
        if(!recent.Any(x=>Math.Abs((x-t).TotalSeconds)<3))recent.Add(t);
        recent.RemoveAll(x=>x<bad.AddMinutes(-6));
    }
    internal bool Fresh(DateTime now){return Failed && bad>=now.AddSeconds(-100)&&bad<=now.AddSeconds(5);}
    internal bool Stuck(DateTime now) {
        return Fresh(now)&&recent.Count>=3&&(bad-recent.Min()).TotalSeconds>=90;
    }
    internal string Label(DateTime now) {
        if(Failed)return (Fresh(now)?"异常 · ":"上次异常 · ")+error+"   "+Time(bad);
        return ok==DateTime.MinValue?"暂时没有连接记录":"上次连通   "+Time(ok);
    }
    static string Time(DateTime t){return t.ToLocalTime().ToString(t.ToLocalTime().Date==DateTime.Today?"HH:mm:ss":"MM-dd HH:mm");}
}
class Signals {
    internal Channel remote=new Channel(), local=new Channel(), worker=new Channel(), policy=new Channel();
    internal DateTime lastTask;
    internal Channel[] All {get{return new[]{remote,local,worker,policy};}}
    internal void Read(string s) {
        if(s.Length<26 || s[23]!='Z')return;
        bool app=s.Contains("[AppServerConnection]"),exec=s.Contains("[tpp-local-executor]");
        bool locked=s.IndexOf("lockdown",StringComparison.OrdinalIgnoreCase)>=0 ||s.Contains("锁定模式")||s.Contains("lock_down_mode");
        if(!app&&!exec&&!locked&&!s.Contains("turn-start config"))return;
        DateTime t;
        if(!DateTime.TryParseExact(s.Substring(0,24),"yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out t)||t>DateTime.UtcNow.AddSeconds(5))return;
        if(s.Contains("turn-start config")||s.Contains("method=turn/start ")) {if(t>lastTask)lastTask=t;return;}
        if(app&&s.Contains("app_server_connection.state_changed")&&!s.Contains("cause=stop_process")){
            Channel c=s.Contains(" hostId=local ")?local:s.Contains(" hostId=durable ")?remote:null;
            if(c!=null){
                if(s.Contains(" next=connected "))c.Up(t);
                else if(s.Contains(" next=error ")||s.Contains(" next=disconnected "))c.Down(t,Reason(s));
            }
        }
        if(app&&s.Contains("app_server_connection.websocket_error ")&&s.Contains("hostKind=durable"))remote.Down(t,Reason(s));
        if(exec&&s.Contains("Local Work executor connected to rendezvous"))worker.Up(t);
        if(exec&&s.Contains("Local Work executor rendezvous unavailable"))worker.Down(t,Reason(s));
        if(locked && (s.Contains(" warning ")||s.Contains(" error ")) && (s.IndexOf("fail",StringComparison.OrdinalIgnoreCase)>=0||s.Contains("无法检查")))policy.Down(t,Reason(s));
        if(locked&&s.Contains("lockdown_mode_check_succeeded"))policy.Up(t);
    }
    static string Reason(string s){
        foreach(string code in new[]{"403","401","429"})if(s.Contains("response: "+code)||s.Contains("httpStatus="+code)||s.Contains("status="+code)||s.Contains("HTTP "+code))return code;
        if(s.Contains("response: 5")||s.Contains("httpStatus=5"))return "服务端错误";
        if(s.Contains("ECONNRESET")||s.Contains("TLS connection"))return "连接中断";
        if(s.Contains("TIMED_OUT")||s.Contains("timeout"))return "超时";
        return "连接失败";
    }
    internal bool Denied(DateTime now){return All.Any(c=>c.Failed&&c.blocked>c.ok&&c.blocked>now.AddMinutes(-4));}
    internal bool Eligible(DateTime now, int passes, DateTime lastTry, DateTime started) {
        return passes>=2 && (now-lastTry).TotalMinutes>=30 && (now-started).TotalSeconds>=90 &&
            (now-lastTask).TotalMinutes>=5 && !Denied(now) && All.Any(c=>c.Stuck(now)&&c.bad>=started);
    }
}
class Tail {
    internal const string Family="OpenAI.Codex_2p2nqsd0c76g0";
    static readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@"AppData\Local\Packages",Family,@"LocalCache\Local\Codex\Logs");
    class Offset {internal long pos;internal string fragment="";}
    readonly Dictionary<string,Offset> files=new Dictionary<string,Offset>();
    internal Signals state=new Signals();
    internal bool readable;
    internal void Update(DateTime started) {
        readable=false;
        var now=DateTime.UtcNow;
        foreach(var date in new[]{now.AddDays(-1),now,DateTime.Now}.Select(d=>d.ToString("yyyy/MM/dd",CultureInfo.InvariantCulture)).Distinct()) {
            var dir=Path.Combine(root,date.Replace('/','\\'));
            if(!Directory.Exists(dir))continue;
            foreach(var file in new DirectoryInfo(dir).GetFiles("codex-desktop-*.log").Where(f=>f.Length>0&&f.LastWriteTimeUtc>=started.AddSeconds(-8)).OrderByDescending(f=>f.LastWriteTimeUtc).Take(10)) {
                try {
                    Offset item;
                    if(!files.TryGetValue(file.FullName,out item)) files[file.FullName]=item=new Offset();
                    using(var f=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                        if(item.pos>f.Length){item.pos=0;item.fragment="";}
                        if(f.Length-item.pos>4*1024*1024){item.pos=f.Length-4*1024*1024;item.fragment="";}
                        f.Position=item.pos;
                        readable=true;if(f.Position==f.Length)continue;
                        using(var sr=new StreamReader(f,Encoding.UTF8)){
                            var lines=(item.fragment+sr.ReadToEnd()).Split('\n');
                            item.pos=f.Position;
                            item.fragment=lines[lines.Length-1];if(item.fragment.Length>16384)item.fragment="";
                            for(int j=0;j<lines.Length-1;j++)state.Read(lines[j]);
                        }
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
static class Client {
    internal static int Probe(bool via) {
        try {
            var r=(HttpWebRequest)WebRequest.Create(Review.Address);
            if(via)r.Proxy=new WebProxy("http://127.0.0.1:7897",false);
            r.Method="GET";r.AllowAutoRedirect=false;r.UseDefaultCredentials=false;r.Credentials=null;
            r.CookieContainer=null;r.Timeout=12000;r.ReadWriteTimeout=12000;r.KeepAlive=false;r.UserAgent="LeleConnectionCheck/2.0";
            using(var resp=(HttpWebResponse)r.GetResponse())return (int)resp.StatusCode;
        }catch(WebException e){
            using(var resp=e.Response as HttpWebResponse) {
                if(resp!=null)return (int)resp.StatusCode;
                switch(e.Status){
                    case WebExceptionStatus.NameResolutionFailure:return -2;
                    case WebExceptionStatus.Timeout:return -3;
                    case WebExceptionStatus.SecureChannelFailure:case WebExceptionStatus.TrustFailure:return -4;
                    default:return -1;
                }
            }
        }catch{return -1;}
    }
    internal static string Result(int code) {
        switch(code) {
            case 0:return "未检测";
            case -5:return "端口已变，跳过检测";
            case 401:return "401 · 到达认证环节";
            case 403:return "403 · 请求被拒绝";
            case 429:return "429 · 请求过多，稍后重试";
            case -2:return "域名解析失败";
            case -3:return "请求超时";
            case -4:return "安全连接失败";
            case -1:return "未能连接接口";
            default:return "HTTP "+code+" · 与预期不符";
        }
    }
    internal static bool Match(Process p) {
        try {
            string path=p.MainModule.FileName;
            int session; using(var self=Process.GetCurrentProcess())session=self.SessionId;
            return p.SessionId==session &&
            Regex.IsMatch(path,@"^[A-Z]:\\Program Files\\WindowsApps\\OpenAI\.Codex_[0-9.]+_(x64|arm64|x86)__2p2nqsd0c76g0\\app\\ChatGPT\.exe$",RegexOptions.IgnoreCase);
        } catch{return false;}
    }
    internal static Process Find() {
        Process result=null;
        foreach(var p in Process.GetProcessesByName("ChatGPT")){
            try{
                if(Match(p)&&(result==null || p.StartTime<result.StartTime)){if(result!=null)result.Dispose();result=p;continue;}
            }catch{}
            p.Dispose();
        }
        return result;
    }
    internal static void Launch(){
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),@"shell:AppsFolder\"+Tail.Family+"!App"){UseShellExecute=true});
    }
}
}
