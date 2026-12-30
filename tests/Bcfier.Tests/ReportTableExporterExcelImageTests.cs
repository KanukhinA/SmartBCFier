using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.ReportTable;
using ClosedXML.Excel;
using ClosedXML.Excel.Drawings;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportTableExporterExcelImageTests : IDisposable
  {
    private readonly string _tempDir;

    public ReportTableExporterExcelImageTests()
    {
      _tempDir = Path.Combine(Path.GetTempPath(), "bcfier-xlsx-img-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
      try
      {
        if (Directory.Exists(_tempDir))
          Directory.Delete(_tempDir, true);
      }
      catch
      {
        // ignore
      }
    }

    [Fact]
    public void ExportExcel_WideSnapshots_WidenColumnsAndStayInsideCells()
    {
      string wide = CreatePng("wide.png", 800, 240);
      string tall = CreatePng("tall.png", 240, 800);
      string xlsx = Path.Combine(_tempDir, "layout.xlsx");

      var columns = new List<ReportTableColumnConfig>
      {
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Snapshot, Visible = true },
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Title, Visible = true },
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.DescriptionAndSnapshot, Visible = true }
      };

      var rows = new List<ReportTableRow>
      {
        MakeRow(1, "A", new[] { wide, tall }),
        MakeRow(2, "B", new[] { wide })
      };

      var context = new ReportExportContext("layout")
      {
        SnapshotMaxHeight = 320
      };

      ReportTableExporter.ExportExcel(xlsx, rows, columns, "layout", null, context);

      using (var workbook = new XLWorkbook(xlsx))
      {
        IXLWorksheet sheet = workbook.Worksheet("BCF");
        Assert.True(sheet.Pictures.Count >= 3);

        var boxes = new List<PictureBox>();
        foreach (IXLPicture picture in sheet.Pictures)
        {
          PictureBox box = MeasurePicture(sheet, picture);
          boxes.Add(box);

          Assert.True(
            box.Right <= box.CellRight + 1,
            $"Picture overflows column: right={box.Right}, cellRight={box.CellRight}, col={box.Column}, colWidth={sheet.Column(box.Column).Width}, pic={picture.Width}x{picture.Height}, orig={picture.OriginalWidth}x{picture.OriginalHeight}, place={picture.Placement}");
          Assert.True(
            box.Bottom <= box.CellBottom + 1,
            $"Picture overflows row: bottom={box.Bottom}, cellBottom={box.CellBottom}, rowHeight={sheet.Row(box.Row).Height}");
        }

        for (int i = 0; i < boxes.Count; i++)
        {
          for (int j = i + 1; j < boxes.Count; j++)
          {
            Assert.False(
              boxes[i].Intersects(boxes[j]),
              $"Pictures overlap: {boxes[i]} vs {boxes[j]}");
          }
        }

        foreach (PictureBox box in boxes)
        {
          int columnPx = ColumnWidthToPixels(sheet.Column(box.Column).Width);
          Assert.True(
            columnPx >= box.Right - box.Left + 4,
            $"Column {box.Column} is narrower than the picture: colPx={columnPx}, picW={box.Right - box.Left}");
        }

        int snapshotCol = boxes.Min(b => b.Column);
        Assert.True(
          ColumnWidthToPixels(sheet.Column(snapshotCol).Width) > ColumnWidthToPixels(48),
          "Snapshot column should grow beyond the old AdjustToContents cap of 48.");
      }
    }

    [Fact]
    public void ExportExcel_StackedSnapshots_DoNotOverlapNextRow()
    {
      string snap1 = CreatePng("stack1.png", 640, 360);
      string snap2 = CreatePng("stack2.png", 640, 360);
      string xlsx = Path.Combine(_tempDir, "stack.xlsx");

      var columns = new List<ReportTableColumnConfig>
      {
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Snapshot, Visible = true }
      };

      var rows = new List<ReportTableRow>
      {
        MakeRow(1, "A", new[] { snap1, snap2 }),
        MakeRow(2, "B", new[] { snap1, snap2 })
      };

      var context = new ReportExportContext("stack")
      {
        SnapshotMaxHeight = 320
      };

      ReportTableExporter.ExportExcel(xlsx, rows, columns, "stack", null, context);

      using (var workbook = new XLWorkbook(xlsx))
      {
        IXLWorksheet sheet = workbook.Worksheet("BCF");
        var boxes = sheet.Pictures.Select(p => MeasurePicture(sheet, p)).OrderBy(b => b.Top).ToList();
        Assert.Equal(4, boxes.Count);

        for (int i = 0; i < boxes.Count; i++)
        {
          Assert.True(boxes[i].Bottom <= boxes[i].CellBottom + 1);
          Assert.True(boxes[i].Right <= boxes[i].CellRight + 1);
          for (int j = i + 1; j < boxes.Count; j++)
            Assert.False(boxes[i].Intersects(boxes[j]));
        }

        foreach (IXLPicture picture in sheet.Pictures)
          Assert.True(picture.Height >= 200, $"Stacked snapshot became too small: {picture.Width}x{picture.Height}");
      }
    }

    [Fact]
    public void ExportExcel_ManySnapshots_KeepReadableSizeAcrossContinuationRows()
    {
      var paths = new List<string>();
      for (int i = 0; i < 8; i++)
        paths.Add(CreatePng("many" + i + ".png", 640, 360));

      string xlsx = Path.Combine(_tempDir, "many.xlsx");
      var columns = new List<ReportTableColumnConfig>
      {
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Snapshot, Visible = true },
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Title, Visible = true }
      };
      var rows = new List<ReportTableRow>
      {
        MakeRow(1, "Many", paths),
        MakeRow(2, "Next", new[] { paths[0] })
      };
      rows[0].SetText(ReportTableColumnKind.Title, "Many");
      rows[1].SetText(ReportTableColumnKind.Title, "Next");

      var context = new ReportExportContext("many") { SnapshotMaxHeight = 320 };
      ReportTableExporter.ExportExcel(xlsx, rows, columns, "many", null, context);

      using (var workbook = new XLWorkbook(xlsx))
      {
        IXLWorksheet sheet = workbook.Worksheet("BCF");
        Assert.Equal(9, sheet.Pictures.Count);

        var boxes = sheet.Pictures.Select(p => MeasurePicture(sheet, p)).ToList();
        foreach (IXLPicture picture in sheet.Pictures)
        {
          Assert.True(
            picture.Height >= 200,
            $"Snapshot shrunk too far: {picture.Width}x{picture.Height}");
        }

        for (int i = 0; i < boxes.Count; i++)
        {
          Assert.True(boxes[i].Bottom <= boxes[i].CellBottom + 1);
          Assert.True(boxes[i].Right <= boxes[i].CellRight + 1);
          for (int j = i + 1; j < boxes.Count; j++)
            Assert.False(boxes[i].Intersects(boxes[j]), $"Pictures overlap: {boxes[i]} vs {boxes[j]}");
        }

        int firstPicRow = sheet.Pictures.Min(p => p.TopLeftCell.Address.RowNumber);
        IXLCell title = sheet.Cell(firstPicRow, 3);
        Assert.True(title.IsMerged(), "Issue title should merge across continuation rows.");
        Assert.True(title.MergedRange().RowCount() > 1);
      }
    }

    [Fact]
    public void ExportExcel_CommentsAndSnapshot_KeepsBlockTextWithItsPicture()
    {
      string snap1 = CreatePng("vp1.png", 640, 360);
      string snap2 = CreatePng("vp2.png", 640, 360);
      string snap3 = CreatePng("vp3.png", 800, 240);
      string xlsx = Path.Combine(_tempDir, "comments.xlsx");

      var issue = new Markup(DateTime.UtcNow)
      {
        Topic = new Topic { Guid = Guid.NewGuid().ToString(), Title = "Issue" }
      };
      AddViewpointComment(issue, snap1, "Первый вид");
      AddViewpointComment(issue, snap2, "Второй вид");
      AddViewpointComment(issue, snap3, "Третий вид");

      var columns = new List<ReportTableColumnConfig>
      {
        new ReportTableColumnConfig
        {
          Kind = ReportTableColumnKind.CommentsAndSnapshot,
          Visible = true,
          ShowCommentAuthor = false,
          ShowCommentDate = false
        },
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Title, Visible = true }
      };
      var rows = new List<ReportTableRow>
      {
        new ReportTableRow
        {
          RowNumber = 1,
          Issue = issue,
          SnapshotPaths = new List<string> { snap1, snap2, snap3 }
        }
      };
      rows[0].SetText(ReportTableColumnKind.Title, "Issue");

      var context = new ReportExportContext("comments") { SnapshotMaxHeight = 320 };
      ReportTableExporter.ExportExcel(xlsx, rows, columns, "comments", null, context);

      using (var workbook = new XLWorkbook(xlsx))
      {
        IXLWorksheet sheet = workbook.Worksheet("BCF");
        Assert.Equal(3, sheet.Pictures.Count);

        foreach (IXLPicture picture in sheet.Pictures)
        {
          Assert.True(
            picture.Height >= 120,
            $"Comment snapshot shrunk too far: {picture.Width}x{picture.Height}");

          PictureBox box = MeasurePicture(sheet, picture);
          Assert.True(box.Bottom <= box.CellBottom + 1);
          Assert.True(box.Right <= box.CellRight + 1);

          string text = sheet.Cell(box.Row, box.Column).GetString() ?? string.Empty;
          Assert.False(string.IsNullOrWhiteSpace(text), "Block text should sit in the same row as its snapshot.");
        }

        var texts = sheet.Pictures
          .Select(p => sheet.Cell(p.TopLeftCell.Address.RowNumber, p.TopLeftCell.Address.ColumnNumber).GetString())
          .ToList();
        Assert.Contains(texts, t => t.Contains("Первый вид"));
        Assert.Contains(texts, t => t.Contains("Второй вид"));
        Assert.Contains(texts, t => t.Contains("Третий вид"));
        Assert.Equal(3, texts.Distinct().Count());
      }
    }

    [Fact]
    public void ExportExcel_ContinuationRows_KeepConditionalFormatOnMergedIssue()
    {
      string previousStatuses = string.Join(",", Globals.AvailStatuses ?? Array.Empty<string>());
      Globals.SetStatuses("Замечание,Соответствует");
      try
      {
        var paths = new List<string>();
        for (int i = 0; i < 4; i++)
          paths.Add(CreatePng("cf" + i + ".png", 640, 360));

        string xlsx = Path.Combine(_tempDir, "cf.xlsx");
        var issue = new Markup(DateTime.UtcNow)
        {
          Topic = new Topic
          {
            Guid = Guid.NewGuid().ToString(),
            Title = "CF",
            TopicStatus = "Замечание"
          }
        };
        foreach (string path in paths)
          issue.Viewpoints.Add(new ViewPoint { Guid = Guid.NewGuid().ToString(), SnapshotPath = path });

        var columns = new List<ReportTableColumnConfig>
        {
          new ReportTableColumnConfig { Kind = ReportTableColumnKind.TopicStatus, Visible = true },
          new ReportTableColumnConfig { Kind = ReportTableColumnKind.CommentsAndSnapshot, Visible = true }
        };
        var rows = new List<ReportTableRow>
        {
          new ReportTableRow
          {
            RowNumber = 1,
            Issue = issue,
            SnapshotPaths = paths
          }
        };
        rows[0].SetText(ReportTableColumnKind.TopicStatus, "Замечание");

        var document = new ReportDocumentSettings
        {
          ShowRowNumbers = true,
          ShowFieldBlocks = false,
          RowColorBy = ReportRowColorBy.TopicStatus
        };
        var context = new ReportExportContext("cf", document) { SnapshotMaxHeight = 320 };
        ReportTableExporter.ExportExcel(xlsx, rows, columns, "cf", null, context);

        using (var workbook = new XLWorkbook(xlsx))
        {
          IXLWorksheet sheet = workbook.Worksheet("BCF");
          Assert.True(sheet.Pictures.Count >= 4);

          int firstPicRow = sheet.Pictures.Min(p => p.TopLeftCell.Address.RowNumber);
          int lastPicRow = sheet.Pictures.Max(p => p.TopLeftCell.Address.RowNumber);
          Assert.True(lastPicRow > firstPicRow, "Issue with several snapshots should continue onto extra rows.");
          Assert.True(sheet.Cell(firstPicRow, 2).IsMerged());
          Assert.Equal(firstPicRow, sheet.Cell(lastPicRow, 4).GetValue<int>());

          IXLRange cfRange = sheet.ConditionalFormats.First().Range;
          Assert.True(cfRange.LastRow().RowNumber() >= lastPicRow);
        }
      }
      finally
      {
        if (!string.IsNullOrWhiteSpace(previousStatuses))
          Globals.SetStatuses(previousStatuses);
      }
    }

    private static void AddViewpointComment(Markup issue, string snapshotPath, string text)
    {
      string guid = Guid.NewGuid().ToString();
      issue.Viewpoints.Add(new ViewPoint { Guid = guid, SnapshotPath = snapshotPath });
      issue.Comment.Add(new Comment
      {
        Guid = Guid.NewGuid().ToString(),
        Comment1 = text,
        Viewpoint = new CommentViewpoint { Guid = guid }
      });
    }

    private static ReportTableRow MakeRow(int number, string title, IEnumerable<string> snapshots)
    {
      return new ReportTableRow
      {
        RowNumber = number,
        Description = title,
        SnapshotPaths = snapshots.ToList()
      };
    }

    private string CreatePng(string fileName, int width, int height)
    {
      string path = Path.Combine(_tempDir, fileName);
      using (var bitmap = new Bitmap(width, height))
      using (Graphics graphics = Graphics.FromImage(bitmap))
      {
        graphics.Clear(Color.SteelBlue);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
      }

      return path;
    }

    private static PictureBox MeasurePicture(IXLWorksheet sheet, IXLPicture picture)
    {
      int column = picture.TopLeftCell.Address.ColumnNumber;
      int row = picture.TopLeftCell.Address.RowNumber;
      System.Drawing.Point offset = picture.GetOffset(XLMarkerPosition.TopLeft);

      int left = offset.X;
      for (int c = 1; c < column; c++)
        left += ColumnWidthToPixels(sheet.Column(c).Width);

      int top = offset.Y;
      for (int r = 1; r < row; r++)
        top += RowHeightToPixels(sheet.Row(r).Height);

      int cellLeft = left - offset.X;
      int cellTop = top - offset.Y;
      int cellRight = cellLeft + ColumnWidthToPixels(sheet.Column(column).Width);
      int cellBottom = cellTop + RowHeightToPixels(sheet.Row(row).Height);

      return new PictureBox
      {
        Column = column,
        Row = row,
        Left = left,
        Top = top,
        Right = left + picture.Width,
        Bottom = top + picture.Height,
        CellRight = cellRight,
        CellBottom = cellBottom
      };
    }

    private static int ColumnWidthToPixels(double width)
    {
      const int mdw = 7;
      return (int)Math.Truncate(((256.0 * width + Math.Truncate(128.0 / mdw)) / 256.0) * mdw);
    }

    private static int RowHeightToPixels(double points)
    {
      return (int)Math.Floor(points * 96.0 / 72.0);
    }

    private sealed class PictureBox
    {
      public int Column { get; set; }
      public int Row { get; set; }
      public int Left { get; set; }
      public int Top { get; set; }
      public int Right { get; set; }
      public int Bottom { get; set; }
      public int CellRight { get; set; }
      public int CellBottom { get; set; }

      public bool Intersects(PictureBox other)
      {
        return Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;
      }

      public override string ToString()
      {
        return $"r{Row}c{Column} [{Left},{Top}-{Right},{Bottom}]";
      }
    }
  }
}
