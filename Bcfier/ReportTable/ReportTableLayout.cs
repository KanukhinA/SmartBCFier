using System.Collections.Generic;
using System.Linq;

namespace Bcfier.ReportTable
{
  /// <summary>
  /// Per-BCF раскладка таблицы: колонки и высота снимков.
  /// Хранится в Documents/report-table.xml.
  /// </summary>
  public sealed class ReportTableLayout
  {
    public List<ReportTableColumnConfig> Columns { get; set; } = new List<ReportTableColumnConfig>();

    public double SnapshotMaxHeight { get; set; } = ReportTableSettings.SnapshotMaxHeightDefault;

    public bool HasColumns => Columns != null && Columns.Count > 0;

    public ReportTableLayout Clone()
    {
      return new ReportTableLayout
      {
        SnapshotMaxHeight = SnapshotMaxHeight,
        Columns = Columns?
          .Select(CloneColumn)
          .Where(c => c != null)
          .ToList()
          ?? new List<ReportTableColumnConfig>()
      };
    }

    public static ReportTableColumnConfig CloneColumn(ReportTableColumnConfig source)
    {
      if (source == null)
        return null;

      var copy = new ReportTableColumnConfig
      {
        Id = source.Id,
        Kind = source.Kind,
        Visible = source.Visible,
        DisplayName = source.DisplayName ?? string.Empty,
        Order = source.Order,
        TextAlign = source.TextAlign,
        CommentScope = source.CommentScope,
        CommentUser = source.CommentUser ?? string.Empty,
        CommentGroupId = source.CommentGroupId ?? string.Empty,
        ShowCommentAuthor = source.ShowCommentAuthor,
        ShowCommentDate = source.ShowCommentDate,
        ShowCommentTime = source.ShowCommentTime
      };
      copy.EnsureId();
      return copy;
    }
  }
}
