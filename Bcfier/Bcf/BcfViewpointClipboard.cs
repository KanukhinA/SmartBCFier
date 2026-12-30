using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Xml;
using System.Xml.Serialization;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.Bcf
{
  /// <summary>
  /// Буфер обмена для переноса/копирования точек обзора (камера, Selection, ClippingPlanes,
  /// SheetCamera, снимок и связанные комментарии) между замечаниями, вкладками и окнами Smart BCFier.
  /// </summary>
  public static class BcfViewpointClipboard
  {
    public const string ClipboardFormat = "SmartBcfier.ViewpointPayload.v1";

    private static readonly Lazy<XmlSerializer> PayloadSerializer =
      new Lazy<XmlSerializer>(() => new XmlSerializer(typeof(ViewpointClipboardPayload)));

    private static readonly Lazy<XmlSerializer> VisInfoSerializer =
      new Lazy<XmlSerializer>(() => new XmlSerializer(typeof(VisualizationInfo)));

    private static readonly Lazy<XmlSerializer> SheetCameraSerializer =
      new Lazy<XmlSerializer>(() => new XmlSerializer(typeof(SheetCamera)));

    /// <summary>
    /// Проверяет, есть ли в буфере обмена скопированная точка обзора Smart BCFier.
    /// </summary>
    public static bool HasViewpoint()
    {
      try
      {
        return Clipboard.ContainsData(ClipboardFormat);
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Копирует точку обзора (вместе со снимком и связанными комментариями) в буфер обмена.
    /// </summary>
    public static bool Copy(Markup sourceIssue, ViewPoint sourceViewpoint)
    {
      if (sourceViewpoint == null)
        return false;

      var payload = new ViewpointClipboardPayload();

      if (sourceViewpoint.VisInfo != null)
      {
        payload.BcfvXml = SerializeToXml(VisInfoSerializer.Value, sourceViewpoint.VisInfo);
        if (sourceViewpoint.VisInfo.SheetCamera != null)
          payload.SheetCameraXml = SerializeToXml(SheetCameraSerializer.Value, sourceViewpoint.VisInfo.SheetCamera);
      }

      if (!string.IsNullOrWhiteSpace(sourceViewpoint.SnapshotPath) && File.Exists(sourceViewpoint.SnapshotPath))
      {
        payload.SnapshotBytes = File.ReadAllBytes(sourceViewpoint.SnapshotPath);
        string ext = Path.GetExtension(sourceViewpoint.SnapshotPath);
        payload.SnapshotExtension = string.IsNullOrWhiteSpace(ext) ? ".png" : ext;
      }

      if (sourceIssue?.Comment != null && !string.IsNullOrWhiteSpace(sourceViewpoint.Guid))
      {
        foreach (Comment c in sourceIssue.Comment)
        {
          if (c == null || c.IsDeleted)
            continue;
          if (c.Viewpoint == null
              || !string.Equals(c.Viewpoint.Guid, sourceViewpoint.Guid, StringComparison.OrdinalIgnoreCase))
            continue;

          payload.Comments.Add(new ClipboardComment
          {
            Author = c.Author,
            Date = c.Date,
            ModifiedDate = c.ModifiedDate,
            ModifiedDateSpecified = c.ModifiedDateSpecified,
            ModifiedAuthor = c.ModifiedAuthor,
            Status = c.Status,
            VerbalStatus = c.VerbalStatus,
            CommentText = c.Comment1
          });
        }
      }

      string xml = SerializeToXml(PayloadSerializer.Value, payload);
      if (string.IsNullOrEmpty(xml))
        return false;

      var dataObj = new DataObject();
      dataObj.SetData(ClipboardFormat, xml);
      Clipboard.SetDataObject(dataObj, true);
      return true;
    }

    /// <summary>
    /// Вставляет точку обзора из буфера обмена в целевое замечание с генерацией нового Guid
    /// и копированием .bcfv / sidecar / snapshot в TempPath целевого BCF.
    /// </summary>
    public static bool TryPasteInto(BcfFile targetBcf, Markup targetIssue, out ViewPoint pastedViewpoint)
    {
      pastedViewpoint = null;
      if (targetBcf == null || targetIssue?.Topic == null)
        return false;

      string xml;
      try
      {
        if (!Clipboard.ContainsData(ClipboardFormat))
          return false;
        xml = Clipboard.GetData(ClipboardFormat) as string;
      }
      catch
      {
        return false;
      }

      if (string.IsNullOrWhiteSpace(xml))
        return false;

      var payload = DeserializeFromXml<ViewpointClipboardPayload>(PayloadSerializer.Value, xml);
      if (payload == null)
        return false;

      if (string.IsNullOrWhiteSpace(targetIssue.Topic.Guid))
        targetIssue.Topic.Guid = Guid.NewGuid().ToString();

      string issueDir = Path.Combine(targetBcf.TempPath, targetIssue.Topic.Guid);
      Directory.CreateDirectory(issueDir);

      string newGuid = Guid.NewGuid().ToString();
      string bcfvName = newGuid + ".bcfv";
      string bcfvPath = Path.Combine(issueDir, bcfvName);

      VisualizationInfo visInfo = null;
      if (!string.IsNullOrWhiteSpace(payload.BcfvXml))
      {
        visInfo = DeserializeFromXml<VisualizationInfo>(VisInfoSerializer.Value, payload.BcfvXml);
      }

      if (visInfo == null)
        visInfo = new VisualizationInfo();

      visInfo.Guid = newGuid;

      SheetCamera sheetCamera = null;
      if (!string.IsNullOrWhiteSpace(payload.SheetCameraXml))
      {
        sheetCamera = DeserializeFromXml<SheetCamera>(SheetCameraSerializer.Value, payload.SheetCameraXml);
        visInfo.SheetCamera = sheetCamera;
      }

      using (var stream = new FileStream(bcfvPath, FileMode.Create, FileAccess.Write, FileShare.None))
      {
        VisInfoSerializer.Value.Serialize(stream, visInfo);
      }

      SheetCameraStore.WriteSidecar(bcfvPath, sheetCamera);

      string snapName = null;
      string snapPath = null;
      if (payload.SnapshotBytes != null && payload.SnapshotBytes.Length > 0)
      {
        string ext = string.IsNullOrWhiteSpace(payload.SnapshotExtension) ? ".png" : payload.SnapshotExtension;
        if (!ext.StartsWith("."))
          ext = "." + ext;
        snapName = newGuid + ext;
        snapPath = Path.Combine(issueDir, snapName);
        File.WriteAllBytes(snapPath, payload.SnapshotBytes);
      }

      if (targetIssue.Viewpoints == null)
      {
        targetIssue.Viewpoints = new ObservableCollection<ViewPoint>();
        targetIssue.RegisterEvents();
      }

      var newVp = new ViewPoint
      {
        Guid = newGuid,
        Viewpoint = bcfvName,
        Snapshot = snapName,
        SnapshotPath = snapPath,
        VisInfo = visInfo,
        Index = targetIssue.Viewpoints.Count,
        IndexSpecified = true
      };

      targetIssue.Viewpoints.Add(newVp);

      if (payload.Comments != null && payload.Comments.Count > 0)
      {
        if (targetIssue.Comment == null)
        {
          targetIssue.Comment = new ObservableCollection<Comment>();
          targetIssue.RegisterEvents();
        }

        foreach (ClipboardComment c in payload.Comments)
        {
          if (c == null)
            continue;

          targetIssue.Comment.Add(new Comment
          {
            Guid = Guid.NewGuid().ToString(),
            Author = c.Author,
            Date = c.Date,
            ModifiedDate = c.ModifiedDate,
            ModifiedDateSpecified = c.ModifiedDateSpecified,
            ModifiedAuthor = c.ModifiedAuthor,
            Status = c.Status,
            VerbalStatus = c.VerbalStatus,
            Comment1 = c.CommentText,
            Viewpoint = new CommentViewpoint { Guid = newGuid }
          });
        }
      }

      targetBcf.HasBeenSaved = false;
      pastedViewpoint = newVp;
      return true;
    }

    private static string SerializeToXml(XmlSerializer serializer, object obj)
    {
      using (var ms = new MemoryStream())
      {
        using (var writer = XmlWriter.Create(ms, new XmlWriterSettings
        {
          Encoding = new UTF8Encoding(false),
          Indent = false
        }))
        {
          serializer.Serialize(writer, obj);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
      }
    }

    private static T DeserializeFromXml<T>(XmlSerializer serializer, string xml) where T : class
    {
      try
      {
        using (var sr = new StringReader(xml))
        using (var reader = XmlReader.Create(sr, new XmlReaderSettings
        {
          DtdProcessing = DtdProcessing.Prohibit,
          XmlResolver = null
        }))
        {
          return serializer.Deserialize(reader) as T;
        }
      }
      catch
      {
        return null;
      }
    }

    [XmlRoot("BcfViewpointClipboardPayload")]
    public class ViewpointClipboardPayload
    {
      public string BcfvXml { get; set; }
      public string SheetCameraXml { get; set; }
      public string SnapshotExtension { get; set; }
      public byte[] SnapshotBytes { get; set; }
      public List<ClipboardComment> Comments { get; set; } = new List<ClipboardComment>();
    }

    public class ClipboardComment
    {
      public string Author { get; set; }
      public DateTime Date { get; set; }
      public DateTime ModifiedDate { get; set; }
      public bool ModifiedDateSpecified { get; set; }
      public string ModifiedAuthor { get; set; }
      public string Status { get; set; }
      public string VerbalStatus { get; set; }
      public string CommentText { get; set; }
    }
  }
}
