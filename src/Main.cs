using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

[assembly: AssemblyTitle("小钥 · 本地密码库")]
[assembly: AssemblyVersion("3.3.0.0")]

static class Program {
    public static Stream Asset(string item)=>Assembly.GetExecutingAssembly().GetManifestResourceStream(item);
    [STAThread] static int Main(string[] args) {
        if(args.Length>0 && args[0]=="--mcp")return AgentMcp.Run(args);
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
            if(new AssemblyName(e.Name).Name!="YamlDotNet") return null;
            using(var sr=new BinaryReader(Asset("YamlDotNet.dll"))) return Assembly.Load(sr.ReadBytes((int)sr.BaseStream.Length));
        };
#if TEST
        try { Checks.Run(); } catch(Exception e) {Console.WriteLine(e.GetType().Name+" "+e.Message);Console.WriteLine(e.StackTrace);return 1;}
#else
        try {
            var app=Init();
            app.Run(new Home());
        } catch(Exception) {Home.ErrorPanel();return 1;}
#endif
        return 0;
    }
    public static Application Init() {
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
        var app=new Application();
        using(var s=Asset("Style.xaml")) app.Resources=(ResourceDictionary)XamlReader.Load(s);
        return app;
    }
}
