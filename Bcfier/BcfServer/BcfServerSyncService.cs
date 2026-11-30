using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
namespace Bcfier.BcfServer
{
  /// <summary>Push/pull через BCF-API 3.0 (CRUD + инкрементальный merge events).</summary>
  public static class BcfServerSyncService
  {
    private static readonly JsonSerializerSettings Snake = new JsonSerializerSettings
    {
      ContractResolver = new DefaultContractResolver
      {
        NamingStrategy = new SnakeCaseNamingStrategy()
      },
      NullValueHandling = NullValueHandling.Ignore
    };
    public static async Task SyncAsync(BcfFile bcf, bool interactive)
    {
      if (bcf == null || !bcf.IsFromServer || bcf.ServerBcfFileId == null)
        return;
      BcfServerSettings settings = BcfServerSettingsStore.Load();
      if (!settings.HasConnection)
        throw new InvalidOperationException(Loc.Get("BcfServerNotConfigured"));
      if (!bcf.HasBeenSaved)
        MarkFileDirty(bcf);

      EnsureDirtyTopicsHaveTitles(bcf);

      string projectId = bcf.ServerBcfFileId.Value.ToString("D");
      using var client = new BcfServerClient(settings.BaseUrl);
      await client.LoginAsync(settings.Login, settings.Password).ConfigureAwait(true);
      HashSet<string> pushedTopicGuids = await PushAsync(client, bcf, projectId, interactive).ConfigureAwait(true);
      await PullAsync(client, bcf, projectId, pushedTopicGuids).ConfigureAwait(true);
      bcf.HasBeenSaved = true;
    }

    /// <summary>Не отправлять в БД dirty topics без заголовка (сервер вернёт 400 / затрёт title).</summary>
    private static void EnsureDirtyTopicsHaveTitles(BcfFile bcf)
    {
      List<string> empty = (bcf.Issues ?? Enumerable.Empty<Markup>())
        .Where(i => i?.Topic != null && i.IsServerDirty && string.IsNullOrWhiteSpace(i.Topic.Title))
        .Select(i => string.IsNullOrWhiteSpace(i.Topic.Guid) ? "?" : i.Topic.Guid)
        .ToList();
      if (empty.Count == 0)
        return;
      throw new InvalidOperationException(
        Loc.Format("BcfServerTopicTitleRequired", string.Join(", ", empty)));
    }

    public static async Task<HashSet<string>> PushAsync(
      BcfServerClient client,
      BcfFile bcf,
      string projectId,
      bool interactive)
    {
      var pushedTopicGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach ((string topicGuid, string commentGuid) in bcf.PendingServerCommentDeletes.ToList())
      {
        try { await client.DeleteCommentAsync(projectId, topicGuid, commentGuid).ConfigureAwait(true); }
        catch { /* already gone */ }
        bcf.PendingServerCommentDeletes.Remove((topicGuid, commentGuid));
        if (!string.IsNullOrWhiteSpace(topicGuid))
          pushedTopicGuids.Add(topicGuid);
      }
      foreach (string topicGuid in bcf.PendingServerTopicDeletes.ToList())
      {
        try { await client.DeleteTopicAsync(projectId, topicGuid).ConfigureAwait(true); }
        catch { /* already gone */ }
        bcf.PendingServerTopicDeletes.Remove(topicGuid);
        if (!string.IsNullOrWhiteSpace(topicGuid))
          pushedTopicGuids.Add(topicGuid);
      }
      foreach (Markup issue in (bcf.Issues ?? Enumerable.Empty<Markup>()).ToList())
      {
        if (issue?.Topic == null || string.IsNullOrWhiteSpace(issue.Topic.Guid))
          continue;
        BcfIssueHelper.SyncLabelsToTopic(issue.Topic);
        string topicGuid = issue.Topic.Guid;
        if (issue.IsServerDirty)
        {
          var body = new
          {
            guid = topicGuid,
            title = issue.Topic.Title ?? string.Empty,
            topic_type = issue.Topic.TopicType,
            topic_status = issue.Topic.TopicStatus,
            priority = issue.Topic.Priority,
            stage = issue.Topic.Stage,
            description = issue.Topic.Description,
            assigned_to = issue.Topic.AssignedTo,
            due_date = issue.Topic.DueDateSpecified ? (DateTimeOffset?)new DateTimeOffset(issue.Topic.DueDate) : null,
            labels = issue.Topic.Labels?.ToList() ?? new List<string>(),
            reference_links = issue.Topic.ReferenceLink?.ToList() ?? new List<string>(),
            index = issue.Topic.IndexSpecified ? (int?)issue.Topic.Index : null
          };
          try
          {
            await client.UpdateTopicAsync(projectId, topicGuid, body).ConfigureAwait(true);
            issue.IsServerDirty = false;
            pushedTopicGuids.Add(topicGuid);
          }
          catch (BcfServerConflictException)
          {
            throw;
          }
          catch (BcfServerNotFoundException)
          {
            try
            {
              await client.CreateTopicAsync(projectId, body).ConfigureAwait(true);
              issue.IsServerDirty = false;
              pushedTopicGuids.Add(topicGuid);
            }
            catch (Exception ex)
            {
              if (interactive)
              {
                ExceptionUi.Show(
                  Loc.Format("BcfServerSyncError", ex.Message) + "\n\n" + ExceptionUi.Format(ex),
                  Loc.Error);
              }
              throw;
            }
          }
        }

        // Viewpoints до comments: иначе Create comment с viewpoint_guid → 400.
        if (issue.Viewpoints != null)
        {
          foreach (ViewPoint vp in issue.Viewpoints.ToList())
          {
            if (vp == null || string.IsNullOrWhiteSpace(vp.Guid) || !vp.IsServerDirty)
              continue;
            JObject jo = BuildViewpointBody(vp);
            try
            {
              await client.CreateViewpointAsync(projectId, topicGuid, jo).ConfigureAwait(true);
              vp.IsServerDirty = false;
            }
            catch
            {
              try
              {
                await client.DeleteViewpointAsync(projectId, topicGuid, vp.Guid).ConfigureAwait(true);
                await client.CreateViewpointAsync(projectId, topicGuid, jo).ConfigureAwait(true);
              }
              catch
              {
                continue;
              }
              vp.IsServerDirty = false;
            }
          }
        }

        if (issue.Comment != null)
        {
          foreach (Comment comment in issue.Comment.ToList())
          {
            if (comment == null || comment.IsDeleted || string.IsNullOrWhiteSpace(comment.Guid))
              continue;
            if (!comment.IsServerDirty)
              continue;
            var cBody = new
            {
              guid = comment.Guid,
              comment = comment.Comment1,
              viewpoint_guid = comment.Viewpoint?.Guid
            };
            try
            {
              await client.UpdateCommentAsync(projectId, topicGuid, comment.Guid, cBody).ConfigureAwait(true);
            }
            catch
            {
              await client.CreateCommentAsync(projectId, topicGuid, cBody).ConfigureAwait(true);
            }
            comment.IsServerDirty = false;
          }
        }
      }
      return pushedTopicGuids;
    }
    public static Task PullAsync(BcfServerClient client, BcfFile bcf, string projectId)
      => PullAsync(client, bcf, projectId, null);

    public static Task PullAsync(
      BcfServerClient client,
      BcfFile bcf,
      string projectId,
      ISet<string> justPushedTopicGuids)
      => BcfServerMerge.PullIncrementalAsync(client, bcf, projectId, justPushedTopicGuids);

    public static void MarkFileDirty(BcfFile bcf)
    {
      if (bcf == null || !bcf.IsFromServer)
        return;
      foreach (Markup issue in bcf.Issues ?? Enumerable.Empty<Markup>())
      {
        issue.IsServerDirty = true;
        if (issue.Comment != null)
        {
          foreach (Comment comment in issue.Comment)
          {
            if (comment != null && !comment.IsDeleted)
              comment.IsServerDirty = true;
          }
        }
        if (issue.Viewpoints == null)
          continue;
        foreach (ViewPoint vp in issue.Viewpoints)
        {
          if (vp != null)
            vp.IsServerDirty = true;
        }
      }
    }
    internal static JObject BuildViewpointBody(ViewPoint vp)
    {
      var jo = new JObject { ["guid"] = vp.Guid };
      if (vp.IndexSpecified)
        jo["index"] = vp.Index;
      VisualizationInfo vis = vp.VisInfo;
      if (vis != null)
      {
        if (vis.PerspectiveCamera != null)
          jo["perspective_camera"] = JObject.FromObject(vis.PerspectiveCamera, JsonSerializer.Create(Snake));
        if (vis.OrthogonalCamera != null)
          jo["orthogonal_camera"] = JObject.FromObject(vis.OrthogonalCamera, JsonSerializer.Create(Snake));
        if (vis.Lines != null && vis.Lines.Length > 0)
          jo["lines"] = JArray.FromObject(vis.Lines, JsonSerializer.Create(Snake));
        if (vis.ClippingPlanes != null && vis.ClippingPlanes.Length > 0)
          jo["clipping_planes"] = JArray.FromObject(vis.ClippingPlanes, JsonSerializer.Create(Snake));
        if (vis.Components != null)
        {
          var components = new JObject();
          if (vis.Components.ViewSetupHints != null)
            components["view_setup_hints"] = JObject.FromObject(vis.Components.ViewSetupHints, JsonSerializer.Create(Snake));
          if (vis.Components.Selection != null && vis.Components.Selection.Length > 0)
            components["selection"] = JArray.FromObject(vis.Components.Selection, JsonSerializer.Create(Snake));
          if (vis.Components.Visibility != null)
            components["visibility"] = JObject.FromObject(vis.Components.Visibility, JsonSerializer.Create(Snake));
          if (vis.Components.Coloring != null && vis.Components.Coloring.Length > 0)
            components["coloring"] = JArray.FromObject(vis.Components.Coloring, JsonSerializer.Create(Snake));
          if (components.HasValues)
            jo["components"] = components;
        }
      }
      if (jo["perspective_camera"] == null && jo["orthogonal_camera"] == null)
      {
        jo["perspective_camera"] = JObject.FromObject(new
        {
          camera_view_point = new { x = 0, y = 0, z = 0 },
          camera_direction = new { x = 0, y = 0, z = -1 },
          camera_up_vector = new { x = 0, y = 1, z = 0 },
          field_of_view = 60
        });
      }
      TryAttachSnapshot(jo, vp);
      return jo;
    }
    private static void TryAttachSnapshot(JObject jo, ViewPoint vp)
    {
      string path = vp?.SnapshotPath;
      if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        return;
      try
      {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes == null || bytes.Length == 0)
          return;
        string type = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                      || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
          ? "jpg"
          : "png";
        jo["snapshot"] = new JObject
        {
          ["snapshot_type"] = type,
          ["snapshot_data"] = Convert.ToBase64String(bytes)
        };
      }
      catch
      {
        // snapshot optional
      }
    }
  }
}
