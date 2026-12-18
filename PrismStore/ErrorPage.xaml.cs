using System;
using Windows.ApplicationModel.Core;
using Windows.Foundation.Metadata;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using PrismStore.Controls;

namespace PrismStore
{
    public class ErrorPageArgs
    {
        public ErrorStateKind Kind { get; set; } = ErrorStateKind.LoadFailed;
        public string ErrorCode { get; set; }
    }

    public sealed partial class ErrorPage : Page
    {
        private const string AcrylicModeSettingKey = "PrismStore_AcrylicMode";
        private readonly UISettings _uiSettings = new UISettings();

        public ErrorPage()
        {
            this.InitializeComponent();
            this.Loaded += ErrorPage_Loaded;
            this.Unloaded += ErrorPage_Unloaded;
            SetupCustomTitleBar();
            ApplyAcrylicBackgroundsIfSupported();
        }

        private void ErrorPage_Loaded(object sender, RoutedEventArgs e)
        {
            _uiSettings.ColorValuesChanged += UiSettings_ColorValuesChanged;
            ApplyAcrylicBackgroundsIfSupported();
        }

        private void ErrorPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _uiSettings.ColorValuesChanged -= UiSettings_ColorValuesChanged;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (AppTitleBarDragRegion != null)
            {
                Window.Current.SetTitleBar(AppTitleBarDragRegion);
            }

            if (e.Parameter is ErrorPageArgs args)
            {
                FullErrorView.ShowPreset(args.Kind, errorCode: args.ErrorCode);
            }
            else
            {
                FullErrorView.ShowPreset(ErrorStateKind.LoadFailed);
            }
        }

        private void SetupCustomTitleBar()
        {
            var coreTitleBar = CoreApplication.GetCurrentView().TitleBar;
            coreTitleBar.ExtendViewIntoTitleBar = true;

            if (AppTitleBarDragRegion != null)
            {
                Window.Current.SetTitleBar(AppTitleBarDragRegion);
            }

            UpdateTitleBarPadding(coreTitleBar);
            coreTitleBar.LayoutMetricsChanged += (s, args) => UpdateTitleBarPadding(s);
        }

        private void UpdateTitleBarPadding(CoreApplicationViewTitleBar coreTitleBar)
        {
            if (TopBarGrid != null)
            {
                double rightInset = coreTitleBar.SystemOverlayRightInset > 0
                    ? coreTitleBar.SystemOverlayRightInset
                    : 138;
                TopBarGrid.Padding = new Thickness(16, 0, rightInset, 0);
            }
        }

        private async void UiSettings_ColorValuesChanged(UISettings sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                ApplyAcrylicBackgroundsIfSupported();
            });
        }

        private void ApplyAcrylicBackgroundsIfSupported()
        {
            if (!ApiInformation.IsTypePresent("Windows.UI.Xaml.Media.AcrylicBrush"))
                return;

            string mode = ApplicationData.Current.LocalSettings.Values[AcrylicModeSettingKey] as string ?? "Full";

            bool isLightTheme = ActualTheme == ElementTheme.Light;
            if (ActualTheme == ElementTheme.Default)
            {
                var bgColor = _uiSettings.GetColorValue(UIColorType.Background);
                isLightTheme = bgColor.R > 128 && bgColor.G > 128 && bgColor.B > 128;
            }

            string themeKey = isLightTheme ? "Light" : "Dark";
            var themeDict = Application.Current.Resources.ThemeDictionaries.ContainsKey(themeKey)
                ? Application.Current.Resources.ThemeDictionaries[themeKey] as ResourceDictionary
                : null;

            Brush GetThemeBrush(string key) =>
                (themeDict != null && themeDict.ContainsKey(key) ? themeDict[key] as Brush : null)
                ?? Application.Current.Resources[key] as Brush;

            var defaultPageBrush = GetThemeBrush("ApplicationPageBackgroundThemeBrush") as SolidColorBrush;
            var defaultChromeBrush = GetThemeBrush("SystemControlBackgroundAltHighBrush") as SolidColorBrush;

            if (string.Equals(mode, "Off", StringComparison.OrdinalIgnoreCase))
            {
                if (RootPageGrid != null) RootPageGrid.Background = defaultPageBrush;
                if (TopBarGrid != null) TopBarGrid.Background = defaultChromeBrush;
                return;
            }

            AcrylicBrush CreateMatchingAcrylic(SolidColorBrush sourceBrush, double opacity, Windows.UI.Color fallback)
            {
                Windows.UI.Color color = sourceBrush != null ? sourceBrush.Color : fallback;
                return new AcrylicBrush
                {
                    BackgroundSource = AcrylicBackgroundSource.HostBackdrop,
                    TintColor = color,
                    TintOpacity = opacity,
                    FallbackColor = color
                };
            }

            Windows.UI.Color defaultFallback = isLightTheme ? Windows.UI.Colors.White : Windows.UI.Colors.Black;
            bool isSemi = string.Equals(mode, "Semi", StringComparison.OrdinalIgnoreCase);

            if (RootPageGrid != null)
            {
                RootPageGrid.Background = isSemi
                    ? (Brush)defaultPageBrush
                    : CreateMatchingAcrylic(defaultPageBrush, 0.80, defaultFallback);
            }

            if (TopBarGrid != null)
            {
                TopBarGrid.Background = CreateMatchingAcrylic(defaultChromeBrush, 0.72, defaultFallback);
            }
        }

        private void FullErrorView_RetryClicked(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(MainPage));
            Frame.BackStack.Clear();
        }
    }
}