using System;
using System.Linq;
using System.Reflection;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle(Studio.ShellIdentity.Name)]
[assembly: AssemblyProduct(Studio.ShellIdentity.Name)]
[assembly: AssemblyInformationalVersion("M1.6")]

namespace Studio
{
    internal static class Brand
    {
        internal static readonly BitmapFrame Logo = Load();

        static BitmapFrame Load()
        {
            using (var stream = typeof(Brand).Assembly.GetManifestResourceStream("Studio.ico")) {
                var ico = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = ico.Frames.OrderByDescending(f => f.PixelWidth).First();
                frame.Freeze();
                return frame;
            }
        }
    }
}
