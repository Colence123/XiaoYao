using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Principal;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using static Checks;

static class AgentChecks {
    sealed class Fixture:HttpMessageHandler{
        public string Url,Auth,Payload;
        public HttpStatusCode Code=HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct){
            Url=r.Method+" "+r.RequestUri.AbsoluteUri;Auth=r.Headers.Authorization.ToString();
            Payload=r.Content==null?"":await r.Content.ReadAsStringAsync();
            return new HttpResponseMessage(Code){Content=new StringContent("{\"internal\":\"hidden\",\"choices\":[{\"message\":{\"content\":\"demo\"}}]}")};
        }
    }
    public static void Run(string dir) {
        string fake=Generator.Make(32,false);
        var audit=new AgentAudit(Path.Combine(dir,"events.bin"));
        int sends=0;
        var broker=new AgentBroker(audit,(grant,prompt,stop)=>{
            Interlocked.Increment(ref sends);
            if(prompt=="error") throw new Exception(fake);
            return Task.FromResult(prompt=="echo"?"echo "+fake:"OK");
        });
        var a=broker.Join("Codex",false);
        var b=broker.Join("Codex",false);
        Assert(a.Code!=b.Code&&broker.Status(a).IndexOf(fake)<0,"distinct pairing and no secret metadata");
        Assert(broker.Use(a,"unknown","verify","")=="DENIED"&&sends==0,"default deny");
        var one=broker.Allow(a,0,"a",fake,0,0,"");
        Assert(broker.Use(b,one.Id,"verify","")=="DENIED"&&sends==0,"same label different connection denied");
        Assert(broker.Use(a,one.Id,"chat","x")=="DENIED"&&sends==0,"action mismatch denied");
        Parallel.For(0,8,i=>broker.Use(a,one.Id,"verify",""));
        Assert(sends==1,"one use atomic consumption");
        var timed=broker.Allow(a,0,"a",fake,1,15,"");
        timed.Until=DateTime.UtcNow.AddSeconds(-1);
        Assert(broker.Use(a,timed.Id,"verify","")=="DENIED"&&sends==1,"expired denied");
        var chat=broker.Allow(a,1,"b",fake,2,-1,"gpt-4o-mini");
        Assert(broker.Use(a,chat.Id,"chat","echo")=="BLOCKED","echo filtered");
        Assert(broker.Use(a,chat.Id,"chat","error")=="FAILED","exception masked");
        broker.Revoke(chat);
        Assert(broker.Use(a,chat.Id,"chat","hi")=="DENIED","manual revoke");
        bool denied=false;
        try{broker.Allow(a,2,"c",fake,3,0,"test");}catch(Notice){denied=true;}
        Assert(denied,"same account configuration denied");
        Assert(!AgentBroker.ValidParameter(3,"../bad")&&!AgentBroker.ValidParameter(2,"https://example.org"),"template and target restricted");
        broker.Dispose();
        var read=new AgentAudit(Path.Combine(dir,"events.bin"));
        Assert(read.Lines.Length>5&&!read.Lines.Any(line=>line.Contains(fake)||line.Contains("echo")),"DPAPI audit reload without secret or prompt");
        Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir,"events.bin"))).Contains("Codex"),"audit encrypted at rest");
        PipeRoundtrip(dir,fake);
        var text=AgentOperation.Extract("{\"internal\":\"hidden\",\"choices\":[{\"message\":{\"content\":\"result\"}}]}");
        Assert(text=="TEXT result","provider response allowlist");
        var http=new Fixture();
        var action=new Grant{Op=2,Parameter="test-model",Secret=fake};
        var response=AgentOperation.Send(action,"hi",CancellationToken.None,http).GetAwaiter().GetResult();
        Assert(http.Url=="POST https://api.openai.com/v1/chat/completions" && http.Auth=="Bearer "+fake&&
            !http.Payload.Contains(fake)&&Wire.Parse(http.Payload)["model"].ToString()=="test-model"&&response=="TEXT demo","fixed outbound destination, credential only in authorization header");
        bool stream;
        string prompt=AgentBroker.Normalize(Wire.Json(new{model="test-model",messages=new[]{new{role="user",content="hi"}},max_tokens=20000}),"test-model",out stream);
        foreach(int op in new[]{6,7}){
            action.Op=op;http=new Fixture();
            response=AgentOperation.Send(action,prompt,CancellationToken.None,http).GetAwaiter().GetResult();
            var body=Wire.Parse(http.Payload);
            Assert(http.Url=="POST "+AgentBroker.Targets[op==6?2:5]&&http.Auth=="Bearer "+fake&&!http.Payload.Contains(fake)&&
                (int)body[op==6?"max_completion_tokens":"max_tokens"]==1024&&body["model"].ToString()=="test-model"&&
                response=="TEXT demo","proxy pinned upstream and output cap "+op);
        }
        action.Op=0;http=new Fixture{Code=HttpStatusCode.Redirect};
        response=AgentOperation.Send(action,"",CancellationToken.None,http).GetAwaiter().GetResult();
        Assert(http.Url=="GET https://api.github.com/user"&&response=="FAILED","redirect is not authentication success");
        using(var blocked=new AgentBroker(new AgentAudit(Path.Combine(dir,"inflight.bin")),async(g,p,token)=>{
            await Task.Delay(10000,token);return "OK";
        })){
            var peer=blocked.Join("Other",false);
            var grant=blocked.Allow(peer,1,"a",fake,4,15,"");
            var run=Task.Run(()=>blocked.Use(peer,grant.Id,"verify",""));
            Assert(SpinWait.SpinUntil(()=>grant.Running,2000),"in-flight request started");
            blocked.Dispose();
            Assert(run.Wait(2000)&&run.Result=="CANCELLED"&&grant.Secret==null,"emergency stop cancels in-flight request");
        }
        ReleaseClient(dir,fake);
        ConfigTests(dir,fake);
    }
    static void ConfigTests(string dir,string fake){
        string path=Path.Combine(dir,"test.env");
        var log=new AgentAudit(Path.Combine(dir,"config.bin"));
        int count=0;
        using(var broker=new AgentBroker(log,(g,p,c)=>{
            Interlocked.Increment(ref count);
            return Task.FromResult(p.Contains("echo")?"TEXT "+fake:"TEXT demo");
        })){
            var a=broker.Join("Codex",false);
            var b=broker.Join("Other",false);
            var g=broker.AllowFile(a,0,"test",fake,6,15,"test-model",path,2);
            Assert(!File.Exists(path)&&broker.Use(b,g.Id,"configure","")=="DENIED","file waits for paired owner");
            Assert(broker.Use(a,g.Id,"configure","")=="OK"&&broker.Use(a,g.Id,"configure","")=="DENIED","one configuration only");
            string data=File.ReadAllText(path);
            var env=File.ReadAllLines(path).ToDictionary(x=>x.Split('=')[0],x=>x.Substring(x.IndexOf('=')+1));
            string url=env["OPENAI_BASE_URL"],token=env["OPENAI_API_KEY"];
            Assert(env.Count==3&&env["OPENAI_MODEL"]=="test-model"&&url.StartsWith("http://127.0.0.1:")&&
                token.Length>=40&&!data.Contains(fake)&&!broker.Status(a).Contains(token),"proxy config contains only scoped values");
            string Post(string key,string model,string text,bool stream=false){
                using(var http=new HttpClient(new HttpClientHandler{UseProxy=false})){
                    http.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",key);
                    var body=Wire.Json(new{model,stream,messages=new[]{new{role="user",content=text}}});
                    var r=http.PostAsync(url+"/chat/completions",new StringContent(body,Encoding.UTF8,"application/json")).GetAwaiter().GetResult();
                    return (int)r.StatusCode+" "+r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                }
            }
            Assert(Post(token+"x","test-model","hi").StartsWith("401")&&Post(token,"wrong","hi").StartsWith("400")&&count==0,"invalid proxy key and model refused");
            Assert(Post(token,"test-model","hello").StartsWith("200 ")&&count==1,"real loopback chat request");
            var blocked=Post(token,"test-model","echo");
            Assert(!blocked.Contains(fake)&&blocked.StartsWith("502")&&count==2,"echo blocked and counts toward quota");
            Assert(Post(token,"test-model","hi").StartsWith("401")&&count==2,"quota enforced");
            var plain=broker.AllowFile(a,0,"test",fake,8,0,"GH_TOKEN",path,0);
            Assert(broker.Use(a,plain.Id,"configure","")=="FAILED"&&File.ReadAllText(path)==data,"existing config never overwritten");
            Assert(!log.Lines.Any(l=>l.Contains(fake)||l.Contains(token)||l.Contains(path)),"audit omits secrets, paths and access tokens");
            foreach(string stop in new[]{"revoke","expire","disconnect"}){
                var file=Path.Combine(dir,stop+".env");
                var holder=broker.Join("Codex",false);
                var session=broker.AllowFile(holder,0,"test",fake,7,15,"test-model",file,5);
                Assert(broker.Use(holder,session.Id,"configure","")=="OK","proxy published before "+stop);
                var code=File.ReadAllLines(file)[1].Split('=')[1];
                var sse=Post(code,"test-model","multi",true);
                Assert(sse.StartsWith("200 data: ")&&sse.Contains("demo")&&sse.Contains("[DONE]")&&session.Remaining==4,"bounded SSE response");
                if(stop=="revoke")broker.Revoke(session);
                if(stop=="expire"){session.Until=DateTime.UtcNow.AddSeconds(-1);broker.Sweep();}
                if(stop=="disconnect")broker.Drop(holder);
                Assert(session.Secret==null&&Post(code,"test-model","retry").StartsWith("401"),"code invalid after "+stop);
            }
            bool denied=false;
            try{broker.AllowFile(a,0,"test",fake,8,15,"GH_TOKEN",path,0);}catch(Notice){denied=true;}
            Assert(denied&&!AgentBroker.ValidParameter(8,"GH_TOKEN\nEXTRA")&&!LocalConfig.Valid(path+".txt")&&
                !LocalConfig.Valid(@"\\localhost\other\test.env"),"deny long-lived plaintext, injected names and unsafe paths");
            denied=false;
            try{bool stream;AgentBroker.Normalize(Wire.Json(new{model="test-model",url="https://example.org",messages=new[]{new{role="user",content="hi"}}}),"test-model",out stream);}
            catch(FormatException){denied=true;}
            Assert(denied,"no arbitrary upstream override");
            var solo=broker.AllowFile(a,0,"test",fake,6,0,"test-model",Path.Combine(dir,"once.env"),1);
            Assert(broker.Use(a,solo.Id,"configure","")=="OK","single call proxy issued");
            var single=File.ReadAllLines(solo.FileTarget)[1].Split('=')[1];
            int before=count;
            Parallel.For(0,4,i=>Post(single,"test-model","parallel"));
            Assert(count==before+1&&solo.Secret==null,"one use atomic across HTTP clients");
        }
    }
    static void ReleaseClient(string dir,string fake) {
        string exe=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\..\小钥.exe"));
        var sid=WindowsIdentity.GetCurrent().User;
        using(var broker=new AgentBroker(new AgentAudit(Path.Combine(dir,"mcp.bin")),(g,p,c)=>Task.FromResult("OK"))){
            broker.Start(sid);
            var start=new ProcessStartInfo(exe,"--mcp Codex "+sid.Value){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
                RedirectStandardError=true,StandardOutputEncoding=new UTF8Encoding(false)
            };
            using(var child=Process.Start(start)){
                int id=0;
                string Request(string method,object param){
                    string json=Wire.Json(new{jsonrpc="2.0",id=++id,method,@params=param});
                    var bytes=Encoding.UTF8.GetBytes(json+"\n");
                    child.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
                    child.StandardInput.BaseStream.Flush();
                    var pending=child.StandardOutput.ReadLineAsync();
                    if(!pending.Wait(8000)||pending.Result==null)throw new Exception("MCP response missing");
                    var parsed=Wire.Parse(pending.Result);
                    if((int)parsed["id"]!=id||parsed["jsonrpc"].ToString()!="2.0"||pending.Result.Contains(fake))throw new Exception("invalid frame");
                    return pending.Result;
                }
                string Tool(string name,object arguments)=>Request("tools/call",new{name,arguments});
                try{
                    Assert(Request("initialize",new{protocolVersion="2025-11-25"}).Contains("2025-11-25"),"release MCP stdio startup");
                    var list=Request("tools/list",new{});
                    Assert(new[]{"connect","status","verify","chat","configure"}.All(t=>list.Contains("vault_"+t))&&!list.Contains("get_secret"),"five scoped tools");
                    var result=Tool("vault_connect",new{});
                    var peer=broker.Peers.Single();
                    Assert(result.Contains(peer.Code),"release MCP Windows pipe pairing");
                    var g=broker.Allow(peer,1,"sample",fake,0,0,"");
                    Assert(Tool("vault_status",new{}).Contains(g.Id),"approved handle discoverable");
                    Assert(Tool("vault_verify",new{grant=g.Id,url="https://example.org"}).Contains("-32602"),"no target override");
                    Assert(Tool("vault_verify",new{grant=g.Id}).Contains("\"OK\""),"release MCP approved request");
                    Assert(Tool("vault_verify",new{grant=g.Id}).Contains("DENIED"),"consumed grant refused");
                    var target=Path.Combine(dir,"compat.env");
                    var write=broker.AllowFile(peer,0,"sample",fake,8,0,"GH_TOKEN",target,0);
                    Assert(Tool("vault_configure",new{grant=write.Id,path=target}).Contains("-32602")&&!File.Exists(target),"MCP cannot choose file");
                    Assert(Tool("vault_configure",new{grant=write.Id}).Contains("\"OK\"")&&File.ReadAllText(target)=="GH_TOKEN="+fake+"\n","release MCP compatibility write and exact readback");
                    Assert(Tool("vault_configure",new{grant=write.Id}).Contains("DENIED"),"plaintext authorization consumed");
                    var proxy=broker.AllowFile(peer,0,"sample",fake,7,15,"test-model",Path.Combine(dir,"sdk.env"),5);
                    var frame=Tool("vault_configure",new{grant=proxy.Id});
                    var access=File.ReadAllLines(proxy.FileTarget)[1].Split('=')[1];
                    string status=Tool("vault_status",new{});
                    Assert(frame.Contains("\"OK\"")&&!frame.Contains(access)&&status.Contains("active")&&!status.Contains(access)&&
                        !status.Contains(proxy.FileTarget),"release MCP proxy write returns no secret, access code or file path");
                    broker.Dispose();
                    Assert(Tool("vault_status",new{}).Contains("DISCONNECTED"),"revocation visible to release client");
                    child.StandardInput.Close();
                    Assert(child.WaitForExit(3500)&&child.ExitCode==0&&child.StandardError.ReadToEnd()=="","clean stdio exit");
                }finally{if(!child.HasExited)child.Kill();}
            }
        }
    }
    static void PipeRoundtrip(string dir,string fake) {
        string name="XiaoYao-test-"+Guid.NewGuid().ToString("N");
        var sid=WindowsIdentity.GetCurrent().User;
        using(var broker=new AgentBroker(new AgentAudit(Path.Combine(dir,"pipe.bin")),(g,p,c)=>Task.FromResult("OK")))
        using(var client=new AgentClient("Hermes",sid,name)) {
            broker.Start(sid,name);
            string connected=client.Call("connect","","");
            Assert(connected.StartsWith("PAIR "), "native pipe connected");
            var peer=broker.Peers.Single();
            Assert(connected.Contains(peer.Code)&&!peer.Isolated,"Windows peer and pairing match");
            var rule=broker.Allow(peer,0,"a",fake,0,15,"");
            string status=client.Call("status","","");
            Assert(status.Contains(rule.Id)&&!status.Contains(fake),"only grant handles returned");
            Assert(client.Call("verify",rule.Id,"")=="OK","granted pipe call");
            broker.Dispose();
            Assert(client.Call("verify",rule.Id,"")!="OK","emergency disconnect");
        }
    }
}
