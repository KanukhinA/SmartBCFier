using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Bcfier.BcfServer;
using Bcfier.Localization;
using Bcfier.Themes;

namespace Bcfier.Windows
{
  /// <summary>Диалог выбора BCF-файла на сервере BCF.</summary>
  public partial class BcfServerPickWindow : Window
  {
    public BcfServerClient.BcfFileItem SelectedFile { get; private set; }

    public BcfServerPickWindow(IEnumerable<BcfServerClient.BcfFileItem> files)
    {
      Loc.ApplyCultureFromSettings();
      InitializeComponent();
      FilesList.ItemsSource = (files ?? Enumerable.Empty<BcfServerClient.BcfFileItem>()).ToList();
      if (FilesList.Items.Count > 0)
        FilesList.SelectedIndex = 0;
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
        // chrome не критичен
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
        // ignore
      }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      try
      {
        if (e.LeftButton == MouseButtonState.Pressed)
          AppWindowChrome.DragMove(this);
      }
      catch
      {
        // ignore
      }
    }

    private void HeaderClose_Click(object sender, RoutedEventArgs e)
    {
      try { DialogResult = false; }
      catch { try { Close(); } catch { /* ignore */ } }
    }

    private void OpenButton_Click(object sender, RoutedEventArgs e) => AcceptSelection();

    private void FilesList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => AcceptSelection();

    private void AcceptSelection()
    {
      SelectedFile = FilesList.SelectedItem as BcfServerClient.BcfFileItem;
      if (SelectedFile == null)
      {
        MessageBox.Show(Loc.Get("BcfServerSelectBcfFile"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Warning);
        return;
      }

      DialogResult = true;
    }
  }
}
