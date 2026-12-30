using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Bcfier.Bcf.Bcf2;
using Bcfier.CustomFields;

namespace Bcfier.Bcf
{
  public enum BcfMergeResolution
  {
    KeepLocal = 0,
    TakeRemote = 1
  }

  /// <summary>
  /// Конфликт одновременного редактирования одного и того же поля в двух копиях .bcf.
  /// </summary>
  public sealed class BcfMergeConflict
  {
    public string TopicGuid { get; set; }
    public string TopicTitle { get; set; }
    public string FieldName { get; set; }
    public string FieldDisplayName { get; set; }
    public string BaseValue { get; set; }
    public string LocalValue { get; set; }
    public string RemoteValue { get; set; }
    public BcfMergeResolution Resolution { get; set; } = BcfMergeResolution.KeepLocal;
    internal Action<BcfMergeResolution> ApplyAction { get; set; }

    public void Apply()
    {
      ApplyAction?.Invoke(Resolution);
    }
  }

  /// <summary>
  /// Итог трёхстороннего слияния (Base + Local + Remote).
  /// </summary>
  public sealed class BcfMergeResult
  {
    public int AddedTopicsFromRemote { get; set; }
    public int RemovedTopicsFromRemote { get; set; }
    public int UpdatedFieldsFromRemote { get; set; }
    public int AddedViewpointsFromRemote { get; set; }
    public int RemovedViewpointsFromRemote { get; set; }
    public int AddedCommentsFromRemote { get; set; }
    public int UpdatedCommentsFromRemote { get; set; }
    public int UpdatedCustomFieldsFromRemote { get; set; }
    public List<BcfMergeConflict> Conflicts { get; } = new List<BcfMergeConflict>();

    public bool HasConflicts => Conflicts.Count > 0;

    public bool HasAnyRemoteChanges =>
      AddedTopicsFromRemote > 0
      || RemovedTopicsFromRemote > 0
      || UpdatedFieldsFromRemote > 0
      || AddedViewpointsFromRemote > 0
      || RemovedViewpointsFromRemote > 0
      || AddedCommentsFromRemote > 0
      || UpdatedCommentsFromRemote > 0
      || UpdatedCustomFieldsFromRemote > 0;
  }

  /// <summary>
  /// Лёгкий снимок состояния BcfFile в памяти на момент открытия/последнего сохранения
  /// (без копирования изображений — только значения полей и Guid).
  /// </summary>
  public sealed class BcfBaseSnapshot
  {
    public Dictionary<string, TopicSnapshot> Topics { get; } =
      new Dictionary<string, TopicSnapshot>(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> ReportCustomFields { get; } =
      new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static BcfBaseSnapshot Capture(BcfFile bcf)
    {
      var snap = new BcfBaseSnapshot();
      if (bcf == null)
        return snap;

      if (bcf.Issues != null)
      {
        foreach (Markup issue in bcf.Issues)
        {
          if (issue?.Topic == null || string.IsNullOrWhiteSpace(issue.Topic.Guid))
            continue;

          snap.Topics[issue.Topic.Guid] = TopicSnapshot.Capture(issue);
        }
      }

      if (bcf.ReportLevelCustomFields != null)
      {
        foreach (CustomFieldValue field in bcf.ReportLevelCustomFields)
        {
          if (field == null || string.IsNullOrWhiteSpace(field.Id))
            continue;
          snap.ReportCustomFields[field.Id] = Norm(field.Value);
        }
      }

      return snap;
    }

    internal static string Norm(string value) => (value ?? string.Empty).Trim();

    internal static string LabelsKey(Topic topic)
    {
      if (topic == null)
        return string.Empty;

      IEnumerable<string> labels = topic.SelectedLabels != null && topic.SelectedLabels.Count > 0
        ? topic.SelectedLabels
        : (IEnumerable<string>)(topic.Labels ?? Array.Empty<string>());

      return string.Join(", ", labels
        .Where(s => !string.IsNullOrWhiteSpace(s))
        .Select(s => s.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
    }

    internal static string DueDateKey(Topic topic)
    {
      if (topic == null || !topic.DueDateSpecified || topic.DueDate == default)
        return string.Empty;
      return topic.DueDate.ToString("yyyy-MM-dd");
    }

    public sealed class TopicSnapshot
    {
      public string Title { get; set; }
      public string TopicStatus { get; set; }
      public string TopicType { get; set; }
      public string Priority { get; set; }
      public string AssignedTo { get; set; }
      public string Stage { get; set; }
      public string Description { get; set; }
      public string DueDateKey { get; set; }
      public string LabelsKey { get; set; }

      public HashSet<string> ViewpointGuids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      public Dictionary<string, CommentSnapshot> Comments { get; } =
        new Dictionary<string, CommentSnapshot>(StringComparer.OrdinalIgnoreCase);

      public static TopicSnapshot Capture(Markup issue)
      {
        Topic t = issue.Topic;
        var ts = new TopicSnapshot
        {
          Title = Norm(t.Title),
          TopicStatus = Norm(t.TopicStatus),
          TopicType = Norm(t.TopicType),
          Priority = Norm(t.Priority),
          AssignedTo = Norm(t.AssignedTo),
          Stage = Norm(t.Stage),
          Description = Norm(t.Description),
          DueDateKey = BcfBaseSnapshot.DueDateKey(t),
          LabelsKey = BcfBaseSnapshot.LabelsKey(t)
        };

        if (issue.Viewpoints != null)
        {
          foreach (ViewPoint vp in issue.Viewpoints)
          {
            if (vp != null && !string.IsNullOrWhiteSpace(vp.Guid))
              ts.ViewpointGuids.Add(vp.Guid);
          }
        }

        if (issue.Comment != null)
        {
          foreach (Comment c in issue.Comment)
          {
            if (c == null || string.IsNullOrWhiteSpace(c.Guid))
              continue;
            ts.Comments[c.Guid] = new CommentSnapshot
            {
              CommentText = Norm(c.Comment1),
              ModifiedDateTicks = c.ModifiedDateSpecified ? c.ModifiedDate.Ticks : 0,
              IsDeleted = c.IsDeleted,
              ViewpointGuid = Norm(c.Viewpoint?.Guid)
            };
          }
        }

        return ts;
      }

      public bool MatchesIssue(Markup issue)
      {
        if (issue?.Topic == null)
          return false;

        TopicSnapshot current = Capture(issue);
        if (!string.Equals(Title, current.Title, StringComparison.Ordinal)
            || !string.Equals(TopicStatus, current.TopicStatus, StringComparison.Ordinal)
            || !string.Equals(TopicType, current.TopicType, StringComparison.Ordinal)
            || !string.Equals(Priority, current.Priority, StringComparison.Ordinal)
            || !string.Equals(AssignedTo, current.AssignedTo, StringComparison.Ordinal)
            || !string.Equals(Stage, current.Stage, StringComparison.Ordinal)
            || !string.Equals(Description, current.Description, StringComparison.Ordinal)
            || !string.Equals(DueDateKey, current.DueDateKey, StringComparison.Ordinal)
            || !string.Equals(LabelsKey, current.LabelsKey, StringComparison.Ordinal))
        {
          return false;
        }

        if (!ViewpointGuids.SetEquals(current.ViewpointGuids))
          return false;

        if (Comments.Count != current.Comments.Count)
          return false;

        foreach (var kv in Comments)
        {
          if (!current.Comments.TryGetValue(kv.Key, out CommentSnapshot curC))
            return false;
          if (!string.Equals(kv.Value.CommentText, curC.CommentText, StringComparison.Ordinal)
              || kv.Value.IsDeleted != curC.IsDeleted)
            return false;
        }

        return true;
      }
    }

    public sealed class CommentSnapshot
    {
      public string CommentText { get; set; }
      public long ModifiedDateTicks { get; set; }
      public bool IsDeleted { get; set; }
      public string ViewpointGuid { get; set; }
    }
  }

  /// <summary>
  /// Трёхстороннее слияние (Base + Local + Remote) для безопасной совместной работы с одним .bcf-файлом.
  /// Сливает замечания, поля, точки обзора, комментарии и общие поля документа по Guid.
  /// </summary>
  public static class BcfThreeWayMerger
  {
    public static BcfMergeResult Merge(BcfFile local, BcfFile remote, BcfBaseSnapshot baseSnapshot = null)
    {
      var result = new BcfMergeResult();
      if (local == null || remote == null)
        return result;

      BcfBaseSnapshot basis = baseSnapshot ?? local.BaseSnapshot ?? new BcfBaseSnapshot();

      if (local.Issues == null)
        local.Issues = new ObservableCollection<Markup>();

      var localByGuid = new Dictionary<string, Markup>(StringComparer.OrdinalIgnoreCase);
      foreach (Markup m in local.Issues)
      {
        if (m?.Topic != null && !string.IsNullOrWhiteSpace(m.Topic.Guid) && !localByGuid.ContainsKey(m.Topic.Guid))
          localByGuid[m.Topic.Guid] = m;
      }

      var remoteByGuid = new Dictionary<string, Markup>(StringComparer.OrdinalIgnoreCase);
      foreach (Markup m in remote.Issues ?? Enumerable.Empty<Markup>())
      {
        if (m?.Topic != null && !string.IsNullOrWhiteSpace(m.Topic.Guid) && !remoteByGuid.ContainsKey(m.Topic.Guid))
          remoteByGuid[m.Topic.Guid] = m;
      }

      // 1) Новые и совпадающие замечания из Remote
      foreach (Markup remoteIssue in remote.Issues ?? Enumerable.Empty<Markup>())
      {
        if (remoteIssue?.Topic == null || string.IsNullOrWhiteSpace(remoteIssue.Topic.Guid))
          continue;

        string guid = remoteIssue.Topic.Guid;
        basis.Topics.TryGetValue(guid, out BcfBaseSnapshot.TopicSnapshot baseTopic);

        if (!localByGuid.TryGetValue(guid, out Markup localIssue))
        {
          if (baseTopic == null)
          {
            // Новое замечание, добавленное коллегой → копируем в local
            ImportRemoteIssue(local, remote, remoteIssue);
            localByGuid[guid] = remoteIssue;
            result.AddedTopicsFromRemote++;
          }
          else if (!baseTopic.MatchesIssue(remoteIssue))
          {
            // Мы удалили замечание локально, но коллега его изменил → безопаснее восстановить и показать конфликт
            ImportRemoteIssue(local, remote, remoteIssue);
            localByGuid[guid] = remoteIssue;
            result.AddedTopicsFromRemote++;
            result.Conflicts.Add(new BcfMergeConflict
            {
              TopicGuid = guid,
              TopicTitle = remoteIssue.Topic.Title ?? guid,
              FieldName = "TopicDeleted",
              FieldDisplayName = "Замечание (удалено / изменено)",
              BaseValue = baseTopic.Title,
              LocalValue = "(удалено)",
              RemoteValue = remoteIssue.Topic.Title ?? "(изменено)",
              Resolution = BcfMergeResolution.TakeRemote,
              ApplyAction = res =>
              {
                if (res == BcfMergeResolution.KeepLocal)
                  local.Issues.Remove(remoteIssue);
              }
            });
          }
          continue;
        }

        // Есть и в Local, и в Remote → сливаем поля, точки обзора и комментарии
        MergeExistingIssue(local, remote, localIssue, remoteIssue, baseTopic, result);
      }

      // 2) Замечания, удалённые коллегой в Remote (были в Base, есть в Local, нет в Remote)
      foreach (Markup localIssue in local.Issues.ToList())
      {
        if (localIssue?.Topic == null || string.IsNullOrWhiteSpace(localIssue.Topic.Guid))
          continue;

        string guid = localIssue.Topic.Guid;
        if (remoteByGuid.ContainsKey(guid))
          continue;

        if (basis.Topics.TryGetValue(guid, out BcfBaseSnapshot.TopicSnapshot baseTopic))
        {
          if (baseTopic.MatchesIssue(localIssue))
          {
            // Мы его не трогали, коллега удалил → удаляем и у нас
            local.Issues.Remove(localIssue);
            result.RemovedTopicsFromRemote++;
          }
          else
          {
            // Мы его правили, а коллега удалил → оставляем по умолчанию, даём выбор в конфликтах
            Markup captured = localIssue;
            result.Conflicts.Add(new BcfMergeConflict
            {
              TopicGuid = guid,
              TopicTitle = localIssue.Topic.Title ?? guid,
              FieldName = "TopicDeletedRemote",
              FieldDisplayName = "Замечание (изменено / удалено)",
              BaseValue = baseTopic.Title,
              LocalValue = localIssue.Topic.Title ?? "(изменено)",
              RemoteValue = "(удалено в файле)",
              Resolution = BcfMergeResolution.KeepLocal,
              ApplyAction = res =>
              {
                if (res == BcfMergeResolution.TakeRemote)
                  local.Issues.Remove(captured);
              }
            });
          }
        }
      }

      // 3) Общие поля документа (ReportLevelCustomFields)
      MergeReportCustomFields(local, remote, basis, result);

      // Обновляем базу до актуального состояния Remote на диске
      local.BaseSnapshot = BcfBaseSnapshot.Capture(remote);
      if (remote.DiskStamp != null)
        local.DiskStamp = remote.DiskStamp;
      local.HasExternalDiskChanges = false;
      local.ExternalDiskChangeUtc = null;

      return result;
    }

    private static void MergeExistingIssue(
      BcfFile local,
      BcfFile remote,
      Markup localIssue,
      Markup remoteIssue,
      BcfBaseSnapshot.TopicSnapshot baseTopic,
      BcfMergeResult result)
    {
      Topic lt = localIssue.Topic;
      Topic rt = remoteIssue.Topic;
      string guid = lt.Guid;
      string topicTitle = lt.Title ?? rt.Title ?? guid;

      // Поля Topic (3-way merge по каждому полю отдельно)
      MergeStringField(
        guid, topicTitle, nameof(Topic.Title), "Заголовок",
        baseTopic?.Title ?? string.Empty,
        BcfBaseSnapshot.Norm(lt.Title),
        BcfBaseSnapshot.Norm(rt.Title),
        val => lt.Title = val,
        result);

      MergeStringField(
        guid, topicTitle, nameof(Topic.TopicStatus), "Статус",
        baseTopic?.TopicStatus ?? string.Empty,
        BcfBaseSnapshot.Norm(lt.TopicStatus),
        BcfBaseSnapshot.Norm(rt.TopicStatus),
        val => lt.TopicStatus = val,
        result);

      MergeStringField(
        guid, topicTitle, nameof(Topic.TopicType), "Тип",
        baseTopic?.TopicType ?? string.Empty,
        BcfBaseSnapshot.Norm(lt.TopicType),
        BcfBaseSnapshot.Norm(rt.TopicType),
        val => lt.TopicType = val,
        result);

      MergeStringField(
        guid, topicTitle, nameof(Topic.Priority), "Приоритет",
        baseTopic?.Priority ?? string.Empty,
        BcfBaseSnapshot.Norm(lt.Priority),
        BcfBaseSnapshot.Norm(rt.Priority),
        val => lt.Priority = val,
        result);

      MergeStringField(
        guid, topicTitle, nameof(Topic.AssignedTo), "Ответственный",
        baseTopic?.AssignedTo ?? string.Empty,
        BcfBaseSnapshot.Norm(lt.AssignedTo),
        BcfBaseSnapshot.Norm(rt.AssignedTo),
        val => lt.AssignedTo = val,
        result);

      MergeStringField(
        guid, topicTitle, nameof(Topic.Stage), "Этап",
        baseTopic?.Stage ?? string.Empty,
        BcfBaseSnapshot.Norm(lt.Stage),
        BcfBaseSnapshot.Norm(rt.Stage),
        val => lt.Stage = val,
        result);

      MergeStringField(
        guid, topicTitle, nameof(Topic.Description), "Описание",
        baseTopic?.Description ?? string.Empty,
        BcfBaseSnapshot.Norm(lt.Description),
        BcfBaseSnapshot.Norm(rt.Description),
        val => lt.Description = val,
        result);

      // DueDate
      string baseDue = baseTopic?.DueDateKey ?? string.Empty;
      string localDue = BcfBaseSnapshot.DueDateKey(lt);
      string remoteDue = BcfBaseSnapshot.DueDateKey(rt);
      MergeStringField(
        guid, topicTitle, nameof(Topic.DueDate), "Срок",
        baseDue, localDue, remoteDue,
        _ =>
        {
          lt.DueDate = rt.DueDate;
          lt.DueDateSpecified = rt.DueDateSpecified;
        },
        result);

      // Labels
      string baseLabels = baseTopic?.LabelsKey ?? string.Empty;
      string localLabels = BcfBaseSnapshot.LabelsKey(lt);
      string remoteLabels = BcfBaseSnapshot.LabelsKey(rt);
      MergeStringField(
        guid, topicTitle, nameof(Topic.Labels), "Метки",
        baseLabels, localLabels, remoteLabels,
        _ =>
        {
          lt.Labels = rt.Labels != null ? rt.Labels.ToArray() : Array.Empty<string>();
          BcfIssueHelper.SyncLabelsFromTopic(lt);
        },
        result);

      // Точки обзора (Viewpoint.Guid)
      MergeViewpoints(local, remote, localIssue, remoteIssue, baseTopic, result);

      // Комментарии (Comment.Guid)
      MergeComments(localIssue, remoteIssue, baseTopic, result);
    }

    private static void MergeStringField(
      string topicGuid,
      string topicTitle,
      string fieldName,
      string displayName,
      string baseVal,
      string localVal,
      string remoteVal,
      Action<string> applyRemote,
      BcfMergeResult result)
    {
      if (string.Equals(localVal, remoteVal, StringComparison.Ordinal))
        return;

      if (string.Equals(localVal, baseVal, StringComparison.Ordinal))
      {
        // Локально не менялось, а в файле изменилось → тихо принимаем remote
        applyRemote(remoteVal);
        result.UpdatedFieldsFromRemote++;
        return;
      }

      if (string.Equals(remoteVal, baseVal, StringComparison.Ordinal))
      {
        // В файле не менялось, меняли только мы → оставляем local
        return;
      }

      // Оба изменили одно и то же поле по-разному → конфликт
      result.Conflicts.Add(new BcfMergeConflict
      {
        TopicGuid = topicGuid,
        TopicTitle = topicTitle,
        FieldName = fieldName,
        FieldDisplayName = displayName,
        BaseValue = baseVal,
        LocalValue = localVal,
        RemoteValue = remoteVal,
        Resolution = BcfMergeResolution.KeepLocal,
        ApplyAction = res =>
        {
          if (res == BcfMergeResolution.TakeRemote)
            applyRemote(remoteVal);
        }
      });
    }

    private static void MergeViewpoints(
      BcfFile local,
      BcfFile remote,
      Markup localIssue,
      Markup remoteIssue,
      BcfBaseSnapshot.TopicSnapshot baseTopic,
      BcfMergeResult result)
    {
      if (localIssue.Viewpoints == null)
        localIssue.Viewpoints = new ObservableCollection<ViewPoint>();

      var localGuids = new HashSet<string>(
        localIssue.Viewpoints.Where(v => v != null && !string.IsNullOrWhiteSpace(v.Guid)).Select(v => v.Guid),
        StringComparer.OrdinalIgnoreCase);

      var remoteGuids = new HashSet<string>(
        (remoteIssue.Viewpoints ?? Enumerable.Empty<ViewPoint>())
          .Where(v => v != null && !string.IsNullOrWhiteSpace(v.Guid))
          .Select(v => v.Guid),
        StringComparer.OrdinalIgnoreCase);

      string topicGuid = localIssue.Topic.Guid;
      string srcDir = Path.Combine(remote.TempPath, topicGuid);
      string dstDir = Path.Combine(local.TempPath, topicGuid);

      // Новые точки обзора из Remote
      foreach (ViewPoint rvp in remoteIssue.Viewpoints ?? Enumerable.Empty<ViewPoint>())
      {
        if (rvp == null || string.IsNullOrWhiteSpace(rvp.Guid))
          continue;
        if (localGuids.Contains(rvp.Guid))
          continue;
        if (baseTopic != null && baseTopic.ViewpointGuids.Contains(rvp.Guid))
          continue; // удалена у нас локально

        Directory.CreateDirectory(dstDir);
        CopyViewpointFiles(srcDir, dstDir, rvp);
        rvp.Index = localIssue.Viewpoints.Count;
        rvp.IndexSpecified = true;
        localIssue.Viewpoints.Add(rvp);
        localGuids.Add(rvp.Guid);
        result.AddedViewpointsFromRemote++;
      }

      // Удалённые в Remote (были в Base, есть в Local, нет в Remote)
      if (baseTopic != null)
      {
        foreach (ViewPoint lvp in localIssue.Viewpoints.ToList())
        {
          if (lvp == null || string.IsNullOrWhiteSpace(lvp.Guid))
            continue;
          if (!baseTopic.ViewpointGuids.Contains(lvp.Guid) || remoteGuids.Contains(lvp.Guid))
            continue;

          // Не удаляем, если мы локально добавили новые комментарии к этой точке обзора
          bool hasNewLocalComments = (localIssue.Comment ?? Enumerable.Empty<Comment>())
            .Any(c => c != null
              && !string.IsNullOrWhiteSpace(c.Guid)
              && !baseTopic.Comments.ContainsKey(c.Guid)
              && string.Equals(c.Viewpoint?.Guid, lvp.Guid, StringComparison.OrdinalIgnoreCase));

          if (!hasNewLocalComments)
          {
            localIssue.Viewpoints.Remove(lvp);
            result.RemovedViewpointsFromRemote++;
          }
        }
      }
    }

    private static void MergeComments(
      Markup localIssue,
      Markup remoteIssue,
      BcfBaseSnapshot.TopicSnapshot baseTopic,
      BcfMergeResult result)
    {
      if (localIssue.Comment == null)
        localIssue.Comment = new ObservableCollection<Comment>();

      var localByGuid = new Dictionary<string, Comment>(StringComparer.OrdinalIgnoreCase);
      foreach (Comment c in localIssue.Comment)
      {
        if (c != null && !string.IsNullOrWhiteSpace(c.Guid) && !localByGuid.ContainsKey(c.Guid))
          localByGuid[c.Guid] = c;
      }

      bool addedAny = false;
      foreach (Comment rc in remoteIssue.Comment ?? Enumerable.Empty<Comment>())
      {
        if (rc == null || string.IsNullOrWhiteSpace(rc.Guid))
          continue;

        if (!localByGuid.TryGetValue(rc.Guid, out Comment lc))
        {
          if (baseTopic == null || !baseTopic.Comments.ContainsKey(rc.Guid))
          {
            localIssue.Comment.Add(CloneComment(rc));
            localByGuid[rc.Guid] = rc;
            result.AddedCommentsFromRemote++;
            addedAny = true;
          }
          continue;
        }

        // Комментарий есть в обеих копиях: обновляем, если изменился в Remote (и новее/не менялся локально)
        BcfBaseSnapshot.CommentSnapshot baseC = null;
        baseTopic?.Comments.TryGetValue(rc.Guid, out baseC);

        string localText = BcfBaseSnapshot.Norm(lc.Comment1);
        string remoteText = BcfBaseSnapshot.Norm(rc.Comment1);
        string baseText = baseC?.CommentText ?? string.Empty;

        bool localChanged = baseC == null
          ? false
          : (!string.Equals(localText, baseText, StringComparison.Ordinal) || lc.IsDeleted != baseC.IsDeleted);
        bool remoteChanged = baseC == null
          ? (!string.Equals(localText, remoteText, StringComparison.Ordinal) || lc.IsDeleted != rc.IsDeleted)
          : (!string.Equals(remoteText, baseText, StringComparison.Ordinal) || rc.IsDeleted != baseC.IsDeleted);

        if (remoteChanged && (!localChanged || (rc.ModifiedDateSpecified && (!lc.ModifiedDateSpecified || rc.ModifiedDate > lc.ModifiedDate))))
        {
          lc.Comment1 = rc.Comment1;
          lc.Status = rc.Status;
          lc.VerbalStatus = rc.VerbalStatus;
          lc.ModifiedDate = rc.ModifiedDate;
          lc.ModifiedDateSpecified = rc.ModifiedDateSpecified;
          lc.ModifiedAuthor = rc.ModifiedAuthor;
          result.UpdatedCommentsFromRemote++;
        }
      }

      if (addedAny && localIssue.Comment.Count > 1)
      {
        List<Comment> sorted = localIssue.Comment.OrderBy(c => c.Date).ToList();
        localIssue.Comment.Clear();
        foreach (Comment c in sorted)
          localIssue.Comment.Add(c);
      }
    }

    private static void MergeReportCustomFields(
      BcfFile local,
      BcfFile remote,
      BcfBaseSnapshot basis,
      BcfMergeResult result)
    {
      if (remote.ReportLevelCustomFields == null || remote.ReportLevelCustomFields.Count == 0)
        return;

      var localById = new Dictionary<string, CustomFieldValue>(StringComparer.OrdinalIgnoreCase);
      foreach (CustomFieldValue f in local.ReportLevelCustomFields)
      {
        if (f != null && !string.IsNullOrWhiteSpace(f.Id) && !localById.ContainsKey(f.Id))
          localById[f.Id] = f;
      }

      foreach (CustomFieldValue rf in remote.ReportLevelCustomFields)
      {
        if (rf == null || string.IsNullOrWhiteSpace(rf.Id))
          continue;

        basis.ReportCustomFields.TryGetValue(rf.Id, out string baseVal);
        baseVal = baseVal ?? string.Empty;
        string remoteVal = BcfBaseSnapshot.Norm(rf.Value);

        if (!localById.TryGetValue(rf.Id, out CustomFieldValue lf))
        {
          if (!basis.ReportCustomFields.ContainsKey(rf.Id))
          {
            local.ReportLevelCustomFields.Add(new CustomFieldValue
            {
              Id = rf.Id,
              Name = rf.Name,
              Section = rf.Section,
              Value = rf.Value
            });
            local.HasCustomFields = true;
            result.UpdatedCustomFieldsFromRemote++;
          }
          continue;
        }

        string localVal = BcfBaseSnapshot.Norm(lf.Value);
        if (!string.Equals(localVal, remoteVal, StringComparison.Ordinal)
            && string.Equals(localVal, baseVal, StringComparison.Ordinal))
        {
          lf.Value = rf.Value;
          result.UpdatedCustomFieldsFromRemote++;
        }
      }
    }

    private static void ImportRemoteIssue(BcfFile local, BcfFile remote, Markup remoteIssue)
    {
      string guid = remoteIssue.Topic.Guid;
      string srcDir = Path.Combine(remote.TempPath, guid);
      string dstDir = Path.Combine(local.TempPath, guid);

      if (Directory.Exists(srcDir))
      {
        Directory.CreateDirectory(dstDir);
        foreach (string file in Directory.GetFiles(srcDir))
        {
          string dest = Path.Combine(dstDir, Path.GetFileName(file));
          File.Copy(file, dest, overwrite: true);
        }
      }

      if (remoteIssue.Viewpoints != null)
      {
        foreach (ViewPoint vp in remoteIssue.Viewpoints)
        {
          if (vp != null && !string.IsNullOrWhiteSpace(vp.Snapshot))
            vp.SnapshotPath = Path.Combine(dstDir, vp.Snapshot);
        }
      }

      remoteIssue.RegisterEvents();
      BcfIssueHelper.SyncLabelsFromTopic(remoteIssue.Topic);
      local.Issues.Add(remoteIssue);
    }

    private static void CopyViewpointFiles(string srcDir, string dstDir, ViewPoint vp)
    {
      if (!string.IsNullOrWhiteSpace(vp.Viewpoint))
      {
        string srcBcfv = Path.Combine(srcDir, vp.Viewpoint);
        string dstBcfv = Path.Combine(dstDir, vp.Viewpoint);
        if (File.Exists(srcBcfv))
          File.Copy(srcBcfv, dstBcfv, overwrite: true);

        string srcSidecar = SheetCameraStore.SidecarPathForViewpoint(srcBcfv);
        string dstSidecar = SheetCameraStore.SidecarPathForViewpoint(dstBcfv);
        if (!string.IsNullOrEmpty(srcSidecar) && File.Exists(srcSidecar))
          File.Copy(srcSidecar, dstSidecar, overwrite: true);
      }

      if (!string.IsNullOrWhiteSpace(vp.Snapshot))
      {
        string srcSnap = Path.Combine(srcDir, vp.Snapshot);
        string dstSnap = Path.Combine(dstDir, vp.Snapshot);
        if (File.Exists(srcSnap))
          File.Copy(srcSnap, dstSnap, overwrite: true);
        vp.SnapshotPath = dstSnap;
      }
    }

    private static Comment CloneComment(Comment src)
    {
      return new Comment
      {
        Guid = src.Guid,
        Author = src.Author,
        Date = src.Date,
        ModifiedDate = src.ModifiedDate,
        ModifiedDateSpecified = src.ModifiedDateSpecified,
        ModifiedAuthor = src.ModifiedAuthor,
        Status = src.Status,
        VerbalStatus = src.VerbalStatus,
        Comment1 = src.Comment1,
        Viewpoint = src.Viewpoint != null ? new CommentViewpoint { Guid = src.Viewpoint.Guid } : null
      };
    }
  }
}
