using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using Scalar=YamlDotNet.RepresentationModel.YamlScalarNode;

// Images in the vault are always small, metadata-free PNGs. Never persist the import path or source URL.
sealed class IconPicture {
    public const int MaxBytes=6*1024*1024, Edge=80, MaxCode=48000;
    public const string Prefix="png:";
    public const string Extensions=".png;.jpg;.jpeg;.ico;.gif;.bmp";
    public readonly BitmapSource Bitmap;
    public readonly string Code;
    IconPicture(BitmapSource bitmap,string code){Bitmap=bitmap;Code=code;}
    static readonly ConditionalWeakTable<Scalar,IconPicture> cache=new ConditionalWeakTable<Scalar,IconPicture>();
    public static IconPicture Read(Scalar node){
        if(node?.Value==null||node.Value.Length>MaxCode||!node.Value.StartsWith(Prefix,StringComparison.Ordinal))return null;
        try{return cache.GetValue(node,n=>Decode(Convert.FromBase64String(n.Value.Substring(Prefix.Length)),n.Value));}
        catch(Exception){return null;}
    }
    public static IconPicture FromFile(string path){
        if(!Extensions.Split(';').Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))throw new Notice("不支持此图片格式。");
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(stream.Length>MaxBytes)throw new Notice("请选择不超过 6 MB 的图片。");
            using(var reader=new BinaryReader(stream))return FromBytes(reader.ReadBytes((int)stream.Length));
        }
    }
    public static IconPicture FromBytes(byte[] bytes){
        try{return Decode(bytes,null);}
        catch(Notice){throw;}
        catch(Exception){throw new Notice("无法读取图片，请换一张 PNG、JPG、ICO、GIF 或 BMP 图片。");}
    }
    static BitmapDecoder Decoder(Stream input,byte[] b,bool stored){
        const BitmapCreateOptions opts=BitmapCreateOptions.IgnoreColorProfile|BitmapCreateOptions.PreservePixelFormat;
        const BitmapCacheOption mode=BitmapCacheOption.None;
        if(b[0]==137&&b[1]==80&&b[2]==78&&b[3]==71)return new PngBitmapDecoder(input,opts,mode);
        if(!stored){
            if(b[0]==255&&b[1]==216)return new JpegBitmapDecoder(input,opts,mode);
            if(b[0]==0&&b[1]==0&&b[2]==1&&b[3]==0&&b[4]>0&&b[4]<=64&&b[5]==0)return new IconBitmapDecoder(input,opts,mode);
            if(b[0]==71&&b[1]==73&&b[2]==70)return new GifBitmapDecoder(input,opts,mode);
            if(b[0]==66&&b[1]==77)return new BmpBitmapDecoder(input,opts,mode);
        }
        throw new Notice("图片格式不受支持。");
    }
    static IconPicture Decode(byte[] bytes,string stored){
        if(bytes==null||bytes.Length<12||bytes.Length>MaxBytes)throw new Notice("图片为空、已损坏或超过 6 MB。");
        using(var input=new MemoryStream(bytes,false)){
            var decoder=Decoder(input,bytes,stored!=null);
            if(decoder.Frames.Count==0||decoder.Frames.Count>128)throw new Notice("图片帧数超出限制。");
            BitmapSource original=decoder is IconBitmapDecoder?
                decoder.Frames.OrderByDescending(f=>Math.Min(256,f.PixelWidth)).ThenByDescending(f=>f.Format.BitsPerPixel).First():decoder.Frames[0];
            int w=original.PixelWidth,h=original.PixelHeight;
            int limit=stored!=null?Edge:8192;
            if(w<=0||h<=0||w>limit||h>limit||(long)w*h>16*1024*1024)throw new Notice("图片尺寸过大，请先缩小图片。");
            double zoom=(double)Edge/Math.Max(w,h);
            if(zoom<1)original=new TransformedBitmap(original,new ScaleTransform(zoom,zoom));
            w=original.PixelWidth;h=original.PixelHeight;
            if(w<1||h<1||w>Edge||h>Edge)throw new Notice("图片比例无法转换为图标。");
            var rgba=new FormatConvertedBitmap(original,PixelFormats.Bgra32,null,0);
            var pixels=new byte[w*h*4];
            rgba.CopyPixels(pixels,w*4,0);
            var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
            bitmap.Freeze();
            if(stored!=null)return new IconPicture(bitmap,stored);
            using(var output=new MemoryStream()){
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));encoder.Save(output);
                string code=Prefix+Convert.ToBase64String(output.ToArray());
                if(code.Length>MaxCode)throw new Notice("图标数据过大。");
                return new IconPicture(bitmap,code);
            }
        }
    }
}
