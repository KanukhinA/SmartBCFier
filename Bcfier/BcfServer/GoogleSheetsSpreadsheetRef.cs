using System;
using System.Text.RegularExpressions;

namespace Bcfier.BcfServer
{
  /// <summary>
  /// Разбор ссылки или «голого» ID таблицы Google Sheets.
  /// </summary>
  public static class GoogleSheetsSpreadsheetRef
  {
    private static readonly Regex UrlIdRegex = new Regex(
      @"docs\.google\.com/spreadsheets/(?:u/\d+/)?d/([a-zA-Z0-9-_]+)",
      RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex BareIdRegex = new Regex(
      @"^[a-zA-Z0-9-_]{20,}$",
      RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool TryParse(string input, out string spreadsheetId)
    {
      spreadsheetId = null;
      if (string.IsNullOrWhiteSpace(input))
        return false;

      string text = input.Trim().Trim('"', '\'');
      Match url = UrlIdRegex.Match(text);
      if (url.Success)
      {
        spreadsheetId = url.Groups[1].Value;
        return true;
      }

      // На случай, если вставили только путь /spreadsheets/d/ID/...
      int dIndex = text.IndexOf("/d/", StringComparison.OrdinalIgnoreCase);
      if (dIndex >= 0)
      {
        string rest = text.Substring(dIndex + 3);
        int end = rest.IndexOfAny(new[] { '/', '?', '#', '&' });
        string candidate = end >= 0 ? rest.Substring(0, end) : rest;
        if (BareIdRegex.IsMatch(candidate))
        {
          spreadsheetId = candidate;
          return true;
        }
      }

      if (BareIdRegex.IsMatch(text))
      {
        spreadsheetId = text;
        return true;
      }

      return false;
    }

    public static string ToEditUrl(string spreadsheetId) =>
      "https://docs.google.com/spreadsheets/d/" + spreadsheetId + "/edit";
  }
}
