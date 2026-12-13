using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Threading.Tasks;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using Map = YamlDotNet.RepresentationModel.YamlMappingNode;
using Seq = YamlDotNet.RepresentationModel.YamlSequenceNode;
using Scalar = YamlDotNet.RepresentationModel.YamlScalarNode;

sealed class Notice : Exception { public Notice(string message): base(message){} }

static class Gpg {
    static IEnumerable<string> Locations(){
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86}){
            var root=Environment.GetFolderPath(folder);
            if(string.IsNullOrEmpty(root))continue;
            yield return Path.Combine(root,"GnuPG","bin");
            yield return Path.Combine(root,"Git","usr","bin");
        }
        var git=Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\GitForWindows","InstallPath",null) as string;
        if(!string.IsNullOrWhiteSpace(git))yield return Path.Combine(git,"usr","bin");
        foreach(string folder in (Environment.GetEnvironmentVariable("PATH")??"").Split(';'))yield return folder;
    }
    static string Locate() {
        foreach (string dir in Locations()) {
            string d=dir.Trim('"',' ');
            if(d.Length<3 || d[1]!=':' || d[2]!='\\') continue;
            try {
                string file=Path.Combine(d,"gpg.exe");
                if(File.Exists(file)) return file;
            } catch(ArgumentException){}
        }
        throw new Notice("未找到 GPG。请安装 GnuPG 或 Git for Windows。");
    }

    // GnuPG reads exactly the first line as the passphrase and the remainder as input.
    public static byte[] Run(bool encrypt, byte[] key, byte[] data) {
        if(key.Length==0 || key.Any(b=>b==0 || b==10 || b==13)) throw new Notice("主密码不能为空或包含换行。");
        var exe=Locate();
        var info=new ProcessStartInfo(exe,
            "--no-options --no-keyring --no-random-seed-file --no-autostart --batch --no-tty --pinentry-mode loopback --no-symkey-cache --passphrase-fd 0 --status-fd 2 --output - " +
            (encrypt ? "--symmetric --s2k-count 65011712 --cipher-algo AES256 -" : "--max-output 33554432 --decrypt -")) {
            WorkingDirectory=Path.GetDirectoryName(exe), UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        using(var proc=Process.Start(info))
        using(var dest=new MemoryStream()) {
            var errors=proc.StandardError.ReadToEndAsync();
            var output=proc.StandardOutput.BaseStream.CopyToAsync(dest);
            var send=Task.Run(()=>{
                try {
                    using(var s=proc.StandardInput.BaseStream) {
                        s.Write(key,0,key.Length); s.WriteByte(10);
                        s.Write(data,0,data.Length);
                    }
                } catch(IOException){}
            });
            if(!proc.WaitForExit(30000)) { proc.Kill(); throw new Notice("GPG 超时，请重试。"); }
            Task.WaitAll(output,errors,send);
            string status=errors.Result;

            if(proc.ExitCode!=0 || !status.Contains(encrypt?"[GNUPG:] END_ENCRYPTION":"[GNUPG:] DECRYPTION_OKAY") ||
                (!encrypt && !status.Contains("[GNUPG:] NEED_PASSPHRASE_SYM"))) {
                if(!encrypt && status.Contains("[GNUPG:] DECRYPTION_FAILED")) return null;
                throw new Notice(encrypt?"GPG 加密失败，文件未写入。":"无法读取对称加密库，请检查文件和 GPG 环境。");
            }
            return dest.ToArray();
        }
    }
}

static class Doc {
    public static Scalar Str(string s)=>new Scalar(s){Style=ScalarStyle.DoubleQuoted};
    public static YamlNode Node(this Map m,string k) => m.Children.TryGetValue(new Scalar(k),out var n)?n:null;
    public static string Get(this Map m,string k)=>m.Node(k) is Scalar s ? s.Value??"" : "";
    public static void Put(this Map m,string k,string v) { m.Children[new Scalar(k)]=Str(v); }
    public static Seq Items(this Map m)=>(Seq)m.Node("credentials");
    public static string[] Tags(this Map m) => m.Node("tags") is Seq list ? list.Children.OfType<Scalar>().Select(s=>s.Value??"").ToArray() :
        (m.Get("tags").Length>0? new []{m.Get("tags")} : Array.Empty<string>());
    public static Map Empty() {
        var meta=new Map();
        meta.Put("created",DateTime.Now.ToString("yyyy-MM-dd"));
        meta.Add("version",new Scalar("1"));
        return new Map { {"meta",meta},{"credentials",new Seq()} };
    }
    public static Map Copy(this Map src) {
        var dst=new Map();
        foreach(var pair in src.Children) dst.Add(pair.Key,pair.Value);
        return dst;
    }
    // Tags are stored on credentials. Never remove a record or mutate the saved snapshot.
    public static Map WithoutTag(this Map root,string target) {
        if(string.IsNullOrWhiteSpace(target))throw new Notice("请选择标签。");
        var list=new Seq();
        bool changed=false;
        foreach(var entry in root.Items().Children.Cast<Map>()) {
            if(!entry.Tags().Contains(target)){list.Add(entry);continue;}
            var copy=entry.Copy();
            var keep=new Seq();
            if(entry.Node("tags") is Seq tags)
                foreach(Scalar value in tags.Children)
                    if(value.Value!=target)keep.Add(value);
            copy.Children["tags"]=keep;
            list.Add(copy);
            changed=true;
        }
        if(!changed)return root;
        var next=root.Copy();
        next.Children["credentials"]=list;
        return next;
    }
    public static Map With(this Map root,int index, Map item) {
        var next=root.Copy();
        var list=new Seq(root.Items().Children.ToArray());
        if(index<0) list.Add(item);
        else if(item==null) list.Children.RemoveAt(index);
        else list.Children[index]=item;
        next.Children["credentials"]=list;
        return next;
    }
    public static Map Read(byte[] data) {
        try {
            var stream=new YamlStream();
            string text=new UTF8Encoding(false,true).GetString(data);
            var parser=new Parser(new StringReader(text));
            int depth=0;
            while(parser.MoveNext()){
                if(parser.Current is YamlDotNet.Core.Events.AnchorAlias)throw new FormatException();
                if(parser.Current is YamlDotNet.Core.Events.MappingStart || parser.Current is YamlDotNet.Core.Events.SequenceStart){
                    if(++depth>80)throw new FormatException();
                }
                if(parser.Current is YamlDotNet.Core.Events.MappingEnd || parser.Current is YamlDotNet.Core.Events.SequenceEnd)depth--;
            }
            stream.Load(new StringReader(text));
            var root=(Map)stream.Documents.Single().RootNode;
            if(root.Items()==null || root.Items().Children.Any(e=>!(e is Map))) throw new FormatException();
            foreach(var item in root.Items().Children.Cast<Map>()) {
                if(item.Children.Keys.Any(k=>!(k is Scalar s) || string.IsNullOrEmpty(s.Value))) throw new FormatException();
                foreach(string field in new[]{"title","id","password","key","token","secret"})
                    if(item.Node(field)!=null && !(item.Node(field) is Scalar))throw new FormatException();
                if(item.Node("tags") is Seq tags && tags.Children.Any(t=>!(t is Scalar)))throw new FormatException();
                if(item.Node("tags") is Map)throw new FormatException();
            }
            return root;
        } catch(Exception){ throw new Notice("YAML 格式不兼容，需包含 credentials 列表。原文件未修改。"); }
    }
    public static byte[] Bytes(YamlNode root) {
        using(var w=new StringWriter()) {
            new YamlStream(new YamlDocument(root)).Save(w,false);
            return Encoding.UTF8.GetBytes(w.ToString());
        }
    }
}

sealed class Vault : IDisposable {
    public readonly string PathName;
    public Map Root;
    byte[] key, snapshot;
    Vault(string path,byte[] password){ PathName=path; key=password; }
    public static Vault Create(string path,string password) {
        var v=new Vault(path,Encoding.UTF8.GetBytes(password));
        v.Save(Doc.Empty());
        return v;
    }
    public static Vault Open(string path,string password) {
        byte[] encrypted=File.ReadAllBytes(path);
        // Original Python NamedTemporaryFile used the Windows locale encoding.
        var utf=Encoding.UTF8.GetBytes(password);
        var legacy=Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
        byte[] local=null;
        try {local=legacy.GetBytes(password);} catch(EncoderFallbackException){}
        byte[] key=utf;
        var data=Gpg.Run(false,key,encrypted);
        if(data==null && local!=null && !utf.SequenceEqual(local)) {
            key=local; data=Gpg.Run(false,key,encrypted);
        }
        if(data==null) throw new Notice("解锁失败，请检查主密码和文件是否完整。");
        try {return new Vault(path,key){Root=Doc.Read(data),snapshot=encrypted};}
        finally {Array.Clear(data,0,data.Length);}
    }
    public void Export(string file) {
        using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
            f.Write(snapshot,0,snapshot.Length); f.Flush(true);
        }
    }
    public void Save(Map next,string newPassword=null) {
        byte[] pass=newPassword==null?key:Encoding.UTF8.GetBytes(newPassword);
        byte[] raw=Doc.Bytes(next);
        byte[] cipher,verified=null;
        try {
            if(!next.Equals(Doc.Read(raw)))throw new Notice("保存前的 YAML 回读不一致，原文件未修改。");
            cipher=Gpg.Run(true,pass,raw);
            verified=Gpg.Run(false,pass,cipher);
            if(verified==null || !raw.SequenceEqual(verified)) throw new Notice("加密回读校验失败，未保存。");
        } finally {
            Array.Clear(raw,0,raw.Length);
            if(verified!=null) Array.Clear(verified,0,verified.Length);
        }
        string temp=PathName+"."+Guid.NewGuid().ToString("N")+".tmp";
        string backup=PathName+".bak.gpg";
        try {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                file.Write(cipher,0,cipher.Length); file.Flush(true);
            }
            if(snapshot==null) File.Move(temp,PathName);
            else {
                // Keep other writers out during the final comparison and replacement.
                using(var current=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                using(var buf=new MemoryStream()) {
                    current.CopyTo(buf);
                    if(!snapshot.SequenceEqual(buf.ToArray())) throw new Notice("文件已被其他程序修改。请锁定后重新打开，避免覆盖。");
                    File.Replace(temp,PathName,backup,true);
                }
            }
            if(pass!=key) {Array.Clear(key,0,key.Length);key=pass;}
            snapshot=cipher;Root=next;
        } finally {try {File.Delete(temp);}catch(IOException){}}
    }
    public void Dispose(){Array.Clear(key,0,key.Length);Root=null;snapshot=null;}
}

static class Generator {
    public static string Make(int length,bool symbols) {
        string[] sets={"ABCDEFGHJKLMNPQRSTUVWXYZ","abcdefghijkmnopqrstuvwxyz","23456789","!@#$%&*+-=?_."};
        if(!symbols) sets=sets.Take(3).ToArray();
        string chars=string.Concat(sets);
        var buf=new byte[128];
        using(var rng=RandomNumberGenerator.Create()){
            while(true) {
                var text=new StringBuilder();
                while(text.Length<length) {
                    rng.GetBytes(buf);
                    foreach(int b in buf) {
                        if(b>=256-256%chars.Length) continue;
                        text.Append(chars[b%chars.Length]);
                        if(text.Length==length) break;
                    }
                }
                var s=text.ToString();
                if(sets.All(group=>s.IndexOfAny(group.ToCharArray())>=0)) return s;
            }
        }
    }
}
