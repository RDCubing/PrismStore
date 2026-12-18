using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.Foundation.Metadata;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Navigation;
using Windows.Web.Http;
using PrismStore.Services;
using Windows.Storage.Pickers;

namespace PrismStore
{
    public class UpdateAvailablePageArgs
    {
        public string LatestVersion { get; set; }
        public string DownloadUrl { get; set; }
        public PrismStore.Models.UpdateInfo UpdateInfo { get; set; }
    }

    public sealed partial class UpdateAvailablePage : Page
    {
        private const string AcrylicModeSettingKey = "PrismStore_AcrylicMode";
        private readonly UISettings _uiSettings = new UISettings();
        private string _downloadUrl;
        private string _latestVersion;
        private StorageFile _downloadedFile;
        private CancellationTokenSource _downloadCts;
        private bool _isTransitioning = false;
        private PrismStore.Models.UpdateInfo _updateInfo;

        public UpdateAvailablePage()
        {
            this.InitializeComponent();
            this.Loaded += UpdateAvailablePage_Loaded;
            this.Unloaded += UpdateAvailablePage_Unloaded;
            SetupCustomTitleBar();
            ApplyAcrylicBackgroundsIfSupported();
        }

        private void UpdateAvailablePage_Loaded(object sender, RoutedEventArgs e)
        {
            _uiSettings.ColorValuesChanged += UiSettings_ColorValuesChanged;
            ApplyAcrylicBackgroundsIfSupported();
            SpinUpdateIconStoryboard.Begin();
            PromptEnterStoryboard.Begin();
        }

        private void UpdateAvailablePage_Unloaded(object sender, RoutedEventArgs e)
        {
            SpinUpdateIconStoryboard.Stop();
            SpinDownloadIconStoryboard.Stop();
            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
            _downloadCts = null;
            _uiSettings.ColorValuesChanged -= UiSettings_ColorValuesChanged;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (AppTitleBarDragRegion != null)
            {
                Window.Current.SetTitleBar(AppTitleBarDragRegion);
            }

            if (e.Parameter is UpdateAvailablePageArgs args)
            {
                _downloadUrl = args.DownloadUrl;
                _latestVersion = args.LatestVersion;
                _updateInfo = args.UpdateInfo;
            }

            if (string.IsNullOrWhiteSpace(_downloadUrl))
                _downloadUrl = AutoUpdateService.DownloadUrl;

            if (string.IsNullOrWhiteSpace(_latestVersion))
                _latestVersion = AutoUpdateService.LatestVersion;

            if (_updateInfo == null)
                _updateInfo = AutoUpdateService.LatestUpdate;
        }

        private async void ChangelogButton_Click(object sender, RoutedEventArgs e)
        {
            var info = _updateInfo ?? AutoUpdateService.LatestUpdate;
            if (info != null)
            {
                await AutoUpdateService.ShowChangelogDialogAsync(info);
            }
        }

        private Task RunStoryboardAsync(Storyboard sb)
        {
            var tcs = new TaskCompletionSource<bool>();
            EventHandler<object> onCompleted = null;
            onCompleted = (s, e) =>
            {
                sb.Completed -= onCompleted;
                tcs.TrySetResult(true);
            };
            sb.Completed += onCompleted;
            sb.Begin();
            return tcs.Task;
        }

        private async Task TransitionSectionAsync(
            FrameworkElement exitElement, Storyboard exitSb,
            FrameworkElement enterElement, Storyboard enterSb)
        {
            if (_isTransitioning) return;
            _isTransitioning = true;

            try
            {
                await RunStoryboardAsync(exitSb);
                exitElement.Visibility = Visibility.Collapsed;

                enterElement.Opacity = 0;
                enterElement.Visibility = Visibility.Visible;
                await RunStoryboardAsync(enterSb);
            }
            finally
            {
                _isTransitioning = false;
            }
        }

        private async void UpdateNowButton_Click(object sender, RoutedEventArgs e)
        {
            await StartDownloadFlowAsync(customTargetFile: null);
        }

        private async void SaveAsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_downloadUrl))
                _downloadUrl = AutoUpdateService.DownloadUrl;

            if (string.IsNullOrWhiteSpace(_downloadUrl) ||
                !Uri.TryCreate(_downloadUrl, UriKind.Absolute, out Uri uri))
            {
                UpdateSubtitleText.Text = "Update download URL is missing from AutoUpdateService.";
                return;
            }

            string fileName = Path.GetFileName(uri.LocalPath);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = !string.IsNullOrWhiteSpace(_latestVersion)
                    ? $"PrismStore_{_latestVersion}.appx"
                    : "PrismStore_Update.appx";
            }

            string ext = Path.GetExtension(fileName);
            if (string.IsNullOrWhiteSpace(ext))
                ext = ".appx";

            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                SuggestedFileName = Path.GetFileNameWithoutExtension(fileName)
            };
            picker.FileTypeChoices.Add("App Package", new[] { ext });

            StorageFile pickedFile = await picker.PickSaveFileAsync();
            if (pickedFile == null)
                return; // User cancelled the Save As dialog

            await StartDownloadFlowAsync(customTargetFile: pickedFile);
        }

        private async Task StartDownloadFlowAsync(StorageFile customTargetFile)
        {
            if (string.IsNullOrWhiteSpace(_downloadUrl))
                _downloadUrl = AutoUpdateService.DownloadUrl;

            if (string.IsNullOrWhiteSpace(_downloadUrl) ||
                !Uri.TryCreate(_downloadUrl, UriKind.Absolute, out Uri uri))
            {
                UpdateSubtitleText.Text = "Update download URL is missing from AutoUpdateService.";
                return;
            }

            SpinUpdateIconStoryboard.Stop();
            SpinDownloadIconStoryboard.Begin();

            DownloadProgressBar.IsIndeterminate = true;
            DownloadProgressBar.Value = 0;
            DownloadStatusText.Text = "Connecting to server...";
            DownloadPercentText.Text = string.Empty;

            await TransitionSectionAsync(
                PromptSection, PromptExitStoryboard,
                DownloadingSection, DownloadingEnterStoryboard);

            await DownloadUpdateAsync(uri, customTargetFile);
        }

        private async Task DownloadUpdateAsync(Uri uri, StorageFile customTargetFile = null)
        {
            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
            _downloadCts = new CancellationTokenSource();
            var token = _downloadCts.Token;

            try
            {
                StorageFile targetFile = customTargetFile;

                if (targetFile == null)
                {
                    string fileName = Path.GetFileName(uri.LocalPath);
                    if (string.IsNullOrWhiteSpace(fileName))
                    {
                        fileName = !string.IsNullOrWhiteSpace(_latestVersion)
                            ? $"PrismStore_{_latestVersion}.appx"
                            : "PrismStore_Update.appx";
                    }

                    StorageFolder updatesFolder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                        "Updates",
                        CreationCollisionOption.OpenIfExists);

                    targetFile = await updatesFolder.CreateFileAsync(
                        fileName,
                        CreationCollisionOption.ReplaceExisting);
                }

                using (var client = new HttpClient())
                {
                    var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).AsTask(token);
                    response.EnsureSuccessStatusCode();

                    ulong totalBytes = response.Content.Headers.ContentLength ?? 0;

                    using (var input = await response.Content.ReadAsInputStreamAsync().AsTask(token))
                    using (var output = await targetFile.OpenAsync(FileAccessMode.ReadWrite).AsTask(token))
                    using (var reader = new DataReader(input))
                    using (var writer = new DataWriter(output))
                    {
                        const uint BufferSize = 16384;
                        ulong downloadedBytes = 0;

                        while (true)
                        {
                            token.ThrowIfCancellationRequested();

                            uint loaded = await reader.LoadAsync(BufferSize).AsTask(token);
                            if (loaded == 0)
                                break;

                            byte[] buffer = new byte[loaded];
                            reader.ReadBytes(buffer);
                            writer.WriteBytes(buffer);
                            await writer.StoreAsync().AsTask(token);

                            downloadedBytes += loaded;

                            if (totalBytes > 0)
                            {
                                double percent = (double)downloadedBytes / totalBytes * 100.0;
                                DownloadProgressBar.IsIndeterminate = false;
                                DownloadProgressBar.Value = percent;
                                DownloadStatusText.Text =
                                    $"{downloadedBytes / 1024d / 1024d:F1} MB of {totalBytes / 1024d / 1024d:F1} MB";
                                DownloadPercentText.Text = $"{percent:F0}%";
                            }
                            else
                            {
                                DownloadProgressBar.IsIndeterminate = true;
                                DownloadStatusText.Text = $"Downloaded {downloadedBytes / 1024d / 1024d:F1} MB...";
                                DownloadPercentText.Text = string.Empty;
                            }
                        }

                        await writer.FlushAsync().AsTask(token);
                    }
                }

                _downloadedFile = targetFile;
                SpinDownloadIconStoryboard.Stop();

                // Read and display the actual saved path in the Ready section
                string savedPath = !string.IsNullOrWhiteSpace(targetFile.Path)
                    ? targetFile.Path
                    : targetFile.Name;

                ReadySubtitleText.Text = !string.IsNullOrWhiteSpace(_latestVersion)
                    ? $"PrismStore v{_latestVersion} has been saved to:\n{savedPath}\n\nUpdate now and close the app using your default app installer?"
                    : $"The update package has been saved to:\n{savedPath}\n\nUpdate now and close the app using your default app installer?";

                await TransitionSectionAsync(
                    DownloadingSection, DownloadingExitStoryboard,
                    ReadySection, ReadyEnterStoryboard);
            }
            catch (OperationCanceledException)
            {
                SpinDownloadIconStoryboard.Stop();
                SpinUpdateIconStoryboard.Begin();
                await TransitionSectionAsync(
                    DownloadingSection, DownloadingExitStoryboard,
                    PromptSection, PromptEnterStoryboard);
            }
            catch (Exception ex)
            {
                SpinDownloadIconStoryboard.Stop();
                SpinUpdateIconStoryboard.Begin();
                UpdateSubtitleText.Text = $"Download failed: {ex.Message}";
                await TransitionSectionAsync(
                    DownloadingSection, DownloadingExitStoryboard,
                    PromptSection, PromptEnterStoryboard);
            }
        }

        private async Task DownloadUpdateAsync(Uri uri)
        {
            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
            _downloadCts = new CancellationTokenSource();
            var token = _downloadCts.Token;

            try
            {
                string fileName = Path.GetFileName(uri.LocalPath);
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    fileName = !string.IsNullOrWhiteSpace(_latestVersion)
                        ? $"PrismStore_{_latestVersion}.appx"
                        : "PrismStore_Update.appx";
                }

                StorageFolder updatesFolder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                    "Updates",
                    CreationCollisionOption.OpenIfExists);

                StorageFile targetFile = await updatesFolder.CreateFileAsync(
                    fileName,
                    CreationCollisionOption.ReplaceExisting);

                using (var client = new HttpClient())
                {
                    var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).AsTask(token);
                    response.EnsureSuccessStatusCode();

                    ulong totalBytes = response.Content.Headers.ContentLength ?? 0;

                    using (var input = await response.Content.ReadAsInputStreamAsync().AsTask(token))
                    using (var output = await targetFile.OpenAsync(FileAccessMode.ReadWrite).AsTask(token))
                    using (var reader = new DataReader(input))
                    using (var writer = new DataWriter(output))
                    {
                        const uint BufferSize = 16384;
                        ulong downloadedBytes = 0;

                        while (true)
                        {
                            token.ThrowIfCancellationRequested();

                            uint loaded = await reader.LoadAsync(BufferSize).AsTask(token);
                            if (loaded == 0)
                                break;

                            byte[] buffer = new byte[loaded];
                            reader.ReadBytes(buffer);
                            writer.WriteBytes(buffer);
                            await writer.StoreAsync().AsTask(token);

                            downloadedBytes += loaded;

                            if (totalBytes > 0)
                            {
                                double percent = (double)downloadedBytes / totalBytes * 100.0;
                                DownloadProgressBar.IsIndeterminate = false;
                                DownloadProgressBar.Value = percent;
                                DownloadStatusText.Text =
                                    $"{downloadedBytes / 1024d / 1024d:F1} MB of {totalBytes / 1024d / 1024d:F1} MB";
                                DownloadPercentText.Text = $"{percent:F0}%";
                            }
                            else
                            {
                                DownloadProgressBar.IsIndeterminate = true;
                                DownloadStatusText.Text = $"Downloaded {downloadedBytes / 1024d / 1024d:F1} MB...";
                                DownloadPercentText.Text = string.Empty;
                            }
                        }

                        await writer.FlushAsync().AsTask(token);
                    }
                }

                _downloadedFile = targetFile;
                SpinDownloadIconStoryboard.Stop();

                ReadySubtitleText.Text = !string.IsNullOrWhiteSpace(_latestVersion)
                    ? $"PrismStore v{_latestVersion} ({targetFile.Name}) has been downloaded. Update now and close the app using your default app installer?"
                    : $"The update package ({targetFile.Name}) has been downloaded. Update now and close the app using your default app installer?";

                await TransitionSectionAsync(
                    DownloadingSection, DownloadingExitStoryboard,
                    ReadySection, ReadyEnterStoryboard);
            }
            catch (OperationCanceledException)
            {
                SpinDownloadIconStoryboard.Stop();
                SpinUpdateIconStoryboard.Begin();
                await TransitionSectionAsync(
                    DownloadingSection, DownloadingExitStoryboard,
                    PromptSection, PromptEnterStoryboard);
            }
            catch (Exception ex)
            {
                SpinDownloadIconStoryboard.Stop();
                SpinUpdateIconStoryboard.Begin();
                UpdateSubtitleText.Text = $"Download failed: {ex.Message}";
                await TransitionSectionAsync(
                    DownloadingSection, DownloadingExitStoryboard,
                    PromptSection, PromptEnterStoryboard);
            }
        }

        private void CancelDownloadButton_Click(object sender, RoutedEventArgs e)
        {
            _downloadCts?.Cancel();
        }

        private async void InstallAndCloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_downloadedFile != null)
            {
                bool launched = await Launcher.LaunchFileAsync(_downloadedFile);
                if (launched)
                {
                    Application.Current.Exit();
                }
            }
        }

        private void LaterButton_Click(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack)
            {
                Frame.GoBack();
            }
            else
            {
                Frame.Navigate(typeof(MainPage));
                Frame.BackStack.Clear();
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
    }
}