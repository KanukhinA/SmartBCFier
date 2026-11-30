using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Bcfier.Localization;
using Bcfier.BcfServer;

namespace Bcfier.Windows
{
  public partial class GoogleSheetsExportWindow : Window
  {
    private string _serviceAccountEmail = string.Empty;

    public GoogleSheetsExportWindow()
    {
      Loc.ApplyCultureFromSettings();
      InitializeComponent();
      ApplyHelpText(null);
    }

    /// <summary>Разобранный ID таблицы (из ссылки или «голого» ID).</summary>
    public string SpreadsheetId { get; private set; } = string.Empty;

    public string SheetName =>
      string.IsNullOrWhiteSpace(SheetNameBox.Text) ? "BCF" : SheetNameBox.Text.Trim();

    /// <summary>Подставляет сохранённую связь и email сервисного аккаунта в подсказку.</summary>
    public void Configure(string spreadsheetId, string sheetName, string serviceAccountEmail)
    {
      if (!string.IsNullOrWhiteSpace(spreadsheetId))
        SpreadsheetIdBox.Text = GoogleSheetsSpreadsheetRef.ToEditUrl(spreadsheetId.Trim());
      if (!string.IsNullOrWhiteSpace(sheetName))
        SheetNameBox.Text = sheetName.Trim();
      ApplyHelpText(serviceAccountEmail);
    }

    private void ApplyHelpText(string serviceAccountEmail)
    {
      _serviceAccountEmail = string.IsNullOrWhiteSpace(serviceAccountEmail)
        ? string.Empty
        : serviceAccountEmail.Trim();

      bool hasEmail = !string.IsNullOrWhiteSpace(_serviceAccountEmail);
      ServiceAccountEmailBox.Text = hasEmail
        ? _serviceAccountEmail
        : Loc.GoogleSheetsExportHelpEmailFallback;
      CopyEmailBtn.IsEnabled = hasEmail;
    }

    private void SelectableText_OnLoaded(object sender, RoutedEventArgs e)
    {
      if (sender is TextBlock textBlock)
        TryEnableTextSelection(textBlock);
    }

    private static void TryEnableTextSelection(TextBlock textBlock)
    {
      try
      {
        var prop = typeof(TextBlock).GetProperty("IsTextSelectionEnabled");
        if (prop != null && prop.CanWrite)
          prop.SetValue(textBlock, true);
      }
      catch
      {
        // Старые runtime без свойства
      }
    }

    private void CopyEmail_OnClick(object sender, RoutedEventArgs e)
    {
      string text = !string.IsNullOrWhiteSpace(_serviceAccountEmail)
        ? _serviceAccountEmail
        : ServiceAccountEmailBox.Text?.Trim();
      if (string.IsNullOrWhiteSpace(text))
        return;

      try
      {
        Clipboard.SetText(text);
      }
      catch
      {
        // Clipboard may be locked
      }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
      string raw = SpreadsheetIdBox.Text?.Trim() ?? string.Empty;
      if (string.IsNullOrWhiteSpace(raw))
      {
        MessageBox.Show(
          Loc.GoogleSheetsSpreadsheetIdRequired,
          Loc.GoogleSheetsExportTitle,
          MessageBoxButton.OK,
          MessageBoxImage.Information);
        SpreadsheetIdBox.Focus();
        return;
      }

      if (!GoogleSheetsSpreadsheetRef.TryParse(raw, out string id))
      {
        MessageBox.Show(
          Loc.GoogleSheetsSpreadsheetIdInvalid,
          Loc.GoogleSheetsExportTitle,
          MessageBoxButton.OK,
          MessageBoxImage.Warning);
        SpreadsheetIdBox.Focus();
        SpreadsheetIdBox.SelectAll();
        return;
      }

      SpreadsheetId = id;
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
