using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bcfier.Data.Utils;

namespace Bcfier.Windows
{
  /// <summary>
  /// Просмотрщик снимка: полный файл, зум/пан через RenderTransform.
  /// </summary>
  public partial class SnapWin : Window
  {
    private Point origin;
    private Point start;

    public SnapWin(string path)
    {
      InitializeComponent();

      ApplyWorkAreaLimits();
      LoadFullSnapshot(path);

      var group = new TransformGroup();
      group.Children.Add(new ScaleTransform());
      group.Children.Add(new TranslateTransform());
      snap.RenderTransform = group;

      MouseWheel += image_MouseWheel;
      MouseLeftButtonDown += image_MouseLeftButtonDown;
      MouseLeftButtonUp += image_MouseLeftButtonUp;
      MouseMove += image_MouseMove;
    }

    /// <summary>Окно не больше ~90% рабочей области экрана.</summary>
    private void ApplyWorkAreaLimits()
    {
      Rect work = SystemParameters.WorkArea;
      MaxWidth = Math.Max(320, work.Width * 0.9);
      MaxHeight = Math.Max(240, work.Height * 0.9);
    }

    /// <summary>Полный bitmap (не 480px-миниатюра), вписанный в лимиты окна.</summary>
    private void LoadFullSnapshot(string path)
    {
      try
      {
        Title = string.IsNullOrWhiteSpace(path) ? "snapshot" : Path.GetFileName(path);

        ImageSource source = ImagingUtils.ImageSourceForViewer(path);
        snap.Source = source;

        if (source is BitmapSource bitmap && bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0)
        {
          double maxW = MaxWidth;
          double maxH = MaxHeight;
          double scale = Math.Min(1.0, Math.Min(maxW / bitmap.PixelWidth, maxH / bitmap.PixelHeight));
          snap.Width = bitmap.PixelWidth * scale;
          snap.Height = bitmap.PixelHeight * scale;
        }
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void image_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
      snap.ReleaseMouseCapture();
    }

    private void image_MouseMove(object sender, MouseEventArgs e)
    {
      if (!snap.IsMouseCaptured)
        return;

      var tt = (TranslateTransform)((TransformGroup)snap.RenderTransform).Children.First(tr => tr is TranslateTransform);
      Vector v = start - e.GetPosition(border);
      tt.X = origin.X - v.X;
      tt.Y = origin.Y - v.Y;
    }

    private void image_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      snap.CaptureMouse();
      var tt = (TranslateTransform)((TransformGroup)snap.RenderTransform).Children.First(tr => tr is TranslateTransform);
      start = e.GetPosition(border);
      origin = new Point(tt.X, tt.Y);
    }

    private void image_MouseWheel(object sender, MouseWheelEventArgs e)
    {
      Point mousePosition = e.GetPosition(snap);
      if (snap.ActualWidth > 0 && snap.ActualHeight > 0)
        snap.RenderTransformOrigin = new Point(mousePosition.X / snap.ActualWidth, mousePosition.Y / snap.ActualHeight);

      var transformGroup = (TransformGroup)snap.RenderTransform;
      var transform = (ScaleTransform)transformGroup.Children[0];

      double zoom = e.Delta > 0 ? .2 : -.2;
      if ((transform.ScaleX > 0.21 && zoom < 0) || (zoom > 0 && transform.ScaleX < 4))
      {
        transform.ScaleX += zoom;
        transform.ScaleY += zoom;
      }
    }
  }
}
