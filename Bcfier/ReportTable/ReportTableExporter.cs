using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Bcfier.Data;
using Bcfier.Localization;
using ClosedXML.Excel;
using ClosedXML.Excel.Drawings;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Bcfier.ReportTable
{
  /// <summary>Экспорт табличного режима в Excel (.xlsx), HTML и PDF.</summary>
  public static class ReportTableExporter
  {
    /// <summary>Прежние пропорции бокса миниатюры (ширина / высота).</summary>
    private const double ImageBoxAspect = 160.0 / 96.0;

    /// <summary>Отступ картинки от левого и верхнего края ячейки, px.</summary>
    private const int ExcelImagePaddingPx = 4;

    /// <summary>Зазор между снимками в одной ячейке, px.</summary>
    private const int ExcelImageGapPx = 6;

    /// <summary>Максимальная высота строки Excel, pt.</summary>
    private const double ExcelMaxRowHeightPt = 409;

    /// <summary>Максимальная ширина столбца Excel.</summary>
    private const double ExcelMaxColumnWidth = 255;

    /// <summary>Ширина цифры Calibri 11, px: так Excel переводит ширину столбца.</summary>
    private const int ExcelColumnMaxDigitWidthPx = 7;

    /// <summary>Высота строки текста Calibri 11 в ячейке Excel, px.</summary>
    private const int ExcelTextLinePx = 20;

    /// <summary>Запас ширины колонки с комментариями до AdjustToContents, символы.</summary>
    private const int ExcelCommentColumnChars = 60;

    private const double PdfMargin = 36;
    private const double PdfImageMaxHeight = 110;
    private const double PdfLineHeight = 11;
    private const double PdfCellPadding = 3;

    /// <summary>Сохраняет .xlsx-протокол: шапка, блоки полей и таблица замечаний.</summary>
    public static void ExportExcel(
      string path,
      IList<ReportTableRow> rows,
      IList<ReportTableColumnConfig> visibleColumns,
      string reportTitle,
      IList<ReportTableUserGroup> groups = null,
      ReportExportContext context = null)
    {
      if (string.IsNullOrWhiteSpace(path))
        throw new ArgumentException("path");

      context = context ?? new ReportExportContext(reportTitle, null, null, groups);
      IList<ReportTableUserGroup> commentGroups = context.Groups ?? groups;
      int gridColCount = Math.Max(1, visibleColumns.Count + (context.ShowRowNumbers ? 1 : 0));
      ResolveExcelImageBox(context.SnapshotMaxHeight, out int imageMaxHeightPx, out int imageMaxWidthPx);
      IList<ReportTableRow> exportRows = rows ?? Array.Empty<ReportTableRow>();
      var imageColumnWidthPx = new Dictionary<int, int>();
      int maxRowPx = ExcelRowHeightToPixels(ExcelMaxRowHeightPt);

      using (var workbook = new XLWorkbook())
      {
        IXLWorksheet sheet = workbook.Worksheets.Add("BCF");
        int r = 1;

        r = WriteExcelProtocolHeader(sheet, context, gridColCount, r);
        WriteExcelGridHeader(sheet, visibleColumns, context.ShowRowNumbers, r);
        r++;
        int firstDataRow = r;

        PrepareExcelExportColumnWidths(
          sheet, visibleColumns, context.ShowRowNumbers, imageMaxWidthPx);

        int colorHelperCol = gridColCount + 1;
        bool writeColorHelper = context.RowColorBy != ReportRowColorBy.None;

        foreach (ReportTableRow row in exportRows)
        {
          int issueStart = r;
          int span = WriteExcelIssue(
            sheet,
            r,
            row,
            visibleColumns,
            commentGroups,
            context,
            imageMaxWidthPx,
            imageMaxHeightPx,
            maxRowPx,
            imageColumnWidthPx);
          span = Math.Max(1, span);
          if (writeColorHelper)
          {
            for (int i = 0; i < span; i++)
              sheet.Cell(issueStart + i, colorHelperCol).Value = issueStart;
          }

          r += span;
        }

        int lastDataRow = Math.Max(firstDataRow, r - 1);
        // Запас строк под правки в Excel: выпадающие списки и CF действуют и ниже данных.
        int validationLastRow = Math.Max(lastDataRow, firstDataRow + Math.Max(exportRows.Count, 1) + 49);

        ApplyExcelListValidations(
          workbook, sheet, visibleColumns, context.ShowRowNumbers, firstDataRow, validationLastRow);
        ApplyExcelConditionalRowFormats(
          sheet,
          visibleColumns,
          context,
          firstDataRow,
          validationLastRow,
          gridColCount,
          writeColorHelper ? colorHelperCol : 0);
        if (writeColorHelper)
          sheet.Column(colorHelperCol).Hide();

        sheet.Columns().AdjustToContents(1, lastDataRow);
        if (context.ShowRowNumbers)
          sheet.Column(1).Width = 6;

        WidenExcelColumnsForPictures(sheet, imageColumnWidthPx);

        workbook.SaveAs(path);
      }
    }

    /// <summary>Заголовок и блоки пользовательских полей над таблицей замечаний.</summary>
    private static int WriteExcelProtocolHeader(
      IXLWorksheet sheet,
      ReportExportContext context,
      int gridColCount,
      int startRow)
    {
      int r = startRow;
      bool wroteTitle = false;

      if (!string.IsNullOrWhiteSpace(context.Title))
      {
        WriteExcelMergedTitle(sheet, context.Title, r, gridColCount);
        r++;
        wroteTitle = true;
      }

      if (!string.IsNullOrWhiteSpace(context.Subtitle))
      {
        WriteExcelMergedTitle(sheet, context.Subtitle, r, gridColCount);
        r++;
        wroteTitle = true;
      }

      if (wroteTitle)
        r++;

      foreach (ReportDocumentBlock block in context.Blocks)
      {
        if (!string.IsNullOrWhiteSpace(block.Heading))
        {
          IXLCell heading = sheet.Cell(r, 1);
          heading.Value = block.Heading;
          heading.Style.Font.Bold = true;
          if (gridColCount > 1)
            sheet.Range(r, 1, r, gridColCount).Merge();
          r++;
        }

        foreach (ReportDocumentField field in block.Fields)
        {
          IXLCell label = sheet.Cell(r, 1);
          label.Value = field.Label;
          label.Style.Font.Bold = true;
          label.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
          ApplyExcelGridBorder(label);

          IXLCell value = sheet.Cell(r, 2);
          value.Value = field.Value;
          value.Style.Alignment.WrapText = true;
          value.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
          ApplyExcelGridBorder(value);

          if (gridColCount > 2)
          {
            sheet.Range(r, 2, r, gridColCount).Merge();
            ApplyExcelGridBorder(sheet.Range(r, 2, r, gridColCount));
          }

          r++;
        }

        r++;
      }

      return r;
    }

    private static void WriteExcelMergedTitle(IXLWorksheet sheet, string text, int row, int colCount)
    {
      IXLCell cell = sheet.Cell(row, 1);
      cell.Value = text;
      cell.Style.Font.Bold = true;
      cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
      if (colCount > 1)
        sheet.Range(row, 1, row, colCount).Merge();
    }

    private static void WriteExcelGridHeader(
      IXLWorksheet sheet,
      IList<ReportTableColumnConfig> visibleColumns,
      bool showRowNumbers,
      int row)
    {
      int col = 1;
      if (showRowNumbers)
      {
        IXLCell numHeader = sheet.Cell(row, col);
        numHeader.Value = Loc.TableRowNumberHeader;
        numHeader.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        col++;
      }

      foreach (ReportTableColumnConfig config in visibleColumns)
      {
        IXLCell cell = sheet.Cell(row, col);
        cell.Value = config.EffectiveHeader;
        ApplyExcelAlign(cell, ReportTableTextAlign.Center);
        col++;
      }

      int lastCol = Math.Max(1, visibleColumns.Count + (showRowNumbers ? 1 : 0));
      IXLRange header = sheet.Range(row, 1, row, lastCol);
      header.Style.Font.Bold = true;
      header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8E8E8");
      header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
      ApplyExcelGridBorder(header);
    }

    private static void ApplyExcelGridBorder(IXLStyle style)
    {
      style.Border.OutsideBorder = XLBorderStyleValues.Thin;
      style.Border.OutsideBorderColor = XLColor.Black;
    }

    private static void ApplyExcelGridBorder(IXLCell cell) => ApplyExcelGridBorder(cell.Style);

    private static void ApplyExcelGridBorder(IXLRange range) => ApplyExcelGridBorder(range.Style);

    /// <summary>Сохраняет самодостаточный HTML-протокол с base64-картинками.</summary>
    public static void ExportHtml(
      string path,
      IList<ReportTableRow> rows,
      IList<ReportTableColumnConfig> visibleColumns,
      string reportTitle,
      IList<ReportTableUserGroup> groups = null,
      ReportExportContext context = null)
    {
      if (string.IsNullOrWhiteSpace(path))
        throw new ArgumentException("path");

      context = context ?? new ReportExportContext(reportTitle, null, null, groups);
      IList<ReportTableUserGroup> commentGroups = context.Groups ?? groups;

      var sb = new StringBuilder();
      sb.AppendLine("<!DOCTYPE html>");
      sb.AppendLine("<html><head><meta charset=\"utf-8\"/>");
      sb.Append("<title>").Append(HtmlEncode(context.Title)).AppendLine("</title>");
      sb.AppendLine("<style>");
      sb.AppendLine("@page{size:A4;margin:18mm 14mm;}");
      sb.AppendLine("body{font-family:'Times New Roman',Times,serif;font-size:12pt;color:#000;margin:0;background:#fff;}");
      sb.AppendLine(".doc{max-width:900px;margin:0 auto;padding:24px;}");
      sb.AppendLine(".doc-title{text-align:center;font-weight:bold;font-size:12pt;margin:0 0 2px;}");
      sb.AppendLine(".section{font-weight:bold;margin:14px 0 4px;}");
      sb.AppendLine("table{border-collapse:collapse;width:100%;margin:0 0 10px;}");
      sb.AppendLine("table.meta{margin-top:10px;}");
      sb.AppendLine("table.meta td{border:1px solid #000;padding:3px 6px;vertical-align:top;}");
      sb.AppendLine("table.meta td.lbl{width:34%;font-weight:bold;}");
      sb.AppendLine("table.grid th,table.grid td{border:1px solid #000;padding:4px 6px;vertical-align:top;}");
      sb.AppendLine("table.grid th{font-weight:bold;text-align:center;background:#e8e8e8;}");
      sb.AppendLine("td.num{width:42px;text-align:center;}");
      sb.AppendLine("img.snap{max-width:220px;max-height:150px;display:block;margin-top:5px;}");
      sb.AppendLine(".desc{white-space:pre-wrap;}");
      sb.AppendLine(".a-left{text-align:left;}");
      sb.AppendLine(".a-center{text-align:center;}");
      sb.AppendLine(".a-right{text-align:right;}");
      sb.AppendLine("</style></head><body><div class=\"doc\">");

      if (!string.IsNullOrWhiteSpace(context.Title))
        sb.Append("<p class=\"doc-title\">").Append(HtmlEncode(context.Title)).AppendLine("</p>");
      if (!string.IsNullOrWhiteSpace(context.Subtitle))
        sb.Append("<p class=\"doc-title\">").Append(HtmlEncode(context.Subtitle)).AppendLine("</p>");

      foreach (ReportDocumentBlock block in context.Blocks)
      {
        if (!string.IsNullOrWhiteSpace(block.Heading))
          sb.Append("<p class=\"section\">").Append(HtmlEncode(block.Heading)).AppendLine("</p>");

        sb.AppendLine("<table class=\"meta\">");
        foreach (ReportDocumentField field in block.Fields)
        {
          sb.Append("<tr><td class=\"lbl\">").Append(HtmlEncode(field.Label)).Append("</td><td>")
            .Append(HtmlEncode(field.Value)).AppendLine("</td></tr>");
        }

        sb.AppendLine("</table>");
      }

      sb.AppendLine("<table class=\"grid\"><thead><tr>");
      if (context.ShowRowNumbers)
        sb.Append("<th class=\"num\">").Append(HtmlEncode(Loc.TableRowNumberHeader)).Append("</th>");
      foreach (ReportTableColumnConfig col in visibleColumns)
      {
        sb.Append("<th class=\"").Append(CssAlign(col.TextAlign)).Append("\">")
          .Append(HtmlEncode(col.EffectiveHeader)).Append("</th>");
      }

      sb.AppendLine("</tr></thead><tbody>");

      foreach (ReportTableRow row in rows ?? Array.Empty<ReportTableRow>())
      {
        string fillHex = ReportRowConditionalFormat.TryGetFillHex(row, context.RowColorBy);
        if (!string.IsNullOrEmpty(fillHex))
          sb.Append("<tr style=\"background:").Append(fillHex.ToLowerInvariant()).Append(";\">");
        else
          sb.Append("<tr>");
        if (context.ShowRowNumbers)
          sb.Append("<td class=\"num\">").Append(row.RowNumber).Append("</td>");
        foreach (ReportTableColumnConfig col in visibleColumns)
        {
          sb.Append("<td class=\"").Append(CssAlign(col.TextAlign)).Append("\">")
            .Append(RenderHtmlCell(row, col, commentGroups, context.IncludeTimeInDates))
            .Append("</td>");
        }

        sb.AppendLine("</tr>");
      }

      sb.AppendLine("</tbody></table></div></body></html>");
      File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>Сохраняет PDF-протокол: шапка, блоки полей и таблица замечаний с рамками.</summary>
    public static void ExportPdf(
      string path,
      IList<ReportTableRow> rows,
      IList<ReportTableColumnConfig> visibleColumns,
      string reportTitle,
      IList<ReportTableUserGroup> groups = null,
      ReportExportContext context = null)
    {
      if (string.IsNullOrWhiteSpace(path))
        throw new ArgumentException("path");

      context = context ?? new ReportExportContext(reportTitle, null, null, groups);
      IList<ReportTableUserGroup> commentGroups = context.Groups ?? groups;

      // Unicode-кодировка обязательна — иначе кириллица не отрисуется в PDF.
      var fontOptions = new XPdfFontOptions(PdfFontEncoding.Unicode);
      var titleFont = new XFont("Times New Roman", 12, XFontStyleEx.Bold, fontOptions);
      var sectionFont = new XFont("Times New Roman", 11, XFontStyleEx.Bold, fontOptions);
      var headFont = new XFont("Times New Roman", 9, XFontStyleEx.Bold, fontOptions);
      var textFont = new XFont("Times New Roman", 9, XFontStyleEx.Regular, fontOptions);
      var headerFill = new XSolidBrush(XColor.FromArgb(232, 232, 232));

      var document = new PdfDocument();
      document.Info.Title = context.Title;

      PdfPage page = null;
      XGraphics gfx = null;
      double y = 0;
      double pageHeight = 0;
      double contentWidth = 0;

      void NewPage()
      {
        page = document.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        gfx?.Dispose();
        gfx = XGraphics.FromPdfPage(page);
        pageHeight = page.Height.Point;
        contentWidth = page.Width.Point - PdfMargin * 2;
        y = PdfMargin;
      }

      List<string> WrapText(string text, XFont font, double maxWidth)
      {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text))
          return result;

        foreach (string paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
          var line = new StringBuilder();
          foreach (string word in paragraph.Split(' '))
          {
            // Слово шире колонки рубим посимвольно, иначе текст вылезет за рамку.
            string piece = word;
            while (gfx.MeasureString(piece, font).Width > maxWidth && piece.Length > 1)
            {
              int fit = piece.Length;
              while (fit > 1 && gfx.MeasureString(piece.Substring(0, fit), font).Width > maxWidth)
                fit--;

              if (line.Length > 0)
              {
                result.Add(line.ToString());
                line.Clear();
              }

              result.Add(piece.Substring(0, fit));
              piece = piece.Substring(fit);
            }

            string candidate = line.Length == 0 ? piece : line + " " + piece;
            if (line.Length > 0 && gfx.MeasureString(candidate, font).Width > maxWidth)
            {
              result.Add(line.ToString());
              line.Clear();
              line.Append(piece);
            }
            else
            {
              line.Clear();
              line.Append(candidate);
            }
          }

          result.Add(line.ToString());
        }

        return result;
      }

      XSize MeasureImage(string imagePath, double maxWidth)
      {
        try
        {
          using (XImage image = XImage.FromFile(imagePath))
          {
            double ratio = Math.Min(
              Math.Min(maxWidth / image.PixelWidth, PdfImageMaxHeight / image.PixelHeight),
              1.0);
            return new XSize(image.PixelWidth * ratio, image.PixelHeight * ratio);
          }
        }
        catch
        {
          return new XSize(0, 0);
        }
      }

      // Строка таблицы: если содержимое не влезает на страницу, хвост ячеек
      // продолжается на следующих страницах, без обрезки комментариев и снимков.
      void DrawGridRow(
        IList<PdfTableCell> cells,
        IList<double> widths,
        bool isHeader,
        Action repeatHeader,
        XSolidBrush rowFill = null)
      {
        XFont font = isHeader ? headFont : textFont;
        var prepared = new List<List<PdfDrawItem>>();
        const double imageGap = 4;
        int cellCount = cells.Count;
        var itemIndex = new int[cellCount];
        var lineIndex = new int[cellCount];

        for (int i = 0; i < cellCount; i++)
        {
          double inner = widths[i] - PdfCellPadding * 2;
          prepared.Add(BuildPdfDrawItems(cells[i], font, inner));
        }

        bool CellDone(int i) => itemIndex[i] >= prepared[i].Count;

        bool AllDone()
        {
          for (int i = 0; i < cellCount; i++)
          {
            if (!CellDone(i))
              return false;
          }

          return true;
        }

        double NextUnitHeight(int i)
        {
          if (CellDone(i))
            return 0;

          PdfDrawItem item = prepared[i][itemIndex[i]];
          if (item.Kind == PdfSegmentKind.Text)
            return PdfLineHeight;
          return Math.Max(item.ImageSize.Height, PdfLineHeight);
        }

        double RenderCellSlice(
          int cell,
          double innerAvail,
          bool draw,
          double x,
          double textYStart,
          double inner,
          XStringFormat format)
        {
          List<PdfDrawItem> items = prepared[cell];
          int ii = itemIndex[cell];
          int li = lineIndex[cell];
          double used = 0;
          double textY = textYStart;

          while (ii < items.Count)
          {
            PdfDrawItem item = items[ii];
            if (item.Kind == PdfSegmentKind.Text)
            {
              IList<string> lines = item.Lines ?? (IList<string>)Array.Empty<string>();
              while (li < lines.Count)
              {
                if (used + PdfLineHeight > innerAvail + 0.01)
                {
                  itemIndex[cell] = ii;
                  lineIndex[cell] = li;
                  return used;
                }

                if (draw)
                {
                  gfx.DrawString(lines[li], font, XBrushes.Black,
                    new XRect(x + PdfCellPadding, textY, inner, PdfLineHeight), format);
                }

                used += PdfLineHeight;
                textY += PdfLineHeight;
                li++;
              }

              ii++;
              li = 0;
            }
            else
            {
              if (used + item.ImageSize.Height > innerAvail + 0.01)
              {
                itemIndex[cell] = ii;
                lineIndex[cell] = li;
                return used;
              }

              if (draw)
              {
                try
                {
                  using (XImage image = XImage.FromFile(item.ImagePath))
                  {
                    gfx.DrawImage(image, x + PdfCellPadding, textY + 2,
                      item.ImageSize.Width, item.ImageSize.Height);
                  }
                }
                catch
                {
                  // Битый снимок не должен прерывать экспорт
                }
              }

              used += item.ImageSize.Height;
              textY += item.ImageSize.Height;
              ii++;
              li = 0;

              if (ii < items.Count && used + imageGap <= innerAvail + 0.01)
              {
                used += imageGap;
                textY += imageGap;
              }
            }
          }

          itemIndex[cell] = ii;
          lineIndex[cell] = li;
          return used;
        }

        void DrawSlice(double sliceHeight, double innerAvail, bool drawContent)
        {
          double x = PdfMargin;
          for (int i = 0; i < cellCount; i++)
          {
            gfx.DrawRectangle(XPens.Black, x, y, widths[i], sliceHeight);
            if (isHeader)
              gfx.DrawRectangle(headerFill, x + 0.5, y + 0.5, widths[i] - 1, sliceHeight - 1);
            else if (rowFill != null)
              gfx.DrawRectangle(rowFill, x + 0.5, y + 0.5, widths[i] - 1, sliceHeight - 1);

            if (drawContent)
            {
              double inner = widths[i] - PdfCellPadding * 2;
              XStringFormat format = cells[i].Align == ReportTableTextAlign.Center
                ? XStringFormats.TopCenter
                : cells[i].Align == ReportTableTextAlign.Right
                  ? XStringFormats.TopRight
                  : XStringFormats.TopLeft;
              RenderCellSlice(i, innerAvail, true, x, y + PdfCellPadding, inner, format);
            }

            x += widths[i];
          }
        }

        bool drewSlice = false;
        int failedStarts = 0;
        int safety = 0;
        while (safety++ < 10000)
        {
          if (AllDone())
          {
            if (drewSlice)
              break;

            double emptyHeight = PdfCellPadding * 2;
            if (y + emptyHeight > pageHeight - PdfMargin)
            {
              NewPage();
              repeatHeader?.Invoke();
            }

            DrawSlice(emptyHeight, 0, false);
            y += emptyHeight;
            break;
          }

          double available = pageHeight - PdfMargin - y;
          double innerAvail = Math.Max(0, available - PdfCellPadding * 2);
          double maxUsed = 0;
          bool anyConsumed = false;
          var simItem = (int[])itemIndex.Clone();
          var simLine = (int[])lineIndex.Clone();

          for (int i = 0; i < cellCount; i++)
          {
            double used = RenderCellSlice(i, innerAvail, false, 0, 0, 0, XStringFormats.TopLeft);
            if (used > 0.01)
              anyConsumed = true;
            if (used > maxUsed)
              maxUsed = used;
          }

          // Симуляция сдвинула курсоры: вернуть их и рисовать уже начисто.
          Array.Copy(simItem, itemIndex, cellCount);
          Array.Copy(simLine, lineIndex, cellCount);

          if (!anyConsumed)
          {
            failedStarts++;
            if (failedStarts < 2)
            {
              NewPage();
              repeatHeader?.Invoke();
              continue;
            }

            double forceInner = innerAvail;
            for (int i = 0; i < cellCount; i++)
              forceInner = Math.Max(forceInner, NextUnitHeight(i));
            innerAvail = forceInner;
            maxUsed = 0;
            for (int i = 0; i < cellCount; i++)
            {
              double used = RenderCellSlice(i, innerAvail, false, 0, 0, 0, XStringFormats.TopLeft);
              if (used > maxUsed)
                maxUsed = used;
            }

            Array.Copy(simItem, itemIndex, cellCount);
            Array.Copy(simLine, lineIndex, cellCount);
          }
          else
          {
            failedStarts = 0;
          }

          double sliceHeight = Math.Max(PdfCellPadding * 2, maxUsed + PdfCellPadding * 2);
          DrawSlice(sliceHeight, innerAvail, true);
          y += sliceHeight;
          drewSlice = true;
        }
      }

      List<PdfDrawItem> BuildPdfDrawItems(PdfTableCell cell, XFont font, double innerWidth)
      {
        var items = new List<PdfDrawItem>();
        if (cell.Segments != null && cell.Segments.Count > 0)
        {
          foreach (PdfCellSegment segment in cell.Segments)
          {
            if (segment.Kind == PdfSegmentKind.Text)
            {
              List<string> lines = WrapText(segment.Text, font, innerWidth);
              if (lines.Count == 0)
                continue;
              items.Add(new PdfDrawItem
              {
                Kind = PdfSegmentKind.Text,
                Lines = lines,
                Height = lines.Count * PdfLineHeight
              });
            }
            else
            {
              XSize size = MeasureImage(segment.ImagePath, innerWidth);
              if (size.Height <= 0)
                continue;
              items.Add(new PdfDrawItem
              {
                Kind = PdfSegmentKind.Image,
                ImagePath = segment.ImagePath,
                ImageSize = size,
                Height = size.Height
              });
            }
          }

          return items;
        }

        List<string> textLines = WrapText(cell.Text, font, innerWidth);
        if (textLines.Count > 0)
        {
          items.Add(new PdfDrawItem
          {
            Kind = PdfSegmentKind.Text,
            Lines = textLines,
            Height = textLines.Count * PdfLineHeight
          });
        }

        foreach (string imagePath in cell.ImagePaths)
        {
          XSize size = MeasureImage(imagePath, innerWidth);
          if (size.Height <= 0)
            continue;
          items.Add(new PdfDrawItem
          {
            Kind = PdfSegmentKind.Image,
            ImagePath = imagePath,
            ImageSize = size,
            Height = size.Height
          });
        }

        return items;
      }

      void DrawCenteredLine(string text, XFont font)
      {
        if (string.IsNullOrWhiteSpace(text))
          return;

        foreach (string line in WrapText(text, font, contentWidth))
        {
          if (y + 16 > pageHeight - PdfMargin)
            NewPage();
          gfx.DrawString(line, font, XBrushes.Black,
            new XRect(PdfMargin, y, contentWidth, 16), XStringFormats.TopCenter);
          y += 16;
        }
      }

      NewPage();

      DrawCenteredLine(context.Title, titleFont);
      DrawCenteredLine(context.Subtitle, titleFont);
      y += 10;

      foreach (ReportDocumentBlock block in context.Blocks)
      {
        if (!string.IsNullOrWhiteSpace(block.Heading))
        {
          if (y + 18 > pageHeight - PdfMargin)
            NewPage();
          gfx.DrawString(block.Heading, sectionFont, XBrushes.Black,
            new XRect(PdfMargin, y, contentWidth, 16), XStringFormats.TopLeft);
          y += 18;
        }

        var metaWidths = new[] { contentWidth * 0.34, contentWidth * 0.66 };
        foreach (ReportDocumentField field in block.Fields)
        {
          DrawGridRow(
            new[]
            {
              new PdfTableCell { Text = field.Label, Align = ReportTableTextAlign.Left },
              new PdfTableCell { Text = field.Value, Align = ReportTableTextAlign.Left }
            },
            metaWidths,
            false,
            null);
        }

        y += 8;
      }

      double[] columnWidths = BuildPdfColumnWidths(visibleColumns, contentWidth, context.ShowRowNumbers);

      List<PdfTableCell> BuildHeaderCells()
      {
        var cells = new List<PdfTableCell>();
        if (context.ShowRowNumbers)
          cells.Add(new PdfTableCell { Text = Loc.TableRowNumberHeader, Align = ReportTableTextAlign.Center });
        foreach (ReportTableColumnConfig col in visibleColumns)
          cells.Add(new PdfTableCell { Text = col.EffectiveHeader, Align = ReportTableTextAlign.Center });
        return cells;
      }

      void DrawHeader() => DrawGridRow(BuildHeaderCells(), columnWidths, true, null);

      DrawHeader();

      foreach (ReportTableRow row in rows ?? Array.Empty<ReportTableRow>())
      {
        var cells = new List<PdfTableCell>();
        if (context.ShowRowNumbers)
        {
          cells.Add(new PdfTableCell
          {
            Text = row.RowNumber.ToString(),
            Align = ReportTableTextAlign.Center
          });
        }

        foreach (ReportTableColumnConfig col in visibleColumns)
          cells.Add(BuildPdfCell(row, col, commentGroups, context.IncludeTimeInDates));

        DrawGridRow(cells, columnWidths, false, DrawHeader, CreatePdfRowFill(row, context.RowColorBy));
      }

      document.Save(path);
      gfx?.Dispose();
    }

    private static PdfTableCell BuildPdfCell(
      ReportTableRow row,
      ReportTableColumnConfig config,
      IList<ReportTableUserGroup> groups,
      bool includeTimeInDates)
    {
      var cell = new PdfTableCell { Align = config.TextAlign };
      IReadOnlyList<string> snapshots = row.GetExistingSnapshotPaths();

      switch (config.Kind)
      {
        case ReportTableColumnKind.Snapshot:
          cell.ImagePaths.AddRange(snapshots);
          break;
        case ReportTableColumnKind.DescriptionAndSnapshot:
          cell.Text = ReportTableCellText.Format(row, config, groups, includeTimeInDates);
          cell.ImagePaths.AddRange(snapshots);
          break;
        case ReportTableColumnKind.TitleAndSnapshot:
          cell.Text = ReportTableCellText.Format(row, config, groups, includeTimeInDates);
          cell.ImagePaths.AddRange(snapshots);
          break;
        case ReportTableColumnKind.CommentsAndSnapshot:
          foreach (ReportTableCommentsSnapshotHelper.Segment segment in
                   ReportTableCommentsSnapshotHelper.BuildSegments(row.Issue, config, groups))
          {
            if (segment.Kind == ReportTableCommentsSnapshotHelper.SegmentKind.Image
                && !string.IsNullOrWhiteSpace(segment.ImagePath))
            {
              cell.Segments.Add(new PdfCellSegment
              {
                Kind = PdfSegmentKind.Image,
                ImagePath = segment.ImagePath
              });
            }
            else if (segment.Kind == ReportTableCommentsSnapshotHelper.SegmentKind.Text
                     && !string.IsNullOrWhiteSpace(segment.Text))
            {
              cell.Segments.Add(new PdfCellSegment
              {
                Kind = PdfSegmentKind.Text,
                Text = segment.Text
              });
            }
          }

          break;
        default:
          cell.Text = ReportTableCellText.Format(row, config, groups, includeTimeInDates);
          break;
      }

      return cell;
    }

    /// <summary>Ширины колонок PDF: текстовым колонкам больше места, датам/статусам меньше.</summary>
    private static double[] BuildPdfColumnWidths(
      IList<ReportTableColumnConfig> visibleColumns,
      double contentWidth,
      bool showRowNumbers)
    {
      double numberWidth = showRowNumbers ? 28 : 0;
      double rest = contentWidth - numberWidth;

      var weights = new List<double>();
      foreach (ReportTableColumnConfig col in visibleColumns)
        weights.Add(PdfColumnWeight(col.Kind));

      double total = 0;
      foreach (double w in weights)
        total += w;
      if (total <= 0)
        total = 1;

      var widths = new List<double>();
      if (showRowNumbers)
        widths.Add(numberWidth);
      foreach (double w in weights)
        widths.Add(rest * w / total);

      return widths.ToArray();
    }

    private static double PdfColumnWeight(ReportTableColumnKind kind)
    {
      switch (kind)
      {
        case ReportTableColumnKind.Title:
        case ReportTableColumnKind.Description:
        case ReportTableColumnKind.TitleAndSnapshot:
        case ReportTableColumnKind.DescriptionAndSnapshot:
        case ReportTableColumnKind.Comments:
        case ReportTableColumnKind.CommentsAndSnapshot:
        case ReportTableColumnKind.Links:
          return 3.0;
        case ReportTableColumnKind.Snapshot:
          return 2.0;
        case ReportTableColumnKind.AssignedTo:
        case ReportTableColumnKind.Labels:
        case ReportTableColumnKind.CreationAuthor:
        case ReportTableColumnKind.ModifiedAuthor:
        case ReportTableColumnKind.Guid:
          return 1.5;
        default:
          return 1.1;
      }
    }

    private enum PdfSegmentKind
    {
      Text,
      Image
    }

    private sealed class PdfCellSegment
    {
      public PdfSegmentKind Kind { get; set; }
      public string Text { get; set; }
      public string ImagePath { get; set; }
    }

    /// <summary>Ячейка таблицы PDF.</summary>
    private sealed class PdfTableCell
    {
      public string Text { get; set; } = string.Empty;

      public List<string> ImagePaths { get; } = new List<string>();

      /// <summary>Чередующийся контент (CommentsAndSnapshot); пусто — Text + ImagePaths.</summary>
      public List<PdfCellSegment> Segments { get; } = new List<PdfCellSegment>();

      public ReportTableTextAlign Align { get; set; } = ReportTableTextAlign.Left;
    }

    private sealed class PdfDrawItem
    {
      public PdfSegmentKind Kind { get; set; }
      public List<string> Lines { get; set; }
      public string ImagePath { get; set; }
      public XSize ImageSize { get; set; }
      public double Height { get; set; }
    }

    /// <summary>
    /// Выпадающие списки Excel для статуса / типа / приоритета / меток
    /// (значения на скрытом листе _Lists).
    /// </summary>
    private static void ApplyExcelListValidations(
      XLWorkbook workbook,
      IXLWorksheet sheet,
      IList<ReportTableColumnConfig> visibleColumns,
      bool showRowNumbers,
      int firstDataRow,
      int lastDataRow)
    {
      if (visibleColumns == null || firstDataRow > lastDataRow)
        return;

      var dropdownKinds = new[]
      {
        ReportTableColumnKind.TopicStatus,
        ReportTableColumnKind.TopicType,
        ReportTableColumnKind.Priority,
        ReportTableColumnKind.Labels
      };

      bool anyDropdownColumn = visibleColumns.Any(c => dropdownKinds.Contains(c.Kind));
      if (!anyDropdownColumn)
        return;

      IXLWorksheet lists = workbook.Worksheets.Add("_Lists");
      lists.Visibility = XLWorksheetVisibility.Hidden;

      int listCol = 1;
      var listRanges = new Dictionary<ReportTableColumnKind, IXLRange>();

      void WriteList(ReportTableColumnKind kind, IEnumerable<string> names)
      {
        List<string> values = (names ?? Enumerable.Empty<string>())
          .Where(n => !string.IsNullOrWhiteSpace(n))
          .Select(n => n.Trim())
          .Distinct(StringComparer.CurrentCultureIgnoreCase)
          .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
          .ToList();
        if (values.Count == 0)
          return;

        lists.Cell(1, listCol).Value = kind.ToString();
        for (int i = 0; i < values.Count; i++)
          lists.Cell(i + 2, listCol).Value = values[i];

        listRanges[kind] = lists.Range(2, listCol, values.Count + 1, listCol);
        listCol++;
      }

      WriteList(ReportTableColumnKind.TopicStatus, Globals.AvailStatuses);
      WriteList(ReportTableColumnKind.TopicType, Globals.AvailTypes);
      WriteList(ReportTableColumnKind.Priority, Globals.AvailPriorities);
      WriteList(ReportTableColumnKind.Labels, Globals.AvailLabels);

      if (listRanges.Count == 0)
      {
        workbook.Worksheets.Delete(lists.Name);
        return;
      }

      int col = showRowNumbers ? 2 : 1;
      foreach (ReportTableColumnConfig config in visibleColumns)
      {
        if (listRanges.TryGetValue(config.Kind, out IXLRange source))
        {
          IXLRange target = sheet.Range(firstDataRow, col, lastDataRow, col);
          IXLDataValidation validation = target.CreateDataValidation();
          validation.List(source, true);
          validation.IgnoreBlanks = true;
          validation.InCellDropdown = true;
          validation.ShowErrorMessage = false;
        }

        col++;
      }
    }

    /// <summary>
    /// Настоящее условное форматирование Excel: красит всю строку данных,
    /// если ячейка поля RowColorBy равна значению из палитры Настроек.
    /// </summary>
    private static void ApplyExcelConditionalRowFormats(
      IXLWorksheet sheet,
      IList<ReportTableColumnConfig> visibleColumns,
      ReportExportContext context,
      int firstDataRow,
      int lastDataRow,
      int lastCol,
      int colorHelperCol)
    {
      if (context == null || context.RowColorBy == ReportRowColorBy.None)
        return;
      if (visibleColumns == null || firstDataRow > lastDataRow || lastCol < 1)
        return;

      ReportTableColumnKind triggerKind = ToColumnKind(context.RowColorBy);
      int triggerCol = FindColumnIndex(visibleColumns, context.ShowRowNumbers, triggerKind);
      if (triggerCol <= 0)
        return;

      string triggerLetter = GetExcelColumnLetter(triggerCol);
      string helperLetter = colorHelperCol > 0 ? GetExcelColumnLetter(colorHelperCol) : null;
      IXLRange dataRange = sheet.Range(firstDataRow, 1, lastDataRow, lastCol);

      foreach (KeyValuePair<string, string> pair in GetConditionalFillMap(context.RowColorBy))
      {
        string value = pair.Key;
        string fillHex = pair.Value;
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(fillHex))
          continue;

        // Строки продолжения держат статус в первой ячейке объединения.
        // Скрытый столбец хранит номер этой строки, INDEX читает актуальное значение.
        string formula;
        if (!string.IsNullOrEmpty(helperLetter))
        {
          formula = string.Format(
            "=IF(${0}{1}=\"\",FALSE,INDEX(${2}$1:${2}$1048576,${0}{1})=\"{3}\")",
            helperLetter,
            firstDataRow,
            triggerLetter,
            EscapeExcelFormulaString(value));
        }
        else
        {
          formula = string.Format(
            "=${0}{1}=\"{2}\"",
            triggerLetter,
            firstDataRow,
            EscapeExcelFormulaString(value));
        }

        dataRange.AddConditionalFormat()
          .WhenIsTrue(formula)
          .Fill.SetBackgroundColor(XLColor.FromHtml(fillHex));
      }
    }

    private static ReportTableColumnKind ToColumnKind(ReportRowColorBy colorBy)
    {
      switch (colorBy)
      {
        case ReportRowColorBy.TopicType:
          return ReportTableColumnKind.TopicType;
        case ReportRowColorBy.Priority:
          return ReportTableColumnKind.Priority;
        case ReportRowColorBy.Labels:
          return ReportTableColumnKind.Labels;
        default:
          return ReportTableColumnKind.TopicStatus;
      }
    }

    private static int FindColumnIndex(
      IList<ReportTableColumnConfig> visibleColumns,
      bool showRowNumbers,
      ReportTableColumnKind kind)
    {
      int col = showRowNumbers ? 2 : 1;
      foreach (ReportTableColumnConfig config in visibleColumns)
      {
        if (config.Kind == kind)
          return col;
        col++;
      }

      return -1;
    }

    private static IEnumerable<KeyValuePair<string, string>> GetConditionalFillMap(ReportRowColorBy colorBy)
    {
      IEnumerable<string> names;
      string listKind;
      switch (colorBy)
      {
        case ReportRowColorBy.TopicType:
          names = Globals.AvailTypes;
          listKind = "type";
          break;
        case ReportRowColorBy.Priority:
          names = Globals.AvailPriorities;
          listKind = "priority";
          break;
        case ReportRowColorBy.Labels:
          names = Globals.AvailLabels;
          listKind = "label";
          break;
        default:
          names = Globals.AvailStatuses;
          listKind = "status";
          break;
      }

      var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (string name in names ?? Enumerable.Empty<string>())
      {
        if (string.IsNullOrWhiteSpace(name))
          continue;
        string trimmed = name.Trim();
        if (!seen.Add(trimmed))
          continue;

        string tint = ReportRowConditionalFormat.TintHex(
          Globals.GetListColor(listKind, trimmed),
          0.22);
        yield return new KeyValuePair<string, string>(trimmed, tint);
      }
    }

    private static string EscapeExcelFormulaString(string value)
    {
      return (value ?? string.Empty).Replace("\"", "\"\"");
    }

    private static string GetExcelColumnLetter(int columnNumber)
    {
      if (columnNumber <= 0)
        return "A";

      var sb = new StringBuilder();
      int n = columnNumber;
      while (n > 0)
      {
        n--;
        sb.Insert(0, (char)('A' + n % 26));
        n /= 26;
      }

      return sb.ToString();
    }

    private static XSolidBrush CreatePdfRowFill(ReportTableRow row, ReportRowColorBy colorBy)
    {
      string fillHex = ReportRowConditionalFormat.TryGetFillHex(row, colorBy);
      if (string.IsNullOrEmpty(fillHex) || fillHex.Length != 7)
        return null;

      try
      {
        byte r = Convert.ToByte(fillHex.Substring(1, 2), 16);
        byte g = Convert.ToByte(fillHex.Substring(3, 2), 16);
        byte b = Convert.ToByte(fillHex.Substring(5, 2), 16);
        return new XSolidBrush(XColor.FromArgb(r, g, b));
      }
      catch
      {
        return null;
      }
    }

    private static void ApplyExcelAlign(IXLCell cell, ReportTableTextAlign align)
    {
      switch (align)
      {
        case ReportTableTextAlign.Center:
          cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
          break;
        case ReportTableTextAlign.Right:
          cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
          break;
        default:
          cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
          break;
      }
    }

    private static string CssAlign(ReportTableTextAlign align)
    {
      switch (align)
      {
        case ReportTableTextAlign.Center:
          return "a-center";
        case ReportTableTextAlign.Right:
          return "a-right";
        default:
          return "a-left";
      }
    }

    /// <summary>Размер бокса миниатюры Excel из слайдера «Снимки».</summary>
    private static void ResolveExcelImageBox(double snapshotMaxHeight, out int maxHeightPx, out int maxWidthPx)
    {
      double clamped = ReportTableSettings.ClampSnapshotMaxHeight(snapshotMaxHeight);
      maxHeightPx = Math.Max(1, (int)Math.Round(clamped));
      maxWidthPx = Math.Max(1, (int)Math.Round(clamped * ImageBoxAspect));
    }

    /// <summary>Колонка, содержимое которой может переноситься на строки продолжения.</summary>
    private static bool IsExcelFlowingColumn(ReportTableColumnKind kind)
    {
      return kind == ReportTableColumnKind.Snapshot
             || kind == ReportTableColumnKind.DescriptionAndSnapshot
             || kind == ReportTableColumnKind.TitleAndSnapshot
             || kind == ReportTableColumnKind.CommentsAndSnapshot;
    }

    /// <summary>Задаёт ширину колонок до укладки: от неё зависят перенос текста и сетка снимков.</summary>
    private static void PrepareExcelExportColumnWidths(
      IXLWorksheet sheet,
      IList<ReportTableColumnConfig> visibleColumns,
      bool showRowNumbers,
      int imageMaxWidthPx)
    {
      int c = 1;
      if (showRowNumbers)
      {
        sheet.Column(c).Width = 6;
        c++;
      }

      int imageColPx = imageMaxWidthPx + ExcelImagePaddingPx * 2;
      int commentColPx = Math.Max(
        imageColPx,
        ExcelCommentColumnChars * ExcelColumnMaxDigitWidthPx + ExcelImagePaddingPx * 2);

      foreach (ReportTableColumnConfig config in visibleColumns)
      {
        if (config.Kind == ReportTableColumnKind.CommentsAndSnapshot)
          sheet.Column(c).Width = ExcelColumnWidthFromPixels(commentColPx);
        else if (IsExcelFlowingColumn(config.Kind))
          sheet.Column(c).Width = ExcelColumnWidthFromPixels(imageColPx);
        else
          sheet.Column(c).Width = Math.Max(sheet.Column(c).Width, 24);

        c++;
      }
    }

    /// <summary>
    /// Пишет одно замечание: реквизиты на первой строке, снимки и комментарии
    /// при необходимости продолжаются ниже. Возвращает число занятых строк листа.
    /// </summary>
    private static int WriteExcelIssue(
      IXLWorksheet sheet,
      int startRow,
      ReportTableRow row,
      IList<ReportTableColumnConfig> visibleColumns,
      IList<ReportTableUserGroup> commentGroups,
      ReportExportContext context,
      int imageMaxWidthPx,
      int imageMaxHeightPx,
      int maxRowPx,
      IDictionary<int, int> imageColumnWidthPx)
    {
      int colCount = visibleColumns.Count + (context.ShowRowNumbers ? 1 : 0);
      var flowing = new Dictionary<int, List<ExcelSheetSlice>>();
      var identityText = new Dictionary<int, string>();
      int identityHeightPx = ExcelTextLinePx + ExcelImagePaddingPx * 2;

      int c = 1;
      if (context.ShowRowNumbers)
      {
        identityText[c] = row.RowNumber.ToString();
        c++;
      }

      foreach (ReportTableColumnConfig config in visibleColumns)
      {
        int columnWidthPx = Math.Max(1, ExcelColumnWidthToPixels(sheet.Column(c).Width));
        if (IsExcelFlowingColumn(config.Kind))
        {
          flowing[c] = BuildExcelFlowingSlices(
            row,
            config,
            commentGroups,
            context.IncludeTimeInDates,
            columnWidthPx,
            imageMaxWidthPx,
            imageMaxHeightPx,
            maxRowPx);
        }
        else
        {
          string text = ReportTableCellText.Format(
            row, config, commentGroups, context.IncludeTimeInDates);
          identityText[c] = text ?? string.Empty;
          identityHeightPx = Math.Max(
            identityHeightPx,
            MeasureExcelTextHeightPx(text, columnWidthPx));
        }

        c++;
      }

      int span = 1;
      foreach (List<ExcelSheetSlice> slices in flowing.Values)
        span = Math.Max(span, slices.Count);

      var rowHeightsPx = new int[span];
      for (int i = 0; i < span; i++)
      {
        int height = ExcelTextLinePx;
        foreach (List<ExcelSheetSlice> slices in flowing.Values)
        {
          if (i < slices.Count)
            height = Math.Max(height, slices[i].ContentHeightPx);
        }

        rowHeightsPx[i] = Math.Min(maxRowPx, Math.Max(height, ExcelTextLinePx));
      }

      span = ExpandExcelSpanForIdentity(rowHeightsPx, identityHeightPx, maxRowPx, out rowHeightsPx);

      for (int i = 0; i < span; i++)
      {
        int sheetRow = startRow + i;
        for (int col = 1; col <= colCount; col++)
        {
          IXLCell cell = sheet.Cell(sheetRow, col);
          ReportTableColumnConfig config = GetExcelColumnConfig(visibleColumns, context.ShowRowNumbers, col);
          if (config != null)
            ApplyExcelAlign(cell, config.TextAlign);
          else
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

          cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
          cell.Style.Alignment.WrapText = true;
          ApplyExcelGridBorder(cell);

          if (flowing.TryGetValue(col, out List<ExcelSheetSlice> slices))
          {
            ExcelSheetSlice slice = i < slices.Count ? slices[i] : null;
            WriteExcelFlowingSlice(sheet, cell, slice, imageColumnWidthPx);
          }
          else if (i == 0 && identityText.TryGetValue(col, out string text))
          {
            if (context.ShowRowNumbers && col == 1)
              cell.Value = row.RowNumber;
            else
              cell.Value = text;
          }
        }

        sheet.Row(sheetRow).Height = ExcelRowHeightFromPixels(rowHeightsPx[i]);
      }

      if (span > 1)
      {
        for (int col = 1; col <= colCount; col++)
        {
          if (flowing.ContainsKey(col))
            continue;

          IXLRange range = sheet.Range(startRow, col, startRow + span - 1, col);
          range.Merge();
          range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
          range.Style.Alignment.WrapText = true;
          ApplyExcelGridBorder(range);
        }
      }

      return span;
    }

    private static ReportTableColumnConfig GetExcelColumnConfig(
      IList<ReportTableColumnConfig> visibleColumns,
      bool showRowNumbers,
      int column)
    {
      int index = showRowNumbers ? column - 2 : column - 1;
      if (index < 0 || index >= visibleColumns.Count)
        return null;
      return visibleColumns[index];
    }

    /// <summary>Добавляет высоту и строки, чтобы объединённые реквизиты вместили текст.</summary>
    private static int ExpandExcelSpanForIdentity(
      int[] rowHeightsPx,
      int identityHeightPx,
      int maxRowPx,
      out int[] expandedHeightsPx)
    {
      var heights = new List<int>(rowHeightsPx ?? Array.Empty<int>());
      if (heights.Count == 0)
        heights.Add(ExcelTextLinePx);

      int total = 0;
      foreach (int h in heights)
        total += h;

      while (total < identityHeightPx)
      {
        int last = heights.Count - 1;
        if (heights[last] < maxRowPx)
        {
          int grow = Math.Min(maxRowPx - heights[last], identityHeightPx - total);
          heights[last] += grow;
          total += grow;
        }
        else
        {
          int next = Math.Min(maxRowPx, Math.Max(ExcelTextLinePx, identityHeightPx - total));
          heights.Add(next);
          total += next;
        }
      }

      expandedHeightsPx = heights.ToArray();
      return expandedHeightsPx.Length;
    }

    private static List<ExcelSheetSlice> BuildExcelFlowingSlices(
      ReportTableRow row,
      ReportTableColumnConfig config,
      IList<ReportTableUserGroup> groups,
      bool includeTimeInDates,
      int columnWidthPx,
      int imageMaxWidthPx,
      int imageMaxHeightPx,
      int maxRowPx)
    {
      if (config.Kind == ReportTableColumnKind.CommentsAndSnapshot)
      {
        return BuildExcelCommentsSnapshotSlices(
          row, config, groups, columnWidthPx, imageMaxWidthPx, imageMaxHeightPx, maxRowPx);
      }

      string text = string.Empty;
      if (config.Kind == ReportTableColumnKind.DescriptionAndSnapshot
          || config.Kind == ReportTableColumnKind.TitleAndSnapshot)
      {
        text = ReportTableCellText.Format(row, config, groups, includeTimeInDates);
      }

      var slices = new List<ExcelSheetSlice>();
      int imageStartY = ExcelImagePaddingPx;
      if (!string.IsNullOrWhiteSpace(text))
      {
        List<string> textChunks = SplitExcelTextToRowChunks(text, columnWidthPx, maxRowPx);
        for (int i = 0; i < textChunks.Count; i++)
        {
          slices.Add(new ExcelSheetSlice
          {
            Text = textChunks[i],
            ContentHeightPx = MeasureExcelTextHeightPx(textChunks[i], columnWidthPx)
          });
        }

        imageStartY = slices[slices.Count - 1].ContentHeightPx + ExcelImageGapPx;
      }

      List<ExcelSheetSlice> imageSlices = PackExcelSnapshots(
        row.GetExistingSnapshotPaths(),
        columnWidthPx,
        imageMaxWidthPx,
        imageMaxHeightPx,
        maxRowPx,
        slices.Count == 0 ? ExcelImagePaddingPx : imageStartY);

      if (imageSlices.Count == 0)
      {
        if (slices.Count == 0)
          slices.Add(new ExcelSheetSlice { ContentHeightPx = ExcelTextLinePx });
        return slices;
      }

      if (slices.Count == 0)
        return imageSlices;

      ExcelSheetSlice lastText = slices[slices.Count - 1];
      ExcelSheetSlice firstImages = imageSlices[0];
      if (lastText.ContentHeightPx + firstImages.ContentHeightPx - ExcelImagePaddingPx <= maxRowPx
          && firstImages.Pictures.Count > 0
          && firstImages.Pictures[0].OffsetY >= lastText.ContentHeightPx)
      {
        lastText.Pictures.AddRange(firstImages.Pictures);
        lastText.ContentHeightPx = Math.Max(lastText.ContentHeightPx, firstImages.ContentHeightPx);
        for (int i = 1; i < imageSlices.Count; i++)
          slices.Add(imageSlices[i]);
      }
      else
      {
        slices.AddRange(imageSlices);
      }

      return slices;
    }

    /// <summary>
    /// CommentsAndSnapshot: блоки как в таблице. Текст блока сверху, снимок под ним.
    /// </summary>
    private static List<ExcelSheetSlice> BuildExcelCommentsSnapshotSlices(
      ReportTableRow row,
      ReportTableColumnConfig config,
      IList<ReportTableUserGroup> groups,
      int columnWidthPx,
      int imageMaxWidthPx,
      int imageMaxHeightPx,
      int maxRowPx)
    {
      var slices = new List<ExcelSheetSlice>();
      IReadOnlyList<ReportTableCommentsSnapshotHelper.UiBlock> blocks =
        row?.Issue != null
          ? ReportTableCommentsSnapshotHelper.BuildUiBlocks(row.Issue, config, groups)
          : Array.Empty<ReportTableCommentsSnapshotHelper.UiBlock>();

      if (blocks.Count == 0 && row != null)
      {
        foreach (string path in row.GetExistingSnapshotPaths())
        {
          blocks = blocks.Concat(new[]
          {
            new ReportTableCommentsSnapshotHelper.UiBlock { ImagePath = path }
          }).ToList();
        }
      }

      foreach (ReportTableCommentsSnapshotHelper.UiBlock block in blocks)
      {
        bool hasImage = !string.IsNullOrWhiteSpace(block.ImagePath) && File.Exists(block.ImagePath);
        if (!hasImage)
        {
          if (string.IsNullOrWhiteSpace(block.Text))
            continue;
          slices.AddRange(SplitExcelTextSlices(block.Text, columnWidthPx, maxRowPx));
          continue;
        }

        if (!TryMeasureFittedImage(
              block.ImagePath,
              imageMaxWidthPx,
              imageMaxHeightPx,
              maxRowPx,
              out int imgW,
              out int imgH))
        {
          if (!string.IsNullOrWhiteSpace(block.Text))
            slices.AddRange(SplitExcelTextSlices(block.Text, columnWidthPx, maxRowPx));
          continue;
        }

        int textBudget = Math.Max(
          0,
          maxRowPx - ExcelImagePaddingPx - imgH - ExcelImageGapPx - ExcelImagePaddingPx);
        string head = block.Text ?? string.Empty;
        string tail = string.Empty;
        if (!string.IsNullOrWhiteSpace(head) && MeasureExcelTextHeightPx(head, columnWidthPx) > textBudget)
          SplitExcelTextByHeight(head, columnWidthPx, textBudget, out head, out tail);

        int textHeight = string.IsNullOrWhiteSpace(head)
          ? ExcelImagePaddingPx
          : MeasureExcelTextHeightPx(head, columnWidthPx);
        int imageOffsetY = string.IsNullOrWhiteSpace(head)
          ? ExcelImagePaddingPx
          : textHeight + ExcelImageGapPx;

        slices.Add(new ExcelSheetSlice
        {
          Text = head ?? string.Empty,
          ContentHeightPx = imageOffsetY + imgH + ExcelImagePaddingPx,
          Pictures =
          {
            new ExcelSlicePicture
            {
              Path = block.ImagePath,
              OffsetX = ExcelImagePaddingPx,
              OffsetY = imageOffsetY,
              Width = imgW,
              Height = imgH
            }
          }
        });

        if (!string.IsNullOrWhiteSpace(tail))
          slices.AddRange(SplitExcelTextSlices(tail, columnWidthPx, maxRowPx));
      }

      if (slices.Count == 0)
        slices.Add(new ExcelSheetSlice { ContentHeightPx = ExcelTextLinePx });

      return slices;
    }

    private static List<ExcelSheetSlice> PackExcelSnapshots(
      IReadOnlyList<string> imagePaths,
      int columnWidthPx,
      int imageMaxWidthPx,
      int imageMaxHeightPx,
      int maxRowPx,
      int startOffsetY)
    {
      var slices = new List<ExcelSheetSlice>();
      if (imagePaths == null || imagePaths.Count == 0)
        return slices;

      var current = new ExcelSheetSlice { ContentHeightPx = Math.Max(startOffsetY, ExcelImagePaddingPx) };
      int x = ExcelImagePaddingPx;
      int y = Math.Max(startOffsetY, ExcelImagePaddingPx);
      int rowBandHeight = 0;

      foreach (string imagePath in imagePaths)
      {
        if (!TryMeasureFittedImage(
              imagePath, imageMaxWidthPx, imageMaxHeightPx, maxRowPx, out int imgW, out int imgH))
          continue;

        bool placed = false;
        int guard = 0;
        while (!placed && guard++ < 8)
        {
          bool wrap = x > ExcelImagePaddingPx && x + imgW + ExcelImagePaddingPx > columnWidthPx;
          if (wrap)
          {
            x = ExcelImagePaddingPx;
            y += rowBandHeight + ExcelImageGapPx;
            rowBandHeight = 0;
          }

          bool overflow = y + imgH + ExcelImagePaddingPx > maxRowPx;
          if (overflow)
          {
            if (current.Pictures.Count > 0)
            {
              current.ContentHeightPx = Math.Max(
                current.ContentHeightPx,
                y + rowBandHeight + ExcelImagePaddingPx);
              slices.Add(current);
              current = new ExcelSheetSlice { ContentHeightPx = ExcelImagePaddingPx };
            }

            x = ExcelImagePaddingPx;
            y = ExcelImagePaddingPx;
            rowBandHeight = 0;
            continue;
          }

          current.Pictures.Add(new ExcelSlicePicture
          {
            Path = imagePath,
            OffsetX = x,
            OffsetY = y,
            Width = imgW,
            Height = imgH
          });
          x += imgW + ExcelImageGapPx;
          rowBandHeight = Math.Max(rowBandHeight, imgH);
          current.ContentHeightPx = Math.Max(
            current.ContentHeightPx,
            y + rowBandHeight + ExcelImagePaddingPx);
          placed = true;
        }
      }

      if (current.Pictures.Count > 0)
        slices.Add(current);

      return slices;
    }

    private static void WriteExcelFlowingSlice(
      IXLWorksheet sheet,
      IXLCell cell,
      ExcelSheetSlice slice,
      IDictionary<int, int> imageColumnWidthPx)
    {
      if (slice == null)
        return;

      if (!string.IsNullOrEmpty(slice.Text))
        cell.Value = slice.Text;

      foreach (ExcelSlicePicture spec in slice.Pictures)
      {
        ExcelPlacedPicture placed = TryPlaceSizedPicture(
          sheet, cell, spec.Path, spec.OffsetX, spec.OffsetY, spec.Width, spec.Height);
        if (placed == null)
          continue;

        int widthPx = spec.OffsetX + spec.Width + ExcelImagePaddingPx;
        if (!imageColumnWidthPx.TryGetValue(placed.Column, out int current) || widthPx > current)
          imageColumnWidthPx[placed.Column] = widthPx;
      }
    }

    /// <summary>Ставит снимок в ячейку с заданным смещением и размером.</summary>
    private static ExcelPlacedPicture TryPlaceSizedPicture(
      IXLWorksheet sheet,
      IXLCell cell,
      string imagePath,
      int offsetX,
      int offsetY,
      int width,
      int height)
    {
      try
      {
        IXLPicture picture = sheet.AddPicture(imagePath);
        picture.MoveTo(cell, offsetX, offsetY);
        picture.WithSize(Math.Max(1, width), Math.Max(1, height));
        picture.WithPlacement(XLPicturePlacement.Move);
        return new ExcelPlacedPicture
        {
          Picture = picture,
          Column = cell.Address.ColumnNumber,
          OffsetX = offsetX,
          OffsetY = offsetY
        };
      }
      catch
      {
        // Битый снимок пропускаем
        return null;
      }
    }

    /// <summary>Вписывает картинку в бокс, пропорции сохраняет, мелкие не растягивает.</summary>
    private static bool TryMeasureFittedImage(
      string imagePath,
      int maxWidthPx,
      int maxHeightPx,
      int maxRowPx,
      out int width,
      out int height)
    {
      width = 0;
      height = 0;
      if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        return false;

      try
      {
        int originalWidth;
        int originalHeight;
        using (Image image = Image.FromFile(imagePath))
        {
          originalWidth = Math.Max(1, image.Width);
          originalHeight = Math.Max(1, image.Height);
        }

        double scale = Math.Min(
          Math.Min(maxWidthPx / (double)originalWidth, maxHeightPx / (double)originalHeight),
          1.0);
        width = Math.Max(1, (int)Math.Round(originalWidth * scale));
        height = Math.Max(1, (int)Math.Round(originalHeight * scale));

        int maxImageHeight = Math.Max(1, maxRowPx - ExcelImagePaddingPx * 2);
        if (height > maxImageHeight)
        {
          double shrink = maxImageHeight / (double)height;
          width = Math.Max(1, (int)Math.Round(width * shrink));
          height = maxImageHeight;
        }

        return true;
      }
      catch
      {
        return false;
      }
    }

    private static List<ExcelSheetSlice> SplitExcelTextSlices(
      string text,
      int columnWidthPx,
      int maxRowPx)
    {
      var slices = new List<ExcelSheetSlice>();
      foreach (string chunk in SplitExcelTextToRowChunks(text, columnWidthPx, maxRowPx))
      {
        slices.Add(new ExcelSheetSlice
        {
          Text = chunk,
          ContentHeightPx = MeasureExcelTextHeightPx(chunk, columnWidthPx)
        });
      }

      return slices;
    }

    private static List<string> SplitExcelTextToRowChunks(
      string text,
      int columnWidthPx,
      int maxRowPx)
    {
      var chunks = new List<string>();
      string rest = text ?? string.Empty;
      int guard = 0;
      while (!string.IsNullOrEmpty(rest) && guard++ < 10000)
      {
        SplitExcelTextByHeight(rest, columnWidthPx, maxRowPx, out string head, out rest);
        if (string.IsNullOrEmpty(head))
        {
          chunks.Add(rest);
          break;
        }

        chunks.Add(head);
      }

      if (chunks.Count == 0)
        chunks.Add(string.Empty);
      return chunks;
    }

    private static void SplitExcelTextByHeight(
      string text,
      int columnWidthPx,
      int maxHeightPx,
      out string head,
      out string tail)
    {
      head = string.Empty;
      tail = string.Empty;
      if (string.IsNullOrEmpty(text))
        return;

      List<string> lines = WrapExcelTextLines(text, columnWidthPx);
      int maxLines = Math.Max(1, (Math.Max(maxHeightPx, ExcelTextLinePx) - ExcelImagePaddingPx * 2) / ExcelTextLinePx);
      if (lines.Count <= maxLines)
      {
        head = text;
        return;
      }

      head = string.Join("\n", lines.Take(maxLines));
      tail = string.Join("\n", lines.Skip(maxLines));
    }

    private static int MeasureExcelTextHeightPx(string text, int columnWidthPx)
    {
      if (string.IsNullOrWhiteSpace(text))
        return ExcelImagePaddingPx * 2;

      int lines = Math.Max(1, WrapExcelTextLines(text, columnWidthPx).Count);
      return ExcelImagePaddingPx + lines * ExcelTextLinePx + ExcelImagePaddingPx;
    }

    private static List<string> WrapExcelTextLines(string text, int columnWidthPx)
    {
      var result = new List<string>();
      int charsPerLine = Math.Max(
        8,
        (Math.Max(columnWidthPx, ExcelColumnMaxDigitWidthPx) - ExcelImagePaddingPx * 2)
        / ExcelColumnMaxDigitWidthPx);

      string normalized = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
      foreach (string paragraph in normalized.Split('\n'))
      {
        if (paragraph.Length == 0)
        {
          result.Add(string.Empty);
          continue;
        }

        int index = 0;
        while (index < paragraph.Length)
        {
          int take = Math.Min(charsPerLine, paragraph.Length - index);
          result.Add(paragraph.Substring(index, take));
          index += take;
        }
      }

      if (result.Count == 0)
        result.Add(string.Empty);
      return result;
    }

    /// <summary>Расширяет столбец, если снимок шире текущей ячейки.</summary>
    private static void WidenExcelColumnsForPictures(
      IXLWorksheet sheet,
      IDictionary<int, int> imageColumnWidthPx)
    {
      if (sheet == null || imageColumnWidthPx == null || imageColumnWidthPx.Count == 0)
        return;

      foreach (KeyValuePair<int, int> pair in imageColumnWidthPx)
      {
        IXLColumn column = sheet.Column(pair.Key);
        int currentPx = ExcelColumnWidthToPixels(column.Width);
        if (pair.Value <= currentPx)
          continue;

        column.Width = Math.Min(ExcelMaxColumnWidth, ExcelColumnWidthFromPixels(pair.Value));
      }
    }

    /// <summary>Высота строки Excel в пунктах из высоты содержимого в пикселях.</summary>
    private static double ExcelRowHeightFromPixels(int pixels)
    {
      double points = Math.Max(0, pixels) * 72.0 / 96.0;
      return Math.Min(Math.Max(points, 15), ExcelMaxRowHeightPt);
    }

    private static int ExcelRowHeightToPixels(double points)
    {
      return Math.Max(1, (int)Math.Floor(points * 96.0 / 72.0));
    }

    /// <summary>Ширина столбца Excel (Calibri 11) из ширины в пикселях, с небольшим запасом.</summary>
    private static double ExcelColumnWidthFromPixels(int pixels)
    {
      if (pixels <= 0)
        return 0;

      double width = pixels < ExcelColumnMaxDigitWidthPx + ExcelImagePaddingPx
        ? pixels / 12.0
        : (pixels - ExcelImagePaddingPx) / (double)ExcelColumnMaxDigitWidthPx;
      width = Math.Ceiling((width + 0.25) * 100.0) / 100.0;
      return Math.Min(ExcelMaxColumnWidth, Math.Max(width, 0));
    }

    private static int ExcelColumnWidthToPixels(double width)
    {
      if (width <= 0)
        return 0;

      double pixels = Math.Truncate(
        ((256.0 * width + Math.Truncate(128.0 / ExcelColumnMaxDigitWidthPx)) / 256.0)
        * ExcelColumnMaxDigitWidthPx);
      return Math.Max(0, (int)pixels);
    }

    private sealed class ExcelPlacedPicture
    {
      public IXLPicture Picture { get; set; }
      public int Column { get; set; }
      public int OffsetX { get; set; }
      public int OffsetY { get; set; }
    }

    /// <summary>Фрагмент содержимого колонки Excel, который укладывается в одну строку листа.</summary>
    private sealed class ExcelSheetSlice
    {
      public string Text { get; set; } = string.Empty;
      public int ContentHeightPx { get; set; }
      public List<ExcelSlicePicture> Pictures { get; } = new List<ExcelSlicePicture>();
    }

    private sealed class ExcelSlicePicture
    {
      public string Path { get; set; }
      public int OffsetX { get; set; }
      public int OffsetY { get; set; }
      public int Width { get; set; }
      public int Height { get; set; }
    }

    private static string RenderHtmlCell(
      ReportTableRow row,
      ReportTableColumnConfig config,
      IList<ReportTableUserGroup> groups,
      bool includeTimeInDates)
    {
      if (config.Kind == ReportTableColumnKind.Snapshot)
        return RenderHtmlImages(row.GetExistingSnapshotPaths());

      if (config.Kind == ReportTableColumnKind.DescriptionAndSnapshot)
      {
        return "<div class=\"desc\">"
               + HtmlEncode(ReportTableCellText.Format(row, config, groups, includeTimeInDates))
               + "</div>"
               + RenderHtmlImages(row.GetExistingSnapshotPaths());
      }

      if (config.Kind == ReportTableColumnKind.TitleAndSnapshot)
      {
        return "<div class=\"desc\">"
               + HtmlEncode(ReportTableCellText.Format(row, config, groups, includeTimeInDates))
               + "</div>"
               + RenderHtmlImages(row.GetExistingSnapshotPaths());
      }

      if (config.Kind == ReportTableColumnKind.CommentsAndSnapshot)
      {
        var sb = new StringBuilder();
        foreach (ReportTableCommentsSnapshotHelper.Segment segment in
                 ReportTableCommentsSnapshotHelper.BuildSegments(row.Issue, config, groups))
        {
          if (segment.Kind == ReportTableCommentsSnapshotHelper.SegmentKind.Image)
            sb.Append(RenderHtmlImage(segment.ImagePath));
          else if (!string.IsNullOrWhiteSpace(segment.Text))
            sb.Append("<div class=\"desc\">").Append(HtmlEncode(segment.Text)).Append("</div>");
        }

        return sb.ToString();
      }

      return "<div class=\"desc\">"
             + HtmlEncode(ReportTableCellText.Format(row, config, groups, includeTimeInDates))
             + "</div>";
    }

    private static string RenderHtmlImages(IReadOnlyList<string> paths)
    {
      if (paths == null || paths.Count == 0)
        return string.Empty;

      var sb = new StringBuilder();
      foreach (string path in paths)
        sb.Append(RenderHtmlImage(path));
      return sb.ToString();
    }

    private static string RenderHtmlImage(string path)
    {
      if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        return string.Empty;

      try
      {
        byte[] bytes = File.ReadAllBytes(path);
        string mime = "image/png";
        string ext = Path.GetExtension(path)?.ToLowerInvariant();
        if (ext == ".jpg" || ext == ".jpeg")
          mime = "image/jpeg";
        else if (ext == ".gif")
          mime = "image/gif";
        else if (ext == ".bmp")
          mime = "image/bmp";

        return "<img class=\"snap\" alt=\"\" src=\"data:" + mime + ";base64,"
               + Convert.ToBase64String(bytes) + "\"/>";
      }
      catch
      {
        return string.Empty;
      }
    }

    private static string HtmlEncode(string value)
    {
      return WebUtility.HtmlEncode(value ?? string.Empty);
    }
  }
}
