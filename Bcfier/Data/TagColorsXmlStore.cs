using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Bcfier.Bcf;
using Bcfier.CustomFields;

namespace Bcfier.Data
{
  /// <summary>
  /// Цвета статусов / типов / приоритетов / меток в Documents/tag-colors.xml внутри BCF.
  /// </summary>
  public static class TagColorsXmlStore
  {
    public const string FileName = "tag-colors.xml";

    public static string GetPath(string tempPath)
    {
      return Path.Combine(CustomFieldsXmlStore.GetDocumentsPath(tempPath), FileName);
    }

    /// <summary>Пишет текущие цветные списки из Globals в Documents/tag-colors.xml.</summary>
    public static void Save(BcfFile bcf)
    {
      if (bcf == null || string.IsNullOrWhiteSpace(bcf.TempPath))
        return;
      Save(
        bcf.TempPath,
        Globals.GetEffectiveStatusEntries(),
        Globals.GetEffectiveTypeEntries(),
        Globals.GetEffectivePriorityEntries(),
        Globals.GetEffectiveLabelEntries());
    }

    public static void Save(
      string tempPath,
      IEnumerable<TopicStatusEntry> statuses,
      IEnumerable<TopicStatusEntry> types,
      IEnumerable<TopicStatusEntry> priorities,
      IEnumerable<TopicStatusEntry> labels)
    {
      if (string.IsNullOrWhiteSpace(tempPath))
        return;

      string docs = CustomFieldsXmlStore.GetDocumentsPath(tempPath);
      Directory.CreateDirectory(docs);
      string path = Path.Combine(docs, FileName);

      var root = new XElement("TagColors");
      AddSection(root, "Statuses", statuses);
      AddSection(root, "Types", types);
      AddSection(root, "Priorities", priorities);
      AddSection(root, "Labels", labels);

      bool any = root.Elements().Any(e => e.HasElements);
      if (!any)
      {
        if (File.Exists(path))
          File.Delete(path);
        return;
      }

      new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(path);
    }

    /// <summary>
    /// Читает tag-colors.xml и накладывает цветные списки на Globals.
    /// Пустая/отсутствующая секция не трогает соответствующий список.
    /// </summary>
    public static void ApplyToGlobals(string tempPath)
    {
      TagColorsLoadResult loaded = Load(tempPath);
      if (loaded == null || !loaded.HasAny)
        return;

      if (loaded.Statuses.Count > 0)
        Globals.MergeStatusEntries(loaded.Statuses);
      if (loaded.Types.Count > 0)
        Globals.MergeTypeEntries(loaded.Types);
      if (loaded.Priorities.Count > 0)
        Globals.MergePriorityEntries(loaded.Priorities);
      if (loaded.Labels.Count > 0)
        Globals.MergeLabelEntries(loaded.Labels);
    }

    public static TagColorsLoadResult Load(string tempPath)
    {
      var result = new TagColorsLoadResult();
      if (string.IsNullOrWhiteSpace(tempPath))
        return result;

      string path = GetPath(tempPath);
      if (!File.Exists(path))
        return result;

      try
      {
        XDocument doc = XDocument.Load(path);
        XElement root = doc.Root;
        if (root == null || !string.Equals(root.Name.LocalName, "TagColors", StringComparison.OrdinalIgnoreCase))
          return result;

        result.Statuses.AddRange(ReadSection(root, "Statuses"));
        result.Types.AddRange(ReadSection(root, "Types"));
        result.Priorities.AddRange(ReadSection(root, "Priorities"));
        result.Labels.AddRange(ReadSection(root, "Labels"));
      }
      catch
      {
        // битый XML не блокирует открытие BCF
      }

      return result;
    }

    private static void AddSection(XElement root, string name, IEnumerable<TopicStatusEntry> items)
    {
      var section = new XElement(name);
      foreach (TopicStatusEntry entry in items ?? Enumerable.Empty<TopicStatusEntry>())
      {
        if (entry == null || string.IsNullOrWhiteSpace(entry.Name))
          continue;

        section.Add(new XElement(
          "Item",
          new XAttribute("Name", entry.Name.Trim()),
          new XAttribute("Color", TopicStatusListCodec.NormalizeColor(entry.Color))));
      }

      if (section.HasElements)
        root.Add(section);
    }

    private static List<TopicStatusEntry> ReadSection(XElement root, string sectionName)
    {
      var list = new List<TopicStatusEntry>();
      XElement section = root.Elements().FirstOrDefault(e =>
        string.Equals(e.Name.LocalName, sectionName, StringComparison.OrdinalIgnoreCase));
      if (section == null)
        return list;

      foreach (XElement item in section.Elements().Where(e =>
                 string.Equals(e.Name.LocalName, "Item", StringComparison.OrdinalIgnoreCase)))
      {
        string name = ((string)item.Attribute("Name") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
          continue;
        string color = (string)item.Attribute("Color");
        list.Add(new TopicStatusEntry(name, color));
      }

      return list;
    }
  }

  public sealed class TagColorsLoadResult
  {
    public List<TopicStatusEntry> Statuses { get; } = new List<TopicStatusEntry>();
    public List<TopicStatusEntry> Types { get; } = new List<TopicStatusEntry>();
    public List<TopicStatusEntry> Priorities { get; } = new List<TopicStatusEntry>();
    public List<TopicStatusEntry> Labels { get; } = new List<TopicStatusEntry>();

    public bool HasAny =>
      Statuses.Count > 0 || Types.Count > 0 || Priorities.Count > 0 || Labels.Count > 0;
  }
}
