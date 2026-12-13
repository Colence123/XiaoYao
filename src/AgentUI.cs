using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

sealed partial class Home {
    AgentBroker broker;
    volatile bool agentDirty;
    bool agentPage,agentOverview;
    string profile="Codex";

    void StopAgents(){
        var current=broker;broker=null;
        current?.Dispose();agentDirty=false;
    }
    void AgentTick(){
        var current=broker;
        if(current==null)return;
        try{current.Sweep();}catch(Notice){}
        if(current.Faulted){
            StopAgents();Navigation();if(agentPage)AgentPage();Tell("代理因通信或审计错误已停止。",true);return;
        }
        if(agentDirty){
            agentDirty=false;
            if(agentPage&&agentOverview)AgentPage();
            else if(!agentPage&&current.Peers.Length>0)Tell("Agent 连接或授权有更新，请查看「Agent 授权」。");
        }
    }
    static ComboBox Choice(string[] list,int selectedIndex=0)=>new ComboBox{ItemsSource=list,SelectedIndex=selectedIndex,Height=38,FontSize=13};
    void AgentView(UIElement body,UIElement controls,bool overview=false){
        Page(body,controls);agentPage=true;agentOverview=overview;
    }
    static Border Section(UIElement body){
        var box=Box(body,White,12,15,Line);box.Margin=M(b:13);return box;
    }
    void AgentPage(){
        var service=broker;
        var header=LineUp(T("Agent 授权",21,Ink,true),null,Btn("操作记录",AuditPage,Blue,White,"\uE81C"));
        header.Margin=M(b:18);
        var panel=Stack(header);
        if(service==null) {
            var intro=Stack(T("代理已关闭",16,Ink,true,6),Para("启动后，先核对连接码，再为每个连接选择凭据、操作和有效期。",13,Muted));
            panel.Children.Add(Section(intro));
            var mode=Choice(new[]{"独立 Windows 账户（推荐）","同账户 · 仅限可信 Agent"});
            var account=Input();
            var name=Field("运行 Agent 的本地用户名",Frame(account));
            var notice=Para("",12,Muted,12);
            void Mode(){
                name.Visibility=mode.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
                notice.Foreground=B(mode.SelectedIndex==0?Muted:Red);
                notice.Text=mode.SelectedIndex==0?"使用不同的标准用户运行 Agent。请限制其对密码库目录、程序和桌面的访问。":"同账户下的程序可能访问你的文件、窗口和进程。此模式禁止写入 Windows 凭据。";
            }
            mode.SelectionChanged+=(s,e)=>Mode();Mode();
            panel.Children.Add(Field("连接范围",mode));panel.Children.Add(name);panel.Children.Add(notice);
            var launch=ActionBtn("启动本地代理",()=>{
                if(staged!=0){Tell("请先保存或放弃暂存的修改。",true);return;}
                var own=WindowsIdentity.GetCurrent().User;var user=own;
                if(mode.SelectedIndex==0){
                    string value=account.Text.Trim();
                    if(value.Length==0||value.IndexOfAny(new[]{'\\','/','@',':','\r','\n'})>=0){Tell("请输入本机独立账户的用户名。",true);return;}
                    try{
                        user=(SecurityIdentifier)new NTAccount(Environment.MachineName,value).Translate(typeof(SecurityIdentifier));
                        if(user.Equals(own)||!user.IsAccountSid())throw new ArgumentException();
                    }catch{Tell("找不到独立账户，或选择了当前用户。",true);return;}
                }
                AgentBroker candidate=null;
                try{
                    candidate=new AgentBroker(AgentAudit.ForVault(path));
                    candidate.Start(user);broker=candidate;broker.Changed+=()=>agentDirty=true;
                    Navigation();AgentPage();
                }catch{candidate?.Dispose();broker=null;Tell("启动失败，请检查其他小钥窗口和本地审计目录权限。",true);}
            },"\uE768");
            launch.Height=41;panel.Children.Add(launch);
            panel.Children.Add(Para("\n锁定、关闭或保存库时，代理自动断开。Agent 调用不会延长解锁时间。",12,Muted));
        }else{
            var peers=service.Peers;var grants=service.Grants;
            var state=Stack(T(service.Isolated?"运行中  ·  独立账户":"运行中  ·  同账户",15,"#087765",true,5),
                Para(peers.Length+" 个连接    /    "+grants.Length+" 项授权    /    锁定时断开",12,Muted));
            if(service.Isolated)state.Children.Add(Para(service.Account,12,Muted));
            panel.Children.Add(Section(state));
            if(service.ConfigResult!=null)panel.Children.Add(Para(service.ConfigResult,13,service.ConfigFailed?Red:Ink,12));
            if(!service.Isolated)panel.Children.Add(Para("同账户模式不提供进程隔离，仅适用于可信 Agent。",12,Red,12));
            if(peers.Length==0)panel.Children.Add(Section(Stack(T("等待 Agent 连接",15,Ink,true,7),
                Para("复制下方接入配置，在客户端启用 MCP，然后调用 vault_connect。",13,Muted))));
            foreach(var peer in peers){
                var grant=Btn("新增授权",()=>AllowPage(peer),Blue,"#E8EDFF");
                grant.VerticalAlignment=VerticalAlignment.Center;
                var info=Stack(T(peer.Agent,15,Ink,true,4),T(peer.Code,13,Muted));
                var connection=Stack(LineUp(info,null,grant));
                foreach(var g in grants.Where(g=>g.Peer==peer)){
                    var revoke=Btn("撤销",()=>{
                        try{service.Revoke(g);AgentPage();Tell("已撤销授权");}catch(Notice ex){Tell(ex.Message,true);}
                    },Red,"#FFF0F2");
                    revoke.VerticalAlignment=VerticalAlignment.Center;
                    var grantInfo=Stack(Para(NameOf(items[g.Index])+"  ·  "+AgentBroker.Actions[g.Op],13,Ink),
                        Para(g.Id+"   "+g.Duration+"   "+g.State,12,Muted));
                    if(g.Parameter!="")grantInfo.Children.Add(Para(g.Parameter,12,Muted));
                    if(g.FileTarget!=null)grantInfo.Children.Add(Para(g.FileTarget,12,Muted));
                    var row=LineUp(grantInfo,null,revoke);row.Margin=M(t:12);connection.Children.Add(row);
                }
                panel.Children.Add(Section(connection));
            }
            panel.Children.Add(Para("客户端名由对方声明，请核对配对码。保存、暂存、锁定或退出时会撤销全部授权。",12,Muted,10));
        }
        AgentView(panel,LineUp(new Border(),Btn("返回凭据",ShowDetail,Muted),Btn("接入配置",ConnectPage,Blue,Cloud,"\uE943")),true);
    }
    public static string Config(string app,string name,string sid,bool toml){
        var args=new[]{"--mcp",name,sid};
        if(toml)return "[mcp_servers.xiaoyao]\ncommand = "+Wire.Json(app)+"\nargs = "+Wire.Json(args)+"\ntool_timeout_sec = 50";
        return "{\n  \"mcpServers\": {\n    \"xiaoyao\": {\n      \"command\": "+Wire.Json(app)+",\n      \"args\": "+Wire.Json(args)+"\n    }\n  }\n}";
    }
    void ConnectPage(){
        var select=Choice(AgentBroker.Profiles,Array.IndexOf(AgentBroker.Profiles,profile));
        var format=Choice(new[]{"TOML · Codex","JSON · MCP"},profile=="Codex"?0:1);
        var preview=Input();preview.IsReadOnly=true;preview.TextWrapping=TextWrapping.Wrap;preview.FontSize=12;
        preview.FontFamily=new System.Windows.Media.FontFamily("Consolas");preview.MinHeight=98;
        void RefreshConfig(){
            profile=AgentBroker.Profiles[select.SelectedIndex];
            preview.Text=Config(Assembly.GetExecutingAssembly().Location,profile,WindowsIdentity.GetCurrent().User.Value,format.SelectedIndex==0);
        }
        select.SelectionChanged+=(s,e)=>{format.SelectedIndex=select.SelectedIndex==0?0:1;RefreshConfig();};
        format.SelectionChanged+=(s,e)=>RefreshConfig();RefreshConfig();
        var p=Stack(T("接入配置",21,Ink,true,14),Para("将配置合并到对应客户端。独立账户需能执行程序，建议将 EXE 单独复制到双方可读、Agent 不可写的目录。",13,Muted,15),
            Field("客户端标记",select),Field("配置格式",format),Frame(preview),
            Para("\n1. 启动小钥代理，在客户端调用 vault_connect。\n2. 核对配对码，回到小钥选择「新增授权」。\n3. 让客户端调用 vault_status 获取授权编号，再使用对应工具。",13,Muted));
        AgentView(p,LineUp(new Border(),Btn("返回",AgentPage,Muted),ActionBtn("复制配置",()=>Copy(preview.Text,false),"\uE8C8")));
    }
    void AllowPage(Peer peer){
        var service=broker;
        if(service==null||!service.Peers.Contains(peer)){AgentPage();return;}
        var options=items.Select((a,i)=>new{Item=a,Index=i})
            .Where(x=>SecretKey(x.Item)!=null).ToArray();
        if(options.Length==0){Tell("请先添加凭据。",true);return;}
        int[] operations=peer.Isolated?new[]{6,7,0,1,4,2,5,3,8}:new[]{6,7,0,1,4,2,5,8};
        var choose=Choice(options.Select(x=>NameOf(x.Item)+"  ·  "+x.Item.Get("id")).ToArray(),-1);
        var field=Choice(Array.Empty<string>(),-1);
        var operation=Choice(new[]{"请选择目标和操作"}.Concat(operations.Select(i=>AgentBroker.Actions[i])).ToArray());
        var period=Choice(new[]{"仅一次 · 5 分钟内","15 分钟","1 小时","持续至断开或锁定"});
        var key=Input();
        var parameter=Field("模型名称",Frame(key));
        var quota=Choice(new[]{"1 次","5 次","20 次","50 次"});
        var budget=Field("调用上限 · 每次最多 1024 个输出 token",quota);
        period.SelectionChanged+=(s,e)=>{
            quota.IsEnabled=period.SelectedIndex!=0;
            if(!quota.IsEnabled)quota.SelectedIndex=0;
        };
        var destination=Para("尚未选择",12,Muted);
        string file=null;
        var pick=Btn("选择文件",()=>{
            string chosen=PickFile("新建配置文件","xiaoyao.env",".env");
            if(chosen==null||broker!=service)return;
            if(!LocalConfig.Valid(chosen)||File.Exists(chosen)){
                file=null;destination.Text="请选择未使用的本地 .env 文件名。";destination.Foreground=B(Red);return;
            }
            file=chosen;destination.Text=file;destination.Foreground=B(Ink);
        },Blue,Cloud);
        var output=Field("新建 .env · 请避开同步目录和版本库",LineUp(destination,null,pick));
        var consent=new CheckBox{Content="我了解同账户程序可回读此文件，允许单次写入明文",Foreground=B(Red),FontSize=12,Margin=M(b:14)};
        var code=Input();code.MaxLength=4;
        var note=Para("",12,Muted,12);
        void UpdateFields(){
            if(choose.SelectedIndex<0)return;
            var a=options[choose.SelectedIndex].Item;
            var names=new[]{"key","token","secret","password"}.Where(k=>a.Get(k)!="").ToArray();
            field.ItemsSource=names;field.SelectedIndex=0;
        }
        void UpdateOp(){
            output.Visibility=budget.Visibility=consent.Visibility=Visibility.Collapsed;
            consent.IsChecked=false;file=null;destination.Text="尚未选择";destination.Foreground=B(Muted);
            if(operation.SelectedIndex<=0){
                note.Text="仅允许选择预设目标，Agent 无法修改地址。";
                note.Foreground=B(Muted);period.IsEnabled=true;parameter.Visibility=Visibility.Collapsed;return;
            }
            int op=operations[operation.SelectedIndex-1];
            bool config=op==3;
            bool proxy=AgentBroker.IsProxy(op),plain=op==8;
            if(op>=6)output.Visibility=Visibility.Visible;
            if(proxy)budget.Visibility=Visibility.Visible;
            if(plain)consent.Visibility=Visibility.Visible;
            parameter.Visibility=AgentBroker.Kind(op)=="verify"?Visibility.Collapsed:Visibility.Visible;
            ((TextBlock)parameter.Children[0]).Text=plain?"环境变量名 · 如 GH_TOKEN":config?"目标名称 · XiaoYao/ 下的专用项":"模型名称";
            int provider=AgentBroker.Provider(op);
            key.Text=provider==2?"gpt-4o-mini":provider==5?"deepseek-flash":"";
            period.IsEnabled=!config&&!plain;period.SelectedIndex=proxy?1:0;quota.SelectedIndex=proxy?1:0;
            note.Text=plain?"真实密钥将写入文件，撤销或锁定后依然可读。仅用于无法接入代理的软件。":
                proxy?AgentBroker.Targets[provider]+"\n写入本地地址、模型和限额访问码。持码者可发起付费对话，失败也计次。断开或锁定时失效。":
                config?"会在小钥当前用户的 Windows 凭据管理器中新建或覆盖该通用凭据。撤销授权不会清除已写入的值。":
                AgentBroker.Targets[op]+(AgentBroker.Kind(op)=="chat"?"\n允许向此服务发送消息，可能产生费用。":"\n仅返回认证结果。");
            note.Foreground=B(config||plain?Red:Muted);
        }
        choose.SelectionChanged+=(s,e)=>UpdateFields();operation.SelectionChanged+=(s,e)=>UpdateOp();UpdateOp();
        var p=Stack(T("新增授权",21,Ink,true,14),
            Section(Stack(T(peer.ToString(),15,Ink,true,5),Para("核对 Agent 返回的配对码。不要把主密码或密钥交给 Agent。",12,Muted))),
            Field("凭据 · 必选",choose),Field("使用字段",field),Field("允许的操作",operation),note,parameter,Field("有效期",period),
            budget,output,consent,Field("输入 Agent 配对码的最后 4 位",Frame(code)));
        var submit=ActionBtn("确认授权",()=>{
            if(broker!=service||!service.Peers.Contains(peer)){AgentPage();Tell("连接已断开。",true);return;}
            if(choose.SelectedIndex<0||field.SelectedItem==null){Tell("请选择凭据和字段。",true);return;}
            if(operation.SelectedIndex<=0){Tell("请选择允许的操作及目标。",true);return;}
            int op=operations[operation.SelectedIndex-1];var entry=options[choose.SelectedIndex];
            if((string)field.SelectedItem=="password"&&op!=3){Tell("网络操作仅支持 key、token 或 secret。",true);return;}
            if(!peer.Code.Substring(8).Equals(code.Text,StringComparison.OrdinalIgnoreCase)){Tell("配对码不一致，请核对来源。",true);return;}
            string param=key.Text.Trim();
            if(!AgentBroker.ValidParameter(op,param)){Tell(op==8?"变量名请用大写字母、数字和下划线，以 _KEY、_TOKEN 或 _SECRET 结尾。":"名称限 1–64 位英文字母、数字、点、横线或下划线，开头为字母或数字。",true);return;}
            if(op>=6&&file==null){Tell("请选择要新建的 .env 文件。",true);return;}
            if(op==8&&consent.IsChecked!=true){Tell("请先确认明文存储风险。",true);return;}
            int limit=AgentBroker.IsProxy(op)?new[]{1,5,20,50}[quota.SelectedIndex]:0;
            var target=op==8?"将真实密钥以明文写入 "+param+"，撤销不会删除。":
                AgentBroker.Targets[AgentBroker.Provider(op)]+(op==3?param:param==""?"":"\n模型 "+param);
            if(limit>0)target+="\n最多 "+limit+" 次付费调用，每次最多 1024 个输出 token。";
            if(op>=6)target+="\n\n新建文件\n"+file;
            int duration=new[]{0,15,60,-1}[period.SelectedIndex];
            if(!Ask("允许 "+peer+" 使用「"+NameOf(entry.Item)+"」的 "+field.SelectedItem+" 字段？\n\n"+AgentBroker.Actions[op]+" · "+period.SelectedItem+"\n"+target+
                (op==3?"\n\n将覆盖同名项，撤销不会回滚写入。":""),"确认授权",op==8||op==3)||broker!=service)return;
            try{
                var value=entry.Item.Get((string)field.SelectedItem);
                if(op>=6)service.AllowFile(peer,entry.Index,entry.Item.Get("id"),value,op,duration,param,file,limit);
                else service.Allow(peer,entry.Index,entry.Item.Get("id"),value,op,duration,param);
                AgentPage();Tell("已授权，请调用 vault_status 查看编号。");
            }catch(Notice ex){Tell(ex.Message,true);}
        });
        AgentView(p,LineUp(new Border(),Btn("取消",AgentPage,Muted),submit));
    }
    void AuditPage(){
        try{
            var events=(broker?.Audit??AgentAudit.ForVault(path)).Lines;
            var p=Stack(T("操作记录",21,Ink,true,10),Para("最近 200 条。凭据 ID 以指纹显示，不保存请求正文或密钥。",12,Muted,16));
            if(events.Length==0)p.Children.Add(Section(Para("目前没有操作记录。")));
            if(selected>=0&&selected<items.Length)
                p.Children.Add(Para("当前选中凭据  #"+AgentAudit.Fingerprint(items[selected].Get("id")),12,Blue,10));
            foreach(string line in events)p.Children.Add(Section(Para(line,12,Ink)));
            AgentView(p,LineUp(new Border(),Btn("返回",AgentPage,Muted),Btn("刷新",AuditPage,Blue,Cloud)));
        }catch{Tell("无法读取审计记录，请核对当前账户和目录权限。",true);}
    }
}
