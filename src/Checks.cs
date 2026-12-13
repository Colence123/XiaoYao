using System;
using System.IO;
using System.Text;
using System.Linq;
using Map=YamlDotNet.RepresentationModel.YamlMappingNode;
static class Checks {
    public static void Assert(bool b,string what) {if(!b) throw new Exception(what);Console.WriteLine("PASS "+what);}
    static void TagChecks(string path,string password) {
        var before=Doc.Read(Encoding.UTF8.GetBytes(@"meta: {version: 1, extra: 保留}
credentials:
- {id: a, password: '  sample  ', title: 工作, tags: [工作, 工作组, 工作, Work], notes: 工作}
- {id: b, tags: [工作], key: sample, nested: {custom: 5}}
- {id: c, tags: 工作, x-favorite: '1', token: test}
- {id: d, tags: [work, 工作组]}
- {id: e}
- {id: f, tags: []}"));
        var snapshot=Doc.Bytes(before);
        var expected=Doc.Read(snapshot);
        var a=expected.Items().Children.Cast<Map>().ToArray();
        a[0].Children["tags"]=new YamlDotNet.RepresentationModel.YamlSequenceNode(Doc.Str("工作组"),Doc.Str("Work"));
        a[1].Children["tags"]=new YamlDotNet.RepresentationModel.YamlSequenceNode();
        a[2].Children["tags"]=new YamlDotNet.RepresentationModel.YamlSequenceNode();
        var next=before.WithoutTag("工作");
        Assert(expected.Equals(next),"exact tag only, all six records and all other fields retained");
        Assert(snapshot.SequenceEqual(Doc.Bytes(before)),"original draft unchanged");
        Assert(next.WithoutTag("工作").Equals(next),"repeat removal is a no-op");
        using(var v=Vault.Create(path,password)){
            v.Save(before);
            v.Save(next);
        }
        using(var v=Vault.Open(path,password))Assert(v.Root.Equals(expected),"tag deletion after encrypted reload");
        using(var v=Vault.Open(path+".bak.gpg",password))Assert(v.Root.Equals(before),"pre-deletion backup intact");
    }
    public static void Run() {
        Program.Init();
        foreach(var name in new[]{"XiaoYao.LICENSE.txt","YamlDotNet.LICENSE.txt"}){
            using(var input=new StreamReader(Program.Asset(name),Encoding.UTF8)){
                var license=input.ReadToEnd();
                Assert(license==File.ReadAllText(name.StartsWith("XiaoYao")?"LICENSE":"src/YamlDotNet.LICENSE.txt"),"license matches source "+name);
            }
        }
        if(Environment.GetEnvironmentVariable("XY_SITE_TEST")=="1"){
            foreach(string host in new[]{"github.com","www.python.org"}){
                var pic=SiteIcon.Download(SiteIcon.Origin(host),System.Threading.CancellationToken.None).GetAwaiter().GetResult();
                Assert(pic.Code.StartsWith("png:")&&pic.Bitmap.PixelWidth>0&&pic.Bitmap.PixelHeight>0&&pic.Bitmap.PixelWidth<=80&&pic.Bitmap.PixelHeight<=80,
                    "HTTPS "+host+" real icon "+pic.Bitmap.PixelWidth+"x"+pic.Bitmap.PixelHeight);
            }
            return;
        }
        if(Environment.GetEnvironmentVariable("UI_TEST")=="1"){new Home().Screens();return;}
        string d=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"samples-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        string path=Path.Combine(d,"sample.gpg");
        const string p="示例 test 123! ";
        try {
            if(Environment.GetEnvironmentVariable("XY_PREVIEW")=="1"){
                var demo=new Home();demo.PreviewSample(path,p);
                System.Windows.Application.Current.Run(demo);return;
            }
            Home.CustomIconChecks(d,p);
            if(Environment.GetEnvironmentVariable("XY_ICONS_ONLY")=="1")return;
            AgentChecks.Run(d);
            if(Environment.GetEnvironmentVariable("AGENT_ONLY")=="1")return;
            TagChecks(Path.Combine(d,"tag-test.gpg"),p);
            using(var v=Vault.Create(path,p)) {
                var a=new Map();a.Put("id","one");a.Put("password","  ab中文 + 👌  \n");a.Put("notes","yes\n- id: example\n");
                v.Save(v.Root.With(-1,a));
                Assert(v.Root.Items().Children.Count==1,"create and add");
            }
            try {Vault.Open(path,"wrong");throw new Exception("wrong accepted");}catch(Notice){Console.WriteLine("PASS wrong password");}
            using(var v=Vault.Open(path,p))
            using(var stale=Vault.Open(path,p)) {
                Assert(((Map)v.Root.Items().Children[0]).Get("password")=="  ab中文 + 👌  \n","exact whitespace");
                v.Save(v.Root.With(0,null),"rekey!");
                try {stale.Save(stale.Root);throw new Exception("conflict missed");}catch(Notice ex){Assert(ex.Message.Contains("其他程序"),"concurrent modification");}
                using(var old=Vault.Open(path+".bak.gpg",p))Assert(old.Root.Items().Children.Count==1,"backup");
                using(var fresh=Vault.Open(path,"rekey!"))Assert(fresh.Root.Items().Children.Count==0,"delete and rekey");
            }
            var example=Encoding.UTF8.GetBytes("meta: {version: 1}\ncredentials:\n"+
                "- {id: example-login, username: demo, type: password, password: example-only}\n"+
                "- {id: example-api-key, type: api_key, key: demo-only, service: Example Service, tags: [sample, work]}\n");
            File.WriteAllBytes(path,Gpg.Run(true,Encoding.GetEncoding(936).GetBytes(p),example));
            using(var v=Vault.Open(path,p)) {
                Assert(v.Root.Items().Children.Count==2,"legacy CP936 + template");
                v.Save(v.Root);
            }
            Assert(Generator.Make(24,true).Length==24,"generator");
            var w=new Home();
            w.Exercise(path,p);
        }finally {foreach(string f in Directory.GetFiles(d)) File.Delete(f); Directory.Delete(d);}
    }
}


sealed partial class Home {
    public static void CustomIconChecks(string dir,string password){
        var icon=IconPicture.FromFile(Path.GetFullPath("src/key.ico"));
        Checks.Assert(icon.Bitmap.IsFrozen&&icon.Bitmap.PixelWidth==80&&icon.Bitmap.PixelHeight==80,"ICO downsampled to 80 px");
        foreach(var encoder in new System.Windows.Media.Imaging.BitmapEncoder[]{
            new System.Windows.Media.Imaging.JpegBitmapEncoder(),new System.Windows.Media.Imaging.PngBitmapEncoder(),
            new System.Windows.Media.Imaging.GifBitmapEncoder(),new System.Windows.Media.Imaging.BmpBitmapEncoder()}){
            var rect=new System.Windows.Media.Imaging.CroppedBitmap(icon.Bitmap,new System.Windows.Int32Rect(0,0,72,36));
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rect));
            using(var image=new MemoryStream()){
                encoder.Save(image);var picture=IconPicture.FromBytes(image.ToArray());
                Checks.Assert(picture.Bitmap.PixelWidth==72&&picture.Bitmap.PixelHeight==36&&picture.Code.StartsWith("png:"),"image shape preserved "+encoder.GetType().Name);
            }
        }
        foreach(var invalid in new[]{new byte[0],new byte[]{1,2,3},new byte[IconPicture.MaxBytes+1],Encoding.UTF8.GetBytes("<svg><text>invalid</text></svg>")}){
            bool rejected=false;try{IconPicture.FromBytes(invalid);}catch(Notice){rejected=true;}
            Checks.Assert(rejected,"malformed or oversized image rejected");
        }
        Checks.Assert(FileTarget(Path.GetFullPath("src"),"key.ico",IconPicture.Extensions,false)==Path.GetFullPath("src/key.ico"),"image picker matches supported extensions");
        bool unsupported=false;try{FileTarget(Path.GetFullPath("src"),"Store.cs",IconPicture.Extensions,false);}catch(Notice){unsupported=true;}
        Checks.Assert(unsupported,"picker refuses non-image");
        var sample=new Map();sample.Put("title","图片示例");sample.Put("key","sample-value");
        sample.Put(IconField,icon.Code);
        string file=Path.Combine(dir,"icon.gpg");
        using(var test=Vault.Create(file,password))test.Save(test.Root.With(-1,sample));
        using(var test=Vault.Open(file,password)){
            var entry=(Map)test.Root.Items().Children.Single();
            var saved=Appearance.Read(entry);
            Checks.Assert(saved.Picture!=null&&saved.Code==icon.Code&&entry.Get("key")=="sample-value","encrypted icon exact roundtrip");
            Checks.Assert(saved.RowFor(entry,0).Picture==saved.Picture.Bitmap,"list and preview share custom bitmap");
            Checks.Assert(!saved.Code.Contains("key.ico")&&saved.Code.Length<48000,"embedded thumbnail without source path");
        }
        var bad=new Map();bad.Put(IconField,"png:broken!");
        Checks.Assert(Appearance.Read(bad).Code=="key.blue","broken thumbnail fallback");
        Checks.Assert(SiteIcon.Origin("https://Example.org/path/private?q=demo#hidden").AbsoluteUri=="https://example.org/"&&
            SiteIcon.Origin("example.org").AbsoluteUri=="https://example.org/","only normalized HTTPS origin");
        foreach(string invalid in new[]{"http://localhost","https://127.0.0.1/","https://[::1]/","file:///a","https://user:pass@example.org","https://example.com:8080","https://test.local"}){
            bool blocked=false;try{SiteIcon.Origin(invalid);}catch(Notice){blocked=true;}Checks.Assert(blocked,"invalid website blocked");
        }
        foreach(string address in new[]{"127.0.0.1","0.0.0.0","10.0.0.1","169.254.169.254","172.16.0.1","192.168.0.2","198.18.0.1","::1","::ffff:127.0.0.1","fe80::a","fc00::1"})
            Checks.Assert(!SiteIcon.Allowed(System.Net.IPAddress.Parse(address)),"local/non-public DNS target refused");
        var origin=SiteIcon.Origin("example.org");
        var links=SiteIcon.Candidates(origin,"<link REL='shortcut icon' href='/good.png'><link rel=icon href='https://elsewhere.org/pixel.jpg'>"+
            "<link href='https://example.org:8443/p.png' rel='icon'><link rel=icon href='/not.svg'><link href='icon.ico' rel='apple-touch-icon'>").ToArray();
        Checks.Assert(links.Select(l=>l.AbsoluteUri).SequenceEqual(new[]{"https://example.org/good.png","https://example.org/icon.ico"}),"discovery accepts same-site raster icons only");
        Checks.Assert(!SiteIcon.SameSite(origin,new Uri("http://example.org/"))&&!SiteIcon.SameSite(origin,new Uri("https://example.org.evil.com/")),"no insecure or unrelated redirects");
        Checks.Assert(SiteIcon.Retryable(System.Net.WebExceptionStatus.Timeout)&&
            !SiteIcon.Retryable(System.Net.WebExceptionStatus.ProtocolError)&&
            !SiteIcon.Retryable(System.Net.WebExceptionStatus.TrustFailure)&&
            !SiteIcon.Retryable(System.Net.WebExceptionStatus.RequestCanceled),"retry only transient icon transport failures");
        var cancelled=new System.Threading.CancellationToken(true);
        bool stopped=false;
        try{SiteIcon.Fetch(origin,cancelled);}catch(OperationCanceledException){stopped=true;}
        Checks.Assert(stopped,"cancellation before DNS");
        Checks.Assert(Math.Abs(WheelDistance(120,3,16,500)-38.4)<0.01&&Math.Abs(WheelDistance(-30,3,16,500)+9.6)<0.01,"20 percent gentler wheel and fractional deltas");
    }
    static System.Collections.Generic.IEnumerable<T> Desc<T>(System.Windows.DependencyObject e) {
        if(e is T node)yield return node;
        for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(e);i++)
            foreach(var child in Desc<T>(System.Windows.Media.VisualTreeHelper.GetChild(e,i)))yield return child;
    }
    public void Exercise(string file,string key) {
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        void Pump(){
            do {
                surface.Measure(new System.Windows.Size(1000,700));surface.Arrange(new System.Windows.Rect(0,0,1000,700));surface.UpdateLayout();
                Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
                if(busy)System.Threading.Thread.Sleep(15);
            }while(busy);
        }
        void Click(string name) {
            var b=Desc<System.Windows.Controls.Button>(screen).First(btn=>Desc<System.Windows.Controls.TextBlock>(btn).Any(t=>t.Text.Trim()==name));
            b.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Pump();
        }
        path=file;Gate();Pump();
        Desc<System.Windows.Controls.PasswordBox>(screen).First().Password=key;
        Click("解锁密码库");
        Checks.Assert(vault!=null && results.Items.Count==2,"UI unlock");
        Checks.Assert(rows[0].Glyph==rows[1].Glyph&&rows[0].Hue==rows[1].Hue,"legacy type never chooses an icon");
        Checks.Assert(!Desc<System.Windows.Controls.TextBlock>(sidebar).Any(t=>t.Text=="类型"),"no type navigation");
        void Press(string caption){
            var button=Desc<System.Windows.Controls.Button>(overlay).First(b=>(string)b.ToolTip==caption||
                Desc<System.Windows.Controls.TextBlock>(b).Any(t=>t.Text.Trim()==caption));
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
        void Change(bool cancel){
            var icon=Desc<System.Windows.Controls.Button>(detail).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="更换图标");
            Later(()=>{
                Pump();
                Press("云");Press("玫红");Press(cancel?"取消":"选用");
            });
            icon.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Pump();
        }
        Later(()=>{Pump();Press("取消");});
        Checks.Assert(!Ask("测试确认")&&overlay==null&&screen.IsEnabled,"custom confirmation cancels safely");
        Checks.Assert(FileTarget(Path.GetDirectoryName(file),"备用",".gpg",true)==Path.Combine(Path.GetDirectoryName(file),"备用.gpg")
            &&FileTarget(Path.GetDirectoryName(file),Path.GetFileName(file),".gpg",false)==file,"file picker extension and open match");
        bool blocked=false;
        try{FileTarget(Path.GetDirectoryName(file),Path.GetFileName(file),".gpg",true);}catch(Notice){blocked=true;}
        Checks.Assert(blocked,"custom picker refuses overwrite");
        search.Text="example-api-key";Pump();
        Checks.Assert(results.Items.Count==1 && selected==1,"UI search");
        Click("编辑");
        Change(true);
        Checks.Assert(Desc<System.Windows.Controls.Button>(detail).Any(b=>(string)b.ToolTip=="更换图标 · 钥匙 / 靛蓝"),"cancel icon selection preserves original");
        Change(false);
        Desc<System.Windows.Controls.TextBox>(detail).First().Text="示例修改";
        var original=items[1].Get("type");var originalKey=items[1].Get("key");
        Click("暂存");
        Checks.Assert(staged==1&&items[1].Get("title")=="示例修改"&&((Map)vault.Root.Items().Children[1]).Get("title")!="示例修改","UI stage");
        Checks.Assert(rows[1].Glyph==Marks[4]&&rows[1].Hue==InkColors[4]&&items[1].Get(IconField)=="cloud.rose","staged icon shared by detail and list");
        Click("新建");
        Desc<System.Windows.Controls.TextBox>(detail).First().Text="新密码";
        Click("生成密码");
        Click("全部保存");
        Checks.Assert(staged==0&&items.Length==3&&items[2].Get("password").Length==24&&items[2].Node("type")==null&&selected==2,"UI generate and batch save without type");
        search.Text="不会匹配的标题";Pump();Checks.Assert(selected<0,"UI empty state");
        search.Clear();Pump();
        Checks.Assert(results.Items.Count==3,"unfiltered entries");
        Later(()=>{last=DateTime.UtcNow.AddMinutes(-6);Tick();});
        Checks.Assert(!Ask("自动锁定测试")&&dismiss==null,"lock dismisses active modal");
        Pump();
        Checks.Assert(vault==null && rows==null && !editing,"UI idle lock");
        using(var v=Vault.Open(file,key)){
            var a=(Map)v.Root.Items().Children[1];
            Checks.Assert(a.Get("type")==original&&a.Get("key")==originalKey,"legacy metadata and secret unchanged");
            Checks.Assert(Appearance.Read(a).Code=="cloud.rose"&&((Map)v.Root.Items().Children[2]).Get(IconField)=="key.blue","encrypted icon and default exact readback");
            Checks.Assert(a.Get("title")=="示例修改" && a.Get("service")=="Example Service" && a.Tags().Length==2,"reload and preserve custom data");
            v.Export(file+".copy");Checks.Assert(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(file+".copy")),"encrypted export");
        }
    }
    void FillSample(){
        draft=Doc.Empty();
        var names=new[]{"工作邮箱","代码托管","项目看板","云端存储","开发环境","团队文档","设计素材","测试设备"};
        var descriptions=new[]{"lin@example.com","GitHub","产品组","文档备份","本地调试","知识库","设计组","移动端"};
        var symbols=new[]{1,2,8,4,13,6,16,10};
        for(int i=0;i<names.Length;i++) {
            var a=new Map();a.Put("title",names[i]);a.Put(i==0?"username":"service",descriptions[i]);a.Put("id","example-"+i);
            a.Put(IconField,new Appearance(symbols[i],i%8).Code);a.Put("password","sample-only");a.Put("url",i==1?"https://github.com":i==0?"https://mail.example.com":"https://example.org");
            var labels=new YamlDotNet.RepresentationModel.YamlSequenceNode(Doc.Str("工作"));
            if(i<3)labels.Add(Doc.Str("常用"));
            a.Add("tags",labels);
            if(i<2)a.Put("x-favorite","1");
            draft.Items().Add(a);
        }
    }
    public void PreviewSample(string file,string password){
        Title="小钥界面样例";path=file;FillSample();
        File.Copy(Path.GetFullPath("src/key.ico"),Path.Combine(Path.GetDirectoryName(file),"示例图标.ico"));
        for(int n=1;n<=15;n++){
            var entry=new Map();entry.Put("title","滚动测试 "+n);entry.Put("id","scroll-"+n);
            draft.Items().Add(entry);
        }
        vault=Vault.Create(path,password);vault.Save(draft);Build();
    }
    public void Screens(){
        void Render(string file,int w=1060,int h=680) {
            var root=(System.Windows.FrameworkElement)Content;
            root.Measure(new System.Windows.Size(w,h));root.Arrange(new System.Windows.Rect(0,0,w,h));root.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(w,h,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using(var f=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file+".png")))png.Save(f);
            Console.WriteLine("PASS "+file);
        }
        path=System.Reflection.Assembly.GetExecutingAssembly().Location;
        Gate();Render("gate");
        path="keys.gpg";
        FillSample();
        Build();Render("home");
        Checks.Assert(WindowStyle==System.Windows.WindowStyle.None&&System.Windows.Shell.WindowChrome.GetWindowChrome(this)!=null,"custom window frame");
        Later(()=>{Render("icons",900,610);dismiss();});
        PickIcon(Appearance.Read(items[0]),"保存图标");
        Later(()=>{Render("custom",900,610);dismiss();});
        PickIcon(new Appearance{Picture=IconPicture.FromFile(Path.GetFullPath("src/key.ico"))},"保存图标","https://example.org/path",true);
        Later(()=>{Render("confirm",836,540);dismiss();});
        Ask("将敏感内容复制到剪贴板？\n本次解锁期间不再询问。30 秒后会尝试清除。","确认复制");
        path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sample.gpg");
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        timer.Tick+=(s,e)=>{timer.Stop();Render("picker",836,540);dismiss();};
        timer.Start();PickFile("另存加密备份","示例备份.gpg",".gpg");
        path="keys.gpg";
        Checks.Assert(Desc<System.Windows.Controls.TextBlock>(sidebar).Any(t=>t.Text.Trim()=="Agent 授权"),"agent controls visible in navigation");
        AgentPage();Render("agents-off");
        ConnectPage();Render("mcp-config",825,507);
        var temporary=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N")+".bin");
        using(broker=new AgentBroker(new AgentAudit(temporary))){
            Navigation();AgentPage();Render("waiting");
            var demo=broker.Join("Codex",false);
            AllowPage(demo);Render("grant");
            var op=Desc<System.Windows.Controls.ComboBox>(detail).Single(c=>c.Items.Contains(AgentBroker.Actions[6]));
            Checks.Assert(!op.Items.Contains(AgentBroker.Actions[3])&&op.Items.Contains(AgentBroker.Actions[7]),"same user sees proxies and no Windows configuration");
            op.SelectedItem=AgentBroker.Actions[6];Render("grant-proxy",940,1000);
            Checks.Assert(Desc<System.Windows.Controls.ComboBox>(detail).Any(c=>c.Items.Contains("5 次")&&c.SelectedIndex==1),"proxy quota default");
            op.SelectedItem=AgentBroker.Actions[8];Render("grant-plain",940,1000);
            Checks.Assert(Desc<System.Windows.Controls.CheckBox>(detail).Any(c=>c.IsChecked==false&&c.Visibility==System.Windows.Visibility.Visible),"plaintext requires fresh consent");
            Checks.Assert(Desc<System.Windows.Controls.ComboBox>(detail).Any(c=>c.Items.Contains("15 分钟")&&!c.IsEnabled&&c.SelectedIndex==0),"plaintext one-time only");
            broker.Allow(demo,0,"sample","sample-only-12345",0,15,"");
            AgentPage();Render("agents-on",825,507);AuditPage();Render("agent-log");
        }
        broker=null;File.Delete(temporary);Navigation();ShowDetail();Render("after-disconnect");
        Checks.Assert(Desc<System.Windows.Controls.TextBlock>(sidebar).Any(t=>t.Text.Trim()=="管理"),"tag management entry");
        ManageTags();Render("tags",825,507);
        ConfirmTag("工作");Render("confirm-tag",825,507);
        Checks.Assert(Desc<System.Windows.Controls.TextBlock>(detail).Any(t=>t.Text.Contains("8 条凭据")),"affected count visible");
        tag="工作";Stage(draft.WithoutTag("工作"),0);
        Checks.Assert(tag==null && items.Length==8 && AllTags().SequenceEqual(new[]{"常用"}),"staged deletion clears active filter");
        Stage(draft.WithoutTag("常用"),0);ManageTags();Render("no-tags");
        Checks.Assert(AllTags().Length==0 && items.Length==8,"last tag removed without credential loss");
        Edit(1);Render("edit",825,507);ShowDetail();Tools();Render("tools");
        Checks.Assert(Desc<System.Windows.Controls.TextBlock>(detail).Any(t=>t.Text=="查看开源许可"),"license entry in settings");
        Later(()=>{
            Render("licenses",900,610);
            Checks.Assert(Desc<System.Windows.Controls.TextBlock>(overlay).Any(t=>t.Text.Contains("Colence123")&&t.Text.Contains("Antoine Aubry")),"both licenses in dialog");
            dismiss();
        });
        ShowLicenses();
        path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test.gpg");Gate();Render("create",825,507);
    }
}
