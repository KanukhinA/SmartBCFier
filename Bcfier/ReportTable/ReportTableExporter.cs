using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Bcfier.Data;
using Bcfier.Localization;
using ClosedXML.Excel;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Bcfier.ReportTable
{
  /// <summary>Экспорт табличного режима в Excel (.xlsx), HTML и PDF.</summary>
  public static class ReportTableExporter
  {
    /// <summary>Прежние пропорции бокса миниатюры (ширина / высота).</summary>
    private const double ImageBoxAspect = 160.0 / 96.0;

    /// <summary>Перевод высоты картинки (px) в высоту строки Excel (points), как при 96px → 90pt.</summary>
    private const double ImagePxToExcelRowPt = 90.0 / 96.0;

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

      using (var workbook = new XLWorkbook())
      {
        IXLWorksheet sheet = workbook.Worksheets.Add("BCF");
        int r = 1;

        r = WriteExcelProtocolHeader(sheet, context, gridColCount, r);
        WriteExcelGridHeader(sheet, visibleColumns, context.ShowRowNumbers, r);
        r++;
        int firstDataRow = r;

        foreach (ReportTableRow row in exportRows)
        {
          int c = 1;
          if (context.ShowRowNumbers)
          {
            IXLCell numCell = sheet.Cell(r, c);
            numCell.Value = row.RowNumber;
            numCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            numCell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ApplyExcelGridBorder(numCell);
            c++;
          }

          bool hasImage = false;
          int imageCount = 0;
          int textOffsetForRow = 4;
          foreach (ReportTableColumnConfig config in visibleColumns)
          {
            IXLCell cell = sheet.Cell(r, c);
            ApplyExcelAlign(cell, config.TextAlign);
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ApplyExcelGridBorder(cell);

            if (config.Kind == ReportTableColumnKind.Snapshot)
            {
              int added = TryAddPictures(
                sheet, cell, row.GetExistingSnapshotPaths(),
                imageMaxWidthPx, imageMaxHeightPx, offsetY: 4);
              hasImage = added > 0 || hasImage;
              imageCount = Math.Max(imageCount, added);
            }
            else if (config.Kind == ReportTableColumnKind.DescriptionAndSnapshot)
            {
              cell.Value = ReportTableCellText.Format(
                row, config, commentGroups, context.IncludeTimeInDates);
              cell.Style.Alignment.WrapText = true;
              int added = TryAddPictures(
                sheet, cell, row.GetExistingSnapshotPaths(),
                imageMaxWidthPx, imageMaxHeightPx, offsetY: 18);
              hasImage = added > 0 || hasImage;
              imageCount = Math.Max(imageCount, added);
              textOffsetForRow = Math.Max(textOffsetForRow, 18);
            }
            else if (config.Kind == ReportTableColumnKind.TitleAndSnapshot)
            {
              cell.Value = ReportTableCellText.Format(
                row, config, commentGroups, context.IncludeTimeInDates);
              cell.Style.Alignment.WrapText = true;
              int added = TryAddPictures(
                sheet, cell, row.GetExistingSnapshotPaths(),
                imageMaxWidthPx, imageMaxHeightPx, offsetY: 18);
              hasImage = added > 0 || hasImage;
              imageCount = Math.Max(imageCount, added);
              textOffsetForRow = Math.Max(textOffsetForRow, 18);
            }
            else
            {
              cell.Value = ReportTableCellText.Format(
                row, config, commentGroups, context.IncludeTimeInDates);
              cell.Style.Alignment.WrapText = true;
            }

            c++;
          }

          if (hasImage)
          {
            // Высота строки под стопку миниатюр выбранного размера (+ зазор и место под текст).
            double rowPt = ImagePxToExcelRowPt
              * ((imageMaxHeightPx + 6) * Math.Max(imageCount, 1) + textOffsetForRow);
            sheet.Row(r).Height = Math.Min(Math.Max(rowPt, 15), 409);
          }

          r++;
        }

        int lastDataRow = Math.Max(firstDataRow, r - 1);
        // Запас строк под правки в Excel: выпадающие списки и CF действуют и ниже данных.
        int validationLastRow = Math.Max(lastDataRow, firstDataRow + Math.Max(exportRows.Count, 1) + 49);

        ApplyExcelListValidations(
          workbook, sheet, visibleColumns, context.ShowRowNumbers, firstDataRow, validationLastRow);
        ApplyExcelConditionalRowFormats(
          sheet, visibleColumns, context, firstDataRow, validationLastRow, gridColCount);

        sheet.Columns().AdjustToContents(1, 48);
        if (context.ShowRowNumbers)
          sheet.Column(1).Width = 6;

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

      // Одна строка таблицы: измеряем все ячейки, при нехватке места переносим на новую страницу.
      void DrawGridRow(
        IList<PdfTableCell> cells,
        IList<double> widths,
        bool isHeader,
        Action repeatHeader,
        XSolidBrush rowFill = null)
      {
        XFont font = isHeader ? headFont : textFont;
        var cellLines = new List<List<string>>();
        var cellImageSizes = new List<List<XSize>>();
        double rowHeight = PdfCellPadding * 2;
        const double imageGap = 4;

        for (int i = 0; i < cells.Count; i++)
        {
          double inner = widths[i] - PdfCellPadding * 2;
          List<string> lines = WrapText(cells[i].Text, font, inner);
          var sizes = new List<XSize>();
          foreach (string imagePath in cells[i].ImagePaths)
          {
            XSize size = MeasureImage(imagePath, inner);
            if (size.Height > 0)
              sizes.Add(size);
          }

          cellLines.Add(lines);
          cellImageSizes.Add(sizes);

          double height = PdfCellPadding * 2 + lines.Count * PdfLineHeight;
          if (sizes.Count > 0)
          {
            if (lines.Count > 0)
              height += 4;
            for (int s = 0; s < sizes.Count; s++)
            {
              height += sizes[s].Height;
              if (s < sizes.Count - 1)
                height += imageGap;
            }
          }

          rowHeight = Math.Max(rowHeight, height);
        }

        double usable = pageHeight - PdfMargin * 2;
        if (rowHeight > usable)
          rowHeight = usable;

        if (y + rowHeight > pageHeight - PdfMargin)
        {
          NewPage();
          repeatHeader?.Invoke();
        }

        double x = PdfMargin;
        for (int i = 0; i < cells.Count; i++)
        {
          gfx.DrawRectangle(XPens.Black, x, y, widths[i], rowHeight);
          if (isHeader)
            gfx.DrawRectangle(headerFill, x + 0.5, y + 0.5, widths[i] - 1, rowHeight - 1);
          else if (rowFill != null)
            gfx.DrawRectangle(rowFill, x + 0.5, y + 0.5, widths[i] - 1, rowHeight - 1);

          double textY = y + PdfCellPadding;
          double inner = widths[i] - PdfCellPadding * 2;
          XStringFormat format = cells[i].Align == ReportTableTextAlign.Center
            ? XStringFormats.TopCenter
            : cells[i].Align == ReportTableTextAlign.Right
              ? XStringFormats.TopRight
              : XStringFormats.TopLeft;

          foreach (string line in cellLines[i])
          {
            if (textY + PdfLineHeight > y + rowHeight - PdfCellPadding + 1)
              break;
            gfx.DrawString(line, font, XBrushes.Black,
              new XRect(x + PdfCellPadding, textY, inner, PdfLineHeight), format);
            textY += PdfLineHeight;
          }

          IReadOnlyList<string> paths = cells[i].ImagePaths;
          IList<XSize> sizes = cellImageSizes[i];
          for (int s = 0; s < sizes.Count && s < paths.Count; s++)
          {
            if (textY + sizes[s].Height > y + rowHeight - PdfCellPadding + 1)
              break;

            try
            {
              using (XImage image = XImage.FromFile(paths[s]))
              {
                gfx.DrawImage(image, x + PdfCellPadding, textY + 2,
                  sizes[s].Width, sizes[s].Height);
              }
            }
            catch
            {
              // Битый снимок не должен прерывать экспорт
            }

            textY += sizes[s].Height + imageGap;
          }

          x += widths[i];
        }

        y += rowHeight;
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

    /// <summary>Ячейка таблицы PDF.</summary>
    private sealed class PdfTableCell
    {
      public string Text { get; set; } = string.Empty;

      public List<string> ImagePaths { get; } = new List<string>();

      public ReportTableTextAlign Align { get; set; } = ReportTableTextAlign.Left;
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
      int lastCol)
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
      IXLRange dataRange = sheet.Range(firstDataRow, 1, lastDataRow, lastCol);

      foreach (KeyValuePair<string, string> pair in GetConditionalFillMap(context.RowColorBy))
      {
        string value = pair.Key;
        string fillHex = pair.Value;
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(fillHex))
          continue;

        // Относительная строка = первая строка диапазона; Excel сдвигает по строкам сам.
        string formula = string.Format(
          "=${0}{1}=\"{2}\"",
          triggerLetter,
          firstDataRow,
          EscapeExcelFormulaString(value));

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

    /// <summary>Вставляет все снимки замечания в ячейку Excel (друг под другом).</summary>
    private static int TryAddPictures(
      IXLWorksheet sheet,
      IXLCell cell,
      IReadOnlyList<string> imagePaths,
      int maxWidthPx,
      int maxHeightPx,
      int offsetY = 4)
    {
      if (imagePaths == null || imagePaths.Count == 0)
        return 0;

      int added = 0;
      int y = offsetY;
      foreach (string imagePath in imagePaths)
      {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
          continue;

        try
        {
          sheet.AddPicture(imagePath)
            .MoveTo(cell, 4, y)
            .WithSize(maxWidthPx, maxHeightPx);
          added++;
          y += maxHeightPx + 6;
        }
        catch
        {
          // Битый снимок пропускаем
        }
      }

      return added;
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
