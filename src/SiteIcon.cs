using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

// No Agent entry point. The user explicitly starts each fetch in the icon picker.
static class SiteIcon {
    const int ImageLimit=524288, PageLimit=196608;
    static readonly TimeSpan RegexBudget=TimeSpan.FromMilliseconds(120);
    static readonly Regex Link=new Regex(@"<link\b[^>]{1,4096}>",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,RegexBudget);
    static readonly Regex Attr=new Regex(@"\s+(?<key>rel|href|type)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s>]+))",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,RegexBudget);
    public static Uri Origin(string value){
        const string message="请输入公开网站的域名或网址，例如 example.org。";
        value=(value??"").Trim();
        if(value.Length==0||value.Length>4096||value.Contains("\\")||value.Any(char.IsControl))throw new Notice(message);
        if(!value.Contains("://"))value="https://"+value;
        if(!Uri.TryCreate(value,UriKind.Absolute,out var parsed)||(parsed.Scheme!="http"&&parsed.Scheme!="https")||
            !parsed.IsDefaultPort||parsed.UserInfo.Length>0||parsed.HostNameType!=UriHostNameType.Dns)throw new Notice(message);
        string host;
        try{host=parsed.IdnHost.ToLowerInvariant().TrimEnd('.');}catch(UriFormatException){throw new Notice(message);}
        var labels=host.Split('.');
        if(host.Length>253||labels.Length<2||labels.Any(x=>x.Length<1||x.Length>63||x[0]=='-'||x.Last()=='-'||
            x.Any(c=>!(c>='a'&&c<='z'||c>='0'&&c<='9'||c=='-')))||labels.Last().All(char.IsDigit)||
            new[]{"local","internal","localhost","lan","home","onion","invalid","arpa","test"}.Contains(labels.Last())||
            IPAddress.TryParse(host,out _))throw new Notice(message);
        return new Uri("https://"+host+"/");
    }
    static bool TunnelAddress(byte[] bytes)=>bytes.Length==4&&bytes[0]==198&&(bytes[1]==18||bytes[1]==19);
    static bool ViaLocalTunnel(IPAddress remote){
        // Some desktop VPNs synthesize DNS answers from 198.18/15. Accept this range only on an active matching tunnel.
        try{
            return NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up&&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback&&n.GetIPProperties().UnicastAddresses.Any(
                    a=>TunnelAddress(a.Address.GetAddressBytes())&&!remote.Equals(a.Address)));
        }catch(NetworkInformationException){return false;}
    }
    internal static bool Allowed(IPAddress ip,bool checkTunnel=false){
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        if(IPAddress.IsLoopback(ip))return false;
        var b=ip.GetAddressBytes();
        if(b.Length==16)return (b[0]&0xe0)==0x20&&!(b[0]==0x20&&b[1]==1&&
            (b[2]<=1||b[2]==0x0d&&b[3]==0xb8))&&!(b[0]==0x20&&b[1]==2)&&!(b[0]==0x3f&&b[1]==0xff);
        if(TunnelAddress(b))return checkTunnel&&ViaLocalTunnel(ip);
        return !(b[0]==0||b[0]==10||b[0]==127||b[0]>=224||
            b[0]==100&&b[1]>=64&&b[1]<=127||b[0]==169&&b[1]==254||b[0]==172&&b[1]>=16&&b[1]<=31||
            b[0]==192&&(b[1]==168||b[1]==0&&(b[2]==0||b[2]==2)||b[1]==88&&b[2]==99)||
            b[0]==198&&b[1]==51&&b[2]==100||b[0]==203&&b[1]==0&&b[2]==113);
    }
    static IPEndPoint CheckEndpoint(ServicePoint point,IPEndPoint target,int retry){
        if(target.Port!=443||!Allowed(target.Address,true))throw new InvalidOperationException("Invalid icon destination");
        return null;
    }
    internal static bool SameSite(Uri origin,Uri target){
        if(target==null||target.Scheme!="https"||!target.IsDefaultPort||target.UserInfo.Length>0)return false;
        var host=target.IdnHost;
        return host==origin.IdnHost||"www."+host==origin.IdnHost||host=="www."+origin.IdnHost;
    }
    internal static IEnumerable<Uri> Candidates(Uri origin,string html){
        var unique=new HashSet<string>(StringComparer.Ordinal);
        foreach(Match tag in Link.Matches(html)){
            string rel=null,href=null,type=null;
            foreach(Match attr in Attr.Matches(tag.Value)){
                string value=attr.Groups["value"].Value;
                switch(attr.Groups["key"].Value.ToLowerInvariant()){
                    case "rel":rel=value;break;
                    case "href":href=value;break;
                    case "type":type=value;break;
                }
            }
            if(rel==null||string.IsNullOrWhiteSpace(href)||href.Length>1500||
               !rel.ToLowerInvariant().Split((char[])null,StringSplitOptions.RemoveEmptyEntries).Any(r=>r=="icon"||r=="apple-touch-icon")||
               (type??"").StartsWith("image/svg",StringComparison.OrdinalIgnoreCase))continue;
            if(Uri.TryCreate(origin,WebUtility.HtmlDecode(href),out var url)&&SameSite(origin,url)&&
               !url.AbsolutePath.EndsWith(".svg",StringComparison.OrdinalIgnoreCase)&&url.AbsolutePath!="/favicon.ico"&&unique.Add(url.AbsoluteUri))
                yield return url;
        }
    }
    static byte[] Read(Uri origin,ref Uri target,bool html,CancellationToken stop){
        int limit=html?PageLimit:ImageLimit;
        for(int jump=0;jump<3&&SameSite(origin,target);jump++){
            stop.ThrowIfCancellationRequested();
            var request=(HttpWebRequest)WebRequest.Create(target);
            request.Proxy=null;request.AllowAutoRedirect=false;request.UseDefaultCredentials=false;
            request.Credentials=null;request.CookieContainer=null;request.KeepAlive=false;
            request.UserAgent="XiaoYao/3.3";request.Timeout=4500;request.ReadWriteTimeout=4000;
            request.Accept=html?"text/html":"image/png,image/x-icon,image/jpeg,image/gif,image/bmp,*/*;q=0.1";
            request.MaximumResponseHeadersLength=32;
            request.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
            // Check the actual remote endpoint on each fresh connection, after DNS resolution.
            request.ServicePoint.BindIPEndPointDelegate=CheckEndpoint;
            using(stop.Register(request.Abort))
            using(var response=(HttpWebResponse)request.GetResponse()){
                if((int)response.StatusCode>=300&&(int)response.StatusCode<400){
                    if(!Uri.TryCreate(target,response.Headers["Location"],out var next)||!SameSite(origin,next))return null;
                    target=next;continue;
                }
                if(response.StatusCode!=HttpStatusCode.OK||!html&&response.ContentLength>limit)return null;
                using(var stream=response.GetResponseStream())
                using(var buffer=new MemoryStream()){
                    var block=new byte[8192];
                    while(buffer.Length<limit){
                        stop.ThrowIfCancellationRequested();
                        int read=stream.Read(block,0,(int)Math.Min(block.Length,limit-buffer.Length));
                        if(read==0)break;
                        buffer.Write(block,0,read);
                    }
                    if(!html&&buffer.Length==limit&&stream.ReadByte()!=-1)return null;
                    return buffer.ToArray();
                }
            }
        }
        return null;
    }
    internal static bool Retryable(WebExceptionStatus status)=>
        status==WebExceptionStatus.Timeout||status==WebExceptionStatus.ConnectFailure||
        status==WebExceptionStatus.ConnectionClosed||status==WebExceptionStatus.ReceiveFailure||
        status==WebExceptionStatus.NameResolutionFailure||status==WebExceptionStatus.KeepAliveFailure;
    internal static IconPicture Fetch(Uri site,CancellationToken stop){
        Uri origin=Origin(site.AbsoluteUri);
        IconPicture TryImage(Uri link,bool retry=false){
            for(;;){
                try{
                    var bytes=Read(origin,ref link,false,stop);
                    if(bytes==null)return null;
                    return IconPicture.FromBytes(bytes);
                }catch(WebException ex){
                    ex.Response?.Close();
                    stop.ThrowIfCancellationRequested();
                    if(!retry||!Retryable(ex.Status))return null;
                    retry=false;
                }catch(Notice){return null;}
            }
        }
        var first=TryImage(new Uri(origin,"/favicon.ico"),true);
        if(first!=null)return first;
        var page=origin;
        byte[] html;
        try{html=Read(origin,ref page,true,stop);}
        catch(WebException ex){ex.Response?.Close();stop.ThrowIfCancellationRequested();throw new Notice("无法连接网站，请检查网址或网络。");}
        if(html!=null){
            foreach(var link in Candidates(page,Encoding.UTF8.GetString(html)).Take(3)){
                var found=TryImage(link);
                if(found!=null)return found;
            }
        }
        stop.ThrowIfCancellationRequested();
        throw new Notice("未找到可用的网站图标，可改为导入本地图片。");
    }
    public static async Task<IconPicture> Download(Uri site,CancellationToken cancel){
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var token=timeout.Token;
            var task=Task.Run(()=>Fetch(site,token),token);
            var done=await Task.WhenAny(task,Task.Delay(Timeout.Infinite,token)).ConfigureAwait(false);
            if(done!=task||token.IsCancellationRequested){
                _=task.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                throw new Notice("获取超时或已取消，请重试。");
            }
            timeout.CancelAfter(Timeout.Infinite);
            return await task.ConfigureAwait(false);
        }
    }
}
