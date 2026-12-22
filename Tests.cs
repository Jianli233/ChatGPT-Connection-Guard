using System;
using System.Linq;
using System.IO;
using System.Globalization;
namespace Lele {
class Tests{
    static void Ensure(bool c,string name){if(!c)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static string Stamp(DateTime t){return t.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture);}
    static void Main(string[] args){
        if(args.Length != 1)throw new ArgumentException("Pass the path to a fresh SQLite fixture.");
        var now=DateTime.UtcNow.AddSeconds(-2); var old=now.AddMinutes(-10);
        var start=old;
        string ws=" error [AppServerConnection] app_server_connection.websocket_error connectionId=2 errorCode=unknown hostKind=durable message=";
        string up=" info [AppServerConnection] app_server_connection.state_changed initialized=true hostId=durable next=connected pending=0";
        string local=" warning [tpp-local-executor] Local Work executor rendezvous unavailable attempt=1";
        var s=new Signals();
        foreach(int offset in new[]{-120,-60,-2})s.Read(Stamp(now.AddSeconds(offset))+ws+"Unexpected server response: 403");
        Ensure(s.remote.Stuck(now)&&s.Denied(now)&&!s.Eligible(now,2,old.AddHours(-1),start),"403 no restart");
        s.Read(Stamp(now)+up);Ensure(!s.remote.Failed&&!s.Denied(now),"reconnected supersedes denial");
        s.Read(Stamp(now.AddSeconds(-10))+ws+"Unexpected server response: 403");Ensure(!s.remote.Failed,"older logs ignored");
        foreach(int offset in new[]{-120,-60,-2})s.Read(Stamp(now.AddSeconds(offset))+local);
        Ensure(s.Eligible(now,2,old.AddHours(-1),start),"isolated executor failure");
        Ensure(!s.Eligible(now,1,old.AddHours(-1),start),"probe gate");
        Ensure(!s.Eligible(now,2,old,start),"cooldown");
        Ensure(!s.Eligible(now,2,old.AddHours(-1),now.AddSeconds(-60)),"startup gate");
        Ensure(!s.Eligible(now.AddMinutes(3),2,old.AddHours(-1),start),"stale failures");
        s.Read(Stamp(now)+" info [AppServerConnection] response_routed method=turn/start requestId=1");
        Ensure(!s.Eligible(now,2,old.AddHours(-1),start),"recent task gate");
        s.Read(Stamp(now)+" info [tpp-local-executor] Local Work executor connected to rendezvous attempt=1");
        Ensure(!s.worker.Failed,"executor recovered");
        s=new Signals();
        foreach(int offset in new[]{-120,-60,-2})s.Read(Stamp(now.AddSeconds(offset))+ws+"ECONNRESET");
        Ensure(s.Eligible(now,2,old.AddHours(-1),start),"persistent transport failures");
        s.Read(Stamp(now)+" warning [App] failed to check lockdown mode");
        Ensure(s.policy.Fresh(now),"policy check marker");
        foreach(string id in new[]{"401","429","503"}){
            s.Read(Stamp(now)+ws+"Unexpected server response: "+id);
            Ensure(s.Denied(now),"skip "+id);s=new Signals();
        }
        var cfg = new Review { ready = true };
        var rows = new[] {
            "- name: OpenAI 自动", "  type: url-test", "  interval: 60", "  url: " + Review.Address,
            "  expected-status: 401", "  lazy: false", "  tolerance: 50", "  proxies:",
            "  - 🇹🇼 台湾-1", "  - 🇹🇼 台湾-2", "  - 🇹🇼 台湾-3"
        };
        Ensure(Review.Group(rows)=="一致","reference group");
        Ensure(Review.Group(rows.Select(l=>l.Replace("台湾-2","台湾-4")).ToArray())!="一致","member identity mismatch");
        Ensure(Review.Group(rows.Select(l=>l.Replace(Review.Address,"https://chatgpt.com/")).ToArray())!="一致","homepage regression");
        Ensure(Review.Group(rows.Select(l=>l.Replace("expected-status: 401","expected-status: '*'")).ToArray())!="一致","wildcard status");
        Ensure(Review.Source(new[]{"current: abc","- uid: abc","    groups: ../bad","    rules: ok"})==null,"invalid profile path");
        var mock=History.Read(args[0],DateTime.UtcNow);
        Ensure(mock.valid&&!mock.stale&&mock.denied==1&&mock.html==1&&mock.ws==1&&mock.timeout==1&&mock.mcp==1,"fixture aggregate and exclusions");
        Ensure(!History.Read((args[0]+".missing"),now).valid&&!File.Exists((args[0]+".missing")),"read only missing file");
        var verify=new Verify();cfg.via=cfg.system=401;cfg.when=now;
        verify.Record(now,cfg,mock);verify.Record(now.AddSeconds(59),cfg,mock);
        Ensure(verify.passes==1,"full interval required");
        verify.Record(now.AddSeconds(60),cfg,mock);Ensure(verify.passes==2,"two probes");
        cfg.system=403;verify.Record(now.AddSeconds(65),cfg,mock);Ensure(verify.passes==0,"two paths disagree");
        cfg.system=401;verify.Record(now.AddSeconds(70),cfg,mock);mock.last403=now.AddSeconds(75);verify.Record(now.AddSeconds(140),cfg,mock);
        Ensure(verify.passes==0,"new 403 resets verification");
        mock.last403=old;mock.valid=false;verify.Record(now.AddSeconds(190),cfg,mock);Ensure(verify.passes==0,"missing SQL evidence");
    }
}
}
