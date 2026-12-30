using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Xunit;

namespace Bcfier.Tests
{
  public class BcfThreeWayMergerTests
  {
    [Fact]
    public void Merge_NonOverlappingFieldChanges_AndNewComments_MergesWithoutConflicts()
    {
      string localTemp = Path.Combine(Path.GetTempPath(), "BCFierTest_Local_" + Guid.NewGuid().ToString("N"));
      string remoteTemp = Path.Combine(Path.GetTempPath(), "BCFierTest_Remote_" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(localTemp);
      Directory.CreateDirectory(remoteTemp);

      try
      {
        string topicGuid = Guid.NewGuid().ToString();
        string baseCommentGuid = Guid.NewGuid().ToString();

        var local = new BcfFile { TempPath = localTemp };
        var localIssue = CreateIssue(topicGuid, "Исходный заголовок", "Открыт", "Исходное описание");
        localIssue.Comment.Add(new Comment { Guid = baseCommentGuid, Author = "A", Date = new DateTime(2026, 1, 1, 10, 0, 0), Comment1 = "Базовый комментарий" });
        local.Issues.Add(localIssue);

        // Фиксируем Base
        BcfBaseSnapshot baseSnap = BcfBaseSnapshot.Capture(local);
        local.BaseSnapshot = baseSnap;

        // Remote: коллега поменял статус + добавил комментарий + добавил новое замечание
        var remote = new BcfFile { TempPath = remoteTemp };
        var remoteIssue = CreateIssue(topicGuid, "Исходный заголовок", "В работе", "Исходное описание");
        remoteIssue.Comment.Add(new Comment { Guid = baseCommentGuid, Author = "A", Date = new DateTime(2026, 1, 1, 10, 0, 0), Comment1 = "Базовый комментарий" });
        remoteIssue.Comment.Add(new Comment { Guid = Guid.NewGuid().ToString(), Author = "Коллега", Date = new DateTime(2026, 1, 1, 11, 0, 0), Comment1 = "Комментарий коллеги" });
        remote.Issues.Add(remoteIssue);
        remote.Issues.Add(CreateIssue(Guid.NewGuid().ToString(), "Новое замечание коллеги", "Открыт", ""));

        // Local: мы поменяли описание + добавили свой комментарий
        localIssue.Topic.Description = "Обновлённое локально описание";
        localIssue.Comment.Add(new Comment { Guid = Guid.NewGuid().ToString(), Author = "Я", Date = new DateTime(2026, 1, 1, 12, 0, 0), Comment1 = "Мой комментарий" });

        BcfMergeResult res = BcfThreeWayMerger.Merge(local, remote, baseSnap);

        Assert.False(res.HasConflicts);
        Assert.Equal(1, res.AddedTopicsFromRemote);
        Assert.Equal(1, res.UpdatedFieldsFromRemote);
        Assert.Equal(1, res.AddedCommentsFromRemote);
        Assert.Equal(2, local.Issues.Count);
        Assert.Equal("В работе", localIssue.Topic.TopicStatus);
        Assert.Equal("Обновлённое локально описание", localIssue.Topic.Description);
        Assert.Equal(3, localIssue.Comment.Count);
      }
      finally
      {
        if (Directory.Exists(localTemp)) Directory.Delete(localTemp, true);
        if (Directory.Exists(remoteTemp)) Directory.Delete(remoteTemp, true);
      }
    }

    [Fact]
    public void Merge_SameFieldEditedByBoth_ProducesConflictAndAppliesResolution()
    {
      string topicGuid = Guid.NewGuid().ToString();

      var local = new BcfFile();
      var localIssue = CreateIssue(topicGuid, "Старый заголовок", "Открыт", "");
      local.Issues.Add(localIssue);
      BcfBaseSnapshot baseSnap = BcfBaseSnapshot.Capture(local);

      var remote = new BcfFile();
      remote.Issues.Add(CreateIssue(topicGuid, "Заголовок коллеги", "Открыт", ""));

      localIssue.Topic.Title = "Мой заголовок";

      BcfMergeResult res = BcfThreeWayMerger.Merge(local, remote, baseSnap);

      Assert.True(res.HasConflicts);
      Assert.Single(res.Conflicts);
      Assert.Equal("Мой заголовок", res.Conflicts[0].LocalValue);
      Assert.Equal("Заголовок коллеги", res.Conflicts[0].RemoteValue);

      // Выбираем версию коллеги
      res.Conflicts[0].Resolution = BcfMergeResolution.TakeRemote;
      res.Conflicts[0].Apply();

      Assert.Equal("Заголовок коллеги", localIssue.Topic.Title);
    }

    private static Markup CreateIssue(string guid, string title, string status, string description)
    {
      return new Markup
      {
        Topic = new Topic
        {
          Guid = guid,
          Title = title,
          TopicStatus = status,
          Description = description
        },
        Comment = new ObservableCollection<Comment>(),
        Viewpoints = new ObservableCollection<ViewPoint>()
      };
    }
  }
}
