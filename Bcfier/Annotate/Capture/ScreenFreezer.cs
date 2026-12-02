using System;
using System.Windows;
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

    /// <summary>
    /// Full-resolution BitBlt of a screen region. Result is frozen and safe to share
    /// across Image + AnnotationDocument without copying. Do not downscale here —
    /// Quick BCF crop/export depends on 1:1 freeze pixels.
    /// </summary>
    public static BitmapSource CaptureRegion(int x, int y, int width, int height)
    {
      if (width <= 0 || height <= 0)
        throw new ArgumentOutOfRangeException(nameof(width));

      IntPtr hdcScreen = IntPtr.Zero;
      IntPtr hdcMem = IntPtr.Zero;
      IntPtr hBitmap = IntPtr.Zero;
      IntPtr hOld = IntPtr.Zero;

      try
      {
        hdcScreen = NativeScreen.GetDC(IntPtr.Zero);
        hdcMem = NativeScreen.CreateCompatibleDC(hdcScreen);
        hBitmap = NativeScreen.CreateCompatibleBitmap(hdcScreen, width, height);
        hOld = NativeScreen.SelectObject(hdcMem, hBitmap);

        NativeScreen.BitBlt(hdcMem, 0, 0, width, height, hdcScreen, x, y,
          NativeScreen.SRCCOPY | NativeScreen.CAPTUREBLT);

        NativeScreen.SelectObject(hdcMem, hOld);
        hOld = IntPtr.Zero;

        BitmapSource src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
          hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        if (src.CanFreeze && !src.IsFrozen)
          src.Freeze();
        return src;
      }
      finally
      {
        if (hOld != IntPtr.Zero && hdcMem != IntPtr.Zero)
          NativeScreen.SelectObject(hdcMem, hOld);
        if (hdcMem != IntPtr.Zero)
          NativeScreen.DeleteDC(hdcMem);
        if (hdcScreen != IntPtr.Zero)
          NativeScreen.ReleaseDC(IntPtr.Zero, hdcScreen);
        if (hBitmap != IntPtr.Zero)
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
      // CroppedBitmap is a view over the frozen source — no pixel copy until render.
      var cropped = new CroppedBitmap(source, new Int32Rect(x, y, w, h));
      if (cropped.CanFreeze && !cropped.IsFrozen)
        cropped.Freeze();
      return cropped;
    }
  }
}
