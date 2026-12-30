using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Bcfier.Bcf.Bcf2;
using Bcfier.CustomFields;
using Bcfier.Localization;

namespace Bcfier.Bcf
{
  /// <summary>
  /// Documents/ + documents.xml + DocumentReferences (BCF 2.1 / 3.0).
  /// </summary>
  public static class BcfDocumentsStore
  {
    public const string DocumentsFolder = "Documents";
    public const string DocumentsXmlFileName = "documents.xml";
    public const string CustomFieldsFileName = CustomFieldsXmlStore.FileName;

    public static string GetDocumentsPath(string tempPath)
    {
      return Path.Combine(tempPath ?? string.Empty, DocumentsFolder);
    }

    public static string GetDocumentsXmlPath(string tempPath)
    {
      return Path.Combine(tempPath ?? string.Empty, DocumentsXmlFileName);
    }

    public static string NewGuid()
    {
      return System.Guid.NewGuid().ToString().ToLowerInvariant();
    }

    /// <summary>Прикрепляет файл с диска к topic.</summary>
    public static TopicDocumentAttachment AttachFileToTopic(BcfFile bcf, Markup issue, string sourcePath, string description = null)
    {
      if (bcf == null) throw new ArgumentNullException(nameof(bcf));
      if (issue?.Topic == null) throw new ArgumentNullException(nameof(issue));
      if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        throw new FileNotFoundException("Document not found.", sourcePath);

      EnsureTopicAttachments(issue.Topic);

      string docGuid = NewGuid();
      string displayName = Path.GetFileName(sourcePath);
      string docsDir = GetDocumentsPath(bcf.TempPath);
      Directory.CreateDirectory(docsDir);
      string destPath = Path.Combine(docsDir, docGuid);
      File.Copy(sourcePath, destPath, overwrite: true);

      var entry = new BcfDocumentEntry
      {
        Guid = docGuid,
        Filename = displayName,
        Description = description,
        LocalPath = destPath,
        IsCustomFields = false
      };
      bcf.ProjectDocuments.Add(entry);

      var attachment = new TopicDocumentAttachment
      {
        Guid = NewGuid(),
        DocumentGuid = docGuid,
        DisplayName = displayName,
        Description = description,
        LocalPath = destPath,
        IsExternal = false
      };
      issue.Topic.Attachments.Add(attachment);
      bcf.HasBeenSaved = false;
      return attachment;
    }

    /// <summary>Добавляет внешний URL к topic.</summary>
    public static TopicDocumentAttachment AttachUrlToTopic(BcfFile bcf, Markup issue, string url, string description = null)
    {
      if (bcf == null) throw new ArgumentNullException(nameof(bcf));
      if (issue?.Topic == null) throw new ArgumentNullException(nameof(issue));
      if (string.IsNullOrWhiteSpace(url))
        throw new ArgumentException("URL is required.", nameof(url));

      url = url.Trim();
      if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri)
          || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeFile))
        throw new ArgumentException(Loc.InvalidDocumentUrl, nameof(url));

      EnsureTopicAttachments(issue.Topic);

      var attachment = new TopicDocumentAttachment
      {
        Guid = NewGuid(),
        Url = url,
        DisplayName = url,
        Description = description,
        IsExternal = true
      };
      issue.Topic.Attachments.Add(attachment);
      bcf.HasBeenSaved = false;
      return attachment;
    }

    public static void RemoveTopicAttachment(BcfFile bcf, Markup issue, TopicDocumentAttachment attachment)
    {
      if (bcf == null || issue?.Topic?.Attachments == null || attachment == null)
        return;

      issue.Topic.Attachments.Remove(attachment);

      if (!attachment.IsExternal && !string.IsNullOrWhiteSpace(attachment.DocumentGuid))
      {
        bool stillReferenced = bcf.Issues
          .Where(i => i?.Topic?.Attachments != null)
          .SelectMany(i => i.Topic.Attachments)
          .Any(a => !a.IsExternal
            && string.Equals(a.DocumentGuid, attachment.DocumentGuid, StringComparison.OrdinalIgnoreCase));

        BcfDocumentEntry entry = bcf.ProjectDocuments
          .FirstOrDefault(d => string.Equals(d.Guid, attachment.DocumentGuid, StringComparison.OrdinalIgnoreCase));

        if (!stillReferenced && entry != null && !entry.IsCustomFields)
        {
          bcf.ProjectDocuments.Remove(entry);
          if (!string.IsNullOrWhiteSpace(entry.LocalPath) && File.Exists(entry.LocalPath))
          {
            try { File.Delete(entry.LocalPath); }
            catch { /* ignore lock */ }
          }
        }
      }

      bcf.HasBeenSaved = false;
    }

    /// <summary>
    /// Гарантирует document entry для custom-fields и возвращает путь записи содержимого.
    /// </summary>
    public static string EnsureCustomFieldsDocumentPath(BcfFile bcf)
    {
      if (bcf == null) throw new ArgumentNullException(nameof(bcf));

      BcfDocumentEntry existing = bcf.ProjectDocuments.FirstOrDefault(d => d.IsCustomFields);
      if (existing != null)
      {
        if (string.IsNullOrWhiteSpace(existing.LocalPath))
        {
          string docs = GetDocumentsPath(bcf.TempPath);
          Directory.CreateDirectory(docs);
          existing.LocalPath = Path.Combine(docs, existing.Guid);
        }
        return existing.LocalPath;
      }

      string guid = string.IsNullOrWhiteSpace(bcf.CustomFieldsDocumentGuid)
        ? NewGuid()
        : bcf.CustomFieldsDocumentGuid.ToLowerInvariant();
      bcf.CustomFieldsDocumentGuid = guid;

      string docsDir = GetDocumentsPath(bcf.TempPath);
      Directory.CreateDirectory(docsDir);
      string path = Path.Combine(docsDir, guid);

      // Миграция со старого имени
      string legacy = Path.Combine(docsDir, CustomFieldsFileName);
      if (File.Exists(legacy) && !File.Exists(path))
        File.Move(legacy, path);

      var entry = new BcfDocumentEntry
      {
        Guid = guid,
        Filename = CustomFieldsFileName,
        Description = "Smart BCFier custom fields",
        LocalPath = path,
        IsCustomFields = true
      };
      bcf.ProjectDocuments.Add(entry);
      return path;
    }

    public static string ResolveCustomFieldsPath(BcfFile bcf)
    {
      if (bcf == null)
        return null;

      BcfDocumentEntry entry = bcf.ProjectDocuments.FirstOrDefault(d => d.IsCustomFields);
      if (entry != null && !string.IsNullOrWhiteSpace(entry.LocalPath) && File.Exists(entry.LocalPath))
        return entry.LocalPath;

      string docs = GetDocumentsPath(bcf.TempPath);
      string legacy = Path.Combine(docs, CustomFieldsFileName);
      if (File.Exists(legacy))
        return legacy;

      // documents.xml: Filename=custom-fields.xml
      entry = bcf.ProjectDocuments.FirstOrDefault(d =>
        string.Equals(d.Filename, CustomFieldsFileName, StringComparison.OrdinalIgnoreCase));
      if (entry != null && !string.IsNullOrWhiteSpace(entry.LocalPath) && File.Exists(entry.LocalPath))
      {
        entry.IsCustomFields = true;
        bcf.CustomFieldsDocumentGuid = entry.Guid;
        return entry.LocalPath;
      }

      return null;
    }

    /// <summary>Читает documents.xml и раскладывает DocumentReferences по topics.</summary>
    public static void LoadInto(BcfFile bcf)
    {
      if (bcf == null)
        return;

      bcf.ProjectDocuments.Clear();
      string docsDir = GetDocumentsPath(bcf.TempPath);
      string xmlPath = GetDocumentsXmlPath(bcf.TempPath);

      if (File.Exists(xmlPath))
      {
        try
        {
          XDocument doc = XDocument.Load(xmlPath);
          foreach (XElement el in doc.Descendants("Document"))
          {
            string guid = (string)el.Attribute("Guid") ?? el.Attribute("guid")?.Value;
            if (string.IsNullOrWhiteSpace(guid))
              continue;
            guid = guid.Trim().ToLowerInvariant();
            string filename = (string)el.Element("Filename") ?? CustomFieldsFileName;
            string description = (string)el.Element("Description");
            string local = Path.Combine(docsDir, guid);
            if (!File.Exists(local))
            {
              // fallback: иногда оставляют расширение
              string withName = Path.Combine(docsDir, filename);
              if (File.Exists(withName))
                local = withName;
            }

            var entry = new BcfDocumentEntry
            {
              Guid = guid,
              Filename = filename,
              Description = description,
              LocalPath = local,
              IsCustomFields = string.Equals(filename, CustomFieldsFileName, StringComparison.OrdinalIgnoreCase)
            };
            if (entry.IsCustomFields)
              bcf.CustomFieldsDocumentGuid = guid;
            bcf.ProjectDocuments.Add(entry);
          }
        }
        catch (Exception ex)
        {
          bcf.ReadWarnings.Add("documents.xml: " + ex.Message);
        }
      }

      // Legacy custom-fields.xml без реестра
      string legacyCf = Path.Combine(docsDir, CustomFieldsFileName);
      if (File.Exists(legacyCf) && !bcf.ProjectDocuments.Any(d => d.IsCustomFields))
      {
        string guid = NewGuid();
        bcf.CustomFieldsDocumentGuid = guid;
        bcf.ProjectDocuments.Add(new BcfDocumentEntry
        {
          Guid = guid,
          Filename = CustomFieldsFileName,
          Description = "Smart BCFier custom fields",
          LocalPath = legacyCf,
          IsCustomFields = true
        });
      }

      foreach (Markup issue in bcf.Issues ?? Enumerable.Empty<Markup>())
        LoadTopicAttachments(bcf, issue);
    }

    public static void LoadTopicAttachments(BcfFile bcf, Markup issue)
    {
      if (issue?.Topic == null)
        return;

      EnsureTopicAttachments(issue.Topic);
      issue.Topic.Attachments.Clear();

      // Быстрый выход: если в markup.bcf не было <DocumentReferences>, повторный XDocument.Load не нужен.
      if (issue.Topic.DocumentReferences == null || issue.Topic.DocumentReferences.Length == 0)
        return;

      string markupPath = Path.Combine(bcf.TempPath, issue.Topic.Guid, "markup.bcf");
      if (!File.Exists(markupPath))
      {
        // Fallback: сериализованный массив 2.1
        LoadFromSerializedArray(bcf, issue);
        return;
      }

      try
      {
        XDocument doc = XDocument.Load(markupPath);
        XElement topic = doc.Root?.Element("Topic") ?? doc.Descendants("Topic").FirstOrDefault();
        if (topic == null)
        {
          LoadFromSerializedArray(bcf, issue);
          return;
        }

        // BCF 3.0: Topic/DocumentReferences/DocumentReference
        IEnumerable<XElement> refs3 = topic.Element("DocumentReferences")?.Elements("DocumentReference")
          ?? Enumerable.Empty<XElement>();
        // BCF 2.1 / плоская модель: Topic/DocumentReferences (повтор)
        IEnumerable<XElement> refsFlat = topic.Elements("DocumentReferences");

        List<XElement> all = refs3.Concat(refsFlat).ToList();
        if (all.Count == 0)
        {
          LoadFromSerializedArray(bcf, issue);
          return;
        }

        foreach (XElement el in all)
        {
          // Skip wrapper-only nodes that only contain DocumentReference children
          if (el.Name.LocalName == "DocumentReferences" && el.Element("DocumentReference") != null
              && el.Element("DocumentGuid") == null && el.Element("Url") == null
              && el.Element("ReferencedDocument") == null)
            continue;

          TopicDocumentAttachment att = ParseReferenceElement(bcf, el);
          if (att != null)
            issue.Topic.Attachments.Add(att);
        }

        // Also parse nested DocumentReference if we skipped wrappers above incorrectly
        foreach (XElement nested in topic.Elements("DocumentReferences").Elements("DocumentReference"))
        {
          if (issue.Topic.Attachments.Any(a =>
                string.Equals(a.Guid, (string)nested.Attribute("Guid"), StringComparison.OrdinalIgnoreCase)))
            continue;
          TopicDocumentAttachment att = ParseReferenceElement(bcf, nested);
          if (att != null)
            issue.Topic.Attachments.Add(att);
        }
      }
      catch
      {
        LoadFromSerializedArray(bcf, issue);
      }
    }

    private static void LoadFromSerializedArray(BcfFile bcf, Markup issue)
    {
      if (issue.Topic.DocumentReferences == null)
        return;

      foreach (TopicDocumentReferences r in issue.Topic.DocumentReferences)
      {
        if (r == null)
          continue;

        var att = new TopicDocumentAttachment
        {
          Guid = string.IsNullOrWhiteSpace(r.Guid) ? NewGuid() : r.Guid.ToLowerInvariant(),
          Description = r.Description
        };

        if (r.isExternal || LooksLikeUrl(r.ReferencedDocument))
        {
          att.Url = r.ReferencedDocument;
          att.IsExternal = true;
          att.DisplayName = r.ReferencedDocument;
        }
        else
        {
          string relative = (r.ReferencedDocument ?? string.Empty).Replace('\\', '/');
          string name = Path.GetFileName(relative.TrimStart('.', '/'));
          BcfDocumentEntry entry = bcf.ProjectDocuments.FirstOrDefault(d =>
            string.Equals(d.Filename, name, StringComparison.OrdinalIgnoreCase));
          if (entry != null)
          {
            att.DocumentGuid = entry.Guid;
            att.DisplayName = entry.Filename;
            att.LocalPath = entry.LocalPath;
          }
          else
          {
            string local = ResolveRelativeDocument(bcf.TempPath, relative);
            att.DisplayName = name;
            att.LocalPath = local;
            if (File.Exists(local))
            {
              string guid = NewGuid();
              att.DocumentGuid = guid;
              bcf.ProjectDocuments.Add(new BcfDocumentEntry
              {
                Guid = guid,
                Filename = name,
                LocalPath = local
              });
            }
          }
          att.IsExternal = false;
        }

        issue.Topic.Attachments.Add(att);
      }
    }

    private static TopicDocumentAttachment ParseReferenceElement(BcfFile bcf, XElement el)
    {
      string refGuid = ((string)el.Attribute("Guid") ?? (string)el.Attribute("guid") ?? NewGuid())
        .Trim().ToLowerInvariant();
      string documentGuid = (string)el.Element("DocumentGuid");
      string url = (string)el.Element("Url");
      string referenced = (string)el.Element("ReferencedDocument");
      string description = (string)el.Element("Description");
      bool? isExternalAttr = (bool?)el.Attribute("isExternal") ?? (bool?)el.Attribute("IsExternal");

      var att = new TopicDocumentAttachment
      {
        Guid = refGuid,
        Description = description
      };

      if (!string.IsNullOrWhiteSpace(documentGuid))
      {
        documentGuid = documentGuid.Trim().ToLowerInvariant();
        att.DocumentGuid = documentGuid;
        att.IsExternal = false;
        BcfDocumentEntry entry = bcf.ProjectDocuments.FirstOrDefault(d =>
          string.Equals(d.Guid, documentGuid, StringComparison.OrdinalIgnoreCase));
        if (entry != null)
        {
          att.DisplayName = entry.Filename;
          att.LocalPath = entry.LocalPath;
        }
        else
        {
          string local = Path.Combine(GetDocumentsPath(bcf.TempPath), documentGuid);
          att.LocalPath = local;
          att.DisplayName = documentGuid;
        }
        return att;
      }

      if (!string.IsNullOrWhiteSpace(url))
      {
        att.Url = url.Trim();
        att.IsExternal = true;
        att.DisplayName = att.Url;
        return att;
      }

      if (!string.IsNullOrWhiteSpace(referenced))
      {
        bool external = isExternalAttr == true || LooksLikeUrl(referenced);
        if (external)
        {
          att.Url = referenced.Trim();
          att.IsExternal = true;
          att.DisplayName = att.Url;
        }
        else
        {
          string relative = referenced.Replace('\\', '/');
          string name = Path.GetFileName(relative.TrimStart('.', '/'));
          string local = ResolveRelativeDocument(bcf.TempPath, relative);
          att.IsExternal = false;
          att.DisplayName = name;
          att.LocalPath = local;

          BcfDocumentEntry entry = bcf.ProjectDocuments.FirstOrDefault(d =>
            string.Equals(d.Filename, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(d.LocalPath, local, StringComparison.OrdinalIgnoreCase));
          if (entry != null)
          {
            att.DocumentGuid = entry.Guid;
            att.DisplayName = entry.Filename;
            att.LocalPath = entry.LocalPath;
          }
          else if (File.Exists(local))
          {
            string guid = NewGuid();
            att.DocumentGuid = guid;
            bcf.ProjectDocuments.Add(new BcfDocumentEntry
            {
              Guid = guid,
              Filename = name,
              LocalPath = local
            });
          }
        }
        return att;
      }

      return null;
    }

    /// <summary>
    /// Материализует Documents/ и documents.xml; синхронизирует DocumentReferences в markup XML.
    /// </summary>
    public static void WriteForSave(BcfFile bcf, string writeVersion)
    {
      if (bcf == null)
        return;

      bool is30 = string.Equals(writeVersion, "3.0", StringComparison.Ordinal);
      string docsDir = GetDocumentsPath(bcf.TempPath);
      Directory.CreateDirectory(docsDir);

      // Убедиться, что custom-fields в реестре, если файл есть
      string cfPath = ResolveCustomFieldsPath(bcf);
      if (!string.IsNullOrWhiteSpace(cfPath) && File.Exists(cfPath))
      {
        EnsureCustomFieldsDocumentPath(bcf);
        BcfDocumentEntry cf = bcf.ProjectDocuments.First(d => d.IsCustomFields);
        if (!string.Equals(cf.LocalPath, cfPath, StringComparison.OrdinalIgnoreCase)
            && File.Exists(cfPath) && !File.Exists(cf.LocalPath))
        {
          File.Copy(cfPath, cf.LocalPath, overwrite: true);
        }
      }

      var nameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // guid -> on-disk name for 2.1

      foreach (BcfDocumentEntry entry in bcf.ProjectDocuments.ToList())
      {
        if (string.IsNullOrWhiteSpace(entry.Guid))
          entry.Guid = NewGuid();
        entry.Guid = entry.Guid.ToLowerInvariant();

        string canonical = Path.Combine(docsDir, entry.Guid);
        if (!string.IsNullOrWhiteSpace(entry.LocalPath) && File.Exists(entry.LocalPath)
            && !string.Equals(entry.LocalPath, canonical, StringComparison.OrdinalIgnoreCase))
        {
          File.Copy(entry.LocalPath, canonical, overwrite: true);
          // не удаляем legacy сразу — могут читать
        }
        else if (!File.Exists(canonical) && !string.IsNullOrWhiteSpace(entry.LocalPath) && File.Exists(entry.LocalPath))
        {
          // already ok
        }

        if (File.Exists(canonical))
          entry.LocalPath = canonical;

        if (is30)
        {
          nameMap[entry.Guid] = entry.Guid;
        }
        else
        {
          string safe = SanitizeFileName(entry.Filename);
          if (string.IsNullOrWhiteSpace(safe))
            safe = entry.Guid;
          string namedPath = Path.Combine(docsDir, safe);
          if (File.Exists(entry.LocalPath) && !string.Equals(entry.LocalPath, namedPath, StringComparison.OrdinalIgnoreCase))
            File.Copy(entry.LocalPath, namedPath, overwrite: true);
          nameMap[entry.Guid] = safe;
          // Для 2.1 путь ссылки — читаемое имя
        }
      }

      // documents.xml только для 3.0
      string xmlPath = GetDocumentsXmlPath(bcf.TempPath);
      if (is30 && bcf.ProjectDocuments.Count > 0)
      {
        var root = new XElement("DocumentInfo",
          new XElement("Documents",
            bcf.ProjectDocuments.Select(d =>
            {
              var el = new XElement("Document",
                new XAttribute("Guid", d.Guid),
                new XElement("Filename", string.IsNullOrWhiteSpace(d.Filename) ? d.Guid : d.Filename));
              if (!string.IsNullOrWhiteSpace(d.Description))
                el.Add(new XElement("Description", d.Description));
              return el;
            })));
        new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(xmlPath);
      }
      else if (File.Exists(xmlPath))
      {
        File.Delete(xmlPath);
      }

      // Убрать legacy custom-fields.xml при 3.0, если есть канон
      if (is30)
      {
        string legacy = Path.Combine(docsDir, CustomFieldsFileName);
        BcfDocumentEntry cf = bcf.ProjectDocuments.FirstOrDefault(d => d.IsCustomFields);
        if (cf != null && File.Exists(legacy)
            && !string.Equals(legacy, cf.LocalPath, StringComparison.OrdinalIgnoreCase))
        {
          try { File.Delete(legacy); } catch { /* ignore */ }
        }
      }

      foreach (Markup issue in bcf.Issues ?? Enumerable.Empty<Markup>())
      {
        if (issue?.Topic == null)
          continue;
        EnsureTopicAttachments(issue.Topic);
        // Чтобы XmlSerializer не писал устаревший массив
        issue.Topic.DocumentReferences = null;
        PatchMarkupDocumentReferences(bcf, issue, is30, nameMap);
      }
    }

    private static void PatchMarkupDocumentReferences(
      BcfFile bcf,
      Markup issue,
      bool is30,
      IDictionary<string, string> nameMap)
    {
      string markupPath = Path.Combine(bcf.TempPath, issue.Topic.Guid, "markup.bcf");
      if (!File.Exists(markupPath))
        return;

      XDocument doc = XDocument.Load(markupPath);
      XElement topic = doc.Root?.Element("Topic") ?? doc.Descendants("Topic").FirstOrDefault();
      if (topic == null)
        return;

      topic.Elements("DocumentReferences").Remove();

      List<TopicDocumentAttachment> attachments = issue.Topic.Attachments?
        .Where(a => a != null).ToList() ?? new List<TopicDocumentAttachment>();

      if (attachments.Count == 0)
      {
        doc.Save(markupPath);
        return;
      }

      if (is30)
      {
        var wrapper = new XElement("DocumentReferences");
        foreach (TopicDocumentAttachment a in attachments)
        {
          string guid = string.IsNullOrWhiteSpace(a.Guid) ? NewGuid() : a.Guid.ToLowerInvariant();
          a.Guid = guid;
          var refEl = new XElement("DocumentReference", new XAttribute("Guid", guid));
          if (a.IsExternal || !string.IsNullOrWhiteSpace(a.Url))
            refEl.Add(new XElement("Url", a.Url ?? string.Empty));
          else
            refEl.Add(new XElement("DocumentGuid", (a.DocumentGuid ?? string.Empty).ToLowerInvariant()));
          if (!string.IsNullOrWhiteSpace(a.Description))
            refEl.Add(new XElement("Description", a.Description));
          wrapper.Add(refEl);
        }
        InsertDocumentReferences(topic, wrapper);
      }
      else
      {
        foreach (TopicDocumentAttachment a in attachments)
        {
          string guid = string.IsNullOrWhiteSpace(a.Guid) ? NewGuid() : a.Guid;
          a.Guid = guid;
          var refEl = new XElement("DocumentReferences", new XAttribute("Guid", guid));
          if (a.IsExternal || !string.IsNullOrWhiteSpace(a.Url))
          {
            refEl.Add(new XElement("ReferencedDocument", a.Url ?? string.Empty));
            refEl.SetAttributeValue("isExternal", true);
          }
          else
          {
            string fileName = nameMap.TryGetValue(a.DocumentGuid ?? string.Empty, out string mapped)
              ? mapped
              : (a.DisplayName ?? a.DocumentGuid);
            refEl.Add(new XElement("ReferencedDocument", "../Documents/" + fileName));
            refEl.SetAttributeValue("isExternal", false);
          }
          if (!string.IsNullOrWhiteSpace(a.Description))
            refEl.Add(new XElement("Description", a.Description));
          InsertDocumentReferences(topic, refEl);
        }
      }

      doc.Save(markupPath);
    }

    private static void InsertDocumentReferences(XElement topic, XElement node)
    {
      // Порядок schema: ... Description, BimSnippet, DocumentReferences, RelatedTopics ...
      XElement bim = topic.Element("BimSnippet");
      XElement related = topic.Element("RelatedTopics");
      if (bim != null)
        bim.AddAfterSelf(node);
      else if (related != null)
        related.AddBeforeSelf(node);
      else
      {
        XElement desc = topic.Element("Description");
        if (desc != null)
          desc.AddAfterSelf(node);
        else
          topic.Add(node);
      }
    }

    private static void EnsureTopicAttachments(Topic topic)
    {
      if (topic.Attachments == null)
        topic.Attachments = new ObservableCollection<TopicDocumentAttachment>();
    }

    private static bool LooksLikeUrl(string value)
    {
      if (string.IsNullOrWhiteSpace(value))
        return false;
      return value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveRelativeDocument(string tempPath, string relative)
    {
      if (string.IsNullOrWhiteSpace(relative))
        return null;
      string normalized = relative.Replace('\\', '/').Trim();
      while (normalized.StartsWith("../", StringComparison.Ordinal))
        normalized = normalized.Substring(3);
      if (normalized.StartsWith("Documents/", StringComparison.OrdinalIgnoreCase))
        return Path.Combine(tempPath, normalized.Replace('/', Path.DirectorySeparatorChar));
      return Path.Combine(GetDocumentsPath(tempPath), Path.GetFileName(normalized));
    }

    public static string SanitizeFileName(string name)
    {
      if (string.IsNullOrWhiteSpace(name))
        return null;
      string file = Path.GetFileName(name.Trim());
      foreach (char c in Path.GetInvalidFileNameChars())
        file = file.Replace(c, '_');
      return file;
    }
  }
}
