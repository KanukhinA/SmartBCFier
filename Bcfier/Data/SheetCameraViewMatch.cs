using System;

namespace Bcfier.Data
{
  /// <summary>
  /// Правила сопоставления SheetCamera с видами документа (без Revit API).
  /// </summary>
  public static class SheetCameraViewMatch
  {
    /// <summary>
    /// Можно ли считать найденный вид тем же, что в SheetCamera.
    /// Id из другой модели часто совпадает случайно — без совпадения имени не принимаем.
    /// </summary>
    public static bool IsSameView(
      int candidateId,
      string candidateName,
      int sheetId,
      string sheetName)
    {
      bool nameMatches = NamesEqual(candidateName, sheetName);

      if (candidateId == sheetId && nameMatches)
        return true;

      // Имя задано — только по имени (Id в другом документе ненадёжен).
      if (!string.IsNullOrWhiteSpace(sheetName))
        return nameMatches;

      // Имя пустое — оставляем поиск только по Id.
      return candidateId == sheetId;
    }

    /// <summary>
    /// Найденный вид подходит по ViewKind (план / разрез / без ограничения).
    /// </summary>
    public static bool MatchesViewKind(string viewKind, string candidateViewType)
    {
      if (string.IsNullOrWhiteSpace(viewKind))
        return true;

      if (string.IsNullOrWhiteSpace(candidateViewType))
        return false;

      string kind = viewKind.Trim();
      string type = candidateViewType.Trim();

      if (ViewpointOpenStrategy.IsPlanViewKind(kind))
        return ViewpointOpenStrategy.IsPlanViewKind(type);

      // Разрез и фасад не взаимозаменяемы: в другой модели «Север»-фасад
      // не должен открывать одноимённый разрез вместо временного разреза.
      return string.Equals(kind, type, StringComparison.OrdinalIgnoreCase);
    }

    public static bool NamesEqual(string a, string b)
    {
      if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        return false;
      return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }
  }
}
