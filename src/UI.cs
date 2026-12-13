using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using YamlDotNet.RepresentationModel;
using Map=YamlDotNet.RepresentationModel.YamlMappingNode;
using Seq=YamlDotNet.RepresentationModel.YamlSequenceNode;
using Scalar=YamlDotNet.RepresentationModel.YamlScalarNode;
using static System.Windows.Visibility;
using static System.Windows.HorizontalAlignment;

public sealed class EntryRow {
    public ImageSource Picture{get;set;}
    public string Title{get;set;}
    public string Info{get;set;}
    public string Glyph{get;set;}
    public string Star{get;set;}
    public string Hue{get;set;}
    public string Tint{get;set;}
    public int Index{get;set;}
}
sealed partial class Home:Window {
    EntryRow[] rows;
    bool changedPassword;
    Action conceal;
    DateTime concealAt;
    const string Ink="#172640",Muted="#64738B",Blue="#4659DA",Cloud="#F4F6FB",White="#FFFFFF",Line="#E3E8F2",Navy="#162443",Mint="#77E2CA",Red="#BD4051";
    static readonly Dictionary<string,string> Names=new Dictionary<string,string>{
        {"id","唯一 ID"},{"title","标题"},{"password","密码"},{"key","API Key"},{"token","令牌"},{"secret","密钥"},
        {"username","用户名"},{"url","网址"},{"service","服务"},{"notes","备注"},{"tags","标签"}
    };
    static string Label(string k)=>Names.TryGetValue(k,out string n)?n:k;
    static bool Private(string k)=>!new[]{"id","title","url","username","service","tags"}.Contains(k);
    static string NameOf(Map a)=>new[]{a.Get("title"),a.Get("id"),"未命名"}.First(t=>t.Length>0);
    static string Secondary(Map a)=>new[]{a.Get("username"),a.Get("service"),a.Get("url"),a.Get("id")}.FirstOrDefault(t=>t.Length>0)??"";
    static string SecretKey(Map a)=>new[]{"password","key","token","secret"}.FirstOrDefault(k=>a.Get(k).Length>0);
    static bool Starred(Map a)=>a.Get("x-favorite")=="1";
    static Brush B(string color) {var b=(SolidColorBrush)new BrushConverter().ConvertFromString(color);b.Freeze();return b;}
    static Thickness M(double l=0,double t=0,double r=0,double b=0)=>new Thickness(l,t,r,b);
    static TextBlock T(string text,double size=14,string color=Ink,bool bold=false,double bottom=0) =>
        new TextBlock {Text=text,Foreground=B(color),FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=M(b:bottom)};
    static TextBlock Para(string text,double size=13,string color=Muted,double bottom=0) {
        var p=T(text,size,color,false,bottom);p.TextWrapping=TextWrapping.Wrap;p.LineHeight=size*1.62;return p;
    }
    static TextBlock IconText(string glyph,double size=16,string color=Muted) {
        var i=T(glyph,size,color);i.FontFamily=new FontFamily("Segoe MDL2 Assets");i.HorizontalAlignment=Center;return i;
    }
    static StackPanel Stack(params UIElement[] all) {
        var s=new StackPanel();foreach(var e in all)s.Children.Add(e);return s;
    }
    static StackPanel Row(params UIElement[] all) {var s=Stack(all);s.Orientation=Orientation.Horizontal;return s;}
    static Border Box(UIElement e,string color=White,double radius=10,double inset=0,string edge=null) =>
        new Border{Child=e,CornerRadius=new CornerRadius(radius),Padding=new Thickness(inset),Background=B(color),
            BorderBrush=edge==null?null:B(edge),BorderThickness=new Thickness(edge==null?0:1)};
    static void DockAt(DockPanel panel,UIElement e,Dock side=Dock.Top) {DockPanel.SetDock(e,side);panel.Children.Add(e);}
    static DockPanel LineUp(UIElement middle,UIElement left=null,UIElement right=null) {
        var d=new DockPanel();if(left!=null)DockAt(d,left,Dock.Left);if(right!=null)DockAt(d,right,Dock.Right);d.Children.Add(middle);return d;
    }
    static Grid Columns(UIElement a,UIElement b,double width=0) {
        var g=new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition{Width=width==0?new GridLength(1,GridUnitType.Star):new GridLength(width)});
        g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        g.Children.Add(a);Grid.SetColumn(b,1);g.Children.Add(b);return g;
    }
    static ScrollViewer Scroll(UIElement c)=>new ScrollViewer{Content=c,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
    static Button Btn(string text,Action run,string color=Ink,string bg="Transparent",string glyph=null,string tip=null) {
        var b=new Button{Background=B(bg),Foreground=B(color),FontSize=13,MinHeight=34,ToolTip=tip};
        if(glyph!=null) {
            var i=IconText(glyph,15,color);
            b.Content=text==""?(object)i:Row(i,T("  "+text,13,color,true));
        } else b.Content=T(text,13,color,true);
        b.Click+=(s,e)=>run();
        return b;
    }
    static Button ActionBtn(string text,Action action,string glyph=null)=>Btn(text,action,White,Blue,glyph);
    static Button Tiny(string glyph,string tip,Action action,string color=Muted) {
        var b=Btn("",action,color,"Transparent",glyph,tip);
        b.Padding=new Thickness(8);b.Width=34;System.Windows.Automation.AutomationProperties.SetName(b,tip);return b;
    }
    static ContextMenu EditMenu(bool masked=false){
        var menu=new ContextMenu();
        void Add(string label,RoutedUICommand command){
            var option=new MenuItem{Header=label,Command=command};
            menu.Opened+=(s,e)=>option.CommandTarget=menu.PlacementTarget;
            menu.Items.Add(option);
        }
        if(!masked){Add("剪切",ApplicationCommands.Cut);Add("复制",ApplicationCommands.Copy);}
        Add("粘贴",ApplicationCommands.Paste);Add("全选",ApplicationCommands.SelectAll);
        return menu;
    }
    static TextBox Input(string text="")=>new TextBox{Text=text,FontSize=14,MinHeight=24,VerticalContentAlignment=VerticalAlignment.Center,ContextMenu=EditMenu()};
    static Border Frame(UIElement f) {
        var b=Box(f,White,8,0,"#D5DDED");b.Padding=M(11,5,9,5);b.MinHeight=40;
        b.IsKeyboardFocusWithinChanged+=(s,e)=>b.BorderBrush=B((bool)e.NewValue?Blue:"#D5DDED");
        return b;
    }
    static StackPanel Field(string label,UIElement input) {
        var p=Stack(T(label,13,Muted,true,6),input);p.Margin=M(b:15);return p;
    }
    class Secret {
        public PasswordBox HiddenBox=new PasswordBox{FontSize=15,MinHeight=26,PasswordChar='●',ContextMenu=EditMenu(true)};
        public TextBox Shown=Input();
        public Border Body;
        public string Value {get=>Shown.Visibility==Visible?Shown.Text:HiddenBox.Password; set{Hide();HiddenBox.Password=value;}}
        Button toggle;
        public Secret(string s="") {
            HiddenBox.Password=s; Shown.Visibility=Collapsed;
            Shown.IsUndoEnabled=false;InputMethod.SetIsInputMethodEnabled(Shown,false);
            var g=new Grid();g.Children.Add(HiddenBox);g.Children.Add(Shown);
            toggle=Tiny("\uE7B3","显示或隐藏",()=>{
                if(Shown.Visibility==Visible){Hide();HiddenBox.Focus();}
                else{Shown.Text=HiddenBox.Password; HiddenBox.Clear();HiddenBox.Visibility=Collapsed;Shown.Visibility=Visible;
                     Shown.Focus();Shown.CaretIndex=Shown.Text.Length;toggle.Content=IconText("\uE890",15,Blue);}
            });
            Body=Frame(LineUp(g,null,toggle));
        }
        public void Hide() {
            if(Shown.Visibility!=Visible)return;
            HiddenBox.Password=Shown.Text;Shown.Clear();
            HiddenBox.Visibility=Visible;Shown.Visibility=Collapsed;toggle.Content=IconText("\uE7B3",15);
        }
    }
    string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"keys.gpg");
    Vault vault;
    Map draft;
    Map[] items;
    int selected=-1,staged;
    bool favorites;
    string tag=null;
    bool alphabetical,busy,editing,refreshing,lockPending,allowCopy;
    Action saveEdit;
    Grid surface=new Grid();
    Border screen,toast;
    TextBlock message;
    DockPanel sidebar;
    ListBox results;
    TextBox search;
    TextBlock caption;
    Border detail;
    readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    DateTime last=DateTime.UtcNow,noticeUntil,clearAt;
    uint clip;
    int mins=5;
    [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();

    public Home() {
        Title="小钥  ·  本地密码库";Width=1070;Height=715;MinWidth=836;MinHeight=540;
        MinHeight=Math.Min(MinHeight,SystemParameters.WorkArea.Height);
        MinWidth=Math.Min(MinWidth,SystemParameters.WorkArea.Width);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;Background=B(Cloud);UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        using(var stream=Program.Asset("key.ico"))Icon=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        InstallFrame();screen=Box(null,Cloud,0);surface.Children.Add(screen);
        message=Para("",13,White);
        toast=Box(message,Navy,10,13);toast.HorizontalAlignment=Center;toast.VerticalAlignment=VerticalAlignment.Bottom;
        toast.MaxWidth=490;toast.Margin=M(b:22);toast.Visibility=Collapsed;toast.IsHitTestVisible=false;surface.Children.Add(toast);
        Deactivated+=(s,e)=>conceal?.Invoke();
        PreviewKeyDown+=Keys;PreviewMouseDown+=(s,e)=>Touch();PreviewMouseMove+=(s,e)=>Touch();PreviewMouseWheel+=Wheel;
        Closing+=(s,e)=>{if(dismiss!=null){e.Cancel=true;dismiss();return;}if(busy || !Discard())e.Cancel=true;};
        Closed+=(s,e)=>{clock.Stop();StopAgents();ClearClip();vault?.Dispose();SystemEvents.SessionSwitch-=Switch;SystemEvents.PowerModeChanged-=Power;};
        SystemEvents.SessionSwitch+=Switch;SystemEvents.PowerModeChanged+=Power;
        clock.Tick+=(s,e)=>Tick();clock.Start();
        Gate();
    }
    void Switch(object s,SessionSwitchEventArgs e) {if(e.Reason==SessionSwitchReason.SessionLock) Dispatcher.BeginInvoke(new Action(()=>Lock(true)));}
    void Power(object s,PowerModeChangedEventArgs e) {if(e.Mode==PowerModes.Suspend)Dispatcher.BeginInvoke(new Action(()=>Lock(true)));}
    void Touch(){last=DateTime.UtcNow;}
    static double WheelDistance(int delta,int lines,double lineHeight,double page){
        return delta/120d*.8*(lines<0?page:Math.Min(page,lines*lineHeight));
    }
    void Wheel(object sender,MouseWheelEventArgs e){
        Touch();
        if(e.Handled||e.Delta==0||(Keyboard.Modifiers&ModifierKeys.Control)!=0)return;
        var node=e.OriginalSource as DependencyObject;
        while(node!=null){
            if(node is ScrollViewer scroll&&scroll.ScrollableHeight>0){
                double step=scroll.TemplatedParent is ListBox list?(list==results?68:46):16;
                double change=WheelDistance(e.Delta,SystemParameters.WheelScrollLines,step,scroll.ViewportHeight);
                if(change==0){e.Handled=true;return;}
                double dest=Math.Max(0,Math.Min(scroll.ScrollableHeight,scroll.VerticalOffset-change));
                if(dest!=scroll.VerticalOffset){
                    scroll.ScrollToVerticalOffset(dest);e.Handled=true;return;
                }
            }
            node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
        }
    }
    void Tick(){
        var now=DateTime.UtcNow;
        if(now>=concealAt)conceal?.Invoke();
        if(now>=noticeUntil && !busy)toast.Visibility=Collapsed;
        if(clip!=0 && now>=clearAt)ClearClip();
        AgentTick();
        if(vault!=null && now-last>=TimeSpan.FromMinutes(mins))Lock(true);
        else if((editing||staged>0) && !busy && now-last>=TimeSpan.FromMinutes(mins)-TimeSpan.FromSeconds(30))
            Tell("即将自动锁定，请及时保存修改。",true);
    }
    void Tell(string text,bool error=false) {
        message.Text=text;toast.Background=B(error?"#A83249":Navy);toast.Visibility=Visible;noticeUntil=DateTime.UtcNow.AddSeconds(error?6:3);
    }
    bool Discard()=> (!editing && staged==0) || Ask("放弃尚未保存的修改？","放弃修改",true);
    void Lock(bool automatic=false) {
        cancelModals?.Invoke();
        if(busy){StopAgents();lockPending=true;return;}
        if(!automatic && !Discard())return;
        StopAgents();
        bool dirty=editing||staged>0;
        tagCounts=Array.Empty<KeyValuePair<string,int>>();
        FocusManager.SetFocusedElement(this,null);
        ClearClip();vault?.Dispose();vault=null;indexText=null;rows=null;count=null;items=null;draft=null;selected=-1;favorites=false;tag=null;
        allowCopy=editing=false;staged=0;saveEdit=null;results=null;detail=null;sidebar=null;search=null;caption=null;
        toast.Visibility=Collapsed;Gate();
        if(changedPassword)Tell("主密码已更换，请使用新密码解锁。");
        else if(automatic)Tell(dirty?"已自动锁定，未保存的更改已丢弃。":"已自动锁定");
        changedPassword=false;
    }
    async void Work(Action task,Action done,string text,Action<string> fail=null) {
        if(busy)return;
        busy=true;screen.IsEnabled=false;Cursor=Cursors.Wait;Tell(text);
        try {
            await Task.Run(task);
            toast.Visibility=Collapsed;
            done();Touch();
        }catch(Exception ex){
            string msg=ex is Notice?ex.Message:ex is UnauthorizedAccessException?"没有文件访问权限，请检查目录。":
                ex is IOException?"文件不存在、已被占用或无法写入。请检查目录和权限。":"操作失败，请检查 GPG 和文件格式。";
            if(fail==null)Tell(msg,true);else {toast.Visibility=Collapsed;fail(msg);}
        }finally{
            busy=false;screen.IsEnabled=true;Cursor=null;
            if(lockPending){lockPending=false;Lock(true);}
        }
    }
    void ClearClip() {
        if(clip==0)return;
        try {if(GetClipboardSequenceNumber()==clip)Clipboard.Clear();clip=0;} catch(COMException){}
    }
    void Copy(string value,bool secret) {
        if(value.Length==0){Tell("字段为空");return;}
        if(secret&&!allowCopy) {
            var before=vault;
            if(!Ask("将敏感内容复制到剪贴板？\n本次解锁期间不再询问。30 秒后会尝试清除。","确认复制") || before!=vault)return;
            allowCopy=true;
        }
        try{
            var d=new DataObject();d.SetText(value,TextDataFormat.UnicodeText);
            d.SetData("CanIncludeInClipboardHistory",new MemoryStream(new byte[4]));
            d.SetData("CanUploadToCloudClipboard",new MemoryStream(new byte[4]));
            d.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(d,true);
            clip=GetClipboardSequenceNumber();clearAt=DateTime.UtcNow.AddSeconds(30);
            Tell("已复制，30 秒后自动清除");
        }catch(COMException){Tell("剪贴板被占用，请重试。",true);}
    }
    void Keys(object s,KeyEventArgs e) {
        Touch();
        if(dismiss!=null){
            if(e.Key==Key.Escape&&!(e.OriginalSource is ComboBox open&&open.IsDropDownOpen)){dismiss();e.Handled=true;}
            else if(e.Key==Key.L&&Keyboard.Modifiers==ModifierKeys.Control&&vault!=null){cancelModals?.Invoke();e.Handled=true;Later(()=>Lock());}
            return;
        }
        if(busy||vault==null)return;
        if(Keyboard.Modifiers==ModifierKeys.Control) {
            switch(e.Key){
                case Key.L:Lock();break;
                case Key.S:if(editing)saveEdit?.Invoke();else if(staged>0)Commit(draft,selected);break;
                case Key.F:if(Leave()){Refresh(selected);search.Focus();search.SelectAll();}break;
                case Key.N:if(Leave())Edit(-1);break;
                case Key.E:if(!editing&&selected>=0)Edit(selected);break;
                case Key.D:if(!editing&&selected>=0)CopyMain(items[selected]);break;
                default:return;
            }
            e.Handled=true;
        } else if(e.Key==Key.Escape) {
            if(editing){if(Leave())ShowDetail();}
            else if(search.Text!="")search.Clear();else ShowDetail();
            e.Handled=true;
        }
    }
    bool Leave(){if(editing && !Ask("放弃当前表单的修改？","放弃修改",true))return false;if(vault==null)return false;editing=false;saveEdit=null;return true;}
    void Later(Action run){Dispatcher.BeginInvoke(DispatcherPriority.Input,run);}
    void SetScreen(UIElement view) {conceal=null;screen.Child=view;}
    UIElement Brand() {
        var logo=new Image{Source=Icon,Width=32,Height=32,Margin=M(r:10)};
        return Row(logo,T("小钥",20,White,true));
    }
    UIElement Dial() {
        var canvas=new Canvas{Width=260,Height=260};
        void Circle(double r,string stroke,double w,string fill="Transparent") {
            var c=new System.Windows.Shapes.Ellipse{Width=r*2,Height=r*2,Stroke=B(stroke),StrokeThickness=w,Fill=B(fill)};
            Canvas.SetLeft(c,130-r);Canvas.SetTop(c,130-r);canvas.Children.Add(c);
        }
        Circle(124,"#293C61",1);Circle(110,"#3C5384",1,"#1D3053");Circle(80,"#6580C2",1,"#263E6C");
        for(int i=0;i<60;i++) {
            double t=i*Math.PI/30,r=i%5==0?88:95;
            var line=new System.Windows.Shapes.Line{X1=130+r*Math.Sin(t),Y1=130-r*Math.Cos(t),X2=130+101*Math.Sin(t),Y2=130-101*Math.Cos(t),
                Stroke=B(i%5==0?Mint:"#647FAB"),StrokeThickness=i%5==0?3:1.3};
            canvas.Children.Add(line);
        }
        Circle(71,"#5673B7",2,"#344F88"); Circle(56,"#849EFF",1,"#5269E6");
        var keyhole=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 130,103 A 17,17 0 0 1 138,135 L 143,154 Q 143,157 140,157 L 120,157 Q 117,157 117,154 L 122,135 A 17,17 0 0 1 130,103 Z"),Fill=B(White)};
        canvas.Children.Add(keyhole);
        var mark=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 123,12 L137,12 130,22 Z"),Fill=B(Mint)};
        canvas.Children.Add(mark);
        return new Viewbox{Child=canvas,Margin=M(8,20,8,20),MaxHeight=256};
    }
    void Choose(bool create) {
        var result=PickFile(create?"新建密码库":"打开密码库",create?"新密码库.gpg":null,".gpg");
        if(result==null)return;
        path=result;Gate();
    }
    void Gate() {
        bool create=!File.Exists(path);
        var left=new DockPanel();
        DockAt(left,Brand());DockAt(left,Row(IconText("\uE72E",14,Mint),T("   GPG   /   AES-256",12,"#BCD1F1",true)),Dock.Bottom);left.Children.Add(Dial());
        var password=new Secret();var repeat=new Secret();
        var status=Para("",12,Red);status.MinHeight=23;
        var picker=Btn(Path.GetFileName(path),()=>Choose(false),Muted,Cloud,"\uE8B7",path);
        picker.HorizontalAlignment=HorizontalAlignment.Left;picker.MaxWidth=280;
        void Go() {
            if(busy)return;
            var p=password.Value;
            if(p.Length==0){status.Text="请输入主密码";return;}
            if(create&&(p.Length<12||p!=repeat.Value)){status.Text="新密码至少 12 位，两次输入需一致。";return;}
            password.Value="";repeat.Value="";
            Vault loaded=null;
            Work(()=>loaded=create?Vault.Create(path,p):Vault.Open(path,p),()=>{
                vault=loaded;draft=vault.Root;Build();
            },create?"正在创建加密库…":"正在解锁…",msg=>{status.Text=msg;Later(()=>password.HiddenBox.Focus());});
        }
        var submit=ActionBtn(create?"创建密码库":"解锁密码库",Go,create?"\uE710":"\uE785");submit.Height=44;submit.IsDefault=true;
        var form=Stack(T(create?"创建密码库":"解锁密码库",26,Ink,true,12),picker);
        picker.Margin=M(b:23);
        var f=Field(create?"主密码  ·  至少 12 位":"主密码",password.Body);f.Margin=M();form.Children.Add(f);
        if(create){var r=Field("确认主密码",repeat.Body);r.Margin=M(t:9);form.Children.Add(r);}
        form.Children.Add(status);form.Children.Add(submit);
        var open=Btn("打开其他库",()=>Choose(false),Blue);var add=Btn("新建密码库",()=>Choose(true),Blue);
        var links=Columns(open,add);links.Margin=M(t:14);form.Children.Add(links);
        form.VerticalAlignment=VerticalAlignment.Center;form.Margin=M(45,24,45,24);
        var card=Box(Columns(Box(left,Navy,0,28),Scroll(form),310),White,20);
        card.Width=725;card.Height=create?495:445;card.HorizontalAlignment=Center;card.VerticalAlignment=VerticalAlignment.Center;
        card.Effect=new DropShadowEffect{Color=Color.FromRgb(50,66,103),Opacity=.14,BlurRadius=40,ShadowDepth=8,Direction=270};
        card.SizeChanged+=(s,e)=>card.Clip=new RectangleGeometry(new Rect(e.NewSize),18,18);
        var wrap=new Viewbox{Child=card,StretchDirection=StretchDirection.DownOnly,Margin=new Thickness(12)};
        SetScreen(wrap);Later(()=>password.HiddenBox.Focus());
    }
    void Build() {
        sidebar=new DockPanel{Margin=M(12,23,12,15)};
        var listPane=new DockPanel{Margin=M(13,22,12,12)};
        caption=T("全部凭据",19,Ink,true);
        var add=ActionBtn("新建",()=>{if(Leave())Edit(-1);},"\uE710");add.ToolTip="新建凭据   Ctrl+N";
        var top=LineUp(caption,null,add);top.Margin=M(6,0,4,18);DockAt(listPane,top);
        search=Input();var hint=T("搜索凭据、标签…",13,Muted);hint.IsHitTestVisible=false;
        var g=new Grid();g.Children.Add(hint);g.Children.Add(search);
        var clear=Tiny("\uE711","清空搜索",()=>search.Clear());clear.Visibility=Collapsed;
        var mag=IconText("\uE721",15);mag.Margin=M(r:8);
        var find=Frame(LineUp(g,mag,clear));find.Margin=M(4,0,4,10);find.ToolTip="搜索  Ctrl+F";
        DockAt(listPane,find);
        count=T("",12,Muted);Button sort=null;
        sort=Btn("按原序",()=>{if(!Leave())return;alphabetical=!alphabetical;sort.Content=T(alphabetical?"按名称 ↕":"按原序 ↕",12,Muted);Refresh(selected);},Muted);
        sort.Content=T(alphabetical?"按名称 ↕":"按原序 ↕",12,Muted);sort.Padding=M(8,3,8,3);
        var summary=LineUp(count,null,sort);summary.Margin=M(7,0,0,4);DockAt(listPane,summary);
        results=new ListBox{ItemTemplate=(DataTemplate)Application.Current.Resources["entry"],BorderThickness=new Thickness(0),Background=B(White),Padding=new Thickness(0)};
        ScrollViewer.SetHorizontalScrollBarVisibility(results,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(results,true);VirtualizingPanel.SetVirtualizationMode(results,VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(results,ScrollUnit.Pixel);
        results.SelectionChanged+=(s,e)=>{
            if(refreshing || !(results.SelectedItem is EntryRow row))return;
            int at=row.Index;
            if(!Leave()){if(vault!=null)Later(()=>{if(vault!=null)Refresh(selected,false);});return;}
            selected=at;ShowDetail();
        };
        results.MouseDoubleClick+=(s,e)=>{if(selected>=0 && !editing)Edit(selected);};
        listPane.Children.Add(results);
        search.TextChanged+=(s,e)=>{
            if(vault==null)return;
            hint.Visibility=search.Text==""?Visible:Collapsed;clear.Visibility=search.Text==""?Collapsed:Visible;
            if(!refreshing)Refresh(selected,!editing);
        };
        search.PreviewKeyDown+=(s,e)=>{
            if(results.Items.Count>0 && (e.Key==Key.Down||e.Key==Key.Up||e.Key==Key.Enter)){
                if(e.Key==Key.Enter) {if(!editing&&selected>=0)CopyMain(items[selected]);}
                else results.SelectedIndex=Math.Max(0,Math.Min(results.Items.Count-1,results.SelectedIndex+(e.Key==Key.Down?1:-1)));
                e.Handled=true;
            }
        };
        detail=Box(null,Cloud,0);
        var pane=Box(listPane,White,0);pane.BorderBrush=B(Line);pane.BorderThickness=M(r:1);
        var split=Columns(pane,detail,292);
        var whole=Columns(Box(sidebar,Navy,0),split,178);
        whole.SizeChanged+=(s,e)=>{
            split.ColumnDefinitions[0].Width=new GridLength(Math.Min(360,Math.Max(243,e.NewSize.Width*.285)));
            whole.ColumnDefinitions[0].Width=new GridLength(e.NewSize.Width<940?157:180);
        };
        SetScreen(whole);Reindex();Refresh(-1);Later(()=>search?.Focus());
    }
    TextBlock count;
    string[] indexText;
    KeyValuePair<string,int>[] tagCounts=Array.Empty<KeyValuePair<string,int>>();
    string[] AllTags()=>tagCounts.Select(t=>t.Key).ToArray();
    void Reindex(){
        items=draft.Items().Children.Cast<Map>().ToArray();
        tagCounts=items.SelectMany(a=>a.Tags().Where(t=>!string.IsNullOrWhiteSpace(t)).Distinct())
            .GroupBy(t=>t).OrderBy(g=>g.Key).Select(g=>new KeyValuePair<string,int>(g.Key,g.Count())).ToArray();
        rows=items.Select((a,i)=>Appearance.Read(a).RowFor(a,i)).ToArray();
        indexText=items.Select(a=>string.Join(" ",new[]{"title","id","username","service","url","notes"}.Select(k=>a.Get(k))
            .Concat(a.Tags())).ToLowerInvariant()).ToArray();
        if(tag!=null&&!AllTags().Contains(tag))tag=null;
        Navigation();
    }
    void Navigation() {
        sidebar.Children.Clear();
        var foot=Stack();
        if(staged>0){
            var save=ActionBtn("保存更改  ("+staged+")",()=>{if(editing)saveEdit?.Invoke();else Commit(draft,selected);});
            foot.Children.Add(save);foot.Children.Add(Btn("放弃全部更改",()=>{if(Discard()&&vault!=null){draft=vault.Root;staged=0;editing=false;saveEdit=null;Reindex();Refresh(-1);}},"#FFC5C5"));
        }
        var agents=Btn("Agent 授权",()=>{if(Leave())AgentPage();},broker==null?"#D5DDF0":Mint,"Transparent","\uE8D7");
        agents.HorizontalContentAlignment=HorizontalAlignment.Left;foot.Children.Add(agents);
        if(broker!=null){
            var stop=Btn("紧急断开",()=>{StopAgents();Navigation();if(agentPage)AgentPage();Tell("已断开全部 Agent");},"#FFCDD7","#493047","\uE711");
            stop.HorizontalContentAlignment=HorizontalAlignment.Left;foot.Children.Add(stop);
        }
        var settings=Btn("密码库设置",()=>{if(Leave())Tools();},"#D5DDF0","Transparent","\uE713");
        settings.HorizontalContentAlignment=HorizontalAlignment.Left;foot.Children.Add(settings);
        var locked=Btn("立即锁定",()=>Lock(),White,"#293C5F","\uE72E","Ctrl+L");
        locked.HorizontalContentAlignment=HorizontalAlignment.Left;locked.Margin=M(t:6);foot.Children.Add(locked);
        DockAt(sidebar,foot,Dock.Bottom);
        var nav=Stack();
        void Link(string title,bool starred,string glyph,int n,string label=null) {
            bool active=favorites==starred && label==tag;
            string color=active?White:"#CCDAF3";
            var btn=Btn("",()=>{
                if(!Leave())return;
                favorites=starred;tag=label;Navigation();Refresh(-1);
            },color,active?"#354B78":"Transparent");
            btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;btn.Margin=M(b:3);btn.Height=39;
            var i=IconText(glyph,15,active?Mint:"#AFC0E0");i.Margin=M(r:10);
            btn.Content=LineUp(T(title,13,color,active),i,T(n.ToString(),12,active?White:"#A6B6D2"));btn.ToolTip=title;
            nav.Children.Add(btn);
        }
        Link("全部凭据",false,"\uE8A9",items.Length);Link("收藏",true,"\uE734",items.Count(Starred));
        var manage=Btn("管理",()=>{if(Leave())ManageTags();},Mint);
        manage.ToolTip="管理标签";manage.Padding=M(8,4,8,4);
        var heading=LineUp(T("标签",12,"#9CAFCF",true),null,manage);
        heading.Margin=M(12,6,4,2);nav.Children.Add(heading);
        foreach(var t in tagCounts)Link(t.Key,false,"\uE8EC",t.Value,t.Key);
        sidebar.Children.Add(Scroll(nav));
    }
    void ManageTags() {
        var p=Stack(T("管理标签",22,Ink,true,10),
            Para("这里显示全库标签。删除标签会保留所有凭据。",13,Muted,18));
        if(tagCounts.Length==0)
            p.Children.Add(Box(Para("暂无标签。新建或编辑凭据时可以添加标签。"),White,10,16));
        foreach(var pair in tagCounts) {
            string target=pair.Key;
            var remove=Btn("删除标签",()=>ConfirmTag(target),Red,"#FFF0F2");
            var label=Para(target,14,Ink,3);label.FontWeight=FontWeights.SemiBold;
            var text=Stack(label,T(pair.Value+" 条凭据",12,Muted));
            text.Margin=M(r:10);remove.VerticalAlignment=VerticalAlignment.Center;
            var card=Box(LineUp(text,null,remove),White,10,14,Line);
            card.Margin=M(b:9);p.Children.Add(card);
        }
        Page(p,Btn("返回凭据",ShowDetail,Blue,Cloud));
    }
    void ConfirmTag(string target) {
        int affected=tagCounts.Single(t=>t.Key==target).Value;
        bool pending=staged>0;
        var p=Stack(T("删除标签？",22,Ink,true,18),
            Box(Para(target,17,Ink),White,10,16,Line),
            Para("\n将从全库 "+affected+" 条凭据中移除此标签。所有凭据和其他标签都会保留。",14,Ink,12),
            Para(pending?"此次删除将与已有修改一起暂存。按 Ctrl+S 统一保存。":"确认后会自动加密保存，并保留上一版备份。"));
        var apply=Btn(pending?"暂存删除":"确认删除标签",()=>{
            var next=draft.WithoutTag(target);
            if(pending){Stage(next,selected);ManageTags();}
            else Commit(next,selected,ManageTags);
        },White,Red);
        Page(p,LineUp(new Border(),Btn("取消",ManageTags,Muted),apply));
    }
    void Refresh(int prefer,bool render=true) {
        refreshing=true;
        caption.Text=tag??(favorites?"收藏":"全部凭据");caption.ToolTip=caption.Text;
        var terms=search.Text.ToLowerInvariant().Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        var indexes=Enumerable.Range(0,items.Length).Where(i=>(!favorites || Starred(items[i])) &&
            (tag==null||items[i].Tags().Contains(tag))&&terms.All(t=>indexText[i].Contains(t)));
        if(alphabetical)indexes=indexes.OrderBy(i=>NameOf(items[i]),StringComparer.CurrentCultureIgnoreCase);
        var filtered=indexes.Select(i=>rows[i]).ToArray();
        results.ItemsSource=filtered;
        count.Text=filtered.Length+" 条凭据";
        var pick=filtered.FirstOrDefault(r=>r.Index==prefer)??filtered.FirstOrDefault();
        results.SelectedItem=pick;selected=pick?.Index??-1;
        if(pick!=null)results.ScrollIntoView(pick);
        refreshing=false;
        if(render)ShowDetail();
    }
    void Commit(Map next,int at,Action after=null) {
        if(broker!=null){StopAgents();Navigation();}
        bool adding=next.Items().Children.Count>items.Length;
        Work(()=>vault.Save(next),()=>{
            draft=vault.Root;editing=false;saveEdit=null;staged=0;
            if(adding) {favorites=false;tag=null;refreshing=true;search.Clear();refreshing=false;}
            Reindex();Refresh(at);after?.Invoke();Tell("已加密保存");
        },"正在加密并校验…");
    }
    void Stage(Map next,int at) {
        StopAgents();
        editing=false;saveEdit=null;draft=next;staged++;Reindex();Refresh(at);Tell("已暂存，按 Ctrl+S 写入密码库");
    }
    void CopyMain(Map a) {
        string key=SecretKey(a);if(key==null)Tell("此条目没有密码或密钥");else Copy(a.Get(key),true);
    }
    void Page(UIElement main,UIElement foot=null) {
        agentPage=false;
        conceal=null;
        var panel=new DockPanel();
        if(foot!=null) {
            var bar=Box(foot,White,0);bar.Padding=M(20,12,20,12);bar.BorderBrush=B(Line);bar.BorderThickness=M(t:1);
            DockAt(panel,bar,Dock.Bottom);
        }
        var body=Box(main,"Transparent",0);body.Padding=M(24,27,24,24);
        panel.Children.Add(Scroll(body));detail.Child=panel;
    }
    void ShowDetail() {
        agentPage=false;
        editing=false;saveEdit=null;
        if(selected<0) {
            var empty=Stack(IconText(items.Length==0?"\uE72E":"\uE721",32,Blue),
                T(items.Length==0?"密码库还是空的":"没有匹配的凭据",19,Ink,true,8),
                T(items.Length==0?"添加第一个登录账号或 API Key":"试试其他关键词或清除筛选",13,Muted,false,20),
                items.Length==0?ActionBtn("新建凭据",()=>Edit(-1),"\uE710"):ActionBtn("清除筛选",()=>{favorites=false;tag=null;search.Clear();Navigation();Refresh(-1);}));
            empty.Children[0].SetValue(MarginProperty,M(b:18));
            foreach(FrameworkElement c in empty.Children)c.HorizontalAlignment=Center;
            empty.VerticalAlignment=VerticalAlignment.Center;detail.Child=empty;return;
        }
        int at=selected;
        var a=items[at];bool star=Starred(a);
        var fav=Tiny(star?"\uE735":"\uE734",star?"取消收藏":"加入收藏",()=>{
            if(a.Node("x-favorite")!=null&&!star){Tell("已有同名扩展字段，未覆盖。",true);return;}
            var now=a.Copy();if(star)now.Children.Remove("x-favorite");else now.Put("x-favorite","1");
            var next=draft.With(at,now);if(staged>0)Stage(next,at);else Commit(next,at);
        },star?"#D7890D":Muted);
        var edit=Btn("编辑",()=>Edit(at),Blue,White,"\uE70F","Ctrl+E");
        edit.Margin=M(l:6);
        var head=LineUp(T("凭据详情",13,Muted,true),null,Row(fav,edit));
        var name=Para(NameOf(a),23,Ink);name.FontWeight=FontWeights.Bold;
        var icon=IconButton(Appearance.Read(a),choice=>{
            var copy=a.Copy();if(!WriteIcon(copy,choice))return;
            var next=draft.With(at,copy);if(staged>0)Stage(next,at);else Commit(next,at);
        },false,()=>a.Get("url"));
        var header=LineUp(name,icon,Tiny("\uE8C8","复制标题",()=>Copy(NameOf(a),false)));header.Margin=M(0,19,0,22);
        var p=Stack(head,header);
        var fields=Stack();
        void FieldRow(string key,string value) {
            if(string.IsNullOrEmpty(value))return;
            bool secret=Private(key);
            var val=Para(secret?"••••••••••••":value,14,Ink);val.LineHeight=22;
            var buttons=Row();
            if(secret) {
                bool visible=false;
                Button show=null;
                show=Tiny("\uE7B3","显示或隐藏"+Label(key),()=>{
                    if(visible){conceal?.Invoke();return;}
                    conceal?.Invoke();visible=true;val.Text=value;show.Content=IconText("\uE890",15,Blue);
                    concealAt=DateTime.UtcNow.AddSeconds(20);
                    conceal=()=>{visible=false;val.Text="••••••••••••";show.Content=IconText("\uE7B3",15,Muted);conceal=null;};
                });
                buttons.Children.Add(show);
            }
            buttons.Children.Add(Tiny("\uE8C8","复制"+Label(key),()=>Copy(value,secret)));
            buttons.VerticalAlignment=VerticalAlignment.Top;
            var row=LineUp(Stack(T(Label(key),12,Muted,false,4),val),null,buttons);
            var cell=Box(row,White,0);cell.Padding=M(0,14,0,14);
            if(fields.Children.Count>0){cell.BorderBrush=B(Line);cell.BorderThickness=M(t:1);}
            fields.Children.Add(cell);
        }
        var order=new[]{"username","service","password","key","token","secret","url","notes"};
        foreach(string k in order)FieldRow(k,a.Get(k));
        foreach(var pair in a.Children) {
            string k=((Scalar)pair.Key).Value;
            if(k=="type"||k==IconField)continue;
            if(pair.Value is Scalar && (order.Contains(k)||new[]{"title","tags","id","x-favorite"}.Contains(k)))continue;
            if(k=="tags" && pair.Value is Seq)continue;
            FieldRow(k,pair.Value is Scalar s?s.Value:System.Text.Encoding.UTF8.GetString(Doc.Bytes(pair.Value)));
        }
        FieldRow("id",a.Get("id"));
        var card=Box(fields,White,13,0,Line);card.Padding=M(17,1,13,1);
        p.Children.Add(card);
        var wrap=new WrapPanel{Margin=M(t:14)};
        foreach(string label in a.Tags()){
            var b=Btn("# "+label,()=>{favorites=false;tag=label;Navigation();Refresh(at);},Blue,"#E6EBFE");
            b.Margin=M(0,0,6,6);b.MaxWidth=210;wrap.Children.Add(b);
        }
        if(a.Tags().Length>0) wrap.Children.Add(Tiny("\uE8C8","复制全部标签",()=>Copy(string.Join(", ",a.Tags()),false)));
        p.Children.Add(wrap);
        var foot=T(Path.GetFileName(path)+"   ·   "+mins+" 分钟无操作后锁定",12,Muted);foot.ToolTip=path;
        var primary=SecretKey(a);
        var quick=primary==null?null:ActionBtn("复制"+Label(primary),()=>CopyMain(a),"\uE8C8");
        if(quick!=null)quick.ToolTip="Ctrl+D";
        Page(p,LineUp(foot,null,quick));
    }


    void Edit(int at) {
        bool add=at<0;
        var a=add?new Map():items[at];
        editing=true;
        var p=Stack(T(add?"新建凭据":"编辑凭据",22,Ink,true,18));
        var readers=new Dictionary<string,Func<string>>();
        var initial=new Dictionary<string,string>();
        void Track(string key,Func<string> read) {readers.Add(key,read);initial.Add(key,read());}
        var title=Input(a.Get("title"));Track("title",()=>title.Text.Trim());
        var appearance=Appearance.Read(a);
        var first=Field("图标",IconButton(appearance,choice=>appearance=choice,true,
            ()=>readers.TryGetValue("url",out var readUrl)?readUrl():""));first.Margin=M(r:12,b:15);
        p.Children.Add(Columns(first,Field("标题 *",Frame(title)),78));
        var id=Input(a.Get("id"));Track("id",()=>id.Text.Trim());
        p.Children.Add(Field("唯一 ID · 留空自动生成",Frame(id)));
        void Simple(string key,bool multi=false) {
            if(a.Node(key)!=null && !(a.Node(key) is Scalar))return;
            var field=Input(a.Get(key));Track(key,()=>field.Text);
            if(multi){field.AcceptsReturn=true;field.TextWrapping=TextWrapping.Wrap;field.MinHeight=77;field.MaxHeight=200;field.VerticalContentAlignment=VerticalAlignment.Top;field.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;}
            p.Children.Add(Field(Label(key),Frame(field)));
        }
        Simple("username");
        string main=SecretKey(a)??"password";
        var mainLabel=T(Label(main)+(add?" · 可与下方 API Key 二选一":""),13,Muted,true,6);
        var secret=new Secret(a.Get(main));Track(main,()=>secret.Value);
        var length=new ComboBox{ItemsSource=new[]{16,20,24,32,48,64},SelectedIndex=2,Width=57,Height=28,Padding=M(6,4,5,4)};
        var symbols=new CheckBox{Content="含符号",IsChecked=true,VerticalAlignment=VerticalAlignment.Center,FontSize=12,Margin=M(10,0,5,0)};
        var generate=Btn("生成密码",()=>{
            if(secret.Value!="" && !Ask("替换表单中的当前内容？保存后生效。","替换"))return;
            secret.Value=Generator.Make((int)length.SelectedItem,symbols.IsChecked==true);Tell("已生成 "+length.SelectedItem+" 位随机密码");
        },Blue,"#E6EBFE","\uE72C");
        var options=Row(length,symbols,generate);options.Margin=M(t:7,b:14);
        p.Children.Add(mainLabel);p.Children.Add(secret.Body);p.Children.Add(options);
        if(add||main=="password"){
            var api=new Secret(a.Get("key"));Track("key",()=>api.Value);
            p.Children.Add(Field("API Key",api.Body));
        }
        Simple("service");Simple("url");
        var tags=new List<string>(a.Tags());
        var pills=new WrapPanel();var picker=new WrapPanel();
        var tagInput=Input();
        var tagHelp=T("标签  ·  用空格或逗号分隔",13,Muted,true,6);p.Children.Add(tagHelp);
        void DrawTags(){
            pills.Children.Clear();picker.Children.Clear();
            foreach(var tagName in tags.ToArray()){
                var b=Btn(tagName+"  ×",()=>{tags.Remove(tagName);DrawTags();},Blue,"#E3E9FF");
                b.Margin=M(0,0,5,6);b.MaxWidth=220;pills.Children.Add(b);
            }
            foreach(var t in AllTags().Except(tags)) {
                var b=Btn("+ "+t,()=>{tags.Add(t);DrawTags();},Muted,White);b.Margin=M(0,5,5,0);b.MaxWidth=200;picker.Children.Add(b);
            }
        }
        void AddTags(){
            foreach(string t in tagInput.Text.Split(new[]{' ',',','，',';','；','、','\t','\n'},StringSplitOptions.RemoveEmptyEntries))
                if(!tags.Contains(t))tags.Add(t);
            tagInput.Clear();DrawTags();
        }
        tagInput.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){AddTags();e.Handled=true;}};
        p.Children.Add(pills);p.Children.Add(Frame(LineUp(tagInput,null,Btn("添加",AddTags,Blue))));
        var available=Scroll(picker);available.MaxHeight=99;available.Margin=M(b:15);p.Children.Add(available);DrawTags();
        Simple("notes",true);
        foreach(var pair in a.Children){
            string k=((Scalar)pair.Key).Value;
            if(readers.ContainsKey(k)||k=="type"||k==IconField||k=="tags"||k=="x-favorite")continue;
            if(!(pair.Value is Scalar)){p.Children.Add(Para(k+" 为结构化数据，保存时将原样保留。",12,Muted,8));continue;}
            var extra=new Secret(a.Get(k));Track(k,()=>extra.Value);p.Children.Add(Field(k,extra.Body));
        }
        var extras=new List<Func<KeyValuePair<string,string>>>();
        var more=Stack();p.Children.Add(more);
        var addCustom=Btn("添加自定义字段",()=>{
            var k=Input();var v=new Secret();
            var pair=Stack(Field("字段名",Frame(k)),Field("字段内容",v.Body));
            Func<KeyValuePair<string,string>> read=()=>new KeyValuePair<string,string>(k.Text.Trim(),v.Value);
            extras.Add(read);
            pair.Children.Add(Btn("移除字段",()=>{extras.Remove(read);more.Children.Remove(pair);},Red));
            more.Children.Add(pair);k.Focus();
        },Blue,White,"\uE710");
        p.Children.Add(addCustom);
        p.Children.Add(Para("\n暂存可连续编辑多条。锁定或退出前请保存，自动锁定会丢弃未保存的更改。",12,Muted));
        void Apply(bool stage) {
            if(vault==null)return;
            AddTags();
            var next=a.Copy();
            if(title.Text.Trim()==""){Tell("请填写标题",true);title.Focus();return;}
            if(add&&secret.Value.Length==0&&readers["key"]().Length==0){Tell("请填写密码或密钥",true);secret.HiddenBox.Focus();return;}
            if(id.Text.Trim()=="")id.Text=Guid.NewGuid().ToString("N").Substring(0,12);
            if((add||id.Text.Trim()!=a.Get("id")) && items.Any(o=>o.Get("id").Equals(id.Text.Trim(),StringComparison.OrdinalIgnoreCase))) {Tell("ID 已存在，请更换。",true);id.Focus();return;}
            foreach(var f in readers){
                string value=f.Value();
                if(value!=initial[f.Key] || (add && value!=""))next.Put(f.Key,value);
            }
            if((add||appearance.Code!=Appearance.Read(a).Code)&&!WriteIcon(next,appearance))return;
            if(!a.Tags().SequenceEqual(tags))next.Children["tags"]=new Seq(tags.Select(t=>(YamlNode)Doc.Str(t)));
            foreach(var read in extras) {
                var pair=read();
                if(pair.Key==""||Names.ContainsKey(pair.Key)||next.Node(pair.Key)!=null||pair.Key=="type"||pair.Key==IconField||pair.Key=="x-favorite"){
                    Tell("自定义字段名不能为空或重复。",true);return;
                }
                next.Children[Doc.Str(pair.Key)]=Doc.Str(pair.Value);
            }
            var updated=draft.With(at,next);int to=add?items.Length:at;
            if(stage)Stage(updated,to);else Commit(updated,to);
        }
        saveEdit=()=>Apply(false);
        var remove=add?null:Btn("删除",()=>{
            if(Ask("将「"+NameOf(a)+"」标为删除？\n统一保存后生效。","暂存删除",true)&&vault!=null)Stage(draft.With(at,null),-1);
        },Red);
        var cancel=Btn("取消",()=>{if(Leave())ShowDetail();},Muted);
        var hold=Btn("暂存",()=>Apply(true),Blue);
        var save=ActionBtn(staged>0?"全部保存":"保存",saveEdit);
        var footer=LineUp(new Border(),remove,Row(cancel,hold,save));Page(p,footer);
        Later(()=>title.Focus());
    }
    void Tools() {
        var p=Stack(T("密码库设置",22,Ink,true,19),Para(path,13,Muted,14));
        var options=new[]{1,3,5,10,15,30};
        var timeout=new ComboBox{ItemsSource=options.Select(n=>n+" 分钟").ToArray(),SelectedIndex=Array.IndexOf(options,mins),Height=36,Padding=new Thickness(7)};
        timeout.SelectionChanged+=(s,e)=>{mins=options[timeout.SelectedIndex];Touch();};
        p.Children.Add(Field("本次会话无操作后自动锁定",timeout));
        p.Children.Add(Para("保存会保留上一版密文，可从解锁页打开 .bak.gpg 文件。改密前的备份仍需旧主密码。",13,Muted,10));
        var backup=Btn("另存加密备份",()=>{
            if(staged>0){Tell("请先保存或放弃暂存的更改。",true);return;}
            string target=PickFile("另存加密备份",Path.GetFileNameWithoutExtension(path)+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".gpg",".gpg");
            if(target==null||vault==null)return;
            Work(()=>vault.Export(target),()=>Tell("已另存加密备份"),"正在备份…");
        },Blue,White,"\uE74E");
        p.Children.Add(backup);
        p.Children.Add(T("\n更换主密码",17,Ink,true,13));
        var old=new Secret();var pass=new Secret();var repeat=new Secret();
        p.Children.Add(Field("当前主密码",old.Body));p.Children.Add(Field("新主密码 · 至少 12 位",pass.Body));p.Children.Add(Field("确认新主密码",repeat.Body));
        p.Children.Add(ActionBtn("保存新主密码并锁定",()=>{
            if(staged>0){Tell("请先保存或放弃暂存的更改。",true);return;}
            var pw=pass.Value;var now=old.Value;
            if(pw.Length<12||pw!=repeat.Value||pw==now){Tell("新密码需至少 12 位，两次一致，且与原密码不同。",true);return;}
            if(!Ask("更换主密码并锁定？请妥善保管新密码。")||vault==null)return;
            StopAgents();Navigation();
            old.Value=pass.Value=repeat.Value="";
            Work(()=>{using(var check=Vault.Open(path,now)){} vault.Save(draft,pw);},()=>{
                changedPassword=true;lockPending=true;
            },"正在验证并更换主密码…");
        }));
        p.Children.Add(Para("\nCtrl+F  搜索      Ctrl+N  新建      Ctrl+E  编辑\nCtrl+D  复制密钥      Ctrl+S  保存      Ctrl+L  锁定\n\n小钥  3.3.0  (MIT)   ·   YamlDotNet 16.3.0  (MIT)",12));
        p.Children.Add(Btn("查看开源许可",ShowLicenses,Blue,Cloud));
        Page(p,Btn("返回凭据",ShowDetail,Blue,Cloud));
    }
    void ShowLicenses(){
        using(var app=new StreamReader(Program.Asset("XiaoYao.LICENSE.txt")))
        using(var yaml=new StreamReader(Program.Asset("YamlDotNet.LICENSE.txt")))
            Modal("开源许可",Para(app.ReadToEnd().Trim()+"\n\n"+yaml.ReadToEnd().Trim(),13,Ink),"知道了",610);
    }
}
