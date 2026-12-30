using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Xunit;

namespace Bcfier.Tests
{
  public class IssueOrderXmlStoreTests
  {
    private static Markup CreateIssue(string guid, string title, DateTime created, string status = "", string priority = "")
    {
      return new Markup
      {
        Topic = new Topic
        {
          Guid = guid,
          Title = title,
          CreationDate = created,
          TopicStatus = status,
          Priority = priority
        }
      };
    }

    [Fact]
    public void SaveAndLoad_ManualMode_PreservesExactGuidOrder()
    {
      string tempDir = Path.Combine(Path.GetTempPath(), "BcfierTests_" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(tempDir);
      try
      {
        var i1 = CreateIssue("zzzz-1", "Первый", new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));
        var i2 = CreateIssue("aaaa-2", "Второй", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var i3 = CreateIssue("mmmm-3", "Третий", new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

        IssueOrderXmlStore.Save(tempDir, BcfIssueSortMode.Manual, new[] { i1, i2, i3 });

        IssueOrderData loaded = IssueOrderXmlStore.Load(tempDir);
        Assert.NotNull(loaded);
        Assert.Equal(BcfIssueSortMode.Manual, loaded.SortMode);
        Assert.Equal(new[] { "zzzz-1", "aaaa-2", "mmmm-3" }, loaded.OrderedGuids);

        // При чтении папок в алфавитном порядке GUID сортировка по файлу восстанавливает исходный порядок
        List<Markup> sorted = IssueOrderXmlStore.SortIssues(new[] { i2, i3, i1 }, loaded, BcfIssueSortMode.CreationDateAsc);
        Assert.Equal(new[] { "zzzz-1", "aaaa-2", "mmmm-3" }, sorted.Select(x => x.Topic.Guid).ToArray());
      }
      finally
      {
        if (Directory.Exists(tempDir))
          Directory.Delete(tempDir, recursive: true);
      }
    }

    [Fact]
    public void SortIssues_WithoutFile_DefaultsToCreationDateAscending()
    {
      var oldest = CreateIssue("c-oldest", "Б", new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc));
      var middle = CreateIssue("a-middle", "В", new DateTime(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc));
      var newest = CreateIssue("b-newest", "А", new DateTime(2026, 1, 3, 10, 0, 0, DateTimeKind.Utc));

      List<Markup> sorted = IssueOrderXmlStore.SortIssues(
        new[] { newest, oldest, middle },
        orderData: null,
        defaultMode: BcfIssueSortMode.CreationDateAsc);

      Assert.Equal(new[] { "c-oldest", "a-middle", "b-newest" }, sorted.Select(x => x.Topic.Guid).ToArray());
    }

    [Fact]
    public void SortIssues_UsesModeFromFile_WhenNotManual()
    {
      var i1 = CreateIssue("1", "Яблоко", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
      var i2 = CreateIssue("2", "Арбуз", new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));
      var i3 = CreateIssue("3", "Банан", new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

      var orderData = new IssueOrderData { SortMode = BcfIssueSortMode.TitleAsc };
      List<Markup> byTitle = IssueOrderXmlStore.SortIssues(new[] { i1, i2, i3 }, orderData);
      Assert.Equal(new[] { "2", "3", "1" }, byTitle.Select(x => x.Topic.Guid).ToArray());

      var descData = new IssueOrderData { SortMode = BcfIssueSortMode.CreationDateDesc };
      List<Markup> byDateDesc = IssueOrderXmlStore.SortIssues(new[] { i1, i2, i3 }, descData);
      Assert.Equal(new[] { "2", "3", "1" }, byDateDesc.Select(x => x.Topic.Guid).ToArray());
    }
  }
}
