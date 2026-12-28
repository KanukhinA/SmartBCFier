using System.Collections.Generic;
using Bcfier.Localization;
using Bcfier.ReportTable;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportTableDefaultHeaderTests
  {
    [Theory]
    [InlineData("ru")]
    [InlineData("en")]
    public void DefaultHeaders_HaveNoTrailingColon(string language)
    {
      Loc.ApplyCulture(language);

      ReportTableColumnKind[] kinds =
      {
        ReportTableColumnKind.AssignedTo,
        ReportTableColumnKind.DueDate,
        ReportTableColumnKind.CreationAuthor,
        ReportTableColumnKind.Title,
        ReportTableColumnKind.Description,
        ReportTableColumnKind.TopicStatus,
        ReportTableColumnKind.Priority,
        ReportTableColumnKind.Labels
      };

      foreach (ReportTableColumnKind kind in kinds)
      {
        string header = ReportTableColumnConfig.GetDefaultHeader(kind);
        Assert.False(string.IsNullOrWhiteSpace(header));
        Assert.False(header.EndsWith(":"), kind + " header: " + header);
      }
    }

    [Fact]
    public void AutoMap_AcceptsLegacyColonHeaders()
    {
      Loc.ApplyCulture("ru");

      var mapping = new ExcelImportMapping();
      mapping.AutoMap(
        new List<string> { "Автор:", "Ответственный:", "Срок выполнения:" },
        savedColumns: null);

      Assert.Equal(0, mapping.GetColumn(ReportTableColumnKind.CreationAuthor));
      Assert.Equal(1, mapping.GetColumn(ReportTableColumnKind.AssignedTo));
      Assert.Equal(2, mapping.GetColumn(ReportTableColumnKind.DueDate));
    }
  }
}
