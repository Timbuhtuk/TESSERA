using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Bitmap = System.Drawing.Bitmap;

namespace Tessera.Desktop;

internal static class ClipboardImage
{
    internal static Bitmap? Read(IDataObject? data)
    {
        if (data is null) return null;
        if (data.GetDataPresent("PNG", false))
        {
            object? raw = data.GetData("PNG", false);
            using var png = new MemoryStream();
            if (raw is Stream stream)
            {
                if (stream.CanSeek) stream.Position = 0;
                stream.CopyTo(png);
            }
            else if (raw is byte[] bytes) png.Write(bytes);
            if (png.Length > 0)
            {
                png.Position = 0;
                using var decoded = new Bitmap(png);
                return (Bitmap)decoded.Clone();
            }
        }
        object? bitmap = data.GetData(DataFormats.Bitmap);
        if (bitmap is BitmapSource source)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var png = new MemoryStream();
            encoder.Save(png);
            png.Position = 0;
            using var decoded = new Bitmap(png);
            return (Bitmap)decoded.Clone();
        }
        return bitmap is Bitmap drawing ? (Bitmap)drawing.Clone() : null;
    }
}
