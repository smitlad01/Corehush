using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace CoreHush.App
{
    public sealed class ThemePalette
    {
        public bool IsDark;
        public string BgWindowHex;
        public string BgSurfaceHex;
        public string BgRaisedHex;
        public string BgHoverHex;
        public string BgPressedHex;
        public string BgSelectedHex;
        public string TextPrimaryHex;
        public string TextSecondaryHex;
        public string TextTertiaryHex;
        public string AccentHex;
        public string AccentFillHex;
        public string OnAccentHex;
        public string AccentMutedHex;
        public string WarningHex;
        public string WarningFillHex;
        public string WarningTextHex;
        public string DangerHex;
        public string DangerFillHex;
        public string InfoHex;
        public string BorderControlHex;
        public string SeparatorHex;
        public string MemTrackHex;
        public string MemNormalHex;
        public string MemHighHex;
        public string MemCriticalHex;

        public SolidColorBrush BgWindow;
        public SolidColorBrush BgSurface;
        public SolidColorBrush BgRaised;
        public SolidColorBrush BgHover;
        public SolidColorBrush BgPressed;
        public SolidColorBrush BgSelected;
        public SolidColorBrush TextPrimary;
        public SolidColorBrush TextSecondary;
        public SolidColorBrush TextTertiary;
        public SolidColorBrush Accent;
        public SolidColorBrush AccentFill;
        public SolidColorBrush OnAccent;
        public SolidColorBrush AccentMuted;
        public SolidColorBrush Warning;
        public SolidColorBrush WarningFill;
        public SolidColorBrush WarningText;
        public SolidColorBrush Danger;
        public SolidColorBrush DangerFill;
        public SolidColorBrush Info;
        public SolidColorBrush BorderControl;
        public SolidColorBrush Separator;
        public SolidColorBrush MemTrack;
        public SolidColorBrush MemNormal;
        public SolidColorBrush MemHigh;
        public SolidColorBrush MemCritical;
        public SolidColorBrush WhiteBrush;
        public SolidColorBrush Scrim;

        public void BuildBrushes()
        {
            BgWindow = MakeBrush(BgWindowHex);
            BgSurface = MakeBrush(BgSurfaceHex);
            BgRaised = MakeBrush(BgRaisedHex);
            BgHover = MakeBrush(BgHoverHex);
            BgPressed = MakeBrush(BgPressedHex);
            BgSelected = MakeBrush(BgSelectedHex);
            TextPrimary = MakeBrush(TextPrimaryHex);
            TextSecondary = MakeBrush(TextSecondaryHex);
            TextTertiary = MakeBrush(TextTertiaryHex);
            Accent = MakeBrush(AccentHex);
            AccentFill = MakeBrush(AccentFillHex);
            OnAccent = MakeBrush(OnAccentHex);
            AccentMuted = MakeBrush(AccentMutedHex);
            Warning = MakeBrush(WarningHex);
            WarningFill = MakeBrush(WarningFillHex);
            WarningText = MakeBrush(WarningTextHex);
            Danger = MakeBrush(DangerHex);
            DangerFill = MakeBrush(DangerFillHex);
            Info = MakeBrush(InfoHex);
            BorderControl = MakeBrush(BorderControlHex);
            Separator = MakeBrush(SeparatorHex);
            MemTrack = MakeBrush(MemTrackHex);
            MemNormal = MakeBrush(MemNormalHex);
            MemHigh = MakeBrush(MemHighHex);
            MemCritical = MakeBrush(MemCriticalHex);
            WhiteBrush = Freeze(new SolidColorBrush(Colors.White));
            Scrim = Freeze(new SolidColorBrush(Color.FromArgb(IsDark ? (byte)130 : (byte)80, 0, 0, 0)));
        }

        private static SolidColorBrush MakeBrush(string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            return Freeze(new SolidColorBrush(c));
        }

        private static SolidColorBrush Freeze(SolidColorBrush b)
        {
            if (b.CanFreeze) b.Freeze();
            return b;
        }
    }

    public static class Theme
    {
        public static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");

        public static ThemePalette CreateDark()
        {
            // Exact tokens from CoreHushNative-DESIGN.md section 3.1
            ThemePalette p = new ThemePalette();
            p.IsDark = true;
            p.BgWindowHex = "#0B1210";
            p.BgSurfaceHex = "#101A16";
            p.BgRaisedHex = "#16231D";
            p.BgHoverHex = "#112019";
            p.BgPressedHex = "#16291F";
            p.BgSelectedHex = "#12332A";
            p.TextPrimaryHex = "#E8F0EC";
            p.TextSecondaryHex = "#8FA79D";
            p.TextTertiaryHex = "#7A9187";
            p.AccentHex = "#34D399";
            p.AccentFillHex = "#34D399";
            p.OnAccentHex = "#04130D";
            p.AccentMutedHex = "#2A5C4B";
            p.WarningHex = "#F5B83D";
            p.WarningFillHex = "#1B1810";
            p.WarningTextHex = "#F2D9A0";
            p.DangerHex = "#FF6B6B";
            p.DangerFillHex = "#C62F2F";
            p.InfoHex = "#7CB7FF";
            p.BorderControlHex = "#5A7B6D"; // Adjusted to pass >=3.0:1 on dark BgSurface (#101A16) and BgRaised (#16231D)
            p.SeparatorHex = "#16231D";
            p.MemTrackHex = "#192A23";
            p.MemNormalHex = "#268663";
            p.MemHighHex = "#B8892B";
            p.MemCriticalHex = "#C25454";
            p.BuildBrushes();
            return p;
        }

        public static ThemePalette CreateLight()
        {
            // Exact tokens from CoreHushNative-DESIGN.md section 3.2
            ThemePalette p = new ThemePalette();
            p.IsDark = false;
            p.BgWindowHex = "#F2F6F4";
            p.BgSurfaceHex = "#FFFFFF";
            p.BgRaisedHex = "#FFFFFF";
            p.BgHoverHex = "#E6EFEA";
            p.BgPressedHex = "#DCE8E2";
            p.BgSelectedHex = "#D5EFE3";
            p.TextPrimaryHex = "#10201A";
            p.TextSecondaryHex = "#4A645A";
            p.TextTertiaryHex = "#566C62";
            p.AccentHex = "#047857";
            p.AccentFillHex = "#047857";
            p.OnAccentHex = "#FFFFFF";
            p.AccentMutedHex = "#8EBDAE";
            p.WarningHex = "#8A5300";
            p.WarningFillHex = "#FFF6E0";
            p.WarningTextHex = "#633B00";
            p.DangerHex = "#C62F2F";
            p.DangerFillHex = "#C62F2F";
            p.InfoHex = "#1D5FD1";
            p.BorderControlHex = "#6D897D"; // Adjusted from #7C968A to pass >=3.0:1 on #F2F6F4 and #FFFFFF
            p.SeparatorHex = "#DCE6E1";
            p.MemTrackHex = "#DCE6E1";
            p.MemNormalHex = "#047857";
            p.MemHighHex = "#9F6A00";
            p.MemCriticalHex = "#C62F2F";
            p.BuildBrushes();
            return p;
        }

        public static bool SystemPrefersDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int)
                        {
                            return ((int)val) == 0;
                        }
                    }
                }
            }
            catch { }
            return true;
        }

        public static void ApplyResourceColors(ResourceDictionary resources, ThemePalette p)
        {
            resources["BgWindow"] = p.BgWindow;
            resources["BgSurface"] = p.BgSurface;
            resources["BgRaised"] = p.BgRaised;
            resources["BgHover"] = p.BgHover;
            resources["BgPressed"] = p.BgPressed;
            resources["BgSelected"] = p.BgSelected;
            resources["TextPrimary"] = p.TextPrimary;
            resources["TextSecondary"] = p.TextSecondary;
            resources["TextTertiary"] = p.TextTertiary;
            resources["Accent"] = p.Accent;
            resources["AccentFill"] = p.AccentFill;
            resources["OnAccent"] = p.OnAccent;
            resources["AccentMuted"] = p.AccentMuted;
            resources["Warning"] = p.Warning;
            resources["WarningFill"] = p.WarningFill;
            resources["WarningText"] = p.WarningText;
            resources["Danger"] = p.Danger;
            resources["DangerFill"] = p.DangerFill;
            resources["Info"] = p.Info;
            resources["BorderControl"] = p.BorderControl;
            resources["Separator"] = p.Separator;
            resources["MemTrack"] = p.MemTrack;
            resources["MemNormal"] = p.MemNormal;
            resources["MemHigh"] = p.MemHigh;
            resources["MemCritical"] = p.MemCritical;
            resources["Scrim"] = p.Scrim;
        }
    }
}
