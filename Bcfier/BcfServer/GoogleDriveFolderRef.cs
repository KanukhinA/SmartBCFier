using System;
using System.Text.RegularExpressions;

namespace Bcfier.BcfServer
{
  /// <summary>
  /// Разбор ссылки или «голого» ID папки Google Drive.
  /// Пользователю удобнее скопировать адрес из браузера, чем выковыривать ID руками.
  /// </summary>
  public static class GoogleDriveFolderRef
  {
    // drive.google.com/drive/u/1/folders/ID, drive.google.com/drive/folders/ID и т.п.
    private static readonly Regex FolderUrlRegex = new Regex(
      @"drive\.google\.com/(?:drive/)?(?:u/\d+/)?folders/([a-zA-Z0-9\-_]+)",
      RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Старый формат ссылки: drive.google.com/open?id=ID
    private static readonly Regex OpenIdRegex = new Regex(
      @"[?&]id=([a-zA-Z0-9\-_]+)",
      RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex BareIdRegex = new Regex(
      @"^[a-zA-Z0-9\-_]{15,}$",
      RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool TryParse(string input, out string folderId)
    {
      folderId = null;
      if (string.IsNullOrWhiteSpace(input))
        return false;

      string text = input.Trim().Trim('"', '\'', '<', '>');

      Match folder = FolderUrlRegex.Match(text);
      if (folder.Success)
      {
        folderId = folder.Groups[1].Value;
        return true;
      }

      Match openId = OpenIdRegex.Match(text);
      if (openId.Success && BareIdRegex.IsMatch(openId.Groups[1].Value))
      {
        folderId = openId.Groups[1].Value;
        return true;
      }

      if (BareIdRegex.IsMatch(text))
      {
        folderId = text;
        return true;
      }

      return false;
    }

    /// <summary>
    /// ID из ссылки, иначе — исходный текст без пробелов по краям: нераспознанное значение
    /// отдаём серверу как есть, чтобы он сам сказал, что с ним не так.
    /// </summary>
    public static string Normalize(string input)
    {
      return TryParse(input, out string folderId)
        ? folderId
        : (input ?? string.Empty).Trim();
    }
  }
}
