using System;
using System.Linq;
using System.IO;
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
        internal static bool English { get; private set; }
        static string preference;
        internal static string LanguageError { get; private set; }

        internal static void InitializeLanguage(string file = null)
        {
            preference = file ?? Path.Combine(WorkspaceHistory.SettingsDirectory(), "ui-language.txt");
            LanguageError = null;
            string saved = null;
            try { saved = WorkspaceHistory.Read(preference); }
            catch (System.Security.SecurityException error) { LanguageError = error.Message; }
            catch (IOException error) { LanguageError = error.Message; }
            catch (UnauthorizedAccessException error) { LanguageError = error.Message; }
            // Never infer a language from the OS, keyboard layout or installed fonts.
            ApplyLanguage(String.Equals(saved, "en-US", StringComparison.OrdinalIgnoreCase));
        }

        internal static void SelectLanguage(bool english)
        {
            WorkspaceHistory.WriteSetting(preference, english ? "en-US" : "zh-CN");
            ApplyLanguage(english);
        }

        static void ApplyLanguage(bool english)
        {
            English = english;
            CultureInfo.DefaultThreadCurrentUICulture = Thread.CurrentThread.CurrentUICulture =
                CultureInfo.GetCultureInfo(english ? "en-US" : "zh-CN");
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
