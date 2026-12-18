using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace PrismStore.Controls
{
    public enum ErrorStateKind
    {
        LoadFailed,
        NoInternet,
        ServerUnavailable,
        NotFound,
        Empty,
        Unauthorized
    }

    public sealed partial class ErrorStateView : UserControl
    {
        public event RoutedEventHandler RetryClicked;

        public ErrorStateView()
        {
            this.InitializeComponent();
        }

        public void ShowPreset(ErrorStateKind kind, string errorCode = null, string cv = null)
        {
            string glyph = "\uE783"; // Error icon
            string title = "Try that again";
            string message = "Page could not be loaded. Please try again later.";
            string buttonText = "Refresh the page";
            bool showButton = true;

            switch (kind)
            {
                case ErrorStateKind.LoadFailed:
                    glyph = "\uE170"; // Emoji/Neutral face style fallback
                    title = "Try that again";
                    message = "Page could not be loaded. Please try again later.";
                    buttonText = "Refresh the page";
                    break;

                case ErrorStateKind.NoInternet:
                    glyph = "\uE701"; // Wifi/offline icon
                    title = "Check your connection";
                    message = "You aren't connected to the internet. Connect to a network and try again.";
                    buttonText = "Try again";
                    errorCode = errorCode ?? "0x80072EE7";
                    break;

                case ErrorStateKind.ServerUnavailable:
                    glyph = "\uE774"; // Globe/network
                    title = "Something happened on our end";
                    message = "Waiting a bit might help. We're having trouble reaching the PrismStore catalog.";
                    buttonText = "Refresh the page";
                    errorCode = errorCode ?? "0x8000FFFF";
                    break;

                case ErrorStateKind.NotFound:
                    glyph = "\uE721"; // Search
                    title = "We couldn't find that";
                    message = "The item or page you're looking for isn't available right now.";
                    buttonText = "Go back";
                    break;

                case ErrorStateKind.Empty:
                    glyph = "\uE7B8"; // Package
                    title = "Nothing to see here";
                    message = "There are no items in this section yet.";
                    showButton = false;
                    break;

                case ErrorStateKind.Unauthorized:
                    glyph = "\uE72E"; // Lock
                    title = "Sign in required";
                    message = "Sign in with your GDCR account to view or manage this content.";
                    buttonText = "Try again";
                    break;
            }

            ShowCustom(glyph, title, message, showButton ? buttonText : null, errorCode, cv);
        }

        public void ShowCustom(
            string glyph,
            string title,
            string message,
            string buttonText = "Refresh the page",
            string errorCode = null,
            string cv = null)
        {
            TitleText.Text = title;
            MessageText.Text = message;

            if (!string.IsNullOrWhiteSpace(buttonText))
            {
                RetryButton.Content = buttonText;
                RetryButton.Visibility = Visibility.Visible;
            }
            else
            {
                RetryButton.Visibility = Visibility.Collapsed;
            }

            if (!string.IsNullOrWhiteSpace(errorCode))
            {
                ErrorCodeText.Text = $"The error code is {errorCode}, in case you need it.";
                ErrorCodeText.Visibility = Visibility.Visible;
            }
            else
            {
                ErrorCodeText.Visibility = Visibility.Collapsed;
            }

            if (!string.IsNullOrWhiteSpace(cv))
            {
                CvText.Text = $"CV: {cv}";
                CvText.Visibility = Visibility.Visible;
            }
            else if (!string.IsNullOrWhiteSpace(errorCode))
            {
                CvText.Text = $"CV: {GenerateShortCv()}";
                CvText.Visibility = Visibility.Visible;
            }
            else
            {
                CvText.Visibility = Visibility.Collapsed;
            }

            this.Visibility = Visibility.Visible;
        }

        public void Hide()
        {
            this.Visibility = Visibility.Collapsed;
        }

        private void RetryButton_Click(object sender, RoutedEventArgs e)
        {
            RetryClicked?.Invoke(this, e);
        }

        private static string GenerateShortCv()
        {
            return Guid.NewGuid().ToString("N").Substring(0, 14);
        }
    }
}