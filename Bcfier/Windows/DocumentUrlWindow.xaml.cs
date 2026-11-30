using System.Windows;
using System.Windows.Input;
using Bcfier.Localization;

namespace Bcfier.Windows
{
  public partial class DocumentUrlWindow : Window
  {
    public string Url { get; private set; }
    public string Description { get; private set; }

    public DocumentUrlWindow()
    {
      Loc.ApplyCultureFromSettings();
      InitializeComponent();
      UrlBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
      string url = (UrlBox.Text ?? string.Empty).Trim();
      if (string.IsNullOrWhiteSpace(url)
          || !System.Uri.TryCreate(url, System.UriKind.Absolute, out System.Uri uri)
          || (uri.Scheme != System.Uri.UriSchemeHttp
              && uri.Scheme != System.Uri.UriSchemeHttps
              && uri.Scheme != System.Uri.UriSchemeFile))
      {
        MessageBox.Show(Loc.InvalidDocumentUrl, Loc.Error, MessageBoxButton.OK, MessageBoxImage.Warning);
        return;
      }

      Url = url;
      Description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim();
      DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = false;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      if (e.ChangedButton == MouseButton.Left)
        DragMove();
    }

    private void HeaderClose_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = false;
    }
  }
}
