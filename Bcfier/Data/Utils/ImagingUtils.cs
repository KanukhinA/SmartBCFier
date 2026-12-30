using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bcfier.Data.Utils
{
  public static class ImagingUtils
  {
    /// <summary>Максимальный размер снимка BCF (рекомендация BCF 2.1).</summary>
    public const int BcfMaxPixelSize = 1500;

    /// <summary>DPI/PPI сохраняемых снимков (Revit ExportImage + PNG metadata).</summary>
    public const double SnapshotDpi = 300;

    /// <summary>Ширина миниатюры в списке замечаний (96 DIP × 2 для DPI).</summary>
    public const int ListThumbnailPixelWidth = 192;

    /// <summary>Ширина снимка в карточке вида (340 DIP × 2 для DPI).</summary>
    public const int DetailThumbnailPixelWidth = 720;

    /// <summary>Ширина миниатюры по умолчанию, если параметр конвертера не задан.</summary>
    public const int ThumbnailPixelWidth = DetailThumbnailPixelWidth;

    private static readonly ConcurrentDictionary<string, ThumbnailCacheEntry> ThumbnailCache = new();

    private const long ThumbnailFreshnessTicks = TimeSpan.TicksPerSecond * 3;

    private sealed class ThumbnailCacheEntry
    {
      public long LastWriteTicks;
      public long CheckedUtcTicks;
      public BitmapImage Image;
    }

    /// <summary>
    /// Загружает снимок в полном размере, уменьшая только если больше BCF-лимита.
    /// Читает файл в память, чтобы после правки во внешнем редакторе не брался кэш WPF.
    /// </summary>
    public static ImageSource ImageSourceFromPath(string sourcePath)
    {
      try
      {
        byte[] imageBytes = LoadImageData(sourcePath);
        if (imageBytes == null || imageBytes.Length == 0)
          return null;

        BitmapImage image = CreateImage(imageBytes, decodePixelWidth: 0, decodePixelHeight: 0);
        if (image == null)
          return null;

        int width = image.PixelWidth;
        int height = image.PixelHeight;
        if (width <= 0 || height <= 0)
          return image;

        if (width <= BcfMaxPixelSize && height <= BcfMaxPixelSize)
          return image;

        double scale = Math.Max((double)width / BcfMaxPixelSize, (double)height / BcfMaxPixelSize);
        int decodeWidth = Convert.ToInt32(width / scale);
        return CreateImage(imageBytes, decodeWidth, 0);
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
      return null;
    }

    /// <summary>
    /// Полный снимок для просмотрщика: все пиксели файла, layout DPI 96 (не миниатюра списка).
    /// </summary>
    public static ImageSource ImageSourceForViewer(string sourcePath)
    {
      try
      {
        ImageSource loaded = ImageSourceFromPath(sourcePath);
        if (loaded is BitmapSource bitmap)
          return WithDpi(bitmap, 96);
        return loaded;
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
      return null;
    }

    /// <summary>
    /// Сохраняет изображение; формат берётся из расширения файла.
    /// </summary>
    public static void SaveImageSource(ImageSource image, string destPath)
    {
      try
      {
        if (image == null || string.IsNullOrWhiteSpace(destPath))
          return;

        string directory = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(directory))
          Directory.CreateDirectory(directory);

        string ext = Path.GetExtension(destPath);
        if (string.IsNullOrWhiteSpace(ext))
          ext = ".png";

        byte[] imageBytes = GetEncodedImageData(image, ext);
        SaveImageData(imageBytes, destPath);
        InvalidateThumbnailCache(destPath);
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    /// <summary>
    /// Ждёт, пока внешний редактор отпустит файл (актуально для mspaint на Win11).
    /// После WaitForExit классического Paint файл уже свободен и процесса нет — сразу выходим.
    /// Для Win11 Paint процесс-заглушка завершается раньше: ждём появления блокировки,
    /// затем снятия.
    /// </summary>
    public static void WaitForExternalEditor(string filePath)
    {
      try
      {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
          return;

        const int pollMs = 100;
        const int openGraceMs = 1500;
        const int closeWaitMs = 30 * 60 * 1000;

        if (IsFileLocked(filePath))
        {
          WaitUntilFileUnlocked(filePath, closeWaitMs, pollMs);
          return;
        }

        // Классический Paint: WaitForExit уже дождался закрытия, файл свободен.
        if (!IsLikelySnapshotEditorRunning())
          return;

        // Win11 Paint: заглушка вышла, окно ещё стартует и скоро залочит файл.
        int waited = 0;
        while (waited < openGraceMs)
        {
          System.Threading.Thread.Sleep(pollMs);
          waited += pollMs;
          if (IsFileLocked(filePath))
          {
            WaitUntilFileUnlocked(filePath, closeWaitMs, pollMs);
            return;
          }

          if (!IsLikelySnapshotEditorRunning())
            return;
        }
      }
      catch
      {
        // Не блокируем UI навсегда, если статус файла недоступен.
      }
    }

    private static void WaitUntilFileUnlocked(string filePath, int maxWaitMs, int pollMs)
    {
      int waited = 0;
      while (waited < maxWaitMs && IsFileLocked(filePath))
      {
        System.Threading.Thread.Sleep(pollMs);
        waited += pollMs;
      }
    }

    /// <summary>
    /// Есть ли процесс типичного редактора снимков (Paint / Photos).
    /// Нужен, чтобы отличить закрытый классический Paint от заглушки Win11.
    /// </summary>
    private static bool IsLikelySnapshotEditorRunning()
    {
      try
      {
        foreach (Process process in Process.GetProcesses())
        {
          try
          {
            string name = process.ProcessName;
            if (name == null)
              continue;
            if (name.Equals("mspaint", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Paint", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Photos", StringComparison.OrdinalIgnoreCase))
              return true;
          }
          catch
          {
            // процесс мог завершиться во время перечисления
          }
          finally
          {
            try { process.Dispose(); }
            catch { /* ignore */ }
          }
        }
      }
      catch
      {
        return false;
      }

      return false;
    }

    /// <summary>true, если файл открыт другим процессом без доступа на запись.</summary>
    private static bool IsFileLocked(string filePath)
    {
      try
      {
        using (new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
          return false;
      }
      catch (IOException)
      {
        return true;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Ширина декода для PathToImageConv: List → превью списка, иначе карточка/таблица.
    /// </summary>
    public static int ThumbnailWidthFromParameter(object parameter)
    {
      if (parameter != null
          && string.Equals(parameter.ToString(), "List", StringComparison.OrdinalIgnoreCase))
        return ListThumbnailPixelWidth;
      return DetailThumbnailPixelWidth;
    }

    /// <summary>
    /// Миниатюра для UI. Для аннотирования использовать ImageSourceFromPath.
    /// Кэш по пути + ширине + LastWriteTimeUtc, чтобы скролл не передекодировал файл.
    /// </summary>
    public static BitmapImage BitmapFromPath(string path)
    {
      return BitmapFromPath(path, DetailThumbnailPixelWidth);
    }

    /// <summary>
    /// Миниатюра заданной ширины. decodePixelWidth ≤ 0 — DetailThumbnailPixelWidth.
    /// </summary>
    public static BitmapImage BitmapFromPath(string path, int decodePixelWidth)
    {
      try
      {
        if (string.IsNullOrWhiteSpace(path))
          return null;

        if (decodePixelWidth <= 0)
          decodePixelWidth = DetailThumbnailPixelWidth;

        string key = ThumbnailCacheKey(path, decodePixelWidth);
        long nowTicks = DateTime.UtcNow.Ticks;
        if (ThumbnailCache.TryGetValue(key, out ThumbnailCacheEntry fastCached)
            && fastCached.Image != null
            && (nowTicks - fastCached.CheckedUtcTicks) < ThumbnailFreshnessTicks)
        {
          return fastCached.Image;
        }

        if (!File.Exists(path))
          return null;

        long ticks = File.GetLastWriteTimeUtc(path).Ticks;
        if (fastCached != null
            && fastCached.LastWriteTicks == ticks
            && fastCached.Image != null)
        {
          fastCached.CheckedUtcTicks = nowTicks;
          return fastCached.Image;
        }

        BitmapImage image = LoadBitmap(path, decodePixelWidth);
        if (image == null)
          return null;

        ThumbnailCache[key] = new ThumbnailCacheEntry
        {
          LastWriteTicks = ticks,
          CheckedUtcTicks = nowTicks,
          Image = image
        };
        return image;
      }
      catch
      {
        return null;
      }
    }

    /// <summary>Сбрасывает кэш миниатюр для указанного файла (после его перезаписи).</summary>
    public static void InvalidateThumbnailCache(string path)
    {
      if (string.IsNullOrWhiteSpace(path))
        return;

      foreach (string key in ThumbnailCache.Keys)
      {
        if (key.EndsWith("\n" + path, StringComparison.OrdinalIgnoreCase))
          ThumbnailCache.TryRemove(key, out _);
      }
    }

    /// <summary>
    /// Фоново прогревает кэш миниатюр (Frozen BitmapImage), чтобы скролл таблицы не декодировал PNG на UI-потоке.
    /// </summary>
    public static void PreloadThumbnailsAsync(System.Collections.Generic.IEnumerable<string> paths, int decodePixelWidth = 0)
    {
      if (paths == null)
        return;

      var list = new System.Collections.Generic.List<string>();
      var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (string p in paths)
      {
        if (!string.IsNullOrWhiteSpace(p) && seen.Add(p))
          list.Add(p);
      }

      if (list.Count == 0)
        return;

      int width = decodePixelWidth <= 0 ? DetailThumbnailPixelWidth : decodePixelWidth;
      System.Threading.Tasks.Task.Run(() =>
      {
        foreach (string p in list)
        {
          try
          {
            string key = ThumbnailCacheKey(p, width);
            if (ThumbnailCache.ContainsKey(key))
              continue;
            BitmapFromPath(p, width);
          }
          catch
          {
            // фоновый прелоад не критичен
          }
        }
      });
    }

    private static string ThumbnailCacheKey(string path, int decodePixelWidth)
    {
      return decodePixelWidth.ToString() + "\n" + path;
    }

    /// <summary>
    /// Загружает BitmapImage. decodePixelWidth=0 — исходный размер файла.
    /// </summary>
    private static BitmapImage LoadBitmap(string path, int decodePixelWidth)
    {
      try
      {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
          return null;

        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(path);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        if (decodePixelWidth > 0)
          image.DecodePixelWidth = decodePixelWidth;
        image.EndInit();
        if (image.CanFreeze)
          image.Freeze();
        return image;
      }
      catch
      {
        return null;
      }
    }
    /// <summary>
    /// Приводит изображение к 96 DPI с автоматическим ресайзом до BCF-лимита.
    /// </summary>
    public static BitmapSource ConvertBitmapTo96Dpi(BitmapImage bitmapImage)
    {
      try
      {
        double dpi = 96;
        int width = bitmapImage.PixelWidth;
        int height = bitmapImage.PixelHeight;

        if (width > BcfMaxPixelSize || height > BcfMaxPixelSize)
        {
          double scale = Math.Max((double)width / BcfMaxPixelSize, (double)height / BcfMaxPixelSize);
          width = Convert.ToInt32(width / scale);
          height = Convert.ToInt32(height / scale);
        }

        int stride = width * 4;
        byte[] pixelData = new byte[stride * height];
        bitmapImage.CopyPixels(pixelData, stride, 0);

        return BitmapSource.Create(width, height, dpi, dpi, PixelFormats.Bgra32, null, pixelData, stride);
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
      return null;
    }

    private static byte[] LoadImageData(string filePath)
    {
      try
      {
        FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read);
        BinaryReader br = new BinaryReader(fs);
        byte[] imageBytes = br.ReadBytes((int)fs.Length);
        br.Close();
        fs.Close();
        return imageBytes;
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
      return null;
    }

    /// <summary>
    /// Создаёт BitmapImage из байтов файла.
    /// Не использовать IgnoreImageCache со StreamSource: у потока нет URI, WPF падает с ArgumentNullException.
    /// </summary>
    private static BitmapImage CreateImage(byte[] imageData, int decodePixelWidth, int decodePixelHeight)
    {
      try
      {
        if (imageData == null || imageData.Length == 0)
          return null;

        BitmapImage result = new BitmapImage();
        result.BeginInit();
        if (decodePixelWidth > 0)
          result.DecodePixelWidth = decodePixelWidth;
        if (decodePixelHeight > 0)
          result.DecodePixelHeight = decodePixelHeight;
        result.StreamSource = new MemoryStream(imageData);
        result.CreateOptions = BitmapCreateOptions.None;
        result.CacheOption = BitmapCacheOption.OnLoad;
        result.EndInit();
        if (result.CanFreeze)
          result.Freeze();
        return result;
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
      return null;
    }

    private static void SaveImageData(byte[] imageData, string filePath)
    {
      try
      {
        FileStream fs = new FileStream(filePath, FileMode.Create,
        FileAccess.Write);
        BinaryWriter bw = new BinaryWriter(fs);
        bw.Write(imageData);
        bw.Close();
        fs.Close();
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private static byte[] GetEncodedImageData(ImageSource image, string preferredFormat)
    {
      try
      {
        byte[] result = null;
        BitmapEncoder encoder = null;
        switch (preferredFormat.ToLower())
        {
          case ".jpg":
          case ".jpeg":
            encoder = new JpegBitmapEncoder();
            break;
          case ".bmp":
            encoder = new BmpBitmapEncoder();
            break;
          case ".png":
            encoder = new PngBitmapEncoder();
            break;
          case ".tif":
          case ".tiff":
            encoder = new TiffBitmapEncoder();
            break;
          case ".gif":
            encoder = new GifBitmapEncoder();
            break;
          case ".wmp":
            encoder = new WmpBitmapEncoder();
            break;
        }
        if (image is BitmapSource bitmap)
        {
          MemoryStream stream = new MemoryStream();
          encoder.Frames.Add(BitmapFrame.Create(WithDpi(bitmap, SnapshotDpi)));
          encoder.Save(stream);
          stream.Seek(0, SeekOrigin.Begin);
          result = new byte[stream.Length];
          BinaryReader br = new BinaryReader(stream);
          br.Read(result, 0, (int)stream.Length);
          br.Close();
          stream.Close();
        }
        return result;
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
      return null;
    }

    /// <summary>
    /// Копия BitmapSource с заданным DPI (пиксели те же; меняется только metadata).
    /// </summary>
    private static BitmapSource WithDpi(BitmapSource source, double dpi)
    {
      if (source == null)
        return null;

      if (Math.Abs(source.DpiX - dpi) < 0.01 && Math.Abs(source.DpiY - dpi) < 0.01)
        return source;

      int width = source.PixelWidth;
      int height = source.PixelHeight;
      if (width <= 0 || height <= 0)
        return source;

      PixelFormat format = source.Format.BitsPerPixel > 0 ? source.Format : PixelFormats.Bgra32;
      BitmapSource readable = source;
      if (format != PixelFormats.Bgra32 && format != PixelFormats.Pbgra32 && format != PixelFormats.Bgr32)
      {
        readable = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        format = PixelFormats.Bgra32;
      }

      int stride = (width * format.BitsPerPixel + 7) / 8;
      byte[] pixels = new byte[stride * height];
      readable.CopyPixels(pixels, stride, 0);

      BitmapSource result = BitmapSource.Create(
        width, height, dpi, dpi, format, readable.Palette, pixels, stride);
      if (result.CanFreeze)
        result.Freeze();
      return result;
    }
  }
}
