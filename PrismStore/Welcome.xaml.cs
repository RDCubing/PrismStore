using System;
using System.Collections.Generic;
using System.Linq;
using Windows.ApplicationModel.Core;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;
using PrismStore.Services;

namespace PrismStore
{
    public sealed partial class Welcome : Page
    {
        public const string WelcomeCompletedSettingKey = "HasOpened";
        private const string AcrylicModeSettingKey = "PrismStore_AcrylicMode";

        private readonly UISettings _uiSettings = new UISettings();
        private int _currentStep = 0;
        private const int TotalSteps = 7;
        private bool _isTransitioning = false;
        private bool _isInitializingCombo = false;
        private bool _isFromSettings = false;

        private DispatcherTimer _mockUpdatesTimer;
        private double _mockProgress = 15;

        // Idle & 3D Ring Motion State
        private bool _isIdleMotionActive = false;
        private bool _isRing3DActive = false;
        private double _ringAngle = 0.0;
        private DateTime _lastRenderTime = DateTime.UtcNow;

        private sealed class OrbitIconNode
        {
            public Image Element { get; set; }
            public double BaseX { get; set; }
            public double BaseY { get; set; }
            public double Phase { get; set; }
            public CompositeTransform Transform { get; set; }
        }

        private sealed class RingIconNode
        {
            public Image Element { get; set; }
            public double AngleOffset { get; set; }
            public CompositeTransform Transform { get; set; }
        }

        private readonly List<OrbitIconNode> _orbitNodes = new List<OrbitIconNode>();
        private readonly List<RingIconNode> _ringNodes = new List<RingIconNode>();
        private readonly Dictionary<FrameworkElement, Storyboard> _activeStageStoryboards = new Dictionary<FrameworkElement, Storyboard>();

        public Welcome()
        {
            this.InitializeComponent();
            SetupCustomTitleBar();
            ApplyAcrylicBackgroundsIfSupported();
            BuildStepDots();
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
                TopBarGrid.Padding = new Thickness(0, 0, rightInset, 0);
            }
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _uiSettings.ColorValuesChanged += UiSettings_ColorValuesChanged;
            CompositionTarget.Rendering += CompositionTarget_Rendering;
            ApplyAcrylicBackgroundsIfSupported();

            if (e.Parameter is string param && param == "FromSettings")
            {
                _isFromSettings = true;
                BackButton.Visibility = Visibility.Visible;
            }

            var navManager = SystemNavigationManager.GetForCurrentView();
            navManager.AppViewBackButtonVisibility = AppViewBackButtonVisibility.Collapsed;

            if (PrismStoreService.PrismStore.Count == 0 && PrismStoreService.TopApps.Count == 0)
            {
                try { await PrismStoreService.LoadAsync(); } catch { }
            }

            PopulateOrbitAnd3DRingIcons();
            EnterStep(0, isInitial: true, isBackward: false);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _uiSettings.ColorValuesChanged -= UiSettings_ColorValuesChanged;
            CompositionTarget.Rendering -= CompositionTarget_Rendering;
            StopMockUpdatesAnimation();
            StopAllStageStoryboards();
            _isIdleMotionActive = false;
            _isRing3DActive = false;
        }

        private async void UiSettings_ColorValuesChanged(UISettings sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                ApplyAcrylicBackgroundsIfSupported();
            });
        }

        private void CornerNeonIcon_ImageFailed(object sender, ExceptionRoutedEventArgs e)
        {
            if (CornerNeonIcon != null)
            {
                CornerNeonIcon.Visibility = Visibility.Collapsed;
            }
        }

        // ==========================================
        // STORYBOARD TRACKING (PREVENTS STALE HIDES)
        // ==========================================
        private void RunStageStoryboard(FrameworkElement target, Storyboard sb, Action onCompleted = null)
        {
            if (target != null && _activeStageStoryboards.TryGetValue(target, out var existing))
            {
                existing.Stop();
            }

            if (target != null)
            {
                _activeStageStoryboards[target] = sb;
            }

            sb.Completed += (s, e) =>
            {
                if (target != null && _activeStageStoryboards.TryGetValue(target, out var current) && current == sb)
                {
                    _activeStageStoryboards.Remove(target);
                }
                onCompleted?.Invoke();
            };

            sb.Begin();
        }

        private void CancelElementStoryboard(FrameworkElement target)
        {
            if (target != null && _activeStageStoryboards.TryGetValue(target, out var existing))
            {
                existing.Stop();
                _activeStageStoryboards.Remove(target);
            }
        }

        private void StopAllStageStoryboards()
        {
            foreach (var sb in _activeStageStoryboards.Values.ToList())
            {
                sb.Stop();
            }
            _activeStageStoryboards.Clear();
        }

        // ==========================================
        // SMOOTH 60FPS IDLE FLOAT & 3D RING ENGINE
        // ==========================================
        private void CompositionTarget_Rendering(object sender, object e)
        {
            var now = DateTime.UtcNow;
            double dt = Math.Min(0.05, (now - _lastRenderTime).TotalSeconds);
            _lastRenderTime = now;
            double t = now.TimeOfDay.TotalSeconds;

            if (_isIdleMotionActive)
            {
                if (MainIconContainer.Visibility == Visibility.Visible && MainIconContainer.RenderTransform is CompositeTransform mainT)
                {
                    mainT.TranslateY = Math.Sin(t * 1.8) * 5.0;
                }

                for (int i = 0; i < _orbitNodes.Count; i++)
                {
                    var node = _orbitNodes[i];
                    node.Transform.TranslateY = Math.Sin(t * 2.1 + node.Phase) * 6.5;
                    node.Transform.TranslateX = Math.Cos(t * 1.5 + node.Phase) * 4.0;
                }
            }

            if (_isRing3DActive && _ringNodes.Count > 0)
            {
                _ringAngle += dt * 0.78;

                const double centerX = 240.0;
                const double centerY = 170.0;
                const double radiusX = 185.0;
                const double radiusY = 34.0;
                const double iconHalf = 44.0;

                foreach (var node in _ringNodes)
                {
                    double theta = _ringAngle + node.AngleOffset;
                    double sinT = Math.Sin(theta);
                    double cosT = Math.Cos(theta);

                    double depth = (cosT + 1.0) * 0.5;
                    double scale = 0.62 + (depth * 0.50);
                    double x = centerX + (sinT * radiusX) - iconHalf;
                    double y = centerY + (cosT * radiusY) - iconHalf;

                    Canvas.SetLeft(node.Element, x);
                    Canvas.SetTop(node.Element, y);
                    Canvas.SetZIndex(node.Element, (int)(depth * 100));

                    node.Transform.ScaleX = scale;
                    node.Transform.ScaleY = scale;
                    node.Element.Opacity = 0.35 + (depth * 0.65);
                }
            }
        }

        // ==========================================
        // ACRYLIC SETTINGS SYNC
        // ==========================================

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

            Color defaultFallback = isLightTheme ? Colors.White : Colors.Black;
            Color pageColor = defaultPageBrush != null ? defaultPageBrush.Color : defaultFallback;
            Color headerColor = defaultChromeBrush != null ? defaultChromeBrush.Color : defaultFallback;

            var pageAcrylic = new AcrylicBrush
            {
                BackgroundSource = AcrylicBackgroundSource.HostBackdrop,
                TintColor = pageColor,
                TintOpacity = 0.95,
                FallbackColor = pageColor
            };

            var headerAcrylic = new AcrylicBrush
            {
                BackgroundSource = AcrylicBackgroundSource.HostBackdrop,
                TintColor = headerColor,
                TintOpacity = 0.92,
                FallbackColor = headerColor
            };

            bool isSemi = string.Equals(mode, "Semi", StringComparison.OrdinalIgnoreCase);

            if (RootPageGrid != null)
                RootPageGrid.Background = isSemi ? (Brush)defaultPageBrush : pageAcrylic;

            if (TopBarGrid != null)
                TopBarGrid.Background = headerAcrylic;
        }

        // ==========================================
        // BORDERLESS CATALOG ICON POPULATION (CLOSER RING)
        // ==========================================
        private List<string> GetCatalogIconUrls()
        {
            var urls = new List<string>();

            if (PrismStoreService.TopApps != null)
                urls.AddRange(PrismStoreService.TopApps.Select(a => a?.ImagePath));
            if (PrismStoreService.PrismStore != null)
                urls.AddRange(PrismStoreService.PrismStore.Select(a => a?.ImagePath));
            if (PrismStoreService.NeonStore != null)
                urls.AddRange(PrismStoreService.NeonStore.Select(a => a?.ImagePath));

            return urls
                .Where(u => !string.IsNullOrWhiteSpace(u) && Uri.TryCreate(u, UriKind.Absolute, out _))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .ToList();
        }

        private void PopulateOrbitAnd3DRingIcons()
        {
            OrbitIconsCanvas.Children.Clear();
            Ring3DCanvas.Children.Clear();
            _orbitNodes.Clear();
            _ringNodes.Clear();

            var iconUrls = GetCatalogIconUrls();
            if (iconUrls.Count == 0)
            {
                OrbitIconsCanvas.Visibility = Visibility.Collapsed;
                Ring3DCanvas.Visibility = Visibility.Collapsed;
                return;
            }

            OrbitIconsCanvas.Visibility = Visibility.Visible;

            const double canvasCenter = 190.0;
            const double orbitRadius = 136.0;
            const double iconSize = 62.0;
            int orbitCount = Math.Min(6, iconUrls.Count);

            for (int i = 0; i < orbitCount; i++)
            {
                double angle = (-Math.PI / 2.0) + (i * (Math.PI * 2.0 / orbitCount)) + 0.35;
                double left = canvasCenter + Math.Cos(angle) * orbitRadius - (iconSize / 2.0);
                double top = canvasCenter + Math.Sin(angle) * orbitRadius - (iconSize / 2.0);

                var transform = new CompositeTransform { CenterX = iconSize / 2.0, CenterY = iconSize / 2.0 };
                var img = new Image
                {
                    Width = iconSize,
                    Height = iconSize,
                    Source = new BitmapImage(new Uri(iconUrls[i])),
                    Stretch = Stretch.Uniform,
                    RenderTransform = transform
                };

                Canvas.SetLeft(img, left);
                Canvas.SetTop(img, top);
                OrbitIconsCanvas.Children.Add(img);

                _orbitNodes.Add(new OrbitIconNode
                {
                    Element = img,
                    BaseX = left,
                    BaseY = top,
                    Phase = i * 1.15,
                    Transform = transform
                });
            }

            int ringCount = Math.Min(8, Math.Max(6, iconUrls.Count));
            for (int i = 0; i < ringCount; i++)
            {
                string url = iconUrls[i % iconUrls.Count];
                var transform = new CompositeTransform { CenterX = 44, CenterY = 44 };
                var img = new Image
                {
                    Width = 88,
                    Height = 88,
                    Source = new BitmapImage(new Uri(url)),
                    Stretch = Stretch.Uniform,
                    RenderTransform = transform
                };

                Ring3DCanvas.Children.Add(img);
                _ringNodes.Add(new RingIconNode
                {
                    Element = img,
                    AngleOffset = (Math.PI * 2.0 * i) / ringCount,
                    Transform = transform
                });
            }
        }

        // ==========================================
        // STEP INDICATOR PILLS & NAVIGATION
        // ==========================================
        private void BuildStepDots()
        {
            StepDotsPanel.Children.Clear();
            for (int i = 0; i < TotalSteps; i++)
            {
                var dot = new Rectangle
                {
                    Width = 8,
                    Height = 8,
                    RadiusX = 4,
                    RadiusY = 4,
                    Margin = new Thickness(0, 0, 8, 0),
                    Fill = new SolidColorBrush(Colors.Gray)
                };
                StepDotsPanel.Children.Add(dot);
            }
        }

        private void UpdateStepDots(int activeIndex)
        {
            var accentBrush = Application.Current.Resources["SystemControlForegroundAccentBrush"] as Brush
                ?? new SolidColorBrush(Color.FromArgb(255, 0, 120, 215));
            var inactiveBrush = new SolidColorBrush(Colors.Gray);

            for (int i = 0; i < StepDotsPanel.Children.Count; i++)
            {
                if (StepDotsPanel.Children[i] is Rectangle dot)
                {
                    dot.Fill = (i == activeIndex) ? accentBrush : inactiveBrush;
                    dot.Width = (i == activeIndex) ? 22 : 8;
                }
            }
        }

        private void PrimaryActionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isTransitioning)
                return;

            if (_currentStep < TotalSteps - 1)
            {
                EnterStep(_currentStep + 1, isInitial: false, isBackward: false);
            }
            else
            {
                CompleteWelcomeAndNavigate();
            }
        }

        private void SkipButton_Click(object sender, RoutedEventArgs e)
        {
            CompleteWelcomeAndNavigate();
        }

        private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            CompleteWelcomeAndNavigate("OpenSettings");
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isTransitioning)
                return;

            if (_currentStep > 0)
            {
                EnterStep(_currentStep - 1, isInitial: false, isBackward: true);
            }
            else if (Frame.CanGoBack)
            {
                Frame.GoBack();
            }
        }

        private void CompleteWelcomeAndNavigate(string mainPageParameter = null)
        {
            ApplicationData.Current.LocalSettings.Values[WelcomeCompletedSettingKey] = true;

            if (App.HasPendingUpdate)
            {
                App.HasPendingUpdate = false;
                Frame.Navigate(typeof(UpdateAvailablePage), new UpdateAvailablePageArgs
                {
                    LatestVersion = AutoUpdateService.LatestVersion,
                    DownloadUrl = AutoUpdateService.DownloadUrl
                });
                Frame.BackStack.Clear();
                return;
            }

            if (mainPageParameter != null)
                Frame.Navigate(typeof(MainPage), mainPageParameter);
            else
                Frame.Navigate(typeof(MainPage));

            Frame.BackStack.Clear();
        }

        private void FinishWelcome(string mainPageParameter = null)
        {
            ApplicationData.Current.LocalSettings.Values[WelcomeCompletedSettingKey] = true;

            if (App.HasPendingUpdate)
            {
                App.HasPendingUpdate = false;
                Frame.Navigate(typeof(UpdateAvailablePage), new UpdateAvailablePageArgs
                {
                    LatestVersion = AutoUpdateService.LatestVersion,
                    DownloadUrl = AutoUpdateService.DownloadUrl
                });
                Frame.BackStack.Clear();
                return;
            }

            if (mainPageParameter != null)
                Frame.Navigate(typeof(MainPage), mainPageParameter);
            else
                Frame.Navigate(typeof(MainPage));

            Frame.BackStack.Clear();
        }

        // ==========================================
        // 7-STEP CHOREOGRAPHED SLOW SLIDE ANIMATIONS
        // ==========================================
        private void EnterStep(int stepIndex, bool isInitial, bool isBackward)
        {
            _isTransitioning = true;
            _currentStep = stepIndex;
            UpdateStepDots(stepIndex);

            StopMockUpdatesAnimation();
            _isIdleMotionActive = false;
            _isRing3DActive = false;

            BackButton.Visibility = (stepIndex > 0 || _isFromSettings) ? Visibility.Visible : Visibility.Collapsed;
            OpenSettingsButton.Visibility = (stepIndex == 6) ? Visibility.Visible : Visibility.Collapsed;
            SkipButton.Visibility = (stepIndex == 6) ? Visibility.Collapsed : Visibility.Visible;
            PrimaryActionButton.Content = (stepIndex == 6) ? "Finish" : "Next";

            // Steps 3, 4, and 5 don't center the PrismStore icon, so dock PrismStore + NeonStore bottom-right
            bool showCornerDock = (stepIndex >= 3 && stepIndex <= 5);
            UpdateCornerBrandDock(showCornerDock);

            switch (stepIndex)
            {
                case 0:
                    SlideTitleText.Text = "Welcome to PrismStore";
                    SlideSubtitleText.Text = "The GDCR's UWP Store built for Windows 10.";
                    AnimateStep0_FluentPopAndOrbit(isBackward);
                    break;

                case 1:
                    SlideTitleText.Text = "Free-for-all database";
                    SlideSubtitleText.Text = "PrismStore relies on the all-in-one unified GeekHub database, so you can see more than just UWP apps!";
                    AnimateStep1_MainBehindAnd3DRing(isBackward);
                    break;

                case 2:
                    SlideTitleText.Text = "Unified GDCR Account";
                    SlideSubtitleText.Text = "These unlock exclusive features including uploading your own apps, ratings and reviews, and so much more!";
                    AnimateStep2_SlideOutKeepMainAndDiscord(isBackward);
                    break;

                case 3:
                    SlideTitleText.Text = "Want to upload your own apps?";
                    SlideSubtitleText.Text = "PrismStore lets you upload your apps directly. For more info, visit our discord server for support!";
                    AnimateStep3_UploaderSlideIn(isBackward);
                    break;

                case 4:
                    SlideTitleText.Text = "Ratings & reviews, upgraded";
                    SlideSubtitleText.Text = "Reviews are improved with synced Discord avatars, star breakdowns, and live edits so your feedback reaches every publisher directly.";
                    AnimateStep4_ReviewsSlideIn(isBackward);
                    break;

                case 5:
                    SlideTitleText.Text = "Introducing seamless app updates";
                    SlideSubtitleText.Text = "PrismStore keeps your installed catalog up to date automatically, downloading new builds, checking installed versions, and even guiding you through trusted developer certificates so every sideloaded package installs cleanly without guesswork.";
                    AnimateStep5_UpdatesSlideIn(isBackward);
                    break;

                case 6:
                    SlideTitleText.Text = "Let's get started";
                    SlideSubtitleText.Text = "What do you want to enable?";
                    AnimateStep6_FinalSetup();
                    break;
            }

            AnimateRightTextEntrance(isInitial, isBackward);
        }

        private void UpdateCornerBrandDock(bool show)
        {
            if (CornerBrandDock == null)
                return;

            CancelElementStoryboard(CornerBrandDock);
            var transform = (CompositeTransform)CornerBrandDock.RenderTransform;

            if (show)
            {
                if (CornerBrandDock.Visibility == Visibility.Visible && CornerBrandDock.Opacity > 0.9)
                    return;

                CornerBrandDock.Visibility = Visibility.Visible;
                CornerBrandDock.Opacity = 0;
                transform.TranslateX = 36;
                transform.TranslateY = 20;

                var sb = new Storyboard();

                var slideX = new DoubleAnimation
                {
                    BeginTime = TimeSpan.FromMilliseconds(160),
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(560),
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(slideX, transform);
                Storyboard.SetTargetProperty(slideX, "TranslateX");

                var slideY = new DoubleAnimation
                {
                    BeginTime = TimeSpan.FromMilliseconds(160),
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(560),
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(slideY, transform);
                Storyboard.SetTargetProperty(slideY, "TranslateY");

                var fade = new DoubleAnimation
                {
                    BeginTime = TimeSpan.FromMilliseconds(160),
                    To = 1.0,
                    Duration = TimeSpan.FromMilliseconds(460),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(fade, CornerBrandDock);
                Storyboard.SetTargetProperty(fade, "Opacity");

                sb.Children.Add(slideX);
                sb.Children.Add(slideY);
                sb.Children.Add(fade);
                RunStageStoryboard(CornerBrandDock, sb);
            }
            else if (CornerBrandDock.Visibility == Visibility.Visible)
            {
                var sb = new Storyboard();

                var slideY = new DoubleAnimation
                {
                    To = 20,
                    Duration = TimeSpan.FromMilliseconds(360),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                };
                Storyboard.SetTarget(slideY, transform);
                Storyboard.SetTargetProperty(slideY, "TranslateY");

                var fade = new DoubleAnimation
                {
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(320),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                };
                Storyboard.SetTarget(fade, CornerBrandDock);
                Storyboard.SetTargetProperty(fade, "Opacity");

                sb.Children.Add(slideY);
                sb.Children.Add(fade);
                RunStageStoryboard(CornerBrandDock, sb, () =>
                {
                    CornerBrandDock.Visibility = Visibility.Collapsed;
                    transform.TranslateX = 0;
                    transform.TranslateY = 0;
                });
            }
        }

        private void AnimateRightTextEntrance(bool isInitial, bool isBackward)
        {
            CancelElementStoryboard(RightTextPanel);
            var transform = (CompositeTransform)RightTextPanel.RenderTransform;
            transform.TranslateX = isInitial ? 44 : (isBackward ? -68 : 68);
            RightTextPanel.Opacity = 0;

            var sb = new Storyboard();

            var slide = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(640),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(slide, transform);
            Storyboard.SetTargetProperty(slide, "TranslateX");

            var fade = new DoubleAnimation
            {
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(540),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, RightTextPanel);
            Storyboard.SetTargetProperty(fade, "Opacity");

            sb.Children.Add(slide);
            sb.Children.Add(fade);
            RunStageStoryboard(RightTextPanel, sb, () => _isTransitioning = false);
        }

        // STEP 0: Fluent Button Pop-Up + Slow Glide In of Closely Clustered Catalog Icons
        private void AnimateStep0_FluentPopAndOrbit(bool isBackward)
        {
            if (isBackward)
            {
                SlideElementOut(Ring3DCanvas, toRight: true);
            }
            HideStageElements(keepMainIcon: true, keepOrbitIcons: true, keepRing3D: isBackward);

            CancelElementStoryboard(MainIconContainer);
            CancelElementStoryboard(OrbitIconsCanvas);

            var mainTransform = (CompositeTransform)MainIconContainer.RenderTransform;
            bool wasAlreadyCentered = MainIconContainer.Visibility == Visibility.Visible && MainIconContainer.Opacity > 0.2;
            mainTransform.TranslateX = wasAlreadyCentered ? 0 : (isBackward ? -48 : 48);
            mainTransform.TranslateY = 0;
            if (!wasAlreadyCentered)
            {
                mainTransform.ScaleX = 0.78;
                mainTransform.ScaleY = 0.78;
                MainIconContainer.Opacity = 0;
            }
            MainIconContainer.Visibility = Visibility.Visible;

            var orbitTransform = (CompositeTransform)OrbitIconsCanvas.RenderTransform;
            orbitTransform.TranslateX = isBackward ? -64 : 64;
            orbitTransform.TranslateY = 0;
            orbitTransform.ScaleX = 0.84;
            orbitTransform.ScaleY = 0.84;
            OrbitIconsCanvas.Visibility = Visibility.Visible;
            OrbitIconsCanvas.Opacity = 0;

            var mainSb = new Storyboard();

            var mainSlide = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(620),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(mainSlide, mainTransform);
            Storyboard.SetTargetProperty(mainSlide, "TranslateX");

            var scaleX = new DoubleAnimationUsingKeyFrames();
            scaleX.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(0), Value = mainTransform.ScaleX });
            scaleX.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(420),
                Value = 1.04,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            scaleX.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(680),
                Value = 1.0,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            });
            Storyboard.SetTarget(scaleX, mainTransform);
            Storyboard.SetTargetProperty(scaleX, "ScaleX");

            var scaleY = new DoubleAnimationUsingKeyFrames();
            scaleY.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(0), Value = mainTransform.ScaleY });
            scaleY.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(420),
                Value = 1.04,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            scaleY.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(680),
                Value = 1.0,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            });
            Storyboard.SetTarget(scaleY, mainTransform);
            Storyboard.SetTargetProperty(scaleY, "ScaleY");

            var mainFade = new DoubleAnimation
            {
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(480),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(mainFade, MainIconContainer);
            Storyboard.SetTargetProperty(mainFade, "Opacity");

            mainSb.Children.Add(mainSlide);
            mainSb.Children.Add(scaleX);
            mainSb.Children.Add(scaleY);
            mainSb.Children.Add(mainFade);
            RunStageStoryboard(MainIconContainer, mainSb);

            var orbitSb = new Storyboard();

            var orbitSlide = new DoubleAnimation
            {
                BeginTime = TimeSpan.FromMilliseconds(180),
                To = 0,
                Duration = TimeSpan.FromMilliseconds(660),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(orbitSlide, orbitTransform);
            Storyboard.SetTargetProperty(orbitSlide, "TranslateX");

            var orbitFade = new DoubleAnimation
            {
                BeginTime = TimeSpan.FromMilliseconds(180),
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(540),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(orbitFade, OrbitIconsCanvas);
            Storyboard.SetTargetProperty(orbitFade, "Opacity");

            var orbitScaleX = new DoubleAnimation
            {
                BeginTime = TimeSpan.FromMilliseconds(180),
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(640),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(orbitScaleX, orbitTransform);
            Storyboard.SetTargetProperty(orbitScaleX, "ScaleX");

            var orbitScaleY = new DoubleAnimation
            {
                BeginTime = TimeSpan.FromMilliseconds(180),
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(640),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(orbitScaleY, orbitTransform);
            Storyboard.SetTargetProperty(orbitScaleY, "ScaleY");

            orbitSb.Children.Add(orbitSlide);
            orbitSb.Children.Add(orbitFade);
            orbitSb.Children.Add(orbitScaleX);
            orbitSb.Children.Add(orbitScaleY);
            RunStageStoryboard(OrbitIconsCanvas, orbitSb, () => _isIdleMotionActive = true);
        }

        // STEP 1: Main Icon Behind (Opacity 0.75) + 3D Ring Sliding In Front
        private void AnimateStep1_MainBehindAnd3DRing(bool isBackward)
        {
            if (isBackward)
            {
                SlideElementOut(DiscordOverlayContainer, toRight: true);
            }
            else
            {
                SlideElementOut(OrbitIconsCanvas, toRight: false);
            }

            HideStageElements(
                keepMainIcon: true,
                keepOrbitIcons: !isBackward,
                keepDiscordOverlay: isBackward,
                keepRing3D: true);

            CancelElementStoryboard(MainIconContainer);
            MainIconContainer.Visibility = Visibility.Visible;
            var mainTransform = (CompositeTransform)MainIconContainer.RenderTransform;
            mainTransform.TranslateX = 0;
            mainTransform.TranslateY = 0;

            var sb = new Storyboard();

            var mainOpacity = new DoubleAnimation
            {
                To = 0.75,
                Duration = TimeSpan.FromMilliseconds(560),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(mainOpacity, MainIconContainer);
            Storyboard.SetTargetProperty(mainOpacity, "Opacity");

            var mainScaleX = new DoubleAnimation
            {
                To = 1.08,
                Duration = TimeSpan.FromMilliseconds(620),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            var mainScaleY = new DoubleAnimation
            {
                To = 1.08,
                Duration = TimeSpan.FromMilliseconds(620),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(mainScaleX, mainTransform);
            Storyboard.SetTargetProperty(mainScaleX, "ScaleX");
            Storyboard.SetTarget(mainScaleY, mainTransform);
            Storyboard.SetTargetProperty(mainScaleY, "ScaleY");

            sb.Children.Add(mainOpacity);
            sb.Children.Add(mainScaleX);
            sb.Children.Add(mainScaleY);
            RunStageStoryboard(MainIconContainer, sb);

            if (_ringNodes.Count > 0)
            {
                _isRing3DActive = true;
                SlideElementIn(Ring3DCanvas, fromLeft: isBackward);
            }
        }

        // STEP 2: Keep Main Icon & Slowly Slide Discord Badge Over It
        private void AnimateStep2_SlideOutKeepMainAndDiscord(bool isBackward)
        {
            if (isBackward)
            {
                SlideElementOut(UploaderVisualContainer, toRight: true);
            }
            else
            {
                SlideElementOut(Ring3DCanvas, toRight: false);
            }

            HideStageElements(
                keepMainIcon: true,
                keepRing3D: !isBackward,
                keepUploader: isBackward,
                keepDiscordOverlay: true);

            CancelElementStoryboard(MainIconContainer);
            CancelElementStoryboard(DiscordOverlayContainer);

            bool wasMainVisible = MainIconContainer.Visibility == Visibility.Visible && MainIconContainer.Opacity > 0.2;
            MainIconContainer.Visibility = Visibility.Visible;
            var mainTransform = (CompositeTransform)MainIconContainer.RenderTransform;
            mainTransform.TranslateX = wasMainVisible ? 0 : (isBackward ? -96 : 96);
            mainTransform.TranslateY = 0;
            if (!wasMainVisible)
            {
                MainIconContainer.Opacity = 0;
            }

            var mainSb = new Storyboard();

            var mainSlide = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(620),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(mainSlide, mainTransform);
            Storyboard.SetTargetProperty(mainSlide, "TranslateX");

            var mainOpacity = new DoubleAnimation
            {
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(520),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var mainScaleX = new DoubleAnimation
            {
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(580),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            var mainScaleY = new DoubleAnimation
            {
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(580),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(mainOpacity, MainIconContainer);
            Storyboard.SetTargetProperty(mainOpacity, "Opacity");
            Storyboard.SetTarget(mainScaleX, mainTransform);
            Storyboard.SetTargetProperty(mainScaleX, "ScaleX");
            Storyboard.SetTarget(mainScaleY, mainTransform);
            Storyboard.SetTargetProperty(mainScaleY, "ScaleY");

            mainSb.Children.Add(mainSlide);
            mainSb.Children.Add(mainOpacity);
            mainSb.Children.Add(mainScaleX);
            mainSb.Children.Add(mainScaleY);
            RunStageStoryboard(MainIconContainer, mainSb);

            DiscordOverlayContainer.Visibility = Visibility.Visible;
            var discordTransform = (CompositeTransform)DiscordOverlayContainer.RenderTransform;
            discordTransform.TranslateX = isBackward ? -64 : 64;
            discordTransform.TranslateY = 0;
            discordTransform.ScaleX = 0.75;
            discordTransform.ScaleY = 0.75;
            DiscordOverlayContainer.Opacity = 0;

            var discordSb = new Storyboard();

            var discordSlide = new DoubleAnimation
            {
                BeginTime = TimeSpan.FromMilliseconds(160),
                To = 0,
                Duration = TimeSpan.FromMilliseconds(600),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(discordSlide, discordTransform);
            Storyboard.SetTargetProperty(discordSlide, "TranslateX");

            var discordFade = new DoubleAnimation
            {
                BeginTime = TimeSpan.FromMilliseconds(160),
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(480),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(discordFade, DiscordOverlayContainer);
            Storyboard.SetTargetProperty(discordFade, "Opacity");

            var discordScaleX = new DoubleAnimation
            {
                BeginTime = TimeSpan.FromMilliseconds(160),
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(600),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(discordScaleX, discordTransform);
            Storyboard.SetTargetProperty(discordScaleX, "ScaleX");

            var discordScaleY = new DoubleAnimation
            {
                BeginTime = TimeSpan.FromMilliseconds(160),
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(600),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(discordScaleY, discordTransform);
            Storyboard.SetTargetProperty(discordScaleY, "ScaleY");

            discordSb.Children.Add(discordSlide);
            discordSb.Children.Add(discordFade);
            discordSb.Children.Add(discordScaleX);
            discordSb.Children.Add(discordScaleY);
            RunStageStoryboard(DiscordOverlayContainer, discordSb);
        }

        // STEP 3: Slowly Slide Uploader In
        private void AnimateStep3_UploaderSlideIn(bool isBackward)
        {
            if (isBackward)
            {
                SlideElementOut(ReviewsVisualContainer, toRight: true);
            }
            else
            {
                SlideElementOut(MainIconContainer, toRight: false);
                SlideElementOut(DiscordOverlayContainer, toRight: false);
            }

            HideStageElements(
                keepMainIcon: !isBackward,
                keepDiscordOverlay: !isBackward,
                keepReviews: isBackward,
                keepUploader: true);

            SlideElementIn(UploaderVisualContainer, fromLeft: isBackward);
        }

        // STEP 4: Slowly Slide Placeholder Review Cards In
        private void AnimateStep4_ReviewsSlideIn(bool isBackward)
        {
            if (isBackward)
            {
                SlideElementOut(UpdatesVisualContainer, toRight: true);
            }
            else
            {
                SlideElementOut(UploaderVisualContainer, toRight: false);
            }

            HideStageElements(
                keepUploader: !isBackward,
                keepUpdates: isBackward,
                keepReviews: true);

            SlideElementIn(ReviewsVisualContainer, fromLeft: isBackward);
        }

        // STEP 5: Slowly Slide Live Animated App Updates In
        private void AnimateStep5_UpdatesSlideIn(bool isBackward)
        {
            if (isBackward)
            {
                SlideElementOut(MainIconContainer, toRight: true);
                SlideElementOut(OrbitIconsCanvas, toRight: true);
            }
            else
            {
                SlideElementOut(ReviewsVisualContainer, toRight: false);
            }

            HideStageElements(
                keepReviews: !isBackward,
                keepMainIcon: isBackward,
                keepOrbitIcons: isBackward,
                keepUpdates: true);

            SlideElementIn(UpdatesVisualContainer, fromLeft: isBackward);
            StartMockUpdatesAnimation();
        }

        // STEP 6: Slide Updates Away, Slowly Glide Back Main Icon + Floating Catalog Icons
        private void AnimateStep6_FinalSetup()
        {
            SlideElementOut(UpdatesVisualContainer, toRight: false);
            HideStageElements(keepMainIcon: true, keepOrbitIcons: true, keepUpdates: true);
            AnimateStep0_FluentPopAndOrbit(isBackward: false);
        }

        // ==========================================
        // SLOW SLIDE HELPERS & LIVE MOCK UPDATE LOOP
        // ==========================================
        private void HideStageElements(
            bool keepMainIcon = false,
            bool keepOrbitIcons = false,
            bool keepRing3D = false,
            bool keepDiscordOverlay = false,
            bool keepUploader = false,
            bool keepReviews = false,
            bool keepUpdates = false)
        {
            void CancelAndHide(FrameworkElement el, bool keep)
            {
                if (el == null || keep) return;
                CancelElementStoryboard(el);
                el.Visibility = Visibility.Collapsed;
                el.Opacity = 0;
                if (el.RenderTransform is CompositeTransform t)
                {
                    t.TranslateX = 0;
                    t.TranslateY = 0;
                }
            }

            CancelAndHide(MainIconContainer, keepMainIcon);
            CancelAndHide(OrbitIconsCanvas, keepOrbitIcons);
            CancelAndHide(Ring3DCanvas, keepRing3D);
            CancelAndHide(DiscordOverlayContainer, keepDiscordOverlay);
            CancelAndHide(UploaderVisualContainer, keepUploader);
            CancelAndHide(ReviewsVisualContainer, keepReviews);
            CancelAndHide(UpdatesVisualContainer, keepUpdates);
        }

        private void SlideElementIn(FrameworkElement element, bool fromLeft = false)
        {
            if (element == null) return;

            CancelElementStoryboard(element);

            element.Visibility = Visibility.Visible;
            element.Opacity = 0;

            var transform = element.RenderTransform as CompositeTransform;
            if (transform != null)
            {
                transform.TranslateX = fromLeft ? -96 : 96;
                transform.TranslateY = 0;
            }

            var sb = new Storyboard();

            if (transform != null)
            {
                var slide = new DoubleAnimation
                {
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(640),
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(slide, transform);
                Storyboard.SetTargetProperty(slide, "TranslateX");
                sb.Children.Add(slide);
            }

            var fade = new DoubleAnimation
            {
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(520),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, "Opacity");
            sb.Children.Add(fade);

            RunStageStoryboard(element, sb);
        }

        private void SlideElementOut(FrameworkElement element, bool toRight = false)
        {
            if (element == null)
                return;

            CancelElementStoryboard(element);

            if (element.Visibility != Visibility.Visible || element.Opacity <= 0.05)
            {
                element.Visibility = Visibility.Collapsed;
                element.Opacity = 0;
                if (element.RenderTransform is CompositeTransform t)
                {
                    t.TranslateX = 0;
                    t.TranslateY = 0;
                }
                return;
            }

            var transform = element.RenderTransform as CompositeTransform;
            var sb = new Storyboard();

            if (transform != null)
            {
                var slide = new DoubleAnimation
                {
                    To = toRight ? 96 : -96,
                    Duration = TimeSpan.FromMilliseconds(520),
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseInOut }
                };
                Storyboard.SetTarget(slide, transform);
                Storyboard.SetTargetProperty(slide, "TranslateX");
                sb.Children.Add(slide);
            }

            var fade = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(460),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, "Opacity");
            sb.Children.Add(fade);

            RunStageStoryboard(element, sb, () =>
            {
                element.Visibility = Visibility.Collapsed;
                if (transform != null)
                {
                    transform.TranslateX = 0;
                    transform.TranslateY = 0;
                }
            });
        }

        private void StartMockUpdatesAnimation()
        {
            StopMockUpdatesAnimation();
            _mockProgress = 12;

            _mockUpdatesTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _mockUpdatesTimer.Tick += (s, e) =>
            {
                _mockProgress += 3;
                if (_mockProgress > 115)
                {
                    _mockProgress = 10;
                }

                double p1 = Math.Min(100, _mockProgress);
                MockUpdate1Bar.Value = p1;
                if (p1 < 75)
                {
                    MockUpdate1Status.Text = $"Downloading package... {(int)p1}%";
                    MockUpdate1Badge.Text = "Updating";
                }
                else if (p1 < 100)
                {
                    MockUpdate1Status.Text = $"Installing update... {(int)p1}%";
                    MockUpdate1Badge.Text = "Installing";
                }
                else
                {
                    MockUpdate1Status.Text = "Updated to latest version";
                    MockUpdate1Badge.Text = "Updated";
                }

                double p2 = Math.Max(0, Math.Min(100, _mockProgress - 25));
                MockUpdate2Bar.Value = p2;
                if (p2 <= 5)
                {
                    MockUpdate2Status.Text = "Queued in background...";
                    MockUpdate2Badge.Text = "Queued";
                }
                else if (p2 < 60)
                {
                    MockUpdate2Status.Text = "Verifying package certificate...";
                    MockUpdate2Badge.Text = "Checking";
                }
                else if (p2 < 100)
                {
                    MockUpdate2Status.Text = $"Deploying package... {(int)p2}%";
                    MockUpdate2Badge.Text = "Updating";
                }
                else
                {
                    MockUpdate2Status.Text = "Certificate verified & updated";
                    MockUpdate2Badge.Text = "Updated";
                }
            };
            _mockUpdatesTimer.Start();
        }

        private void StopMockUpdatesAnimation()
        {
            if (_mockUpdatesTimer != null)
            {
                _mockUpdatesTimer.Stop();
                _mockUpdatesTimer = null;
            }
        }
    }
}