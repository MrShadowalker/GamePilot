using GamePilot.Core.Activity;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GamePilot;

internal static class ProfileAvatar
{
    const int Side=PlayerProfile.Side;
    public static BitmapSource Picture(byte[] bytes)
    {
        var image=BitmapSource.Create(Side,Side,96,96,PixelFormats.Bgr24,null,bytes,Side*3);
        image.Freeze();
        return image;
    }

    public static byte[] Read(string path)
    {
        using var file=File.OpenRead(path);
        if(file.Length>8*1024*1024)throw new InvalidDataException();
        var decoder=BitmapDecoder.Create(file,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
        if(decoder is not (PngBitmapDecoder or JpegBitmapDecoder))throw new InvalidDataException();
        var frame=decoder.Frames[0];
        int w=frame.PixelWidth,h=frame.PixelHeight;
        if(w<1 || h<1 || (long)w*h>24000000)throw new InvalidDataException();
        int length=Math.Min(w,h);
        var crop=new CroppedBitmap(frame,new System.Windows.Int32Rect((w-length)/2,(h-length)/2,length,length));
        var scaled=new TransformedBitmap(crop,new ScaleTransform((double)Side/length,(double)Side/length));
        var rgb=new FormatConvertedBitmap(scaled,PixelFormats.Bgr24,null,0);
        var pixels=new byte[PlayerProfile.PixelBytes];
        rgb.CopyPixels(pixels,Side*3,0);
        return pixels;
    }
}
