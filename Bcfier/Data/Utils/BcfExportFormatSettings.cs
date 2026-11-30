using System;

namespace Bcfier.Data.Utils
{
  /// <summary>
  /// Shared default for Save / Copy: BCF only vs BCF + PNG.
  /// Used by Quick BCF and the main panel (Ctrl+S / Ctrl+C).
  /// </summary>
  public static class BcfExportFormatSettings
  {
    public const string SettingKey = "DefaultBcfExportFormat";
    public const string FormatBcf = "Bcf";
    public const string FormatBcfWithImage = "BcfWithImage";

    /// <summary>Default is BCF + image (matches Quick BCF Ctrl+S / Ctrl+C).</summary>
    public static bool SaveWithImageByDefault()
    {
      string value = UserSettings.Get(SettingKey);
      return !string.Equals(value, FormatBcf, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetSaveWithImageByDefault(bool withImage)
    {
      UserSettings.Set(SettingKey, withImage ? FormatBcfWithImage : FormatBcf);
    }
  }
}
