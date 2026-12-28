using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.ReportTable
{
  /// <summary>Строит строки таблицы из открытого BCF-файла.</summary>
  public static class ReportTableBuilder
  {
    /// <summary>
    /// Строит строки по текущему представлению замечаний (с учётом фильтра View, если есть).
    /// </summary>
    public static List<ReportTableRow> BuildRows(BcfFile file)
    {
      var rows = new List<ReportTableRow>();
      if (file == null)
        return rows;

      IEnumerable<Markup> issues;
      if (file.View != null)
        issues = file.View.Cast<Markup>();
      else
        issues = file.Issues ?? Enumerable.Empty<Markup>();

      int number = 1;
      foreach (Markup issue in issues)
      {
        if (issue?.Topic == null)
          continue;

        rows.Add(BuildRow(issue, number++));
      }

      return rows;
    }

    public static ReportTableRow BuildRow(Markup issue, int rowNumber)
    {
      Topic topic = issue.Topic;
      var row = new ReportTableRow
      {
        RowNumber = rowNumber,
        Issue = issue,
        SnapshotPaths = CollectSnapshotPaths(issue),
        Description = topic.Description ?? string.Empty
      };

      SyncRowTexts(row);
      return row;
    }

    /// <summary>
    /// Собирает существующие файлы снимков из viewpoint замечания (порядок как в BCF).
    /// </summary>
    public static IReadOnlyList<string> CollectSnapshotPaths(Markup issue)
    {
      var snapshots = new List<string>();
      if (issue?.Viewpoints == null)
        return snapshots;

      foreach (ViewPoint viewpoint in issue.Viewpoints)
      {
        string path = viewpoint?.SnapshotPath;
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
          continue;
        if (snapshots.Contains(path, StringComparer.OrdinalIgnoreCase))
          continue;
        snapshots.Add(path);
      }

      return snapshots;
    }

    /// <summary>
    /// Пересобирает кэш снимков строки из текущего Issue (после добавления вида без RefreshRows).
    /// </summary>
    public static void SyncRowSnapshots(ReportTableRow row)
    {
      if (row == null)
        return;

      row.SnapshotPaths = CollectSnapshotPaths(row.Issue);
    }

    /// <summary>
    /// Обновляет текстовый снимок строки из Topic (после inline-правок, перед экспортом).
    /// </summary>
    public static void SyncRowTexts(ReportTableRow row)
    {
      if (row?.Issue?.Topic == null)
        return;

      Topic topic = row.Issue.Topic;
      Markup issue = row.Issue;

      row.Description = topic.Description ?? string.Empty;
      row.SetText(ReportTableColumnKind.Title, topic.Title);
      row.SetText(ReportTableColumnKind.Description, topic.Description);
      row.SetText(ReportTableColumnKind.TopicStatus, topic.TopicStatus);
      row.SetText(ReportTableColumnKind.TopicType, topic.TopicType);
      row.SetText(ReportTableColumnKind.Priority, topic.Priority);
      row.SetText(ReportTableColumnKind.AssignedTo, topic.AssignedTo);
      row.SetText(ReportTableColumnKind.Stage, topic.Stage);
      row.SetText(ReportTableColumnKind.Labels, FormatLabels(topic));
      row.SetText(ReportTableColumnKind.DueDate, FormatDueDate(topic));
      row.SetText(ReportTableColumnKind.CreationAuthor, topic.CreationAuthor);
      row.SetText(ReportTableColumnKind.CreationDate, FormatDate(topic.CreationDate));
      row.SetText(ReportTableColumnKind.ModifiedAuthor, topic.ModifiedAuthor);
      row.SetText(
        ReportTableColumnKind.ModifiedDate,
        topic.ModifiedDateSpecified ? FormatDate(topic.ModifiedDate) : string.Empty);
      row.SetText(
        ReportTableColumnKind.Index,
        topic.IndexSpecified ? topic.Index.ToString(CultureInfo.InvariantCulture) : string.Empty);
      row.SetText(ReportTableColumnKind.Guid, topic.Guid);
      row.SetText(ReportTableColumnKind.Comments, FormatComments(issue));
      row.SetText(ReportTableColumnKind.Links, FormatLinks(topic));
      row.SetText(ReportTableColumnKind.Snapshot, string.Empty);
      row.SetText(ReportTableColumnKind.DescriptionAndSnapshot, topic.Description);
      row.SetText(ReportTableColumnKind.TitleAndSnapshot, topic.Title);
    }

    private static string FormatLinks(Topic topic)
    {
      if (topic?.Attachments == null || topic.Attachments.Count == 0)
        return string.Empty;

      var parts = new List<string>();
      foreach (TopicDocumentAttachment att in topic.Attachments)
      {
        if (att == null)
          continue;
        string name = att.DisplayName;
        if (string.IsNullOrWhiteSpace(name))
          continue;
        parts.Add(name.Trim());
      }

      return string.Join("; ", parts);
    }

    private static string FormatLabels(Topic topic)
    {
      if (topic.SelectedLabels != null && topic.SelectedLabels.Count > 0)
        return string.Join(", ", topic.SelectedLabels.Where(x => !string.IsNullOrWhiteSpace(x)));

      if (topic.Labels != null && topic.Labels.Length > 0)
        return string.Join(", ", topic.Labels.Where(x => !string.IsNullOrWhiteSpace(x)));

      return string.Empty;
    }

    private static string FormatDueDate(Topic topic)
    {
      if (!topic.DueDateSpecified || topic.DueDate == default)
        return string.Empty;

      // Срок — календарная дата: в интерфейсе задаётся только день (DatePicker), поэтому
      // ни времени, ни перевода часового пояса быть не должно. ToLocalTime() здесь сдвигал
      // полночь на смещение пояса и мог увести дату на сутки назад при отрицательном UTC.
      return topic.DueDate.ToString("d", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Формат даты создания/изменения: локальное время, с часами ("g") или только день ("d").
    /// </summary>
    public static string FormatDate(DateTime value, bool includeTime = true)
    {
      if (value == default)
        return string.Empty;

      DateTime local = value.ToLocalTime();
      return includeTime
        ? local.ToString("g", CultureInfo.CurrentCulture)
        : local.ToString("d", CultureInfo.CurrentCulture);
    }

    private static string FormatComments(Markup issue)
    {
      if (issue.Comment == null || issue.Comment.Count == 0)
        return string.Empty;

      var sb = new StringBuilder();
      foreach (Comment comment in issue.Comment)
      {
        if (comment == null || comment.IsDeleted)
          continue;
        if (string.IsNullOrWhiteSpace(comment.Comment1))
          continue;

        if (sb.Length > 0)
          sb.AppendLine();

        string author = string.IsNullOrWhiteSpace(comment.Author) ? "?" : comment.Author.Trim();
        sb.Append(author);
        sb.Append(": ");
        sb.Append(comment.Comment1.Trim());
      }

      return sb.ToString();
    }
  }
}
