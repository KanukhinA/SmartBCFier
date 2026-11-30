using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bcfier.Annotate.Core;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
// QuickBcfSession lives in parent namespace

namespace Bcfier.Annotate.Ui
{
  /// <summary>
  /// Legacy maximized editor — Quick BCF / Paint paths use <see cref="Capture.AnnotateOverlaySession"/> instead.
  /// Kept so BAML/resources resolve; new code should not open this window.
  /// </summary>
  public partial class AnnotateSessionWindow : Window
  {
    private AnnotationDocument _doc;
    private readonly bool _quickBcfMode;
    private readonly Func<bool> _canAppendCurrent;

    public AnnotateSessionWindow(
      BitmapSource image,
      bool quickBcfMode,
      Func<bool> canAppendCurrent = null)
    {
      Loc.ApplyCultureFromSettings();
      WpfResourceBootstrap.Ensure();
      InitializeComponent();
      ApplySitchToolIcons();
      _quickBcfMode = quickBcfMode;
      _canAppendCurrent = canAppendCurrent;

      _doc = new AnnotationDocument(EnsureBitmap(image));
      CanvasHost.Document = _doc;
      CanvasHost.Tool = AnnotateToolKind.Arrow;

      ApplyLocalizedChrome();
      LoadQuickSettingsIntoUi();

      if (!_quickBcfMode)
        SaveFlyout.IsOpen = false;
    }

    public AnnotateSaveDestination Destination { get; private set; } = AnnotateSaveDestination.Cancelled;
    public BitmapSource ResultImage { get; private set; }

    public static bool TryAnnotateImage(BitmapSource source, out BitmapSource result, IntPtr ownerHwnd = default)
    {
      return Annotate.QuickBcfSession.TryAnnotateExisting(source, out result, ownerHwnd);
    }

    /// <summary>
    /// Glyphs from Sitch ToolIcons.cs (MIT):
    /// https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Editor/ToolIcons.cs
    /// Undo/Redo: https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Editor/EditorWindow.xaml
    /// </summary>
    private void ApplySitchToolIcons()
    {
      ToolArrow.Content = SitchToolIcons.Create(AnnotateToolKind.Arrow);
      ToolRect.Content = SitchToolIcons.Create(AnnotateToolKind.Rectangle);
      ToolEllipse.Content = SitchToolIcons.Create(AnnotateToolKind.Ellipse);
      ToolPen.Content = SitchToolIcons.Create(AnnotateToolKind.Pen);
      ToolText.Content = SitchToolIcons.Create(AnnotateToolKind.Text);
      ToolNumber.Content = SitchToolIcons.Create(AnnotateToolKind.Number);
      ToolBlur.Content = SitchToolIcons.Create(AnnotateToolKind.Blur);

      UndoBtn.Content = SitchToolIcons.Undo();
      UndoBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");
      GearBtn.Content = SitchToolIcons.Settings();
      GearBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");
      SaveBtn.Content = SitchToolIcons.Save();
      SaveBtn.Foreground = (Brush)FindResource("SpBrush.OnPrimary");
      CloseBtn.Content = SitchToolIcons.Close();
      CloseBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");
    }

    private void ApplyLocalizedChrome()
    {
      Title = Loc.Get("QuickBcfAnnotateTitle");
      SaveCurrentText.Text = Loc.Get("QuickBcfAddToCurrent");
      SaveNewText.Text = Loc.Get("QuickBcfAddToNew");
      SaveFileText.Text = Loc.Get("QuickBcfSaveFile");
      SaveFileWithImageText.Text = Loc.Get("QuickBcfSaveFileWithImage");
      GearAuthorLabel.Text = Loc.AuthorName;
      GearTitleLabel.Text = Loc.IssueTitle;
      GearStatusLabel.Text = Loc.Status;
      GearSaveBtn.Content = Loc.Get("Save");
    }

    private void LoadQuickSettingsIntoUi()
    {
      AuthorBox.Text = BcfAuthorContext.ResolveAuthor() ?? string.Empty;
      string title = UserSettings.Get("QuickBcfDefaultTitle");
      TitleBox.Text = string.IsNullOrWhiteSpace(title) ? Loc.NewIssue : title;
      StatusBox.Items.Clear();
      foreach (string s in Globals.AvailStatuses ?? Array.Empty<string>())
        StatusBox.Items.Add(s);
      string st = UserSettings.Get("QuickBcfDefaultStatus");
      if (!string.IsNullOrWhiteSpace(st) && StatusBox.Items.Contains(st))
        StatusBox.SelectedItem = st;
      else if (StatusBox.Items.Count > 0)
        StatusBox.SelectedIndex = 0;
    }

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
      var btn = sender as ToggleButton;
      if (btn == null)
        return;
      ToolArrow.IsChecked = ReferenceEquals(btn, ToolArrow);
      ToolRect.IsChecked = ReferenceEquals(btn, ToolRect);
      ToolEllipse.IsChecked = ReferenceEquals(btn, ToolEllipse);
      ToolPen.IsChecked = ReferenceEquals(btn, ToolPen);
      ToolText.IsChecked = ReferenceEquals(btn, ToolText);
      ToolNumber.IsChecked = ReferenceEquals(btn, ToolNumber);
      ToolBlur.IsChecked = ReferenceEquals(btn, ToolBlur);

      string tag = btn.Tag as string;
      if (Enum.TryParse(tag, out AnnotateToolKind kind))
        CanvasHost.Tool = kind;
    }

    private void Color_Click(object sender, RoutedEventArgs e)
    {
      if (sender is Button b && b.Tag is string hex)
      {
        try
        {
          var c = (Color)ColorConverter.ConvertFromString(hex);
          if (_doc != null)
            _doc.Stroke = c;
        }
        catch { /* ignore */ }
      }
    }

    private void ThicknessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
      if (_doc != null)
        _doc.Thickness = e.NewValue;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => _doc?.Undo();

    private void Gear_Click(object sender, RoutedEventArgs e)
    {
      LoadQuickSettingsIntoUi();
      GearPopup.IsOpen = true;
    }

    private void GearSave_Click(object sender, RoutedEventArgs e)
    {
      UserSettings.Set("BCFusername", AuthorBox.Text?.Trim() ?? string.Empty);
      UserSettings.Set("QuickBcfDefaultTitle", TitleBox.Text?.Trim() ?? string.Empty);
      string st = StatusBox.SelectedItem as string;
      if (!string.IsNullOrWhiteSpace(st))
        UserSettings.Set("QuickBcfDefaultStatus", st);
      GearPopup.IsOpen = false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
      if (!_quickBcfMode)
      {
        Finish(AnnotateSaveDestination.ConfirmedImageOnly);
        return;
      }

      bool showCurrent = _canAppendCurrent != null && _canAppendCurrent();
      SaveCurrentBtn.Visibility = showCurrent ? Visibility.Visible : Visibility.Collapsed;
      SaveFlyout.IsOpen = true;
    }

    private void SaveCurrent_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      Finish(AnnotateSaveDestination.CurrentList);
    }

    private void SaveNew_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      Finish(AnnotateSaveDestination.NewList);
    }

    private void SaveFile_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      Finish(AnnotateSaveDestination.SaveFile);
    }

    private void SaveFileWithImage_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      Finish(AnnotateSaveDestination.SaveFileWithImage);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
      Destination = AnnotateSaveDestination.Cancelled;
      DialogResult = false;
      Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key == Key.Escape)
      {
        Close_Click(sender, e);
        e.Handled = true;
      }
      else if (e.Key == Key.S
        && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
        && (Keyboard.Modifiers & ModifierKeys.Alt) == 0
        && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
      {
        SaveFlyout.IsOpen = false;
        if (_quickBcfMode)
        {
          Finish(BcfExportFormatSettings.SaveWithImageByDefault()
            ? AnnotateSaveDestination.SaveFileWithImage
            : AnnotateSaveDestination.SaveFile);
        }
        else
          Finish(AnnotateSaveDestination.ConfirmedImageOnly);
        e.Handled = true;
      }
      else if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
      {
        _doc?.Undo();
        e.Handled = true;
      }
    }

    private void Finish(AnnotateSaveDestination dest)
    {
      try
      {
        ResultImage = _doc?.Flatten();
        Destination = dest;
        DialogResult = true;
        Close();
      }
      catch
      {
        Destination = AnnotateSaveDestination.Cancelled;
        try { DialogResult = false; }
        catch { try { Close(); } catch { /* ignore */ } }
        throw;
      }
    }

    private static BitmapSource EnsureBitmap(BitmapSource source)
    {
      if (source is BitmapSource bs)
      {
        if (bs.CanFreeze && !bs.IsFrozen)
        {
          var clone = bs.Clone();
          clone.Freeze();
          return clone;
        }
        return bs;
      }
      return source;
    }
  }
}
