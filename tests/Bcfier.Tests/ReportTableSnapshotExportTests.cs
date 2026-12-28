using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using Bcfier.Bcf.Bcf2;
using Bcfier.ReportTable;
using ClosedXML.Excel;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportTableSnapshotExportTests : IDisposable
  {
    private readonly string _tempDir;

    public ReportTableSnapshotExportTests()
    {
      _tempDir = Path.Combine(Path.GetTempPath(), "bcfier-snap-export-" + Guid.NewGuid().ToString("N"));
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
    public void GetExistingSnapshotPaths_IncludesViewpointsAddedAfterBuild()
    {
      string first = CreatePng("first.png");
      string second = CreatePng("second.png");
      ReportTableRow row = BuildRowWithSnapshots(first);

      Assert.Single(row.SnapshotPaths);
      Assert.Single(row.GetExistingSnapshotPaths());

      row.Issue.Viewpoints.Add(new ViewPoint { SnapshotPath = second });

      Assert.Single(row.SnapshotPaths);
      IReadOnlyList<string> live = row.GetExistingSnapshotPaths();
      Assert.Equal(2, live.Count);
      Assert.Equal(first, live[0]);
      Assert.Equal(second, live[1]);
      Assert.True(row.HasSnapshot);
    }

    [Fact]
    public void ExportExcelAndPdf_WriteAllSnapshotsAddedAfterBuild()
    {
      string first = CreatePng("one.png", Color.SteelBlue);
      string second = CreatePng("two.png", Color.IndianRed);
      ReportTableRow row = BuildRowWithSnapshots(first);
      row.Issue.Viewpoints.Add(new ViewPoint { SnapshotPath = second });

      var rows = new List<ReportTableRow> { row };
      var columns = new List<ReportTableColumnConfig>
      {
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Snapshot, Visible = true },
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Title, Visible = true }
      };

      string xlsx = Path.Combine(_tempDir, "late.xlsx");
      ReportTableExporter.ExportExcel(xlsx, rows, columns, "late");
      using (var workbook = new XLWorkbook(xlsx))
      {
        Assert.Equal(2, workbook.Worksheet("BCF").Pictures.Count);
      }

      string pdf = Path.Combine(_tempDir, "late.pdf");
      ReportTableExporter.ExportPdf(pdf, rows, columns, "late");
      Assert.Equal(2, CountPdfImages(pdf));
    }

    private static ReportTableRow BuildRowWithSnapshots(params string[] paths)
    {
      var issue = new Markup(DateTime.UtcNow)
      {
        Topic = new Topic
        {
          Guid = Guid.NewGuid().ToString(),
          Title = "Issue"
        }
      };

      foreach (string path in paths)
        issue.Viewpoints.Add(new ViewPoint { SnapshotPath = path });

      return ReportTableBuilder.BuildRow(issue, 1);
    }

    private string CreatePng(string fileName, Color? fill = null)
    {
      string path = Path.Combine(_tempDir, fileName);
      using (var bitmap = new Bitmap(80, 40))
      using (Graphics graphics = Graphics.FromImage(bitmap))
      {
        graphics.Clear(fill ?? Color.SteelBlue);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
      }

      return path;
    }

    private static int CountPdfImages(string path)
    {
      string text = Encoding.ASCII.GetString(File.ReadAllBytes(path));
      int count = 0;
      int index = 0;
      while (true)
      {
        int found = text.IndexOf("/Subtype /Image", index, StringComparison.Ordinal);
        if (found < 0)
          found = text.IndexOf("/Subtype/Image", index, StringComparison.Ordinal);
        if (found < 0)
          break;
        count++;
        index = found + 8;
      }

      return count;
    }
  }
}
