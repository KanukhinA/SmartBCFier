using System.Collections.Generic;
using Bcfier.Bcf.Bcf2;
using Bcfier.Localization;

namespace Bcfier.ReportTable
{
  /// <summary>
  /// Единый текст ячейки для Excel / Sheets / HTML / PDF (без встраивания картинок).
  /// </summary>
  public static class ReportTableCellText
  {
    /// <summary>Текст ячейки так же, как при экспорте в Excel (кроме снимков).</summary>
    public static string Format(
      ReportTableRow row,
      ReportTableColumnConfig config,
      IList<ReportTableUserGroup> groups = null,
      bool includeTimeInDates = true)
    {
      if (row == null || config == null)
        return string.Empty;

      switch (config.Kind)
      {
        case ReportTableColumnKind.Snapshot:
          return string.Empty;
        case ReportTableColumnKind.DescriptionAndSnapshot:
          return row.Description ?? row.GetText(ReportTableColumnKind.Description) ?? string.Empty;
        case ReportTableColumnKind.TitleAndSnapshot:
          return row.GetText(ReportTableColumnKind.Title);
        case ReportTableColumnKind.Comments:
          return ReportTableCommentHelper.FormatForColumn(row.Issue, config, groups) ?? string.Empty;
        case ReportTableColumnKind.CommentsAndSnapshot:
          return ReportTableCommentsSnapshotHelper.FormatPlainText(row.Issue, config, groups) ?? string.Empty;
        case ReportTableColumnKind.CreationDate:
          return FormatCreationDate(row.Issue?.Topic, includeTimeInDates);
        case ReportTableColumnKind.ModifiedDate:
          return FormatModifiedDate(row.Issue?.Topic, includeTimeInDates);
        default:
          return row.GetText(config.Kind) ?? string.Empty;
      }
    }

    private static string FormatCreationDate(Topic topic, bool includeTimeInDates)
    {
      if (topic == null)
        return string.Empty;
      return ReportTableBuilder.FormatDate(topic.CreationDate, includeTimeInDates);
    }

    private static string FormatModifiedDate(Topic topic, bool includeTimeInDates)
    {
      if (topic == null || !topic.ModifiedDateSpecified)
        return string.Empty;
      return ReportTableBuilder.FormatDate(topic.ModifiedDate, includeTimeInDates);
    }

    /// <summary>
    /// Kind для обратной синхронизации Google Sheets: составные колонки сводятся к текстовому полю.
    /// </summary>
    public static string SyncKind(ReportTableColumnConfig config)
    {
      if (config == null)
        return string.Empty;

      switch (config.Kind)
      {
        case ReportTableColumnKind.DescriptionAndSnapshot:
          return ReportTableColumnKind.Description.ToString();
        case ReportTableColumnKind.TitleAndSnapshot:
          return ReportTableColumnKind.Title.ToString();
        default:
          return config.Kind.ToString();
      }
    }

    /// <summary>Заголовок колонки «№» для экспорта с нумерацией строк.</summary>
    public static string RowNumberHeader => Loc.TableRowNumberHeader;

    public static string RowNumberSyncKind => ReportTableColumnKind.Index.ToString();
  }
}
