using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

sealed partial class Home {
    sealed class Location {
        public readonly string Full;
        public readonly bool Folder;
        public Location(string name,bool directory){Full=name;Folder=directory;}
        public string Name=>Path.GetFileName(Full);
        public string Symbol=>Folder?"\uE838":"\uE8A5";
        public override string ToString()=>Name;
    }
    static string FileTarget(string dir,string input,string ext,bool save) {
        var name=input.Trim();
        if(string.IsNullOrEmpty(name)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.EndsWith("."))
            throw new Notice("请填写有效的文件名。");
        if(ext==IconPicture.Extensions){
            if(!ext.Split(';').Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase))throw new Notice("请选择支持的图片文件。");
        }else if(!name.EndsWith(ext,StringComparison.OrdinalIgnoreCase)){
            if(Path.HasExtension(name))throw new Notice("请选择 "+ext+" 文件。");
            name+=ext;
        }
        string result=Path.GetFullPath(Path.Combine(dir,name));
        if(!Directory.Exists(dir))throw new Notice("目录不可用，请重新选择。");
        if(save&&(File.Exists(result)||Directory.Exists(result)))throw new Notice("同名文件已存在，请换一个名称。");
        if(!save&&!File.Exists(result))throw new Notice("找不到这个文件，请重新选择。");
        if(ext==".env"&&!LocalConfig.Valid(result))throw new Notice("请选择本地固定磁盘中的普通文件夹。");
        return result;
    }
    string PickFile(string title,string suggested,string ext){
        string dir=null,result=null;
        int revision=0;
        Action submit=null;
        bool save=suggested!=null,closed=false,loading=false,images=ext==IconPicture.Extensions;
        string[] formats=ext.Split(';');
        bool Match(string value)=>formats.Any(s=>value.EndsWith(s,StringComparison.OrdinalIgnoreCase));
        var formatName=images?"PNG、JPG、ICO、GIF、BMP":ext;
        var address=Input();
        var name=Input(suggested??"");
        var feedback=Para("",12,Red);feedback.MinHeight=20;
        var status=Para("",13,Muted);status.HorizontalAlignment=HorizontalAlignment.Center;status.IsHitTestVisible=false;
        var list=new ListBox{ItemTemplate=(DataTemplate)Application.Current.Resources["location"],Background=Brushes.Transparent,BorderThickness=M()};
        VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Auto);
        var area=new Grid();area.Children.Add(list);area.Children.Add(status);
        void SizeList(){area.Height=Math.Max(76,Math.Min(250,surface.ActualHeight-385));}
        SizeChangedEventHandler resized=(s,e)=>SizeList();
        SizeList();surface.SizeChanged+=resized;
        async void Browse(string target,string selectedFile=null){
            int mine=++revision;
            loading=true;list.ItemsSource=null;feedback.Text="";status.Text="正在读取…";
            try{
                if(string.IsNullOrWhiteSpace(target)||!Path.IsPathRooted(target))throw new IOException();
                string full=Path.GetFullPath(target);
                if(images&&full.StartsWith(@"\\"))throw new IOException();
                address.Text=full;
                var children=await Task.Run(()=>Directory.EnumerateDirectories(full).Select(p=>new Location(p,true))
                    .Concat(Directory.EnumerateFiles(full).Where(Match).Select(p=>new Location(p,false)))
                    .OrderByDescending(p=>p.Folder).ThenBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).ToArray());
                if(closed||mine!=revision)return;
                dir=full;
                if(selectedFile!=null)name.Text=selectedFile;
                else if(!save)name.Clear();
                list.ItemsSource=children;status.Text=children.Length==0?"此处没有文件夹或可选文件":"";
            }catch(Exception){
                if(closed||mine!=revision)return;
                dir=null;status.Text="无法读取文件夹，请检查路径或权限。";
            }finally{if(mine==revision)loading=false;}
        }
        void Go(){
            string value=address.Text.Trim().Trim('"');
            if(Match(value)&&Path.IsPathRooted(value)){
                try{Browse(Path.GetDirectoryName(value),Path.GetFileName(value));}
                catch(ArgumentException){feedback.Text="路径无效。";}
            }else Browse(value);
        }
        var up=Tiny("\uE74A","上一级",()=>{
            if(dir!=null)Browse(Directory.GetParent(dir)?.FullName??dir);
        });
        var route=LineUp(Frame(LineUp(address,null,Tiny("\uE72A","前往",Go))),up);
        address.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Go();}};
        var shortcuts=new WrapPanel{Margin=M(0,5,0,5)};
        void Link(string label,string folder){
            if(string.IsNullOrEmpty(folder))return;
            var b=Btn(label,()=>Browse(folder),Blue,"Transparent",null,folder);
            b.Padding=M(9,3,9,3);shortcuts.Children.Add(b);
        }
        string start=Path.GetDirectoryName(Path.GetFullPath(path));
        Link("库目录",start);Link("桌面",Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        if(images)Link("图片",Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Link("文档",Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        foreach(string drive in Environment.GetLogicalDrives().Take(10))Link(drive.Substring(0,2),drive);
        list.SelectionChanged+=(s,e)=>{if(list.SelectedItem is Location entry&&!entry.Folder){name.Text=entry.Name;feedback.Text="";}};
        void Visit(){
            if(list.SelectedItem is Location item){
                if(item.Folder)Browse(item.Full);
                else {name.Text=item.Name;if(!save)submit();else{name.Focus();name.SelectAll();}}
            }
        }
        list.MouseDoubleClick+=(s,e)=>{
            if(e.OriginalSource is DependencyObject from&&ItemsControl.ContainerFromElement(list,from)!=null){Visit();e.Handled=true;}
        };
        list.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Visit();}};
        name.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;submit();}};
        var label=T("文件名  ·  "+formatName,12,Muted,true,6);label.Margin=M(0,11,0,6);
        var body=Stack(route,shortcuts,Box(area,Cloud,9,4,Line),label,Frame(name),feedback);
        bool Validate(){
            if(loading){feedback.Text="正在读取，请稍候。";return false;}
            if(dir==null||address.Text!=dir){Go();return false;}
            if(name.Text==""&&list.SelectedItem is Location folder&&folder.Folder){Visit();return false;}
            try{result=FileTarget(dir,name.Text,ext,save);return true;}
            catch(Notice ex){feedback.Text=ex.Message;}
            catch(Exception){feedback.Text="路径无效，请检查文件名和目录。";}
            return false;
        }
        try{
            Later(()=>{if(!closed)Browse(start);});
            return Modal(title,body,save?"选择位置":images?"导入":"打开",628,Validate,save?(Control)name:list,false,accept=>submit=accept,images)?result:null;
        }finally{closed=true;surface.SizeChanged-=resized;}
    }
}
