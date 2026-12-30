using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bcfier.Annotate;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.Themes;

namespace Bcfier.Windows
{
  /// <summary>
  /// Диалог прикрепления картинки к замечанию: вставка из буфера обмена (Ctrl+V),
  /// перетаскивание файла, выбор файла с диска и опциональная аннотация.
  /// </summary>
  public partial class AttachImageWindow : Window
  {
    private static readonly string[] ImageExtensions =
    {
      ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"
    };

    private BitmapSource _currentImage;

    /// <summary>Итоговое изображение, выбранное пользователем.</summary>
    public BitmapSource ResultImage => _currentImage;

    public AttachImageWindow()
    {
      Loc.ApplyCultureFromSettings();
      InitializeComponent();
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

      Focus();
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
      try
      {
        if (e.ClickCount == 2)
        {
          WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
          return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
          AppWindowChrome.DragMove(this);
      }
      catch
      {
      }
    }

    private void HeaderClose_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
      if (_currentImage == null)
        return;
      DialogResult = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key == Key.Escape)
      {
        DialogResult = false;
        e.Handled = true;
        return;
      }

      if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
      {
        TryPasteFromClipboard(showEmptyHint: true);
        e.Handled = true;
        return;
      }

      if (e.Key == Key.Enter && _currentImage != null && Keyboard.Modifiers == ModifierKeys.None)
      {
        DialogResult = true;
        e.Handled = true;
      }
    }

    private void PasteBtn_Click(object sender, RoutedEventArgs e)
    {
      TryPasteFromClipboard(showEmptyHint: true);
    }

    private void BrowseBtn_Click(object sender, RoutedEventArgs e)
    {
      BrowseForImageFile();
    }

    private void DropZone_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
      if (_currentImage == null)
        BrowseForImageFile();
    }

    private void ClearBtn_Click(object sender, RoutedEventArgs e)
    {
      SetImage(null, string.Empty);
    }

    private void AnnotateBtn_Click(object sender, RoutedEventArgs e)
    {
      if (_currentImage == null)
        return;

      try
      {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (QuickBcfSession.TryAnnotateExisting(_currentImage, out BitmapSource annotated, hwnd)
            && annotated != null)
        {
          SetImage(annotated, StatusText.Text);
        }
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
      if (HasDroppableImageFile(e.Data))
      {
        e.Effects = DragDropEffects.Copy;
        SetDragHighlight(true);
      }
      else
      {
        e.Effects = DragDropEffects.None;
        SetDragHighlight(false);
      }
      e.Handled = true;
    }

    private void DropZone_DragLeave(object sender, DragEventArgs e)
    {
      SetDragHighlight(false);
    }

    private void DropZone_Drop(object sender, DragEventArgs e)
    {
      SetDragHighlight(false);
      e.Handled = true;

      string imagePath = ExtractFirstImageFilePath(e.Data);
      if (string.IsNullOrWhiteSpace(imagePath))
        return;

      LoadImageFromFile(imagePath);
    }

    private void SetDragHighlight(bool active)
    {
      if (DropZoneDash == null || DropZoneBorder == null)
        return;

      DropZoneDash.Stroke = (Brush)FindResource(active ? "SpBrush.Primary" : "SpBrush.Border");
      DropZoneBorder.Background = (Brush)FindResource(active ? "SpBrush.Field" : "SpBrush.Card");
    }

    private void BrowseForImageFile()
    {
      try
      {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
          Filter = Loc.Get("OpenImageFilter"),
          DefaultExt = ".png",
          CheckFileExists = true,
          CheckPathExists = true,
          RestoreDirectory = true
        };
        if (dialog.ShowDialog(this) != true)
          return;

        LoadImageFromFile(dialog.FileName);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void LoadImageFromFile(string filePath)
    {
      try
      {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
          return;

        BitmapSource bmp = ImagingUtils.ImageSourceFromPath(filePath) as BitmapSource;
        if (bmp == null)
          return;

        SetImage(bmp, Path.GetFileName(filePath));
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void TryPasteFromClipboard(bool showEmptyHint)
    {
      try
      {
        BitmapSource pasted = TryReadImageFromClipboard(out string sourceLabel);
        if (pasted != null)
        {
          SetImage(pasted, sourceLabel);
          return;
        }

        if (showEmptyHint)
          StatusText.Text = Loc.AttachImageClipboardEmpty;
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private static BitmapSource TryReadImageFromClipboard(out string sourceLabel)
    {
      sourceLabel = Loc.AttachImageFromClipboard;

      // 1) PNG-поток в буфере (браузеры, мессенджеры, Snipping Tool) — без искажения альфы.
      try
      {
        if (Clipboard.ContainsData("PNG") && Clipboard.GetData("PNG") is MemoryStream pngStream)
        {
          pngStream.Position = 0;
          var bmp = new BitmapImage();
          bmp.BeginInit();
          bmp.CacheOption = BitmapCacheOption.OnLoad;
          bmp.StreamSource = pngStream;
          bmp.EndInit();
          bmp.Freeze();
          return bmp;
        }
      }
      catch
      {
        // пробуем следующий формат
      }

      // 2) Стандартное изображение из буфера обмена.
      try
      {
        if (Clipboard.ContainsImage())
        {
          BitmapSource wpfImage = Clipboard.GetImage();
          if (wpfImage != null)
          {
            // Приводим к Bgr32, чтобы избежать прозрачного фона из некоторых DIB-источников.
            var converted = new FormatConvertedBitmap(wpfImage, PixelFormats.Bgr32, null, 0);
            converted.Freeze();
            return converted;
          }
        }
      }
      catch
      {
        // пробуем WinForms fallback
      }

      // 3) WinForms fallback (если WPF Clipboard.GetImage вернул null).
      try
      {
        if (System.Windows.Forms.Clipboard.ContainsImage())
        {
          using (System.Drawing.Image winImg = System.Windows.Forms.Clipboard.GetImage())
          {
            if (winImg != null)
            {
              using (var ms = new MemoryStream())
              {
                winImg.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                ms.Position = 0;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
              }
            }
          }
        }
      }
      catch
      {
      }

      // 4) Скопированный файл-картинка из Проводника (Ctrl+C на файле).
      try
      {
        if (Clipboard.ContainsFileDropList())
        {
          StringCollection files = Clipboard.GetFileDropList();
          if (files != null)
          {
            foreach (string file in files)
            {
              if (IsSupportedImageFile(file) && File.Exists(file))
              {
                BitmapSource bmp = ImagingUtils.ImageSourceFromPath(file) as BitmapSource;
                if (bmp != null)
                {
                  sourceLabel = Path.GetFileName(file);
                  return bmp;
                }
              }
            }
          }
        }
      }
      catch
      {
      }

      return null;
    }

    private void SetImage(BitmapSource image, string sourceLabel)
    {
      _currentImage = image;
      bool hasImage = image != null;

      PreviewImage.Source = image;
      PreviewPanel.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
      EmptyStatePanel.Visibility = hasImage ? Visibility.Collapsed : Visibility.Visible;
      DropZoneDash.Visibility = hasImage ? Visibility.Collapsed : Visibility.Visible;
      DropZoneHost.Cursor = hasImage ? Cursors.Arrow : Cursors.Hand;

      AnnotateBtn.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
      ClearBtn.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
      ConfirmBtn.IsEnabled = hasImage;

      if (hasImage)
      {
        string dims = $"{image.PixelWidth} × {image.PixelHeight} px";
        StatusText.Text = string.IsNullOrWhiteSpace(sourceLabel)
          ? dims
          : $"{sourceLabel}  ·  {dims}";
      }
      else
      {
        StatusText.Text = string.Empty;
      }
    }

    private static bool HasDroppableImageFile(IDataObject data)
    {
      return !string.IsNullOrWhiteSpace(ExtractFirstImageFilePath(data));
    }

    private static string ExtractFirstImageFilePath(IDataObject data)
    {
      if (data == null || !data.GetDataPresent(DataFormats.FileDrop))
        return null;

      if (data.GetData(DataFormats.FileDrop) is not string[] files)
        return null;

      return files.FirstOrDefault(f => IsSupportedImageFile(f) && File.Exists(f));
    }

    private static bool IsSupportedImageFile(string path)
    {
      if (string.IsNullOrWhiteSpace(path))
        return false;
      string ext = Path.GetExtension(path);
      return ImageExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
    }
  }
}
