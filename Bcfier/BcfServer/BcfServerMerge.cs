using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Bcfier.BcfServer
{
  /// <summary>Инкрементальный merge remote events в локальный BcfFile.</summary>
  internal static class BcfServerMerge
  {
    private const int FullReloadEventThreshold = 200;

    private static readonly JsonSerializerSettings Snake = new JsonSerializerSettings
    {
      ContractResolver = new DefaultContractResolver
      {
        NamingStrategy = new SnakeCaseNamingStrategy()
      },
      NullValueHandling = NullValueHandling.Ignore
    };

    private static readonly JsonSerializer SnakeSerializer = JsonSerializer.Create(Snake);

    public static async Task PullIncrementalAsync(
      BcfServerClient client,
      BcfFile bcf,
      string projectId,
      ISet<string> justPushedTopicGuids)
    {
      DateTimeOffset since = bcf.ServerEventsWatermark;

      IReadOnlyList<BcfServerClient.BcfApiTopicEvent> topicEvents =
        await client.GetTopicEventsAsync(projectId, since).ConfigureAwait(true);
      IReadOnlyList<BcfServerClient.BcfApiCommentEvent> commentEvents =
        await client.GetCommentEventsAsync(projectId, since).ConfigureAwait(true);
      IReadOnlyList<BcfServerClient.BcfApiViewpointEvent> viewpointEvents =
        await client.GetViewpointEventsAsync(projectId, since).ConfigureAwait(true);

      topicEvents = topicEvents ?? Array.Empty<BcfServerClient.BcfApiTopicEvent>();
      commentEvents = commentEvents ?? Array.Empty<BcfServerClient.BcfApiCommentEvent>();
      viewpointEvents = viewpointEvents ?? Array.Empty<BcfServerClient.BcfApiViewpointEvent>();

      int total = topicEvents.Count + commentEvents.Count + viewpointEvents.Count;
      if (total == 0)
      {
        bcf.ServerEventsWatermark = DateTimeOffset.UtcNow;
        return;
      }

      if (total > FullReloadEventThreshold)
      {
        await FullReloadAsync(client, bcf, projectId).ConfigureAwait(true);
        return;
      }

      var timeline = new List<(DateTimeOffset Date, string Kind, object Event)>(total);
      foreach (var e in topicEvents)
      {
        if (e != null)
          timeline.Add((e.Date, "topic", e));
      }
      foreach (var e in commentEvents)
      {
        if (e != null)
          timeline.Add((e.Date, "comment", e));
      }
      foreach (var e in viewpointEvents)
      {
        if (e != null)
          timeline.Add((e.Date, "viewpoint", e));
      }

      timeline.Sort((a, b) => a.Date.CompareTo(b.Date));

      bool needFallbackReload = false;
      foreach ((DateTimeOffset _, string kind, object ev) in timeline)
      {
        try
        {
          if (kind == "topic")
          {
            var topicEv = (BcfServerClient.BcfApiTopicEvent)ev;
            // свои только что запушенные topic events — no-op
            if (justPushedTopicGuids != null
                && !string.IsNullOrWhiteSpace(topicEv.TopicGuid)
                && justPushedTopicGuids.Contains(topicEv.TopicGuid))
              continue;

            if (!await ApplyTopicEventAsync(client, bcf, projectId, topicEv).ConfigureAwait(true))
              needFallbackReload = true;
          }
          else if (kind == "comment")
          {
            await ApplyCommentEventAsync(client, bcf, projectId, (BcfServerClient.BcfApiCommentEvent)ev)
              .ConfigureAwait(true);
          }
          else
          {
            await ApplyViewpointEventAsync(client, bcf, projectId, (BcfServerClient.BcfApiViewpointEvent)ev)
              .ConfigureAwait(true);
          }
        }
        catch
        {
          // одно событие не должно ронять весь sync
        }
      }

      if (needFallbackReload)
      {
        await FullReloadAsync(client, bcf, projectId).ConfigureAwait(true);
        return;
      }

      DateTimeOffset maxDate = timeline.Max(t => t.Date);
      bcf.ServerEventsWatermark = maxDate > DateTimeOffset.UtcNow ? maxDate : DateTimeOffset.UtcNow;
      bcf.RefreshReportMetadata();
    }

    private static async Task FullReloadAsync(
      BcfServerClient client,
      BcfFile bcf,
      string projectId)
    {
      // Не затирать незапушенные локальные правки.
      if (bcf.Issues.Any(i => i.IsServerDirty
                              || (i.Comment != null && i.Comment.Any(c => c != null && c.IsServerDirty))
                              || (i.Viewpoints != null && i.Viewpoints.Any(v => v != null && v.IsServerDirty))))
      {
        bcf.ServerEventsWatermark = DateTimeOffset.UtcNow;
        return;
      }

      BcfFile reloaded = await BcfServerLoader
        .OpenFromServerAsync(client, projectId, bcf.Filename)
        .ConfigureAwait(true);
      string oldTemp = bcf.TempPath;
      bcf.TempPath = reloaded.TempPath;
      bcf.Issues.Clear();
      foreach (Markup issue in reloaded.Issues.ToList())
        bcf.Issues.Add(issue);
      bcf.ServerEventsWatermark = DateTimeOffset.UtcNow;
      try { Data.Utils.Utils.DeleteDirectory(oldTemp); } catch { /* ignore */ }
      bcf.RefreshReportMetadata();
    }

    private static async Task<bool> ApplyTopicEventAsync(
      BcfServerClient client,
      BcfFile bcf,
      string projectId,
      BcfServerClient.BcfApiTopicEvent ev)
    {
      string topicGuid = ev.TopicGuid;
      if (string.IsNullOrWhiteSpace(topicGuid))
        return true;

      string op = PrimaryAction(ev.Actions);
      Markup local = FindIssue(bcf, topicGuid);

      if (IsDelete(op))
      {
        if (local == null)
          return true;
        if (local.IsServerDirty || bcf.PendingServerTopicDeletes.Contains(topicGuid))
          return true;
        bcf.Issues.Remove(local);
        return true;
      }

      if (local != null && local.IsServerDirty)
        return true;

      BcfServerClient.BcfApiTopic dto = await client.GetTopicAsync(projectId, topicGuid).ConfigureAwait(true);
      if (dto == null)
      {
        // create без topic на сервере — fallback
        return !IsCreate(op);
      }

      if (local == null)
      {
        local = new Markup
        {
          Topic = new Topic { Guid = topicGuid },
          Comment = new ObservableCollection<Comment>(),
          Viewpoints = new ObservableCollection<ViewPoint>()
        };
        bcf.Issues.Add(local);
        try { Directory.CreateDirectory(Path.Combine(bcf.TempPath, topicGuid)); } catch { /* ignore */ }
      }

      ApplyTopicDto(local.Topic, dto);
      local.IsServerDirty = false;
      BcfIssueHelper.SyncLabelsFromTopic(local.Topic);
      return true;
    }

    private static async Task ApplyCommentEventAsync(
      BcfServerClient client,
      BcfFile bcf,
      string projectId,
      BcfServerClient.BcfApiCommentEvent ev)
    {
      string commentGuid = ev.CommentGuid;
      if (string.IsNullOrWhiteSpace(commentGuid))
        return;

      string op = PrimaryAction(ev.Actions);
      string topicGuid = ev.TopicGuid
                         ?? TryTopicGuidFromPayload(PrimaryActionValue(ev.Actions));

      if (IsDelete(op))
      {
        if (string.IsNullOrWhiteSpace(topicGuid))
        {
          // ищем по всем issues
          foreach (Markup issue in bcf.Issues ?? Enumerable.Empty<Markup>())
          {
            Comment found = FindComment(issue, commentGuid);
            if (found == null)
              continue;
            if (found.IsServerDirty
                || bcf.PendingServerCommentDeletes.Contains((issue.Topic?.Guid, commentGuid)))
              return;
            issue.Comment?.Remove(found);
            return;
          }
          return;
        }

        Markup issueDel = FindIssue(bcf, topicGuid);
        if (issueDel == null)
          return;
        Comment localDel = FindComment(issueDel, commentGuid);
        if (localDel == null)
          return;
        if (localDel.IsServerDirty
            || bcf.PendingServerCommentDeletes.Contains((topicGuid, commentGuid)))
          return;
        issueDel.Comment?.Remove(localDel);
        return;
      }

      if (string.IsNullOrWhiteSpace(topicGuid))
        return;

      Markup issueUp = FindIssue(bcf, topicGuid);
      if (issueUp == null)
        return;

      Comment local = FindComment(issueUp, commentGuid);
      if (local != null && local.IsServerDirty)
        return;
      if (bcf.PendingServerCommentDeletes.Contains((topicGuid, commentGuid)))
        return;

      BcfServerClient.BcfApiComment dto =
        TryCommentFromPayload(PrimaryActionValue(ev.Actions))
        ?? await client.GetCommentAsync(projectId, topicGuid, commentGuid).ConfigureAwait(true);
      if (dto == null)
        return;

      if (local == null)
      {
        local = new Comment { Guid = commentGuid };
        if (issueUp.Comment == null)
          issueUp.Comment = new ObservableCollection<Comment>();
        issueUp.Comment.Add(local);
      }

      ApplyCommentDto(local, dto);
      local.IsServerDirty = false;
    }

    private static async Task ApplyViewpointEventAsync(
      BcfServerClient client,
      BcfFile bcf,
      string projectId,
      BcfServerClient.BcfApiViewpointEvent ev)
    {
      string vpGuid = ev.ViewpointGuid;
      if (string.IsNullOrWhiteSpace(vpGuid))
        return;

      string op = PrimaryAction(ev.Actions);
      string topicGuid = ev.TopicGuid
                         ?? TryTopicGuidFromPayload(PrimaryActionValue(ev.Actions));

      if (IsDelete(op))
      {
        if (string.IsNullOrWhiteSpace(topicGuid))
        {
          foreach (Markup issue in bcf.Issues ?? Enumerable.Empty<Markup>())
          {
            ViewPoint found = FindViewpoint(issue, vpGuid);
            if (found == null)
              continue;
            if (found.IsServerDirty)
              return;
            issue.Viewpoints?.Remove(found);
            return;
          }
          return;
        }

        Markup issueDel = FindIssue(bcf, topicGuid);
        ViewPoint localDel = FindViewpoint(issueDel, vpGuid);
        if (localDel == null)
          return;
        if (localDel.IsServerDirty)
          return;
        issueDel.Viewpoints?.Remove(localDel);
        return;
      }

      if (string.IsNullOrWhiteSpace(topicGuid))
        return;

      Markup issueUp = FindIssue(bcf, topicGuid);
      if (issueUp == null)
        return;

      ViewPoint local = FindViewpoint(issueUp, vpGuid);
      if (local != null && local.IsServerDirty)
        return;

      BcfServerClient.BcfApiViewpoint dto =
        await client.GetViewpointAsync(projectId, topicGuid, vpGuid).ConfigureAwait(true);
      if (dto == null)
        return;

      if (local == null)
      {
        local = new ViewPoint(false) { Guid = vpGuid };
        if (issueUp.Viewpoints == null)
          issueUp.Viewpoints = new ObservableCollection<ViewPoint>();
        issueUp.Viewpoints.Add(local);
      }

      if (dto.Index != null)
      {
        local.Index = dto.Index.Value;
        local.IndexSpecified = true;
      }

      local.VisInfo = ToVisualizationInfo(dto);
      await ApplySnapshotAsync(client, bcf, projectId, topicGuid, local).ConfigureAwait(true);
      local.IsServerDirty = false;
    }

    internal static VisualizationInfo ToVisualizationInfo(BcfServerClient.BcfApiViewpoint dto)
    {
      var vis = new VisualizationInfo();
      if (dto == null)
        return vis;

      if (!string.IsNullOrWhiteSpace(dto.Guid))
        vis.Guid = dto.Guid;

      if (dto.PerspectiveCamera != null)
      {
        try { vis.PerspectiveCamera = dto.PerspectiveCamera.ToObject<PerspectiveCamera>(SnakeSerializer); }
        catch { /* ignore */ }
      }
      if (dto.OrthogonalCamera != null)
      {
        try { vis.OrthogonalCamera = dto.OrthogonalCamera.ToObject<OrthogonalCamera>(SnakeSerializer); }
        catch { /* ignore */ }
      }
      if (dto.Lines != null && dto.Lines.Count > 0)
      {
        try { vis.Lines = dto.Lines.ToObject<Line[]>(SnakeSerializer); }
        catch { /* ignore */ }
      }
      if (dto.ClippingPlanes != null && dto.ClippingPlanes.Count > 0)
      {
        try { vis.ClippingPlanes = dto.ClippingPlanes.ToObject<ClippingPlane[]>(SnakeSerializer); }
        catch { /* ignore */ }
      }

      if (dto.Components != null)
      {
        var components = new Components();
        try
        {
          JToken selection = dto.Components["selection"] ?? dto.Components["Selection"];
          if (selection != null)
            components.Selection = selection.ToObject<Component[]>(SnakeSerializer);

          JToken visibility = dto.Components["visibility"] ?? dto.Components["Visibility"];
          if (visibility != null)
            components.Visibility = visibility.ToObject<ComponentVisibility>(SnakeSerializer);

          JToken coloring = dto.Components["coloring"] ?? dto.Components["Coloring"];
          if (coloring != null)
            components.Coloring = coloring.ToObject<ComponentColoringColor[]>(SnakeSerializer);

          JToken hints = dto.Components["view_setup_hints"] ?? dto.Components["ViewSetupHints"];
          if (hints != null)
            components.ViewSetupHints = hints.ToObject<ViewSetupHints>(SnakeSerializer);
        }
        catch
        {
          // partial ok
        }
        vis.Components = components;
      }

      return vis;
    }

    private static async Task ApplySnapshotAsync(
      BcfServerClient client,
      BcfFile bcf,
      string projectId,
      string topicGuid,
      ViewPoint vp)
    {
      try
      {
        byte[] snap = await client.DownloadViewpointSnapshotAsync(projectId, topicGuid, vp.Guid)
          .ConfigureAwait(true);
        if (snap == null || snap.Length == 0)
          return;
        string topicDir = Path.Combine(bcf.TempPath, topicGuid);
        Directory.CreateDirectory(topicDir);
        string snapPath = Path.Combine(topicDir, vp.Snapshot);
        File.WriteAllBytes(snapPath, snap);
        vp.SnapshotPath = null;
        vp.SnapshotPath = snapPath;
      }
      catch
      {
        // snapshot optional
      }
    }

    private static void ApplyTopicDto(Topic topic, BcfServerClient.BcfApiTopic dto)
    {
      if (topic == null || dto == null)
        return;
      topic.Guid = dto.Guid ?? topic.Guid;
      topic.Title = dto.Title;
      topic.TopicType = dto.TopicType;
      topic.TopicStatus = dto.TopicStatus;
      topic.Priority = dto.Priority;
      topic.Stage = dto.Stage;
      topic.Description = dto.Description;
      topic.AssignedTo = dto.AssignedTo;
      if (!string.IsNullOrWhiteSpace(dto.CreationAuthor))
        topic.CreationAuthor = dto.CreationAuthor;
      if (dto.CreationDate != default)
        topic.CreationDate = dto.CreationDate.LocalDateTime;
      topic.Labels = dto.Labels?.ToArray();
      topic.ReferenceLink = dto.ReferenceLinks?.ToArray();
      if (dto.DueDate != null)
      {
        topic.DueDate = dto.DueDate.Value.LocalDateTime;
        topic.DueDateSpecified = true;
      }
      else
      {
        topic.DueDateSpecified = false;
      }
      if (dto.Index != null)
      {
        topic.Index = dto.Index.Value;
        topic.IndexSpecified = true;
      }
    }

    private static void ApplyCommentDto(Comment comment, BcfServerClient.BcfApiComment dto)
    {
      comment.Guid = dto.Guid ?? comment.Guid;
      comment.Comment1 = dto.Comment;
      comment.Author = dto.Author;
      comment.Date = dto.Date.LocalDateTime;
      if (!string.IsNullOrWhiteSpace(dto.ViewpointGuid))
        comment.Viewpoint = new CommentViewpoint { Guid = dto.ViewpointGuid };
      else
        comment.Viewpoint = null;
    }

    private static Markup FindIssue(BcfFile bcf, string topicGuid) =>
      bcf?.Issues?.FirstOrDefault(i =>
        i?.Topic != null
        && string.Equals(i.Topic.Guid, topicGuid, StringComparison.OrdinalIgnoreCase));

    private static Comment FindComment(Markup issue, string commentGuid) =>
      issue?.Comment?.FirstOrDefault(c =>
        c != null && string.Equals(c.Guid, commentGuid, StringComparison.OrdinalIgnoreCase));

    private static ViewPoint FindViewpoint(Markup issue, string vpGuid) =>
      issue?.Viewpoints?.FirstOrDefault(v =>
        v != null && string.Equals(v.Guid, vpGuid, StringComparison.OrdinalIgnoreCase));

    private static string PrimaryAction(IList<BcfServerClient.BcfApiEventAction> actions) =>
      actions?.FirstOrDefault()?.Type ?? string.Empty;

    private static string PrimaryActionValue(IList<BcfServerClient.BcfApiEventAction> actions) =>
      actions?.FirstOrDefault()?.Value;

    private static bool IsCreate(string op) =>
      string.Equals(op, "create", StringComparison.OrdinalIgnoreCase);

    private static bool IsDelete(string op) =>
      string.Equals(op, "delete", StringComparison.OrdinalIgnoreCase);

    private static string TryTopicGuidFromPayload(string payload)
    {
      if (string.IsNullOrWhiteSpace(payload))
        return null;
      try
      {
        JObject jo = JObject.Parse(payload);
        return (string)(jo["topic_guid"] ?? jo["TopicGuid"]);
      }
      catch
      {
        return null;
      }
    }

    private static BcfServerClient.BcfApiComment TryCommentFromPayload(string payload)
    {
      if (string.IsNullOrWhiteSpace(payload))
        return null;
      try
      {
        return JsonConvert.DeserializeObject<BcfServerClient.BcfApiComment>(payload, Snake);
      }
      catch
      {
        return null;
      }
    }
  }
}
