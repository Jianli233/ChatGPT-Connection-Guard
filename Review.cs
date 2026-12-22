using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics;
[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace Lele {
internal static class NativeDB {
    const string Lib="winsqlite3.dll";
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int len,out IntPtr stmt, IntPtr tail);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]internal static extern long sqlite3_column_int64(IntPtr stmt,int i);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_close(IntPtr db);
}
class History {
    internal bool valid,stale;
    internal int denied,html,ws,timeout,mcp;
    internal DateTime last403,lastWs,lastTimeout,latest,limit;
    static readonly DateTime epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
    internal static string FileName=Path.Combine(Review.Home,".codex","logs_2.sqlite");
    internal bool Recent(DateTime now){return valid&&last403>now.AddMinutes(-4);}
    internal bool Alarms(DateTime now){return valid&&(Recent(now)||lastWs>now.AddSeconds(-100)||lastTimeout>now.AddSeconds(-100)||limit>now.AddMinutes(-5));}
    internal string Summary(){
        if(!valid)return "日志不可用 · 已暂停自动重启";
        if(stale)return "最近 30 分钟没有新日志";
        return "403 × "+denied+"   ·   连接失败 × "+ws+"   ·   超时 × "+timeout;
    }
    internal static History Read(string path,DateTime now,bool offlineTest=false) {
        var h=new History();IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
        try{
            if(!File.Exists(path))return h;
            long end=(long)(now-epoch).TotalSeconds;
            string sql=@"WITH entries AS (
              SELECT ts,target,feedback_log_body b FROM logs WHERE ts BETWEEN "+(end-1800).ToString(CultureInfo.InvariantCulture)+" AND "+(end+2).ToString(CultureInfo.InvariantCulture)+@" AND level IN ('WARN','ERROR','DEBUG','INFO') AND target IN (
              'codex_models_manager::manager','codex_api::endpoint::responses_websocket','codex_http_client::client','codex_core_plugins::manager','codex_app_server::request_processors::plugins','codex_mcp_startup','codex_core::session::startup_prewarm','codex_core::session::turn')
            ), flags AS (
              SELECT ts,b like '%403 Forbidden%' AS denied,b like '%Unable to load site%' AS html,
                b like '%failed to connect to Responses WebSocket%' AS ws,
                b like '%failed to refresh available models%timed out%' AS slow,
                b like '%MCP server startup failed%gpt-niang-usage%' AS mcp,
                b like '%429 Too Many Requests%' AS throttled
              FROM entries
            )
            SELECT sum(denied),sum(denied AND html),sum(ws),sum(slow),sum(mcp),
              max(CASE WHEN denied THEN ts END),max(CASE WHEN ws THEN ts END),max(CASE WHEN slow THEN ts END),
              max(CASE WHEN throttled THEN ts END),(SELECT max(ts) FROM logs) FROM flags";
            string input=offlineTest?new Uri(Path.GetFullPath(path)).AbsoluteUri+"?immutable=1":path;
            if(NativeDB.sqlite3_open_v2(Encoding.UTF8.GetBytes(input+"\0"),out db,offlineTest?65:1,IntPtr.Zero)!=0)return h;
            if(NativeDB.sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(sql+"\0"),-1,out stmt,IntPtr.Zero)!=0||NativeDB.sqlite3_step(stmt)!=100)return h;
            Func<int,long> get=i=>NativeDB.sqlite3_column_int64(stmt,i);
            h.denied=(int)get(0);h.html=(int)get(1);h.ws=(int)get(2);h.timeout=(int)get(3);h.mcp=(int)get(4);
            h.last403=epoch.AddSeconds(get(5));h.lastWs=epoch.AddSeconds(get(6));h.lastTimeout=epoch.AddSeconds(get(7));h.limit=epoch.AddSeconds(get(8));h.latest=epoch.AddSeconds(get(9));
            h.stale=h.latest<now.AddMinutes(-30)||h.latest>now.AddMinutes(1);h.valid=true;
        }catch{h.valid=false;}
        finally{if(stmt!=IntPtr.Zero)NativeDB.sqlite3_finalize(stmt);if(db!=IntPtr.Zero)NativeDB.sqlite3_close(db);}
        return h;
    }
}
class Review {
    internal static readonly string Home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    internal static readonly string Folder=Path.Combine(Home,@"AppData\Roaming\io.github.clash-verge-rev.clash-verge-rev");
    internal const string Address="https://chatgpt.com/backend-api/codex/models?client_version=0.179.0";
    internal string live="未读取",source="未读取",rules="未读取",cached="未读取",original="未读取";
    internal bool tun,port,ready;
    internal int via,system;
    internal DateTime when;
    internal string routing {get{return !port?"混合端口与基准不同":!tun?"配置中未见 TUN 开启":ready?"测速与规则符合基准":"配置与内置基准有差异";}}
    static string Value(string line){return line.Substring(line.IndexOf(':')+1).Trim().Trim('\'','"');}
    internal static string Group(string[] data){
        bool active=false,members=false;var names=new List<string>();var values=new Dictionary<string,string>();
        foreach(string row in data){
            if(row.StartsWith("- name:")){
                if(active)break;
                active=Value(row)=="OpenAI 自动";continue;
            }
            if(!active||row.Trim().Length==0||row.TrimStart().StartsWith("#"))continue;
            if(!row.StartsWith("  "))break;
            if(members&&row.Trim().StartsWith("- ")){names.Add(row.Trim().Substring(2).Trim().Trim('\'','"'));continue;}
            int idx=row.IndexOf(':');if(idx<0)continue;
            string key=row.Substring(0,idx).Trim();values[key]=Value(row);members=key=="proxies";
        }
        if(!active)return "未找到专用组";
        var diff=new List<string>();
        foreach(var item in new[]{"url="+Address,"type=url-test","interval=60","expected-status=401","lazy=false","tolerance=50"}){
            int cut=item.IndexOf('=');string key=item.Substring(0,cut),val;
            if(!values.TryGetValue(key,out val)||val!=item.Substring(cut+1))diff.Add(key);
        }
        if(names.Count!=3||!Enumerable.Range(1,3).All(i=>names.Contains("🇹🇼 台湾-"+i)))diff.Add("成员名单");
        return diff.Count==0?"一致":string.Join("、",diff)+" 有变化";
    }
    internal static string[] Source(string[] profile) {
        string cur=profile.Where(x=>x.StartsWith("current:")).Select(Value).FirstOrDefault();
        bool active=false;string group=null,rule=null;
        foreach(string row in profile){
            if(row.StartsWith("- uid:"))active=Value(row)==cur;
            if(!active)continue;
            if(row.StartsWith("    groups:"))group=Value(row);
            if(row.StartsWith("    rules:"))rule=Value(row);
        }
        if(new[]{group,rule}.Any(x=>x==null||!Regex.IsMatch(x,"^[a-zA-Z0-9_-]{1,80}$")))return null;
        return new[]{group,rule};
    }
    static bool HasRules(string[] lines){
        return new[]{"openai.com","chatgpt.com","oaistatic.com","oaiusercontent.com"}.All(d=>lines.Any(l=>l.Trim().TrimStart('-',' ').Trim('\'','"')=="DOMAIN-SUFFIX,"+d+",OpenAI 自动"));
    }
    static string PathField(string text,string name){
        var m=Regex.Match(text,"\""+name+"\"\\s*:\\s*\"([^\"]+)\"");
        if(!m.Success)return "";
        return m.Groups[1].Value.Replace(@"\\",@"\").Replace('/','\\');
    }
    internal static string Plugin(string dir){
        try{
            var mcp=PathField(File.ReadAllText(Path.Combine(dir,".mcp.json")),"command");
            string info=File.ReadAllText(Path.Combine(dir,"installation.json"));
            var node=PathField(info,"nodePath");var codex=PathField(info,"codexPath");
            if(!node.Equals(mcp,StringComparison.OrdinalIgnoreCase))return "Node 指向不一致";
            if(!Regex.IsMatch(node,@"^[A-Z]:\\Program Files\\WindowsApps\\OpenAI\.CodexPrimaryRuntime\.[\w.-]+\\dependencies\\node\\bin\\node\.exe$",RegexOptions.IgnoreCase)||!File.Exists(node))return "Node 路径待核对";
            if(!Regex.IsMatch(codex,@"^[A-Z]:\\Program Files\\WindowsApps\\OpenAI\.Codex_[\w.-]+\\app\\resources\\codex\.exe$",RegexOptions.IgnoreCase)||!File.Exists(codex))return "Codex 路径待核对";
            return "路径有效";
        }catch{return "未读取";}
    }
    internal static Review Inspect(){
        var result=new Review();
        try{
            string[] generated=File.ReadAllLines(Path.Combine(Folder,"clash-verge.yaml"));
            result.live=Group(generated);
            result.port=generated.Any(x=>x.TrimEnd()=="mixed-port: 7897");
            result.tun=generated.SkipWhile(x=>x.TrimEnd()!="tun:").Skip(1).TakeWhile(x=>x.StartsWith(" ")).Any(x=>x.Trim()=="enable: true");
            var ids=Source(File.ReadAllLines(Path.Combine(Folder,"profiles.yaml")));
            if(ids!=null){
                result.source=Group(File.ReadAllLines(Path.Combine(Folder,"profiles",ids[0]+".yaml")));
                result.rules=HasRules(generated)&&HasRules(File.ReadAllLines(Path.Combine(Folder,"profiles",ids[1]+".yaml")))?"4 条均存在":"规则有变化";
            }
            result.ready=result.tun&&result.port&&result.live=="一致"&&result.source=="一致"&&result.rules=="4 条均存在";
        }catch{}
        try{
            string parent=Path.Combine(Home,@".codex\plugins\cache\gpt-niang-local\gpt-niang-usage");
            var folder=new DirectoryInfo(parent).GetDirectories().OrderByDescending(d=>File.GetLastWriteTimeUtc(Path.Combine(d.FullName,".mcp.json"))).FirstOrDefault();
            if(folder!=null)result.cached=Plugin(folder.FullName);
        }catch{}
        string pluginDir = Environment.GetEnvironmentVariable("GPT_GUARD_PLUGIN_DIR");
        result.original = string.IsNullOrWhiteSpace(pluginDir) ? "未配置" : Plugin(pluginDir);
        return result;
    }
    internal bool Good{get{return via==401&&system==401;}}
}
class Verify {
    internal int passes;
    internal DateTime at,first;
    internal void Record(DateTime t,Review r,History h){
        if(!r.Good||!r.ready||!h.valid||h.stale||h.Recent(t)||h.limit>t.AddMinutes(-5)||h.last403>=first&&passes!=0){
            passes=0;first=DateTime.MinValue;
        }else if(passes==0||t<at||(t-at).TotalSeconds>180){passes=1;first=t;}
        else if((t-first).TotalSeconds>=60)passes=2;
        at=t;
    }
}
}
