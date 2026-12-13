using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Json=System.Collections.Generic.Dictionary<string,object>;

static class AgentOperation {
    // The model and destination are chosen by the desktop user, never from tool arguments.
    public static async Task<string> Execute(Grant grant,string prompt,CancellationToken stop) {
        string secret=grant.Secret;
        stop.ThrowIfCancellationRequested();
        if(grant.Op==3){
            if(!grant.Once||!grant.Peer.Isolated)return "DENIED";
            return Configure(grant.Parameter,secret)?"OK":"FAILED";
        }
        var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false,UseDefaultCredentials=false};
        handler.SslProtocols=System.Security.Authentication.SslProtocols.Tls12;
        return await Send(grant,prompt,stop,handler).ConfigureAwait(false);
    }
    internal static async Task<string> Send(Grant grant,string prompt,CancellationToken stop,HttpMessageHandler handler){
        string secret=grant.Secret;
        stop.ThrowIfCancellationRequested();
        int provider=AgentBroker.Provider(grant.Op);
        bool chat=AgentBroker.Kind(provider)=="chat";
        using(var http=new HttpClient(handler))
        using(var request=new HttpRequestMessage(chat?HttpMethod.Post:HttpMethod.Get,AgentBroker.Targets[provider])){
            request.Headers.UserAgent.ParseAdd("XiaoYao/3.3");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",secret);
            if(chat){
                var payload=grant.Proxy?Wire.Parse(prompt):new Json{{"messages",new[]{new{role="user",content=prompt}}},{"budget",1024}};
                var body=new Json{{"model",grant.Parameter},{"messages",payload["messages"]}};
                body[provider==2?"max_completion_tokens":"max_tokens"]=payload["budget"];
                if(provider==2)body["store"]=false;
                request.Content=new StringContent(Wire.Json(body),Encoding.UTF8,"application/json");
            }
            using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,stop).ConfigureAwait(false)){
                if(response.StatusCode==HttpStatusCode.Unauthorized || response.StatusCode==HttpStatusCode.Forbidden)return "NOT_AUTHORIZED";
                if(response.StatusCode!=HttpStatusCode.OK)return "FAILED";
                if(!chat)return "OK";
                if(response.Content.Headers.ContentLength>131072)return "BLOCKED";
                using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var cancel=stop.Register(()=>stream.Dispose()))
                using(var data=new MemoryStream()){
                    var buf=new byte[4096];int n;
                    while((n=await stream.ReadAsync(buf,0,buf.Length,stop).ConfigureAwait(false))>0){
                        if(data.Length+n>131072)return "BLOCKED";
                        data.Write(buf,0,n);
                    }
                    return Extract(Encoding.UTF8.GetString(data.ToArray()));
                }
            }
        }
    }
    public static string Extract(string json){
        var root=Wire.Parse(json);
        var first=(Json)((object[])root["choices"])[0];
        string text=(string)((Json)first["message"])["content"];
        return string.IsNullOrWhiteSpace(text)?"FAILED":"TEXT "+text;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Credential {
        public uint Flags,Type;
        public string TargetName,Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist,AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias,UserName;
    }
    [DllImport("advapi32.dll",EntryPoint="CredWriteW",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredWrite(ref Credential data,uint flags);
    static bool Configure(string slot,string secret) {
        if(!AgentBroker.ValidParameter(3,slot)||string.IsNullOrEmpty(secret))return false;
        var item=new Credential{Type=1,TargetName="XiaoYao/"+slot,UserName=slot,Persist=2,
            CredentialBlobSize=(uint)(secret.Length*2),CredentialBlob=Marshal.StringToCoTaskMemUni(secret)};
        try{return CredWrite(ref item,0);}finally{Marshal.ZeroFreeCoTaskMemUnicode(item.CredentialBlob);}
    }
}
