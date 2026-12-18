using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Foundation.Metadata;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.Web.Http;
using Newtonsoft.Json;
using PrismStore.Models;

namespace PrismStore.Services
{
    public enum UpdateResult
    {
        Available,
        UpToDate,
        Failed
    }

    public static class AutoUpdateService
    {
        private const string UpdateJsonUrl = "https://raw.githubusercontent.com/RDCubing/geekhubapi/main/updateprism.json";

        public static string LatestVersion { get; private set; }
        public static string DownloadUrl { get; private set; }
        public static UpdateInfo LatestUpdate { get; private set; }

        public static async Task<UpdateResult> CheckAsync(bool showPromptIfAvailable = true)
        {
            try
            {
                string url = $"{UpdateJsonUrl}?t={DateTime.UtcNow.Ticks}";

                using (HttpClient client = new HttpClient())
                {
                    string json = await client.GetStringAsync(new Uri(url));
                    UpdateInfo update = JsonConvert.DeserializeObject<UpdateInfo>(json);

                    if (update == null || string.IsNullOrWhiteSpace(update.Version))
                    {
                        LatestVersion = null;
                        DownloadUrl = null;
                        return UpdateResult.Failed;
                    }

                    Version currentVersion = GetAppVersion();
                    Version latestVersion = new Version(update.Version);

                    if (latestVersion > currentVersion)
                    {
                        LatestVersion = update.Version;
                        DownloadUrl = update.DownloadUrl;
                        LatestUpdate = update;

                        if (showPromptIfAvailable && Window.Current?.Content is Frame rootFrame)
                        {
                            rootFrame.Navigate(typeof(UpdateAvailablePage), new UpdateAvailablePageArgs
                            {
                                LatestVersion = LatestVersion,
                                DownloadUrl = DownloadUrl,
                                UpdateInfo = LatestUpdate
                            });
                        }

                        return UpdateResult.Available;
                    }

                    LatestVersion = null;
                    DownloadUrl = null;
                    LatestUpdate = null;
                    return UpdateResult.UpToDate;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[UPDATE ERROR] " + ex.Message);
                LatestVersion = null;
                DownloadUrl = null;
                return UpdateResult.Failed;
            }
        }

        public static async Task ShowChangelogDialogAsync(UpdateInfo update)
        {
            if (update == null || Window.Current?.Content == null)
                return;

            string message = !string.IsNullOrWhiteSpace(update.Message)
                ? $"{update.Message}\n\nVersion: {update.Version}"
                : $"Version: {update.Version}";

            if (!string.IsNullOrWhiteSpace(update.Changelog))
            {
                message += $"\n\nWhat's New:\n{update.Changelog}";
            }

            var dialog = new ContentDialog
            {
                Title = update.Name ?? "What's New",
                Content = new ScrollViewer
                {
                    MaxHeight = 360,
                    Content = new TextBlock
                    {
                        Text = message,
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            };

            if (ApiInformation.IsPropertyPresent("Windows.UI.Xaml.Controls.ContentDialog", "CloseButtonText"))
                dialog.CloseButtonText = "Close";
            else
                dialog.SecondaryButtonText = "Close";

            await dialog.ShowAsync();
        }

        private static Version GetAppVersion()
        {
            var v = Package.Current.Id.Version;
            return new Version(v.Major, v.Minor, v.Build, v.Revision);
        }

        public static async Task ShowUpdateDialogAsync(UpdateInfo update)
        {
            if (Window.Current?.Content == null)
                return;

            string message = $"{update.Message}\n\nVersion: {update.Version}";
            if (!string.IsNullOrWhiteSpace(update.Changelog))
            {
                message += $"\n\nWhat's New:\n{update.Changelog}";
            }

            var dialog = new ContentDialog
            {
                Title = update.Name ?? "Update Available",
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = "Update"
            };

            if (ApiInformation.IsPropertyPresent("Windows.UI.Xaml.Controls.ContentDialog", "CloseButtonText"))
                dialog.CloseButtonText = "Later";
            else
                dialog.SecondaryButtonText = "Later";

            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                await DownloadAndInstallUpdateAsync(update);
            }
        }

        public static async Task DownloadAndInstallUpdateAsync(UpdateInfo update)
        {
            if (string.IsNullOrWhiteSpace(update.DownloadUrl))
                return;

            try
            {
                Uri uri = new Uri(update.DownloadUrl);
                FileSavePicker picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.Downloads
                };
                string ext = Path.GetExtension(uri.LocalPath);
                if (string.IsNullOrWhiteSpace(ext)) ext = ".appx";
                picker.FileTypeChoices.Add("App Package", new[] { ext });
                picker.SuggestedFileName = Path.GetFileNameWithoutExtension(uri.LocalPath);

                StorageFile file = await picker.PickSaveFileAsync();
                if (file != null)
                {
                    using (HttpClient client = new HttpClient())
                    {
                        var buffer = await client.GetBufferAsync(uri);
                        await FileIO.WriteBufferAsync(file, buffer);
                    }
                    await Launcher.LaunchFileAsync(file);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[UPDATE DOWNLOAD ERROR] " + ex.Message);
            }
        }
    }
}