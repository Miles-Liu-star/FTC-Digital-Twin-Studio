using System;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Reflection;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle(Studio.ShellIdentity.Name)]
[assembly: AssemblyProduct(Studio.ShellIdentity.Name)]
[assembly: AssemblyCompany(Studio.Brand.Publisher)]
[assembly: AssemblyVersion(Studio.Brand.Version)]
[assembly: AssemblyFileVersion(Studio.Brand.Version + ".0")]
[assembly: AssemblyInformationalVersion(Studio.Brand.Version)]

namespace Studio
{
    internal static class Brand
    {
        internal const string Version = "1.6.1";
        internal const string Publisher = "Miles-Liu-star";
        internal static readonly BitmapFrame Logo = Load();

        // UI resources only. Do not change the system input language or data formatting.
        internal static CultureInfo UiCulture(CultureInfo requested)
        {
            return requested.TwoLetterISOLanguageName == "en" ? requested : CultureInfo.GetCultureInfo("zh-CN");
        }

        internal static void InitializeLanguage()
        {
            CultureInfo.DefaultThreadCurrentUICulture = Thread.CurrentThread.CurrentUICulture =
                UiCulture(CultureInfo.CurrentUICulture);
        }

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
