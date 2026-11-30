using System;
using Bcfier.Data.Utils;

namespace Bcfier.Data
{
  /// <summary>
  /// Имя автора для замечаний/комментариев.
  /// Приоритет: настройки BCFier → хост (Revit / Windows) → Windows login.
  /// </summary>
  public static class BcfAuthorContext
  {
    /// <summary>Поставщик имени от хоста (Revit Username и т.п.), без чтения BCFusername.</summary>
    public static Func<string> GetCurrentAuthor { get; set; }

    public static string ResolveAuthor()
    {
      string fromSettings = UserSettings.Get("BCFusername");
      if (!string.IsNullOrWhiteSpace(fromSettings))
        return fromSettings.Trim();

      string fromHost = GetCurrentAuthor?.Invoke();
      if (!string.IsNullOrWhiteSpace(fromHost))
        return fromHost.Trim();

      // Utils — имя класса в Bcfier.Data.Utils; без global конфликтует с этим namespace.
      return global::Bcfier.Data.Utils.Utils.GetWindowsUsername();
    }
  }
}
