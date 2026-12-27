using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NeonTxt
{
    public class ThemePalette
    {
        public bool IsDark { get; set; }

        // Surfaces (calm neutral graphite / warm alabaster paper)
        public SolidColorBrush WindowBg { get; set; }
        public SolidColorBrush HeaderBg { get; set; }
        public SolidColorBrush SidebarBg { get; set; }
        public SolidColorBrush EditorBg { get; set; }
        public SolidColorBrush SurfaceBg { get; set; }
        public SolidColorBrush ElevatedBg { get; set; }
        public SolidColorBrush HoverBg { get; set; }
        public SolidColorBrush SelectedBg { get; set; }
        public SolidColorBrush Hairline { get; set; }
        public SolidColorBrush PopupBg { get; set; }

        // Typography
        public SolidColorBrush TextPrimary { get; set; }
        public SolidColorBrush TextSecondary { get; set; }
        public SolidColorBrush TextMuted { get; set; }

        // Refined Neon Indigo-Iris Accent (used sparingly for focus & primary CTA)
        public SolidColorBrush Accent { get; set; }
        public SolidColorBrush AccentHover { get; set; }
        public SolidColorBrush AccentSoftBg { get; set; }
        public SolidColorBrush AccentSoftHover { get; set; }
        public SolidColorBrush AccentSoftBorder { get; set; }
        public SolidColorBrush AccentText { get; set; }

        // Quiet semantic status dots & tags
        public SolidColorBrush DotInbox { get; set; }
        public SolidColorBrush DotArchive { get; set; }
        public SolidColorBrush DotDigest { get; set; }
        public SolidColorBrush TagBg { get; set; }
        public SolidColorBrush TagFg { get; set; }

        // Soft banners & scrollbars
        public SolidColorBrush BannerBg { get; set; }
        public SolidColorBrush BannerBorder { get; set; }
        public SolidColorBrush BannerFg { get; set; }
        public SolidColorBrush ScrollThumb { get; set; }
        public SolidColorBrush ScrollThumbHover { get; set; }

        public static SolidColorBrush Hex(string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static ThemePalette CreateDark()
        {
            return new ThemePalette
            {
                IsDark = true,
                WindowBg = Hex("#111216"),
                HeaderBg = Hex("#111216"),
                SidebarBg = Hex("#16171C"),
                EditorBg = Hex("#111216"),
                SurfaceBg = Hex("#1C1E25"),
                ElevatedBg = Hex("#232630"),
                HoverBg = Hex("#21242D"),
                SelectedBg = Hex("#232735"),
                Hairline = Hex("#23262F"),
                PopupBg = Hex("#1A1C23"),

                TextPrimary = Hex("#EDEFF4"),
                TextSecondary = Hex("#9299A8"),
                TextMuted = Hex("#5E6575"),

                Accent = Hex("#6C8CFF"),
                AccentHover = Hex("#819DFF"),
                AccentSoftBg = Hex("#1B2136"),
                AccentSoftHover = Hex("#232C49"),
                AccentSoftBorder = Hex("#2E3B63"),
                AccentText = Hex("#FFFFFF"),

                DotInbox = Hex("#E5A93C"),
                DotArchive = Hex("#3ECF8E"),
                DotDigest = Hex("#A78BFA"),
                TagBg = Hex("#1E212B"),
                TagFg = Hex("#9BA5BA"),

                BannerBg = Hex("#1D1B16"),
                BannerBorder = Hex("#3A311E"),
                BannerFg = Hex("#F3D078"),
                ScrollThumb = Hex("#2C303D"),
                ScrollThumbHover = Hex("#43495D")
            };
        }

        public static ThemePalette CreateLight()
        {
            return new ThemePalette
            {
                IsDark = false,
                WindowBg = Hex("#FCFCFB"),
                HeaderBg = Hex("#FCFCFB"),
                SidebarBg = Hex("#F4F4F1"),
                EditorBg = Hex("#FCFCFB"),
                SurfaceBg = Hex("#EBEBE7"),
                ElevatedBg = Hex("#FFFFFF"),
                HoverBg = Hex("#E7E7E2"),
                SelectedBg = Hex("#E8EEFC"),
                Hairline = Hex("#E6E6E0"),
                PopupBg = Hex("#FFFFFF"),

                TextPrimary = Hex("#17181C"),
                TextSecondary = Hex("#5E6370"),
                TextMuted = Hex("#9297A4"),

                Accent = Hex("#4F6BFF"),
                AccentHover = Hex("#3B57EA"),
                AccentSoftBg = Hex("#EDF1FF"),
                AccentSoftHover = Hex("#DFE7FF"),
                AccentSoftBorder = Hex("#CBD6FF"),
                AccentText = Hex("#FFFFFF"),

                DotInbox = Hex("#D97706"),
                DotArchive = Hex("#059669"),
                DotDigest = Hex("#7C3AED"),
                TagBg = Hex("#EAEAE5"),
                TagFg = Hex("#565B68"),

                BannerBg = Hex("#FDF8E8"),
                BannerBorder = Hex("#EFE0AE"),
                BannerFg = Hex("#8A5A00"),
                ScrollThumb = Hex("#D0D2DA"),
                ScrollThumbHover = Hex("#A8ACB8")
            };
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyWindowTitleBarTheme(Window window, bool dark)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int val = dark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, 19, ref val, sizeof(int));
                }
                // Subtle Mica/caption color alignment on Windows 11 (DWMWA_CAPTION_COLOR = 35)
                // COLORREF is 0x00BBGGRR: #111216 -> 0x00161211, #FCFCFB -> 0x00FBFCFC
                int captionColor = dark ? 0x00161211 : 0x00FBFCFC;
                DwmSetWindowAttribute(hwnd, 35, ref captionColor, sizeof(int));
            }
            catch { }
        }
    }
}
