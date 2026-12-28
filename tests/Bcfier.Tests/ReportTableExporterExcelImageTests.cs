using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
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
      }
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
      Point offset = picture.GetOffset(XLMarkerPosition.TopLeft);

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
