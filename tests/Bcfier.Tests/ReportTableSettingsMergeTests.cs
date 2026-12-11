using System.Collections.Generic;
using System.IO;
using System.Linq;
using Bcfier.ReportTable;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportTableSettingsMergeTests
  {
    [Fact]
    public void MergeStoredColumns_PreservesCustomOrder()
    {
      var stored = new List<ReportTableColumnConfig>
      {
        Col(ReportTableColumnKind.Priority, order: 0, visible: true),
        Col(ReportTableColumnKind.Title, order: 1, visible: true),
        Col(ReportTableColumnKind.AssignedTo, order: 2, visible: true),
        Col(ReportTableColumnKind.Comments, order: 3, visible: false)
      };

      List<ReportTableColumnConfig> merged = ReportTableSettings.MergeStoredColumns(stored);

      Assert.Equal(ReportTableColumnKind.Priority, merged[0].Kind);
      Assert.Equal(ReportTableColumnKind.Title, merged[1].Kind);
      Assert.Equal(ReportTableColumnKind.AssignedTo, merged[2].Kind);
      Assert.Equal(0, merged[0].Order);
      Assert.Equal(1, merged[1].Order);
      Assert.Equal(2, merged[2].Order);

      Assert.Contains(merged, c => c.Kind == ReportTableColumnKind.Comments);
      Assert.True(merged.Skip(3).All(c => c.Kind != ReportTableColumnKind.Priority
        && c.Kind != ReportTableColumnKind.Title
        && c.Kind != ReportTableColumnKind.AssignedTo));
    }

    [Fact]
    public void ReportTableXmlStore_RoundTrip_PreservesOrder()
    {
      string temp = Path.Combine(Path.GetTempPath(), "bcfier-report-table-" + Path.GetRandomFileName());
      Directory.CreateDirectory(temp);
      try
      {
        var layout = new ReportTableLayout
        {
          SnapshotMaxHeight = 200,
          Columns = new List<ReportTableColumnConfig>
          {
            Col(ReportTableColumnKind.DueDate, order: 0, visible: true),
            Col(ReportTableColumnKind.Title, order: 1, visible: true),
            Col(ReportTableColumnKind.Priority, order: 2, visible: false),
            Col(ReportTableColumnKind.Comments, order: 3, visible: true)
          }
        };

        ReportTableXmlStore.Save(temp, layout);
        ReportTableLayout loaded = ReportTableXmlStore.Load(temp);

        Assert.NotNull(loaded);
        Assert.Equal(200, loaded.SnapshotMaxHeight);
        Assert.Equal(ReportTableColumnKind.DueDate, loaded.Columns[0].Kind);
        Assert.Equal(ReportTableColumnKind.Title, loaded.Columns[1].Kind);
        Assert.Equal(ReportTableColumnKind.Priority, loaded.Columns[2].Kind);
        Assert.False(loaded.Columns[2].Visible);
        Assert.Equal(0, loaded.Columns[0].Order);
        Assert.Equal(1, loaded.Columns[1].Order);
        Assert.Equal(2, loaded.Columns[2].Order);
      }
      finally
      {
        try
        {
          Directory.Delete(temp, recursive: true);
        }
        catch
        {
          // ignore cleanup failures
        }
      }
    }

    private static ReportTableColumnConfig Col(
      ReportTableColumnKind kind,
      int order,
      bool visible)
    {
      var config = new ReportTableColumnConfig
      {
        Kind = kind,
        Order = order,
        Visible = visible,
        DisplayName = string.Empty,
        TextAlign = ReportTableTextAlign.Left,
        CommentScope = ReportTableCommentScope.All,
        ShowCommentAuthor = true,
        ShowCommentDate = true,
        ShowCommentTime = false
      };
      config.EnsureId();
      return config;
    }
  }
}
