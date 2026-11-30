using System;
using System.IO;
using Bcfier.Localization;

namespace Bcfier.Data.Utils
{
  /// <summary>
  /// Default BCF report file names: append today's date when the name is still the placeholder.
  /// </summary>
  public static class BcfFileNaming
  {
    public static bool IsDefaultReportName(string name)
    {
      if (string.IsNullOrWhiteSpace(name))
        return true;

      string trimmed = Path.GetFileNameWithoutExtension(name.Trim());
      if (string.IsNullOrWhiteSpace(trimmed))
        return true;

      if (string.Equals(trimmed, Loc.Get("NewBcfReport"), StringComparison.OrdinalIgnoreCase))
        return true;

      // Stable across UI language switches after the file was created.
      return string.Equals(trimmed, "New BCF Report", StringComparison.OrdinalIgnoreCase)
             || string.Equals(trimmed, "Новый BCF-отчёт", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns a save/copy base name (no extension). If <paramref name="name"/> is empty or the
    /// default placeholder, appends today's date: e.g. "Новый BCF-отчёт 2026-11-30".
    /// </summary>
    public static string WithDateIfDefault(string name)
    {
      string localizedDefault = Loc.Get("NewBcfReport");
      string trimmed = string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();
      string baseName = string.IsNullOrWhiteSpace(trimmed)
        ? localizedDefault
        : Path.GetFileNameWithoutExtension(trimmed);

      if (string.IsNullOrWhiteSpace(baseName))
        baseName = localizedDefault;

      if (!IsDefaultReportName(baseName))
        return baseName;

      string date = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
      return localizedDefault + " " + date;
    }
  }
}
