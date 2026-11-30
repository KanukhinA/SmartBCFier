using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bcfier.Revit.Entry
{
  /// <summary>Простые иконки ленты без внешних PNG.</summary>
  public static class RibbonIcons
  {
    public static ImageSource QuickBcf(int size)
    {
      var dv = new DrawingVisual();
      using (DrawingContext dc = dv.RenderOpen())
      {
        // SP Primary tile
        dc.DrawRoundedRectangle(
          new SolidColorBrush(Color.FromRgb(0x00, 0x5E, 0x96)),
          null,
          new Rect(0, 0, size, size),
          size * 0.18,
          size * 0.18);

        double m = size * 0.18;
        var frame = new Rect(m, m * 1.15, size - 2 * m, size - 2.4 * m);
        dc.DrawRoundedRectangle(
          new SolidColorBrush(Color.FromRgb(0xF3, 0xF5, 0xF8)),
          new Pen(new SolidColorBrush(Color.FromRgb(0x0D, 0xA9, 0xCA)), Math.Max(1, size / 16.0)),
          frame,
          2,
          2);

        // Accent corner mark (fast / capture)
        var accent = new SolidColorBrush(Color.FromRgb(0x0D, 0xA9, 0xCA));
        dc.DrawEllipse(accent, null, new Point(size * 0.72, size * 0.30), size * 0.10, size * 0.10);
      }

      var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
      bmp.Render(dv);
      bmp.Freeze();
      return bmp;
    }
  }
}
