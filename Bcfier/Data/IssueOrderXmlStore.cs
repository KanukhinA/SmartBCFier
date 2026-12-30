using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.CustomFields;
using Bcfier.Data.Utils;

namespace Bcfier.Data
{
  /// <summary>Режим сортировки замечаний в отчёте.</summary>
  public enum BcfIssueSortMode
  {
    CreationDateAsc,
    CreationDateDesc,
    Manual,
    TitleAsc,
    StatusAsc,
    PriorityAsc
  }

  /// <summary>Данные файла Documents/issue-order.xml.</summary>
  public sealed class IssueOrderData
  {
    public BcfIssueSortMode SortMode { get; set; } = BcfIssueSortMode.CreationDateAsc;
    public List<string> OrderedGuids { get; } = new List<string>();
  }

  /// <summary>
  /// Настройка сортировки и сохранённый порядок замечаний в Documents/issue-order.xml.
  /// При наличии файла используется он; при отсутствии — сортировка по умолчанию (по дате создания).
  /// </summary>
  public static class IssueOrderXmlStore
  {
    public const string FileName = "issue-order.xml";
    public const string SortModeSettingKey = "IssueSortMode";

    public static string GetPath(string tempPath)
    {
      return Path.Combine(CustomFieldsXmlStore.GetDocumentsPath(tempPath), FileName);
    }

    public static BcfIssueSortMode GetDefaultSortMode()
    {
      return ParseSortMode(UserSettings.Get(SortModeSettingKey), BcfIssueSortMode.CreationDateAsc);
    }

    public static void SetDefaultSortMode(BcfIssueSortMode mode)
    {
      UserSettings.Set(SortModeSettingKey, mode.ToString());
    }

    public static BcfIssueSortMode ParseSortMode(
      string raw,
      BcfIssueSortMode fallback = BcfIssueSortMode.CreationDateAsc)
    {
      if (string.IsNullOrWhiteSpace(raw))
        return fallback;

      return Enum.TryParse(raw.Trim(), ignoreCase: true, out BcfIssueSortMode parsed)
        ? parsed
        : fallback;
    }

    /// <summary>Сохраняет режим сортировки и текущий порядок GUID замечаний в Documents/issue-order.xml.</summary>
    public static void Save(BcfFile bcf)
    {
      if (bcf == null || string.IsNullOrWhiteSpace(bcf.TempPath))
        return;

      BcfIssueSortMode mode = bcf.IssueSortMode ?? GetDefaultSortMode();
      Save(bcf.TempPath, mode, bcf.Issues);
    }

    public static void Save(string tempPath, BcfIssueSortMode sortMode, IEnumerable<Markup> issues)
    {
      if (string.IsNullOrWhiteSpace(tempPath))
        return;

      string docs = CustomFieldsXmlStore.GetDocumentsPath(tempPath);
      Directory.CreateDirectory(docs);
      string path = Path.Combine(docs, FileName);

      var root = new XElement(
        "IssueOrder",
        new XAttribute("SortMode", sortMode.ToString()));

      var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (Markup issue in issues ?? Enumerable.Empty<Markup>())
      {
        string guid = issue?.Topic?.Guid?.Trim();
        if (string.IsNullOrEmpty(guid) || !seen.Add(guid))
          continue;

        root.Add(new XElement("Issue", new XAttribute("Guid", guid)));
      }

      new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(path);
    }

    /// <summary>Читает Documents/issue-order.xml; возвращает null, если файла нет или он повреждён.</summary>
    public static IssueOrderData Load(string tempPath)
    {
      if (string.IsNullOrWhiteSpace(tempPath))
        return null;

      string path = GetPath(tempPath);
      if (!File.Exists(path))
        return null;

      try
      {
        XDocument doc = XDocument.Load(path);
        XElement root = doc.Root;
        if (root == null || !string.Equals(root.Name.LocalName, "IssueOrder", StringComparison.OrdinalIgnoreCase))
          return null;

        var data = new IssueOrderData
        {
          SortMode = ParseSortMode((string)root.Attribute("SortMode"), BcfIssueSortMode.Manual)
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement item in root.Elements().Where(e =>
                   string.Equals(e.Name.LocalName, "Issue", StringComparison.OrdinalIgnoreCase)))
        {
          string guid = ((string)item.Attribute("Guid") ?? string.Empty).Trim();
          if (string.IsNullOrEmpty(guid) || !seen.Add(guid))
            continue;
          data.OrderedGuids.Add(guid);
        }

        return data;
      }
      catch
      {
        // битый XML не блокирует открытие BCF
        return null;
      }
    }

    /// <summary>
    /// Сортирует замечания при открытии: при наличии orderData — по нему,
    /// при отсутствии — по defaultMode (по умолчанию по дате создания).
    /// </summary>
    public static List<Markup> SortIssues(
      IList<Markup> issues,
      IssueOrderData orderData,
      BcfIssueSortMode defaultMode = BcfIssueSortMode.CreationDateAsc)
    {
      if (issues == null || issues.Count <= 1)
        return issues?.ToList() ?? new List<Markup>();

      if (orderData != null)
      {
        if (orderData.SortMode == BcfIssueSortMode.Manual && orderData.OrderedGuids.Count > 0)
          return SortByGuidOrder(issues, orderData.OrderedGuids);

        return SortByMode(issues, orderData.SortMode);
      }

      if (defaultMode == BcfIssueSortMode.Manual)
      {
        bool hasExplicitIndex = issues.Any(x => x?.Topic != null && x.Topic.IndexSpecified);
        if (hasExplicitIndex)
        {
          return issues
            .OrderBy(x => x?.Topic?.Index ?? int.MaxValue)
            .ThenBy(x => x?.Topic?.CreationDate ?? DateTime.MaxValue)
            .ToList();
        }

        return SortByMode(issues, BcfIssueSortMode.CreationDateAsc);
      }

      return SortByMode(issues, defaultMode);
    }

    /// <summary>Применяет выбранный режим сортировки к уже открытому файлу (сохраняя текущее выделение).</summary>
    public static void ApplySortInPlace(BcfFile bcf, BcfIssueSortMode mode)
    {
      if (bcf == null)
        return;

      bcf.IssueSortMode = mode;
      if (bcf.Issues == null || bcf.Issues.Count <= 1 || mode == BcfIssueSortMode.Manual)
        return;

      Markup selected = bcf.SelectedIssue;
      List<Markup> sorted = SortByMode(bcf.Issues, mode);

      for (int targetIndex = 0; targetIndex < sorted.Count; targetIndex++)
      {
        Markup item = sorted[targetIndex];
        int currentIndex = bcf.Issues.IndexOf(item);
        if (currentIndex >= 0 && currentIndex != targetIndex)
          bcf.Issues.Move(currentIndex, targetIndex);
      }

      if (selected != null)
        bcf.SelectedIssue = selected;
    }

    private static List<Markup> SortByGuidOrder(IList<Markup> issues, List<string> orderedGuids)
    {
      var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
      for (int i = 0; i < orderedGuids.Count; i++)
      {
        if (!rank.ContainsKey(orderedGuids[i]))
          rank[orderedGuids[i]] = i;
      }

      return issues
        .OrderBy(x =>
        {
          string guid = x?.Topic?.Guid?.Trim();
          return !string.IsNullOrEmpty(guid) && rank.TryGetValue(guid, out int pos)
            ? pos
            : int.MaxValue;
        })
        .ThenBy(x => x?.Topic?.CreationDate ?? DateTime.MaxValue)
        .ThenBy(x => x?.Topic?.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
        .ToList();
    }

    private static List<Markup> SortByMode(IList<Markup> issues, BcfIssueSortMode mode)
    {
      switch (mode)
      {
        case BcfIssueSortMode.CreationDateDesc:
          return issues
            .OrderByDescending(x => x?.Topic?.CreationDate ?? DateTime.MinValue)
            .ThenBy(x => x?.Topic?.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        case BcfIssueSortMode.TitleAsc:
          return issues
            .OrderBy(x => x?.Topic?.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x?.Topic?.CreationDate ?? DateTime.MaxValue)
            .ToList();

        case BcfIssueSortMode.StatusAsc:
          return issues
            .OrderBy(x => string.IsNullOrWhiteSpace(x?.Topic?.TopicStatus) ? 1 : 0)
            .ThenBy(x => x?.Topic?.TopicStatus ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x?.Topic?.CreationDate ?? DateTime.MaxValue)
            .ToList();

        case BcfIssueSortMode.PriorityAsc:
          return issues
            .OrderBy(x => string.IsNullOrWhiteSpace(x?.Topic?.Priority) ? 1 : 0)
            .ThenBy(x => x?.Topic?.Priority ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x?.Topic?.CreationDate ?? DateTime.MaxValue)
            .ToList();

        case BcfIssueSortMode.CreationDateAsc:
        default:
          return issues
            .OrderBy(x => x?.Topic?.CreationDate ?? DateTime.MaxValue)
            .ThenBy(x => x?.Topic?.Index ?? int.MaxValue)
            .ThenBy(x => x?.Topic?.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
      }
    }
  }
}
