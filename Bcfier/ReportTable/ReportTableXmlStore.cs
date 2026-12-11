using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Bcfier.Bcf;
using Bcfier.CustomFields;

namespace Bcfier.ReportTable
{
  /// <summary>
  /// Раскладка таблицы (состав/порядок колонок + высота снимков) в Documents/report-table.xml.
  /// </summary>
  public static class ReportTableXmlStore
  {
    public const string FileName = "report-table.xml";

    public static string GetPath(string tempPath)
    {
      return Path.Combine(CustomFieldsXmlStore.GetDocumentsPath(tempPath), FileName);
    }

    /// <summary>
    /// Пишет раскладку файла в Documents. Если layout ещё не задан — снимает глобальный дефолт
    /// и закрепляет его за файлом, чтобы отчёт запомнил вид при первом save.
    /// </summary>
    public static void Save(BcfFile bcf)
    {
      if (bcf == null || string.IsNullOrWhiteSpace(bcf.TempPath))
        return;

      ReportTableLayout layout = EnsureLayout(bcf);
      Save(bcf.TempPath, layout);
    }

    public static void Save(string tempPath, ReportTableLayout layout)
    {
      if (string.IsNullOrWhiteSpace(tempPath) || layout == null || !layout.HasColumns)
        return;

      string docs = CustomFieldsXmlStore.GetDocumentsPath(tempPath);
      Directory.CreateDirectory(docs);
      string path = Path.Combine(docs, FileName);

      double height = ReportTableSettings.ClampSnapshotMaxHeight(layout.SnapshotMaxHeight);
      var root = new XElement(
        "ReportTable",
        new XAttribute("SnapshotMaxHeight", height.ToString("0", CultureInfo.InvariantCulture)));

      foreach (ReportTableColumnConfig column in layout.Columns.OrderBy(c => c.Order))
      {
        if (column == null)
          continue;
        column.EnsureId();

        root.Add(new XElement(
          "Column",
          new XAttribute("Id", column.Id ?? string.Empty),
          new XAttribute("Kind", column.Kind.ToString()),
          new XAttribute("Visible", column.Visible ? "true" : "false"),
          new XAttribute("Order", column.Order.ToString(CultureInfo.InvariantCulture)),
          new XAttribute("DisplayName", column.DisplayName ?? string.Empty),
          new XAttribute("TextAlign", column.TextAlign.ToString()),
          new XAttribute("CommentScope", column.CommentScope.ToString()),
          new XAttribute("CommentUser", column.CommentUser ?? string.Empty),
          new XAttribute("CommentGroupId", column.CommentGroupId ?? string.Empty),
          new XAttribute("ShowCommentAuthor", column.ShowCommentAuthor ? "true" : "false"),
          new XAttribute("ShowCommentDate", column.ShowCommentDate ? "true" : "false"),
          new XAttribute("ShowCommentTime", column.ShowCommentTime ? "true" : "false")));
      }

      if (!root.Elements().Any())
      {
        if (File.Exists(path))
          File.Delete(path);
        return;
      }

      new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(path);
    }

    /// <summary>Читает report-table.xml в layout файла; отсутствие файла — no-op.</summary>
    public static void LoadInto(BcfFile bcf)
    {
      if (bcf == null)
        return;

      ReportTableLayout layout = Load(bcf.TempPath);
      if (layout == null || !layout.HasColumns)
        return;

      bcf.TableLayout = layout;
    }

    public static ReportTableLayout Load(string tempPath)
    {
      if (string.IsNullOrWhiteSpace(tempPath))
        return null;

      string path = GetPath(tempPath);
      if (!File.Exists(path))
        return null;

      try
      {
        XDocument doc = XDocument.Load(path);
        XElement root = doc.Root;
        if (root == null || !string.Equals(root.Name.LocalName, "ReportTable", StringComparison.OrdinalIgnoreCase))
          return null;

        double height = ReportTableSettings.SnapshotMaxHeightDefault;
        string heightRaw = (string)root.Attribute("SnapshotMaxHeight");
        if (double.TryParse(heightRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
          height = ReportTableSettings.ClampSnapshotMaxHeight(parsed);

        var stored = new List<ReportTableColumnConfig>();
        foreach (XElement columnEl in root.Elements().Where(e =>
                   string.Equals(e.Name.LocalName, "Column", StringComparison.OrdinalIgnoreCase)))
        {
          ReportTableColumnConfig column = ReadColumn(columnEl);
          if (column != null)
            stored.Add(column);
        }

        if (stored.Count == 0)
          return null;

        return new ReportTableLayout
        {
          SnapshotMaxHeight = height,
          Columns = ReportTableSettings.MergeStoredColumns(stored)
        };
      }
      catch
      {
        return null;
      }
    }

    /// <summary>Гарантирует layout на файле: из архива или снимок глобальных настроек.</summary>
    public static ReportTableLayout EnsureLayout(BcfFile bcf)
    {
      if (bcf == null)
        return CaptureFromGlobal();

      if (bcf.TableLayout != null && bcf.TableLayout.HasColumns)
        return bcf.TableLayout;

      ReportTableLayout captured = CaptureFromGlobal();
      bcf.TableLayout = captured;
      return captured;
    }

    public static ReportTableLayout CaptureFromGlobal()
    {
      return new ReportTableLayout
      {
        SnapshotMaxHeight = ReportTableSettings.GetSnapshotMaxHeight(),
        Columns = ReportTableSettings.LoadColumns()
          .Select(ReportTableLayout.CloneColumn)
          .ToList()
      };
    }

    private static ReportTableColumnConfig ReadColumn(XElement columnEl)
    {
      string kindRaw = ((string)columnEl.Attribute("Kind") ?? string.Empty).Trim();
      if (!Enum.TryParse(kindRaw, true, out ReportTableColumnKind kind))
        return null;

      ReportTableTextAlign align = ReportTableTextAlign.Left;
      string alignRaw = (string)columnEl.Attribute("TextAlign");
      if (!string.IsNullOrWhiteSpace(alignRaw))
        Enum.TryParse(alignRaw, true, out align);

      ReportTableCommentScope scope = ReportTableCommentScope.All;
      string scopeRaw = (string)columnEl.Attribute("CommentScope");
      if (!string.IsNullOrWhiteSpace(scopeRaw))
        Enum.TryParse(scopeRaw, true, out scope);

      int order = 0;
      int.TryParse((string)columnEl.Attribute("Order"), NumberStyles.Integer, CultureInfo.InvariantCulture, out order);

      bool visible = true;
      string visibleRaw = (string)columnEl.Attribute("Visible");
      if (!string.IsNullOrWhiteSpace(visibleRaw))
        bool.TryParse(visibleRaw, out visible);

      bool isCommentKind = kind == ReportTableColumnKind.Comments
        || kind == ReportTableColumnKind.CommentsAndSnapshot;

      bool showAuthor = true;
      string showAuthorRaw = (string)columnEl.Attribute("ShowCommentAuthor");
      if (!string.IsNullOrWhiteSpace(showAuthorRaw))
        bool.TryParse(showAuthorRaw, out showAuthor);

      bool showDate = true;
      string showDateRaw = (string)columnEl.Attribute("ShowCommentDate");
      if (!string.IsNullOrWhiteSpace(showDateRaw))
        bool.TryParse(showDateRaw, out showDate);

      bool showTime = false;
      string showTimeRaw = (string)columnEl.Attribute("ShowCommentTime");
      if (!string.IsNullOrWhiteSpace(showTimeRaw))
        bool.TryParse(showTimeRaw, out showTime);

      var config = new ReportTableColumnConfig
      {
        Id = ((string)columnEl.Attribute("Id") ?? string.Empty).Trim(),
        Kind = kind,
        Visible = visible,
        Order = order,
        DisplayName = (string)columnEl.Attribute("DisplayName") ?? string.Empty,
        TextAlign = align,
        CommentScope = isCommentKind ? scope : ReportTableCommentScope.All,
        CommentUser = (string)columnEl.Attribute("CommentUser") ?? string.Empty,
        CommentGroupId = (string)columnEl.Attribute("CommentGroupId") ?? string.Empty,
        ShowCommentAuthor = showAuthor,
        ShowCommentDate = showDate,
        ShowCommentTime = showTime
      };
      config.EnsureId();
      return config;
    }
  }
}
