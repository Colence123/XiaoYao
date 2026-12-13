using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Map=YamlDotNet.RepresentationModel.YamlMappingNode;

sealed partial class Home {
    Action dismiss;
    Action cancelModals;
    Border overlay;
    const string IconField="x-xiaoyao-icon";
    static readonly string[] Shapes={"key","mail","terminal","lock","cloud","folder","web","person",
        "work","home","phone","pc","card","lightning","heart","star",
        "camera","music","game","shop","wifi","pin","chat","settings"};
    static readonly string[] Titles={"钥匙","邮件","代码","锁","云","文件夹","网络","用户",
        "工作","家","手机","电脑","卡片","闪电","爱心","星标",
        "相机","音乐","游戏","购物","无线","地点","消息","设置"};
    static readonly string[] Marks={"\uE8D7","\uE715","\uE943","\uE72E","\uE753","\uE8B7","\uE774","\uE77B",
        "\uE821","\uE80F","\uE8EA","\uE7F8","\uE8C7","\uE945","\uEB51","\uE735",
        "\uE722","\uE8D6","\uE7FC","\uE719","\uE701","\uE707","\uE8BD","\uE713"};
    static readonly string[] Colors={"blue","jade","violet","orange","rose","ocean","olive","slate"};
    static readonly string[] ColorNames={"靛蓝","青绿","紫罗兰","琥珀","玫红","湖蓝","草绿","石墨"};
    static readonly string[] InkColors={Blue,"#057C69","#8851BA","#B75A16","#C23D65","#1078A0","#547922","#50647E"};
    static readonly string[] Washes={"#E5EAFF","#D6F5ED","#F0E5FF","#FFEDDC","#FFE5EF","#D9F2FF","#E9F3D5","#E3EAF2"};
    struct Appearance {
        public int Shape,Color;
        public IconPicture Picture;
        public Appearance(int shape,int color){Shape=shape;Color=color;Picture=null;}
        public string Code=>Picture?.Code??Shapes[Shape]+"."+Colors[Color];
        public string Caption=>Picture==null?Titles[Shape]+" / "+ColorNames[Color]:"自定义图片";
        public static Appearance Read(Map item){
            var picture=IconPicture.Read(item.Node(IconField) as YamlDotNet.RepresentationModel.YamlScalarNode);
            if(picture!=null)return new Appearance{Picture=picture};
            var a=item.Get(IconField).Split('.');
            if(a.Length!=2)return default;
            int i=Array.IndexOf(Shapes,a[0]),j=Array.IndexOf(Colors,a[1]);
            return i<0||j<0?default:new Appearance(i,j);
        }
        public EntryRow RowFor(Map item,int index)=>new EntryRow{Index=index,Title=NameOf(item),Info=Secondary(item),
            Picture=Picture?.Bitmap,Glyph=Picture==null?Marks[Shape]:"",Hue=InkColors[Color],Tint=Picture==null?Washes[Color]:White,Star=Starred(item)?"\uE735":""};
        public Border Badge(int size){
            var b=Picture==null?Box(IconText(Marks[Shape],size*.48,InkColors[Color]),Washes[Color],size*.27):
                Box(new Image{Source=Picture.Bitmap,Stretch=Stretch.Uniform},White,size*.27,Math.Max(2,size/10),Line);
            b.Width=b.Height=size;return b;
        }
    }
    bool WriteIcon(Map item,Appearance choice){
        if(item.Node(IconField)!=null&&!item.Get(IconField).StartsWith(IconPicture.Prefix,StringComparison.Ordinal)&&item.Get(IconField)!=Appearance.Read(item).Code){
            Tell("此凭据已有同名扩展数据，已保留原值。",true);return false;
        }
        item.Put(IconField,choice.Code);return true;
    }
    Button IconButton(Appearance initial,Action<Appearance> apply,bool edit,Func<string> address){
        var value=initial;
        Button b=null;
        void Paint(){
            b.Content=edit?(object)Row(value.Badge(32),IconText(" \uE70D",11)):value.Badge(48);
            b.ToolTip="更换图标 · "+value.Caption;
        }
        b=Btn("",()=>{
            var next=PickIcon(value,edit?"选用":staged>0?"暂存图标":"保存图标",address());
            if(!next.HasValue||next.Value.Code==value.Code)return;
            value=next.Value;if(edit)Paint();apply(value);
        },Ink,edit?White:"Transparent");
        b.Padding=new Thickness(edit?4:0);b.Margin=edit?new Thickness():M(r:12);
        if(edit)b.BorderThickness=new Thickness(1);
        System.Windows.Automation.AutomationProperties.SetName(b,"更换图标");Paint();return b;
    }
    Appearance? PickIcon(Appearance current,string action,string url="",bool showCustom=false){
        using(var lifetime=new CancellationTokenSource()){
        bool loading=false,custom=current.Picture!=null||showCustom;
        var builtIn=current.Picture==null?current:default(Appearance);
        IconPicture photo=current.Picture;
        var source=Input();
        try{source.Text=SiteIcon.Origin(url).IdnHost;}catch(Notice){source.Text="";}
        source.MaxLength=4096;
        var feedback=Para("",12,Muted);feedback.MinHeight=20;
        Button builtTab=null,customTab=null,local=null,fetch=null,reset=null;
        StackPanel preset=null,personal=null;
        var icons=new UniformGrid{Columns=8,Rows=3};
        var palette=new UniformGrid{Columns=8,Rows=1};
        var preview=Box(null,"Transparent",0);
        var summary=T("",15,Ink,true);
        void RefreshChoices(){
            current=custom&&photo!=null?new Appearance{Picture=photo}:builtIn;
            preview.Child=custom&&photo==null?Box(IconText("\uEB9F",23,Muted),Cloud,13,12,Line):current.Badge(52);
            preview.Child.SetValue(FrameworkElement.WidthProperty,52d);preview.Child.SetValue(FrameworkElement.HeightProperty,52d);
            summary.Text=custom&&photo==null?"选择一张图片":current.Caption;
            preset.Visibility=custom?Visibility.Collapsed:Visibility.Visible;
            personal.Visibility=custom?Visibility.Visible:Visibility.Collapsed;
            builtTab.Background=B(!custom?"#E4EAFF":Cloud);customTab.Background=B(custom?"#E4EAFF":Cloud);
            fetch.IsEnabled=local.IsEnabled=reset.IsEnabled=builtTab.IsEnabled=source.IsEnabled=!loading;
            for(int i=0;i<icons.Children.Count;i++){
                var b=(Button)icons.Children[i];
                b.Content=IconText(Marks[i],19,current.Shape==i?InkColors[current.Color]:Muted);
                b.Background=B(current.Shape==i?Washes[current.Color]:"Transparent");
                b.BorderBrush=B(current.Shape==i?InkColors[current.Color]:"Transparent");
            }
            for(int j=0;j<palette.Children.Count;j++){
                var b=(Button)palette.Children[j];
                var swatch=Box(j==current.Color?IconText("\uE73E",13,White):null,InkColors[j],13);
                swatch.Width=swatch.Height=26;b.Content=swatch;
                b.BorderBrush=B(current.Color==j?InkColors[j]:"Transparent");
            }
        }
        void Option(Panel area,string name,Action change){
            var b=Btn("",()=>{change();builtIn=current;RefreshChoices();},Ink,"Transparent",null,name);
            b.Height=38;b.Margin=new Thickness(2);b.Padding=new Thickness(1);b.BorderThickness=new Thickness(1);
            System.Windows.Automation.AutomationProperties.SetName(b,name);area.Children.Add(b);
        }
        for(int i=0;i<Shapes.Length;i++){int n=i;Option(icons,Titles[i],()=>current.Shape=n);}
        for(int i=0;i<Colors.Length;i++){int n=i;Option(palette,ColorNames[i],()=>current.Color=n);}
        void Status(string message,bool failed=false){
            feedback.Text=message;feedback.Foreground=B(failed?Red:Muted);
        }
        async void Load(Func<CancellationToken,Task<IconPicture>> read,string message){
            if(loading||lifetime.IsCancellationRequested)return;
            loading=true;Status(message);RefreshChoices();
            try{
                var picture=await read(lifetime.Token);
                if(lifetime.IsCancellationRequested)return;
                photo=picture;Status("已生成预览，保存后随密码库加密。");
            }catch(Notice ex){Status(ex.Message,true);}
            catch(Exception){Status("图片读取失败，请检查文件或网络。",true);}
            finally{loading=false;if(!lifetime.IsCancellationRequested)RefreshChoices();}
        }
        reset=Btn("恢复默认",()=>{builtIn=default;photo=null;custom=false;Status("");RefreshChoices();},Blue);
        preview.Margin=M(r:14);
        var head=LineUp(summary,preview,reset);head.Margin=M(b:12);
        builtTab=Btn("内置图标",()=>{custom=false;RefreshChoices();},Blue,Cloud);
        customTab=Btn("自定义",()=>{custom=true;RefreshChoices();},Blue,Cloud);
        builtTab.Margin=M(r:3);customTab.Margin=M(l:3);
        var tabs=Columns(builtTab,customTab);tabs.Margin=M(b:10);
        preset=Stack(Box(icons,Cloud,11,5),T("颜色",13,Muted,true),palette);
        ((TextBlock)preset.Children[1]).Margin=M(3,9,0,3);
        local=Btn("导入本地图片",()=>{
            string file=PickFile("导入本地图片",null,IconPicture.Extensions);
            if(file!=null)Load(ct=>Task.Run(()=>IconPicture.FromFile(file),ct),"正在处理图片…");
        },Blue,"#E9EDFF","\uE8E5");
        local.Height=40;
        fetch=Btn("获取网站图标",()=>{
            Uri origin;
            try{origin=SiteIcon.Origin(source.Text);}catch(Notice ex){Status(ex.Message,true);source.Focus();return;}
            source.Text=origin.IdnHost;
            Load(ct=>SiteIcon.Download(origin,ct),"正在获取网站图标…");
        },White,Blue);
        fetch.Margin=M(l:8);fetch.Height=40;
        var website=Field("网站域名或网址",LineUp(Frame(source),null,fetch));website.Margin=M(b:5);
        var hint=Para("支持 PNG、JPG、ICO、GIF、BMP，最大 6 MB。",12,Muted,13);hint.Margin=M(0,4,0,13);
        personal=Stack(local,hint,website,Para("仅点击时连接该网站，不发送原网址的路径或参数。",12,Muted,7),feedback);
        var body=Stack(head,tabs,preset,personal);
        RefreshChoices();
        bool Valid(){
            if(loading)return false;
            if(custom&&photo==null){Status("请先导入图片或获取网站图标。",true);return false;}
            return true;
        }
        try{
            return Modal("选择图标",body,action,454,Valid,custom?local:(Button)icons.Children[current.Shape])?(Appearance?)current:null;
        }finally{lifetime.Cancel();}
        }
    }

    void InstallFrame(){
        WindowStyle=WindowStyle.None;
        SourceInitialized+=(s,e)=>((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this)).AddHook(ChromeMenu);
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=38,GlassFrameThickness=new Thickness(0),
            UseAeroCaptionButtons=false,CornerRadius=new CornerRadius(0),ResizeBorderThickness=new Thickness(6)});
        var pane=new DockPanel();
        Button Caption(string mark,string title,Action run){
            var b=Tiny(mark,title,run,"#E0E8FA");b.Width=42;b.Height=32;b.MinHeight=30;b.Padding=M();
            WindowChrome.SetIsHitTestVisibleInChrome(b,true);return b;
        }
        var min=Caption("\uE921","最小化",()=>WindowState=WindowState.Minimized);
        var max=Caption("\uE922","最大化",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
        var exit=Caption("\uE8BB","关闭",Close);
        exit.MouseEnter+=(s,e)=>exit.Background=B(Red);exit.MouseLeave+=(s,e)=>exit.Background=Brushes.Transparent;
        var brand=Row(new Image{Source=Icon,Width=22,Height=22},T("  小钥",14,White,true));
        brand.Margin=M(l:13);
        var bar=Box(LineUp(new Border(),brand,Row(min,max,exit)),Navy,0);
        bar.Height=38;bar.Padding=M(r:5);
        DockAt(pane,bar);pane.Children.Add(surface);
        var frame=Box(pane,Cloud,0,0,"#9CAAC3");
        Content=frame;
        StateChanged+=(s,e)=>{
            bool full=WindowState==WindowState.Maximized;
            frame.BorderThickness=new Thickness(full?0:1);
            frame.Padding=new Thickness(full?6:0);
            max.Content=IconText(full?"\uE923":"\uE922",15,"#E0E8FA");
            max.ToolTip=full?"还原":"最大化";
            System.Windows.Automation.AutomationProperties.SetName(max,(string)max.ToolTip);
        };
    }
    IntPtr ChromeMenu(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled){
        const int WM_NCRBUTTONUP=0xA5,HTCAPTION=2,WM_SYSCOMMAND=0x112,SC_KEYMENU=0xF100;
        if((msg==WM_NCRBUTTONUP&&w.ToInt64()==HTCAPTION)||
            (msg==WM_SYSCOMMAND&&(w.ToInt64()&0xfff0)==SC_KEYMENU&&l.ToInt64()==32)){
            handled=true;
            var menu=new ContextMenu{PlacementTarget=this,Placement=msg==WM_SYSCOMMAND?PlacementMode.Top:PlacementMode.MousePoint};
            void Item(string label,Action command){
                var option=new MenuItem{Header=label};
                option.Click+=(sender,e)=>command();
                menu.Items.Add(option);
            }
            Item("最小化",()=>WindowState=WindowState.Minimized);
            Item(WindowState==WindowState.Maximized?"还原":"最大化",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
            Item("关闭",Close);menu.IsOpen=true;
        }
        return IntPtr.Zero;
    }
    // The image browser is a child of the icon picker. A lock cancels both frames.
    bool Modal(string title,UIElement body,string action,double width,Func<bool> validate=null,Control focus=null,bool danger=false,Action<Action> bindSubmit=null,bool child=false){
        if((dismiss!=null&&!child)||Dispatcher.HasShutdownStarted)return false;
        var parent=overlay;var exitParent=dismiss;var cancelParent=cancelModals;
        if(parent!=null)parent.Visibility=Visibility.Collapsed;
        var previous=Keyboard.FocusedElement;
        var loop=new DispatcherFrame();bool accepted=false;
        void End(){loop.Continue=false;}
        dismiss=End;
        cancelModals=()=>{accepted=false;End();cancelParent?.Invoke();};
        var cancel=Btn("取消",End,Muted,Cloud);
        void Submit(){
            if(validate!=null&&!validate())return;
            accepted=true;End();
        }
        bindSubmit?.Invoke(Submit);
        var confirm=Btn(action,Submit,White,danger?Red:Blue);
        confirm.Margin=M(l:9);confirm.MinWidth=82;cancel.MinWidth=70;
        var top=LineUp(T(title,18,Ink,true),null,Tiny("\uE711","关闭弹窗",End));
        var panel=new DockPanel();
        top.Margin=M(0,0,0,14);DockAt(panel,top);
        var foot=LineUp(new Border(),null,Row(cancel,confirm));foot.Margin=M(t:18);
        DockAt(panel,foot,Dock.Bottom);
        panel.Children.Add(Scroll(body));
        var card=Box(panel,White,17,22,Line);
        card.Padding=M(22,16,22,20);card.MaxWidth=width;
        card.VerticalAlignment=VerticalAlignment.Center;card.Margin=new Thickness(14);
        KeyboardNavigation.SetTabNavigation(card,KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(card,KeyboardNavigationMode.Cycle);
        overlay=Box(card,"#68101E38",0);
        var active=overlay;
        screen.IsEnabled=false;surface.Children.Add(active);
        Later(()=>{if(overlay==active)(focus??cancel).Focus();});
        try{Dispatcher.PushFrame(loop);}
        finally{
            surface.Children.Remove(active);overlay=parent;dismiss=exitParent;cancelModals=cancelParent;
            if(parent!=null)parent.Visibility=Visibility.Visible;
            screen.IsEnabled=parent==null&&!busy;
            if(previous is UIElement old&&old.IsVisible&&old.IsEnabled)old.Focus();
        }
        return accepted;
    }
    bool Ask(string question,string action="确认",bool destructive=false)=>
        Modal("请确认操作",Para(question,14,Ink),action,430,null,null,destructive);
    public static void ErrorPanel(){
        try{
            var w=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Width=380,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterScreen,FontFamily=new FontFamily("Microsoft YaHei UI"),Title="小钥"};
            var close=ActionBtn("关闭",w.Close);
            w.Content=Box(Stack(T("小钥",18,Ink,true,12),Para("操作已停止，请重新打开密码库。",14,Muted,18),close),White,0,22,Line);
            w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)w.Close();};w.ShowDialog();
        }catch(InvalidOperationException){Environment.ExitCode=1;}
    }
}
