using System;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace PrismStore.Controls
{
    public enum HolidayTheme
    {
        None,
        NewYear,
        Valentines,
        Spring,
        Halloween,
        Christmas
    }

    public sealed partial class HolidayFooterArt : UserControl
    {
        public const string HolidayThemesSettingKey = "HolidayThemes";

        // One-line test override: set to e.g. HolidayTheme.Halloween to preview, or null for automatic date detection
        public static HolidayTheme? DebugOverrideTheme { get; set; } = null;

        public static bool IsHolidayThemesEnabled
        {
            get
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                if (values.TryGetValue(HolidayThemesSettingKey, out object val) && val is bool enabled)
                    return enabled;

                return true; // Enabled by default
            }
            set
            {
                ApplicationData.Current.LocalSettings.Values[HolidayThemesSettingKey] = value;
            }
        }

        public HolidayFooterArt()
        {
            this.InitializeComponent();
            this.Loaded += (s, e) => RefreshHolidayTheme();
        }

        public static HolidayTheme DetectHoliday(DateTime date)
        {
            int month = date.Month;
            int day = date.Day;

            if (month == 1 && day >= 1 && day <= 7)
                return HolidayTheme.NewYear;

            if (month == 2 && day >= 10 && day <= 14)
                return HolidayTheme.Valentines;

            if (month == 4 && day >= 1 && day <= 10)
                return HolidayTheme.Spring;

            if (month == 10 && day >= 24 && day <= 31)
                return HolidayTheme.Halloween;

            if (month == 12)
                return HolidayTheme.Christmas;

            return HolidayTheme.None;
        }

        public void RefreshHolidayTheme()
        {
            if (!IsHolidayThemesEnabled)
            {
                RootHolidayGrid.Visibility = Visibility.Collapsed;
                return;
            }

            HolidayTheme theme = DebugOverrideTheme ?? DetectHoliday(DateTime.Now);
            ApplyTheme(theme);
        }

        public void ApplyHolidayForDate(DateTime date)
        {
            if (!IsHolidayThemesEnabled)
            {
                RootHolidayGrid.Visibility = Visibility.Collapsed;
                return;
            }

            ApplyTheme(DetectHoliday(date));
        }

        private void ApplyTheme(HolidayTheme theme)
        {
            ChristmasArt.Visibility = Visibility.Collapsed;
            NewYearArt.Visibility = Visibility.Collapsed;
            ValentinesArt.Visibility = Visibility.Collapsed;
            SpringArt.Visibility = Visibility.Collapsed;
            HalloweenArt.Visibility = Visibility.Collapsed;

            switch (theme)
            {
                case HolidayTheme.Christmas:
                    ChristmasArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                case HolidayTheme.NewYear:
                    NewYearArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                case HolidayTheme.Valentines:
                    ValentinesArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                case HolidayTheme.Spring:
                    SpringArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                case HolidayTheme.Halloween:
                    HalloweenArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                default:
                    RootHolidayGrid.Visibility = Visibility.Collapsed;
                    break;
            }
        }
    }
}