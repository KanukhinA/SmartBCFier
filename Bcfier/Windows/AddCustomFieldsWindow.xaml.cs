using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Bcfier.Bcf;
using Bcfier.CustomFields;
using Bcfier.Localization;
using Bcfier.Themes;

namespace Bcfier.Windows
{
  /// <summary>Диалог управления пользовательскими полями отчёта: добавить и снять.</summary>
  public partial class AddCustomFieldsWindow : Window
  {
    private readonly BcfFile _reportFile;
    private ObservableCollection<CustomFieldPickItem> _items;

    public AddCustomFieldsWindow(BcfFile reportFile)
    {
      _reportFile = reportFile ?? throw new ArgumentNullException(nameof(reportFile));
      Loc.ApplyCultureFromSettings();
      InitializeComponent();
      HintText.Text = Loc.CustomFieldsManageHint;

      _items = CustomFieldsPicker.BuildItems(_reportFile);
      FieldsList.ItemsSource = _items;
      EmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
      OkButton.IsEnabled = _items.Count > 0;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
      CustomFieldsPicker.ApplySelection(_reportFile, _items);
      DialogResult = true;
      Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = false;
      Close();
    }

    private void HeaderClose_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = false;
      Close();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
      try
      {
        AppWindowChrome.Apply(this);
        AppWindowChrome.EnsureHittableBackground(this);
        ApplyChromeClip();
      }
      catch
      {
      }
    }

    private void Window_StateChanged(object sender, EventArgs e) => ApplyChromeClip();

    private void ChromeRoot_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyChromeClip();

    private void ApplyChromeClip()
    {
      try
      {
        double radius = AppWindowChrome.GetWindowClipRadius(this);
        AppWindowChrome.ClipToRoundedRect(ChromeRoot, radius);
      }
      catch
      {
      }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      if (e.ChangedButton == MouseButton.Left)
        DragMove();
    }
  }
}
