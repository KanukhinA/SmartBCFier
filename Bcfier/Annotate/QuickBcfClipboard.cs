using System;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data.Utils;

namespace Bcfier.Annotate
{
  /// <summary>
  /// Puts Quick BCF exports on the Windows clipboard as file drops (and image when present)
  /// so Ctrl+V works in Explorer and image-aware apps.
  /// </summary>
  public static class QuickBcfClipboard
  {
    private static readonly string ClipboardRoot = Path.Combine(
      Path.GetTempPath(), "BCFier", "Clipboard");

    public static bool TryCopy(
      BitmapSource snapshot,
      VisualizationInfo visInfo,
      string suggestedName,
      bool includeBcf,
      bool includeImage)
    {
      if (snapshot == null || (!includeBcf && !includeImage))
        return false;

      try
      {
        BitmapSource frozen = EnsureFrozen(snapshot);
        string baseName = ResolveBaseName(suggestedName);
        string dir = Path.Combine(ClipboardRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        var files = new StringCollection();

        if (includeBcf)
        {
          string bcfPath = Path.Combine(dir, baseName + ".bcf");
          BcfFile bcf = QuickBcfIssueBuilder.CreateSingleIssueFile(frozen, visInfo, suggestedName);
          if (!BcfWriter.Save(bcf, bcfPath) || !File.Exists(bcfPath))
            return false;
          files.Add(bcfPath);
        }

        if (includeImage)
        {
          string pngPath = Path.Combine(dir, baseName + ".png");
          ImagingUtils.SaveImageSource(frozen, pngPath);
          if (!File.Exists(pngPath))
            return false;
          files.Add(pngPath);
        }

        var data = new DataObject();
        if (includeImage)
          data.SetImage(frozen);
        if (files.Count > 0)
          data.SetFileDropList(files);

        if (!TrySetClipboard(data, files))
          return false;

        CleanupOldExports(dir);
        return true;
      }
      catch
      {
        return false;
      }
    }

    private static bool TrySetClipboard(DataObject data, StringCollection files)
    {
      for (int attempt = 0; attempt < 5; attempt++)
      {
        try
        {
          Clipboard.SetDataObject(data, true);
          return true;
        }
        catch
        {
          System.Threading.Thread.Sleep(40);
        }
      }

      // File-drop only via WinForms if WPF clipboard is locked (common under Revit).
      if (files == null || files.Count == 0)
        return false;

      try
      {
        var formsData = new System.Windows.Forms.DataObject();
        formsData.SetFileDropList(files);
        System.Windows.Forms.Clipboard.SetDataObject(formsData, true);
        return true;
      }
      catch
      {
        return false;
      }
    }

    private static BitmapSource EnsureFrozen(BitmapSource source)
    {
      if (source.CanFreeze && !source.IsFrozen)
      {
        BitmapSource clone = source.Clone();
        clone.Freeze();
        return clone;
      }
      return source;
    }

    private static string ResolveBaseName(string suggestedName)
    {
      string name = BcfFileNaming.WithDateIfDefault(suggestedName);

      foreach (char c in Path.GetInvalidFileNameChars())
        name = name.Replace(c, '_');

      name = name.Trim(' ', '.', '_');
      if (string.IsNullOrWhiteSpace(name))
        name = "BCFier";
      if (name.Length > 60)
        name = name.Substring(0, 60).TrimEnd(' ', '.', '_');
      return name;
    }

    private static void CleanupOldExports(string keepDir)
    {
      try
      {
        if (!Directory.Exists(ClipboardRoot))
          return;

        DateTime cutoff = DateTime.UtcNow.AddDays(-1);
        foreach (string dir in Directory.EnumerateDirectories(ClipboardRoot))
        {
          if (string.Equals(dir, keepDir, StringComparison.OrdinalIgnoreCase))
            continue;
          try
          {
            if (Directory.GetCreationTimeUtc(dir) < cutoff)
              Directory.Delete(dir, recursive: true);
          }
          catch
          {
            // best effort
          }
        }
      }
      catch
      {
        // best effort
      }
    }
  }
}
