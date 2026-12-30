using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.ReportTable;

namespace Bcfier.CustomFields
{
  /// <summary>Чтение/запись пользовательских полей проекта в Documents BCF.</summary>
  public static class CustomFieldsXmlStore
  {
    public const string FileName = "custom-fields.xml";
    public const string DocumentsFolder = "Documents";

    public static string GetDocumentsPath(string tempPath)
    {
      return Path.Combine(tempPath ?? string.Empty, DocumentsFolder);
    }

    public static string GetCanonicalPath(string tempPath)
    {
      return Path.Combine(GetDocumentsPath(tempPath), FileName);
    }

    /// <summary>
    /// Сканирует Documents: канон и плоский ключ-значение → поля проекта.
    /// Устаревшие Topic-поля поднимаются на уровень проекта.
    /// Пропускает documents.xml.
    /// </summary>
    public static CustomFieldsLoadResult LoadFromDocuments(string tempPath)
    {
      var result = new CustomFieldsLoadResult();
      string docs = GetDocumentsPath(tempPath);
      if (!Directory.Exists(docs))
        return result;

      // Legacy + любые *.xml кроме documents.xml
      foreach (string path in Directory.GetFiles(docs, "*.*", SearchOption.TopDirectoryOnly))
      {
        string name = Path.GetFileName(path);
        if (string.Equals(name, BcfDocumentsStore.DocumentsXmlFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, TagColorsXmlStore.FileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, ReportTableXmlStore.FileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, IssueOrderXmlStore.FileName, StringComparison.OrdinalIgnoreCase))
          continue;

        // Только XML-содержимое (канон guid-файл без расширения тоже может быть XML)
        if (!LooksLikeXml(path) && !name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
          continue;

        TryLoadFile(path, result);
      }

      return result;
    }

    /// <summary>Загрузка с учётом реестра documents (предпочтительно путь custom-fields).</summary>
    public static CustomFieldsLoadResult LoadFromBcf(BcfFile bcf)
    {
      var result = new CustomFieldsLoadResult();
      if (bcf == null)
        return result;

      string preferred = BcfDocumentsStore.ResolveCustomFieldsPath(bcf);
      if (!string.IsNullOrWhiteSpace(preferred) && File.Exists(preferred))
      {
        TryLoadFile(preferred, result);
        if (result.HasAny)
          return result;
      }

      return LoadFromDocuments(bcf.TempPath);
    }

    private static void TryLoadFile(string path, CustomFieldsLoadResult result)
    {
      try
      {
        XDocument doc = XDocument.Load(path);
        XElement root = doc.Root;
        if (root == null)
          return;

        if (TryParseCanonical(root, result))
          return;

        if (TryParseFlat(root, out List<CustomFieldValue> flat) && flat.Count > 0)
        {
          foreach (CustomFieldValue field in flat)
            AddUnique(result.ReportLevel, field);
        }
      }
      catch (Exception ex)
      {
        result.Warnings.Add(Path.GetFileName(path) + ": " + ex.Message);
      }
    }

    private static bool LooksLikeXml(string path)
    {
      try
      {
        using (var fs = File.OpenRead(path))
        {
          int b;
          do { b = fs.ReadByte(); }
          while (b == ' ' || b == '\t' || b == '\r' || b == '\n');
          return b == '<' || b == 0xEF; // UTF-8 BOM then <
        }
      }
      catch
      {
        return false;
      }
    }

    /// <summary>Пишет custom-fields.xml с полями проекта; пустой набор — удаляет файл.</summary>
    public static void SaveCanonical(
      string tempPath,
      IEnumerable<CustomFieldValue> projectFields,
      ReportDocumentSettings document = null)
    {
      SaveCanonical(tempPath, projectFields, document, bcf: null);
    }

    /// <summary>Пишет custom-fields через BcfDocumentsStore (Guid-файл + реестр).</summary>
    public static void SaveCanonical(
      BcfFile bcf,
      IEnumerable<CustomFieldValue> projectFields,
      ReportDocumentSettings document = null)
    {
      if (bcf == null)
        throw new ArgumentNullException(nameof(bcf));
      SaveCanonical(bcf.TempPath, projectFields, document, bcf);
    }

    private static void SaveCanonical(
      string tempPath,
      IEnumerable<CustomFieldValue> projectFields,
      ReportDocumentSettings document,
      BcfFile bcf)
    {
      string docs = GetDocumentsPath(tempPath);
      string path = bcf != null
        ? BcfDocumentsStore.EnsureCustomFieldsDocumentPath(bcf)
        : GetCanonicalPath(tempPath);

      var reportEl = new XElement("Report");
      foreach (CustomFieldValue field in projectFields ?? Enumerable.Empty<CustomFieldValue>())
      {
        if (field == null || string.IsNullOrWhiteSpace(field.Name) && string.IsNullOrWhiteSpace(field.Id))
          continue;

        var fieldEl = new XElement(
          "Field",
          new XAttribute("Id", field.Id ?? string.Empty),
          new XAttribute("Name", field.Name ?? string.Empty),
          field.Value ?? string.Empty);

        if (!string.IsNullOrWhiteSpace(field.Section))
          fieldEl.SetAttributeValue("Section", field.Section);

        reportEl.Add(fieldEl);
      }

      bool hasDocument = document != null && !document.IsDefault;
      if (!reportEl.HasElements && !hasDocument)
      {
        if (File.Exists(path))
          File.Delete(path);
        if (bcf != null)
        {
          BcfDocumentEntry cf = bcf.ProjectDocuments.FirstOrDefault(d => d.IsCustomFields);
          if (cf != null)
            bcf.ProjectDocuments.Remove(cf);
        }
        string legacy = GetCanonicalPath(tempPath);
        if (File.Exists(legacy) && !string.Equals(legacy, path, StringComparison.OrdinalIgnoreCase))
        {
          try { File.Delete(legacy); } catch { /* ignore */ }
        }
        return;
      }

      if (!Directory.Exists(docs))
        Directory.CreateDirectory(docs);

      var root = new XElement("CustomFields");
      if (hasDocument)
      {
        var documentEl = new XElement(
          "Document",
          new XAttribute("Title", document.Title ?? string.Empty),
          new XAttribute("Subtitle", document.Subtitle ?? string.Empty),
          new XAttribute("ShowFieldBlocks", document.ShowFieldBlocks),
          new XAttribute("ShowRowNumbers", document.ShowRowNumbers),
          new XAttribute("IncludeTimeInDates", document.IncludeTimeInDates));
        if (document.RowColorBy != ReportRowColorBy.None)
          documentEl.SetAttributeValue("RowColorBy", document.RowColorBy.ToString());
        root.Add(documentEl);
      }

      root.Add(reportEl);
      new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(path);
    }

    /// <summary>Очищает устаревшие поля на замечаниях (поля теперь только у проекта).</summary>
    public static void ClearIssueFields(IEnumerable<Markup> issues)
    {
      if (issues == null)
        return;

      foreach (Markup issue in issues)
      {
        if (issue?.CustomFields == null)
          continue;
        issue.CustomFields.Clear();
      }
    }

    private static bool TryParseCanonical(XElement root, CustomFieldsLoadResult result)
    {
      if (!string.Equals(root.Name.LocalName, "CustomFields", StringComparison.OrdinalIgnoreCase))
        return false;

      bool any = false;
      XElement documentEl = root.Elements().FirstOrDefault(e =>
        string.Equals(e.Name.LocalName, "Document", StringComparison.OrdinalIgnoreCase));
      if (documentEl != null)
      {
        result.Document.Title = ((string)documentEl.Attribute("Title") ?? string.Empty).Trim();
        result.Document.Subtitle = ((string)documentEl.Attribute("Subtitle") ?? string.Empty).Trim();
        result.Document.ShowFieldBlocks = ReadBool(documentEl.Attribute("ShowFieldBlocks"), true);
        result.Document.ShowRowNumbers = ReadBool(documentEl.Attribute("ShowRowNumbers"), true);
        result.Document.IncludeTimeInDates = ReadBool(documentEl.Attribute("IncludeTimeInDates"), true);
        string rowColorRaw = ((string)documentEl.Attribute("RowColorBy") ?? string.Empty).Trim();
        result.Document.RowColorBy = ReportRowConditionalFormat.TryParse(rowColorRaw, out ReportRowColorBy rowColorBy)
          ? rowColorBy
          : ReportRowColorBy.None;
        any = true;
      }

      foreach (XElement reportEl in root.Elements().Where(e =>
                 string.Equals(e.Name.LocalName, "Report", StringComparison.OrdinalIgnoreCase)))
      {
        foreach (CustomFieldValue field in ReadFields(reportEl))
        {
          AddUnique(result.ReportLevel, field);
          any = true;
        }
      }

      // Legacy: Topic → проект (без дубликатов Id)
      foreach (XElement topicEl in root.Elements().Where(e =>
                 string.Equals(e.Name.LocalName, "Topic", StringComparison.OrdinalIgnoreCase)))
      {
        foreach (CustomFieldValue field in ReadFields(topicEl))
        {
          AddUnique(result.ReportLevel, field);
          any = true;
        }
      }

      // Поля напрямую под корнем (без Report/Topic)
      foreach (XElement fieldEl in root.Elements().Where(e =>
                 string.Equals(e.Name.LocalName, "Field", StringComparison.OrdinalIgnoreCase)))
      {
        CustomFieldValue field = ReadField(fieldEl);
        if (field == null)
          continue;
        AddUnique(result.ReportLevel, field);
        any = true;
      }

      return any;
    }

    private static IEnumerable<CustomFieldValue> ReadFields(XElement parent)
    {
      foreach (XElement fieldEl in parent.Elements().Where(e =>
                 string.Equals(e.Name.LocalName, "Field", StringComparison.OrdinalIgnoreCase)))
      {
        CustomFieldValue field = ReadField(fieldEl);
        if (field != null)
          yield return field;
      }
    }

    private static CustomFieldValue ReadField(XElement fieldEl)
    {
      string id = ((string)fieldEl.Attribute("Id") ?? (string)fieldEl.Attribute("id") ?? string.Empty).Trim();
      string name = ((string)fieldEl.Attribute("Name") ?? (string)fieldEl.Attribute("name") ?? string.Empty).Trim();
      string section = ((string)fieldEl.Attribute("Section") ?? string.Empty).Trim();
      string value = (fieldEl.Value ?? string.Empty).Trim();
      if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(id))
        return null;

      return new CustomFieldValue
      {
        Id = id,
        Name = string.IsNullOrEmpty(name) ? id : name,
        Section = section,
        Value = value
      };
    }

    private static bool ReadBool(XAttribute attribute, bool fallback)
    {
      return bool.TryParse((string)attribute, out bool parsed) ? parsed : fallback;
    }

    private static bool TryParseFlat(XElement root, out List<CustomFieldValue> fields)
    {
      fields = new List<CustomFieldValue>();
      var children = root.Elements().ToList();
      if (children.Count == 0)
        return false;

      foreach (XElement child in children)
      {
        if (child.HasElements)
          return false;

        string name = child.Name.LocalName;
        if (string.IsNullOrWhiteSpace(name))
          return false;

        fields.Add(new CustomFieldValue
        {
          Id = name,
          Name = name,
          Value = (child.Value ?? string.Empty).Trim()
        });
      }

      return fields.Count > 0;
    }

    private static void AddUnique(ObservableCollection<CustomFieldValue> target, CustomFieldValue field)
    {
      if (field == null)
        return;

      string key = !string.IsNullOrWhiteSpace(field.Id) ? field.Id : field.Name;
      if (string.IsNullOrWhiteSpace(key))
        return;

      bool exists = target.Any(f =>
        string.Equals(
          !string.IsNullOrWhiteSpace(f.Id) ? f.Id : f.Name,
          key,
          StringComparison.OrdinalIgnoreCase));
      if (!exists)
        target.Add(field);
    }
  }

  /// <summary>Результат сканирования Documents XML (поля проекта).</summary>
  public sealed class CustomFieldsLoadResult
  {
    public ObservableCollection<CustomFieldValue> ReportLevel { get; } =
      new ObservableCollection<CustomFieldValue>();

    public ReportDocumentSettings Document { get; } = new ReportDocumentSettings();

    public List<string> Warnings { get; } = new List<string>();

    /// <summary>Есть пользовательские поля отчёта (для превью HasCustomFields).</summary>
    public bool HasFields => ReportLevel.Count > 0;

    /// <summary>
    /// Есть поля или недефолтное оформление (в т.ч. только RowColorBy / шапка).
    /// </summary>
    public bool HasAny => HasFields || !Document.IsDefault;
  }
}
