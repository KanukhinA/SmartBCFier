using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bcfier.Annotate.Capture
{
  public static class ScreenFreezer
  {
    public static BitmapSource CaptureVirtualScreen()
    {
      Int32Rect bounds = NativeScreen.GetVirtualScreenBounds();
      return CaptureRegion(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    public static BitmapSource CaptureRegion(int x, int y, int width, int height)
    {
      if (width <= 0 || height <= 0)
        throw new ArgumentOutOfRangeException(nameof(width));

      IntPtr hdcScreen = NativeScreen.GetDC(IntPtr.Zero);
      IntPtr hdcMem = NativeScreen.CreateCompatibleDC(hdcScreen);
      IntPtr hBitmap = NativeScreen.CreateCompatibleBitmap(hdcScreen, width, height);
      IntPtr hOld = NativeScreen.SelectObject(hdcMem, hBitmap);

      NativeScreen.BitBlt(hdcMem, 0, 0, width, height, hdcScreen, x, y,
        NativeScreen.SRCCOPY | NativeScreen.CAPTUREBLT);

      NativeScreen.SelectObject(hdcMem, hOld);
      NativeScreen.DeleteDC(hdcMem);
      NativeScreen.ReleaseDC(IntPtr.Zero, hdcScreen);

      try
      {
        BitmapSource src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
          hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        src.Freeze();
        return src;
      }
      finally
      {
        NativeScreen.DeleteObject(hBitmap);
      }
    }

    public static BitmapSource Crop(BitmapSource source, Int32Rect region)
    {
      if (source == null)
        throw new ArgumentNullException(nameof(source));
      int x = Math.Max(0, region.X);
      int y = Math.Max(0, region.Y);
      int w = Math.Min(region.Width, source.PixelWidth - x);
      int h = Math.Min(region.Height, source.PixelHeight - y);
      if (w <= 0 || h <= 0)
        return source;
      var cropped = new CroppedBitmap(source, new Int32Rect(x, y, w, h));
      cropped.Freeze();
      return cropped;
    }
  }
}
