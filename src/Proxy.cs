using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;

static class LocalConfig {
    public static bool Valid(string path){
        try{
            if(string.IsNullOrEmpty(path)||path.Length>240||!Regex.IsMatch(path,@"\A[A-Za-z]:\\[^:\r\n]+\.env\z",RegexOptions.IgnoreCase)
                ||path!=Path.GetFullPath(path)||new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed)return false;
            if(Regex.IsMatch(Path.GetFileName(path),@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)\s*\.",RegexOptions.IgnoreCase))return false;
            for(var d=new DirectoryInfo(Path.GetDirectoryName(path));d!=null;d=d.Parent)
                if(!d.Exists||(d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            return true;
        }catch{return false;}
    }
    // Never update an existing file. Verify bytes before publishing the completed file.
    public static void Write(string path,string content){
        if(!Valid(path)||File.Exists(path))throw new IOException();
        var acl=new FileSecurity();
        acl.SetAccessRuleProtection(true,false);
        var sid=WindowsIdentity.GetCurrent().User;
        acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,AccessControlType.Allow));
        string temp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
        var bytes=Wire.Utf8.GetBytes(content);
        bool created=false;
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileSystemRights.FullControl,FileShare.None,4096,FileOptions.WriteThrough,acl)){
                created=true;
                var actual=stream.GetAccessControl();
                var rules=actual.GetAccessRules(true,true,typeof(SecurityIdentifier));
                if(!actual.AreAccessRulesProtected||rules.Count!=1||!rules[0].IdentityReference.Equals(sid))throw new UnauthorizedAccessException();
                stream.Write(bytes,0,bytes.Length);stream.Flush(true);stream.Position=0;
                using(var reader=new BinaryReader(stream)){
                    if(stream.Length!=bytes.Length||!reader.ReadBytes(bytes.Length).SequenceEqual(bytes))throw new IOException();
                }
            }
            if(!Valid(path))throw new IOException();
            File.Move(temp,path);created=false;
            if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new IOException();
        }finally{
            Array.Clear(bytes,0,bytes.Length);
            if(created)File.Delete(temp);
        }
    }
}
sealed partial class AgentBroker {
    LocalEndpoint loopback;
    static string Digest(string key){
        using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(Wire.Utf8.GetBytes(key)));
    }
    // Called under sync. A write request is always single use, even if the proxy outlives it.
    string Publish(Grant g){
        bool ok=false;
        try{
            if(g.Proxy){
                if(loopback==null)loopback=new LocalEndpoint(Forward);
                var bytes=new byte[32];
                using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
                string key="xy_"+BitConverter.ToString(bytes).Replace("-","");
                g.AccessHash=Digest(key);
                LocalConfig.Write(g.FileTarget,"OPENAI_BASE_URL=http://"+loopback.Host+"/v1\nOPENAI_API_KEY="+key+"\nOPENAI_MODEL="+g.Parameter+"\n");
            }else if(g.Op==8&&g.Once){
                LocalConfig.Write(g.FileTarget,g.Parameter+"="+g.Secret+"\n");
            }else throw new InvalidOperationException();
            ok=true;
        }catch(Exception){ok=false;}
        if(!ok||!g.Proxy)Remove(g);
        ConfigFailed=!ok;
        ConfigResult=g.Id+" · "+(!ok?"写入失败，请检查文件是否已存在或目录不可写。":g.Proxy?"代理配置已写入。":"已写入明文，撤销不会删除文件。");
        Changed?.Invoke();
        Log((ok?"写入完成   ":"写入失败   ")+g.Summary);
        return ok?"OK":"FAILED";
    }
    string Forward(string key,string json,out string model,out bool stream){
        model=null;stream=false;
        var digest=Digest(key);
        Grant rule;string secret,payload;
        lock(sync){
            if(stopped||Faulted)return "401";
            rule=grants.FirstOrDefault(g=>g.Proxy&&g.Active&&g.AccessHash==digest&&g.Remaining>0);
            if(rule==null)return "401";
            if(rule.Running)return "429";
            model=rule.Parameter;
            try{payload=Normalize(json,model,out stream);}
            catch{Log("请求格式拒绝   "+rule.Summary);return "400";}
            Log("代理调用   "+rule.Summary+"   余 "+(rule.Remaining-1)+" 次");
            rule.Remaining--;rule.Running=true;secret=rule.Secret;
            Changed?.Invoke();
        }
        string result=ExecuteRule(rule,payload,secret);
        if(!result.StartsWith("TEXT ",StringComparison.Ordinal)||result.Contains(key))return "502";
        return result;
    }
    internal static string Normalize(string json,string model,out bool stream){
        var body=Wire.Parse(json);
        stream=false;
        if((string)body["model"]!=model)throw new FormatException();
        if(body.ContainsKey("stream"))stream=(bool)body["stream"];
        int budget=1024;
        foreach(var k in body.Keys){
            switch(k){
                case "messages":case "model":case "stream":break;
                case "max_completion_tokens":case "max_tokens":
                    int cap=(int)body[k];if(cap<1)throw new FormatException();
                    budget=Math.Min(budget,cap);break;
                default:throw new FormatException();
            }
        }
        var messages=(object[])body["messages"];
        if(messages.Length==0||messages.Length>32)throw new FormatException();
        int length=0;
        foreach(Json m in messages){
            var role=(string)m["role"];var content=(string)m["content"];
            if(m.Count!=2||!new[]{"user","system","assistant"}.Contains(role)||string.IsNullOrWhiteSpace(content)
                ||(length+=content.Length)>4000)throw new FormatException();
        }
        return Wire.Json(new{messages,budget});
    }
}

// Single-request HTTP subset. No proxying of headers, URLs or arbitrary provider parameters.
sealed class LocalEndpoint:IDisposable {
    readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
    readonly SemaphoreSlim slots=new SemaphoreSlim(8);
    readonly CancellationTokenSource shutdown=new CancellationTokenSource();
    public delegate string Dispatch(string key,string body,out string model,out bool stream);
    readonly Dispatch forward;
    public readonly string Host;
    public LocalEndpoint(Dispatch dispatch){
        forward=dispatch;
        listener.ExclusiveAddressUse=true;
        listener.Start(8);
        Host=listener.LocalEndpoint.ToString();
        Task.Run(Accept);
    }
    public void Dispose(){shutdown.Cancel();listener.Stop();}
    async Task Accept(){
        while(!shutdown.IsCancellationRequested){
            try{
                var client=await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                if(!slots.Wait(0)){client.Close();continue;}
                _=Task.Run(()=>Serve(client));
            }catch{if(!shutdown.IsCancellationRequested)Dispose();return;}
        }
    }
    void Serve(TcpClient client){
        try{
            using(client)
            using(var timer=new Timer(_=>client.Close(),null,5000,Timeout.Infinite))
            using(shutdown.Token.Register(()=>client.Close()))
            using(var io=client.GetStream()){
                string key,body;
                try{body=Read(io,out key);}
                catch{Reply(io,"400","","application/json");return;}
                timer.Change(42000,Timeout.Infinite);
                string model;bool stream;
                string result=forward(key,body,out model,out stream);
                if(!result.StartsWith("TEXT ")){Reply(io,result,"","application/json");return;}
                string content=result.Substring(5),id="chatcmpl-"+Guid.NewGuid().ToString("N");
                long created=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var message=new{role="assistant",content};
                if(stream){
                    string Chunk(object delta,string finish)=>"data: "+Wire.Json(new{id,@object="chat.completion.chunk",model,created,
                        choices=new[]{new{index=0,delta,finish_reason=finish}}})+"\n\n";
                    Reply(io,"200",Chunk(message,null)+Chunk(new{},"stop")+"data: [DONE]\n\n","text/event-stream");
                }else Reply(io,"200",Wire.Json(new{id,@object="chat.completion",model,created,
                    choices=new[]{new{index=0,message,finish_reason="stop"}}}),"application/json");
            }
        }catch{ /* Disconnected or revoked. */ }
        finally{slots.Release();}
    }
    string Read(NetworkStream io,out string key){
        var header=new StringBuilder();
        int tail=0;
        while(header.Length<8192){
            int c=io.ReadByte();
            if(c<0||c>126||c<32&&c!=13&&c!=10)throw new IOException();
            header.Append((char)c);
            tail=(tail<<8)|c;
            if(tail==0x0d0a0d0a)break;
        }
        if(tail!=0x0d0a0d0a)throw new IOException();
        var lines=header.ToString().Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries);
        if(lines[0]!="POST /v1/chat/completions HTTP/1.1")throw new IOException();
        var fields=lines.Skip(1).Select(l=>l.Split(new[]{':'},2)).ToDictionary(p=>p[0],p=>p[1].Trim(),StringComparer.OrdinalIgnoreCase);
        if(fields.Keys.Any(k=>!Regex.IsMatch(k,@"\A[A-Za-z0-9_-]+\z"))||fields["Host"]!=Host||
            fields.ContainsKey("Origin")||fields.ContainsKey("Transfer-Encoding")||fields.ContainsKey("Content-Encoding")||
            !fields["Content-Type"].Split(';')[0].Trim().Equals("application/json",StringComparison.OrdinalIgnoreCase)||
            !fields["Authorization"].StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase))throw new IOException();
        key=fields["Authorization"].Substring(7);
        int size=int.Parse(fields["Content-Length"],System.Globalization.NumberStyles.None);
        if(size<2||size>32768)throw new IOException();
        if(fields.ContainsKey("Expect")){
            if(!fields["Expect"].Equals("100-continue",StringComparison.OrdinalIgnoreCase))throw new IOException();
            var go=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");io.Write(go,0,go.Length);
        }
        var data=new byte[size];
        for(int offset=0;offset<size;){
            int n=io.Read(data,offset,size-offset);if(n==0)throw new IOException();offset+=n;
        }
        return Wire.Utf8.GetString(data);
    }
    static void Reply(NetworkStream io,string code,string body,string type){
        if(code!="200")body=Wire.Json(new{error=new{message="Request denied or unavailable",code}});
        byte[] bytes=Wire.Utf8.GetBytes(body);
        var head=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+(code=="200"?" OK":" Error")+"\r\nConnection: close\r\nCache-Control: no-store\r\nContent-Type: "+
            type+"; charset=utf-8\r\nContent-Length: "+bytes.Length+"\r\n\r\n");
        io.Write(head,0,head.Length);io.Write(bytes,0,bytes.Length);
    }
}
