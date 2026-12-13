using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Principal;

sealed class AgentAudit {
    readonly string file;
    readonly object gate=new object();
    string[] lines;
    public string[] Lines {get{lock(gate)return lines.ToArray();}}
    public static string Fingerprint(string id){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-","").Substring(0,16);
    }
    public static AgentAudit ForVault(string vault){
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XiaoYao","audit");
        return new AgentAudit(Path.Combine(dir,Fingerprint(Path.GetFullPath(vault).ToUpperInvariant())+".bin"));
    }
    public AgentAudit(string fileName) {
        file=fileName;
        lines=File.Exists(file)?Read(file):Array.Empty<string>();
    }
    static string[] Read(string file){
        var raw=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(raw).Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
    }
    public void Write(string item) {
        lock(gate){
            var next=new[]{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"   "+item}.Concat(lines).Take(200).ToArray();
            var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(string.Join("\n",next)),null,DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                lines=Read(file);
                if(!lines.SequenceEqual(next))throw new IOException();
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
sealed class Peer {
    public readonly string Code=Guid.NewGuid().ToString("N").Substring(0,12);
    public readonly string Agent;
    public readonly bool Isolated;
    public Peer(string name,bool isolated){Agent=name;Isolated=isolated;}
    public override string ToString()=>Agent+"  ·  "+Code;
}
sealed class Grant {
    public readonly string Id="g"+Guid.NewGuid().ToString("N").Substring(0,16);
    public Peer Peer;
    public int Index,Op;
    public string CredentialRef,Parameter,Secret;
    public string FileTarget,AccessHash;
    public int Remaining;
    public bool Proxy=>AgentBroker.IsProxy(Op);
    public bool Published=>AccessHash!=null;
    public string State=>Running?"执行中":Published?"已启用 · 余 "+Remaining+" 次":FileTarget!=null?"等待写入":"";
    public DateTime Until;
    public bool Once,Used,Running;
    public readonly CancellationTokenSource Cancel=new CancellationTokenSource();
    public bool Active=>!Used && !Cancel.IsCancellationRequested && Until>DateTime.UtcNow;
    public string Duration=>Once?"单次":Until==DateTime.MaxValue?"至断开":Until.ToLocalTime().ToString("HH:mm:ss")+" 到期";
    public string Summary=>Peer.Agent+" / "+Peer.Code+"   "+Id+"   "+AgentBroker.Actions[Op]+"  #"+CredentialRef;
}

sealed partial class AgentBroker:IDisposable {
    public static readonly string[] Profiles={"Codex","Claude Code","Hermes","Other"};
    public static readonly string[] Actions={"GitHub 认证","OpenAI 认证","OpenAI 对话","Windows 凭据配置","DeepSeek 认证","DeepSeek 对话",
        "安全代理 · OpenAI","安全代理 · DeepSeek","兼容代写 · 明文"};
    public static readonly string[] Targets={"https://api.github.com/user","https://api.openai.com/v1/models",
        "https://api.openai.com/v1/chat/completions","Windows · XiaoYao/","https://api.deepseek.com/models","https://api.deepseek.com/chat/completions"};
    public static bool IsProxy(int op)=>op==6||op==7;
    public static int Provider(int op)=>op==6?2:op==7?5:op;
    public static string Kind(int op)=>op==3||op>=6?"configure":op==2||op==5?"chat":"verify";
    public static bool ValidParameter(int op,string value){
        if(value==null || op<0 || op>=Actions.Length)return false;
        if(op==8)return Regex.IsMatch(value,@"\A[A-Z][A-Z0-9_]{0,62}_(?:API_KEY|KEY|TOKEN|SECRET)\z");
        return Kind(op)=="verify"?value.Length==0:Regex.IsMatch(value,@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,63}\z");
    }
    readonly object sync=new object();
    readonly List<Peer> peers=new List<Peer>();
    readonly List<Grant> grants=new List<Grant>();
    readonly Func<Grant,string,CancellationToken,Task<string>> send;
    public readonly AgentAudit Audit;
    public event Action Changed;
    public bool Faulted{get;private set;}
    public string ConfigResult{get;private set;}
    public bool ConfigFailed{get;private set;}
    volatile bool stopped;
    public Peer[] Peers {get{lock(sync)return peers.ToArray();}}
    public Grant[] Grants {get{lock(sync)return grants.Where(g=>g.Active||g.Running).ToArray();}}
    public AgentBroker(AgentAudit audit,Func<Grant,string,CancellationToken,Task<string>> transport=null){
        Audit=audit;send=transport??AgentOperation.Execute;
    }
    void Log(string line){
        try{Audit.Write(line);}
        catch{Faulted=true;Changed?.Invoke();throw new Notice("审计写入失败，代理已暂停。");}
    }
    public Peer Join(string name,bool isolated){
        lock(sync){
            if(stopped||Faulted||peers.Count>=8||!Profiles.Contains(name))throw new Notice("连接被拒绝。");
            var peer=new Peer(name,isolated);
            Log("连接   "+peer);peers.Add(peer);Changed?.Invoke();return peer;
        }
    }
    public Grant Allow(Peer peer,int index,string id,string secret,int op,int minutes,string param){
        if(op>=6)throw new Notice("需要在小钥中选择文件。");
        return Authorize(peer,index,id,secret,op,minutes,param,null,0);
    }
    public Grant AllowFile(Peer peer,int index,string id,string secret,int op,int minutes,string param,string file,int limit){
        if(op<6||op>8||!LocalConfig.Valid(file))throw new Notice("请选择本地磁盘上的新 .env 文件，不能使用链接或共享路径。");
        if(op==8?(minutes!=0||limit!=0):limit<1||limit>50||minutes==0&&limit!=1)
            throw new Notice("请检查配置有效期和调用次数。");
        return Authorize(peer,index,id,secret,op,minutes,param,file,limit);
    }
    Grant Authorize(Peer peer,int index,string id,string secret,int op,int minutes,string param,string file,int limit){
        lock(sync){
            if(stopped||Faulted||!peers.Contains(peer))throw new Notice("连接已断开，请重新配对。");
            if(!ValidParameter(op,param) || !new[]{0,15,60,-1}.Contains(minutes))throw new Notice("请检查模型名或配置名称。");
            if(op==3&&(!peer.Isolated||minutes!=0))throw new Notice("配置写入仅允许独立账户、单次授权。");
            if(string.IsNullOrWhiteSpace(secret)||secret.IndexOf('\0')>=0||
               (op==3 ? secret.Length>1280 : !Regex.IsMatch(secret,@"\A[A-Za-z0-9._~+/\-=]{8,4096}\z")))
                throw new Notice("凭据格式或长度不适用于该操作。");
            if(file!=null&&param.Contains(secret))throw new Notice("不能把密钥用作配置名称。");
            if(grants.Count>=64)throw new Notice("请先撤销不再需要的授权。");
            var g=new Grant{Peer=peer,Index=index,CredentialRef=AgentAudit.Fingerprint(id),Op=op,Secret=secret,
                FileTarget=file,Remaining=limit,Once=minutes==0,Until=minutes<0?DateTime.MaxValue:DateTime.UtcNow.AddMinutes(minutes==0?5:minutes),Parameter=param};
            Log("授权   "+g.Summary+"   "+g.Duration+(param==""?"":"   目标 #"+AgentAudit.Fingerprint(param))+
                (file==null?"":"   文件 #"+AgentAudit.Fingerprint(file))+(limit>0?"   "+limit+" 次":""));
            grants.Add(g);Changed?.Invoke();return g;
        }
    }
    public string Status(Peer peer){
        lock(sync){
            if(stopped||Faulted||!peers.Contains(peer))return "DENIED";
            return "PAIR "+peer.Code+string.Concat(grants.Where(g=>g.Peer==peer && g.Active)
                .Select(g=>"\n"+g.Id+" "+(g.Published?"active":Kind(g.Op))+" "+Actions[g.Op]+" "+g.Duration+" "+g.State));
        }
    }
    void Remove(Grant g) {
        if(g.Published){ConfigFailed=false;ConfigResult=g.Id+" · 代理已失效，请停止使用原配置。";}
        grants.Remove(g);g.Cancel.Cancel();g.Secret=null;g.AccessHash=null;
    }
    public void Revoke(Grant g){
        lock(sync){
            if(!grants.Contains(g))return;
            Remove(g);Changed?.Invoke();Log("撤销   "+g.Summary);
        }
    }
    public void Sweep(){
        lock(sync){
            foreach(var g in grants.Where(x=>x.Until<=DateTime.UtcNow).ToArray()){
                Remove(g);Changed?.Invoke();Log("到期   "+g.Summary);
            }
        }
    }
    public void Drop(Peer peer){
        lock(sync){
            if(!peers.Remove(peer))return;
            foreach(var g in grants.Where(x=>x.Peer==peer).ToArray())Remove(g);
            Changed?.Invoke();Log("断开   "+peer);
        }
    }
    public string Use(Peer peer,string id,string operation,string prompt){
        Grant rule;
        string secret;
        lock(sync){
            if(stopped||Faulted||!peers.Contains(peer))return "DENIED";
            rule=grants.FirstOrDefault(g=>g.Id==id&&g.Peer==peer);
            if(rule==null||!rule.Active||rule.Running||rule.Published||Kind(rule.Op)!=operation ||
               prompt==null||prompt.Length>4000||(operation=="chat"?string.IsNullOrWhiteSpace(prompt):prompt.Length!=0)){
                Log("拒绝   "+peer);return "DENIED";
            }
            Log("执行   "+rule.Summary);
            if(rule.FileTarget!=null)return Publish(rule);
            rule.Running=true;rule.Used=rule.Once;secret=rule.Secret;
        }
        return ExecuteRule(rule,prompt,secret);
    }
    string ExecuteRule(Grant rule,string prompt,string secret){
        string answer;
        try{
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(rule.Cancel.Token)){
                double seconds=Math.Min(35,(rule.Until-DateTime.UtcNow).TotalSeconds);
                if(seconds<=0)throw new OperationCanceledException();
                stop.CancelAfter(TimeSpan.FromSeconds(seconds));stop.Token.ThrowIfCancellationRequested();
                answer=send(rule,prompt,stop.Token).GetAwaiter().GetResult();
                stop.Token.ThrowIfCancellationRequested();
                if(answer==null||answer.Length>8192||answer.IndexOf(secret,StringComparison.Ordinal)>=0||
                    answer.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes(secret))))answer="BLOCKED";
            }
        }catch(OperationCanceledException){answer="CANCELLED";}
        catch{answer="FAILED";}
        lock(sync){
            rule.Running=false;
            if(stopped||!grants.Contains(rule)||rule.Until<=DateTime.UtcNow)return "CANCELLED";
            if(rule.Once||rule.Proxy&&rule.Remaining==0)Remove(rule);
            Log((answer=="OK"||answer.StartsWith("TEXT ")?"完成":"失败")+"   "+rule.Summary);
            Changed?.Invoke();return answer;
        }
    }
    public void Dispose(){
        lock(sync){
            if(stopped)return;
            stopped=true;loopback?.Dispose();
            foreach(var g in grants.ToArray())Remove(g);
            peers.Clear();Changed=null;
            try{Log("已停止并撤销全部授权");}catch(Notice){}
        }
        ClosePipes();
    }
}
