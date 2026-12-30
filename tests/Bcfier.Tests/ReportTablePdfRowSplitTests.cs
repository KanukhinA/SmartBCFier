using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Bcfier.Bcf.Bcf2;
using Bcfier.ReportTable;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportTablePdfRowSplitTests : IDisposable
  {
    private readonly string _tempDir;

    public ReportTablePdfRowSplitTests()
    {
      _tempDir = Path.Combine(Path.GetTempPath(), "bcfier-pdf-split-" + Guid.NewGuid().ToString("N"));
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
    public void ExportPdf_CommentsAndSnapshot_KeepsLaterAuthorsWhenRowExceedsPage()
    {
      var viewpoints = new List<ViewPoint>();
      var comments = new List<Comment>();
      for (int i = 0; i < 12; i++)
      {
        string guid = "vp" + i;
        viewpoints.Add(new ViewPoint
        {
          Guid = guid,
          SnapshotPath = CreatePng("snap" + i + ".png", Color.FromArgb(40 + i * 15, 80, 160 - i * 8))
        });
        comments.Add(new Comment
        {
          Guid = Guid.NewGuid().ToString(),
          Author = i < 6 ? "AliceAuthor" : "BobAuthor",
          Comment1 = i < 6 ? "Alice comment " + i : "Bob comment " + i,
          Date = new DateTime(2026, 12, 30),
          Viewpoint = new CommentViewpoint { Guid = guid }
        });
      }

      var issue = new Markup
      {
        Topic = new Topic
        {
          Guid = Guid.NewGuid().ToString(),
          Title = "Tall row"
        },
        Viewpoints = new ObservableCollection<ViewPoint>(viewpoints),
        Comment = new ObservableCollection<Comment>(comments)
      };

      var rows = new List<ReportTableRow> { ReportTableBuilder.BuildRow(issue, 1) };
      var columns = new List<ReportTableColumnConfig>
      {
        new ReportTableColumnConfig { Kind = ReportTableColumnKind.Title, Visible = true },
        new ReportTableColumnConfig
        {
          Kind = ReportTableColumnKind.CommentsAndSnapshot,
          Visible = true,
          CommentScope = ReportTableCommentScope.All,
          ShowCommentAuthor = true,
          ShowCommentDate = true
        }
      };

      string pdf = Path.Combine(_tempDir, "tall-row.pdf");
      ReportTableExporter.ExportPdf(pdf, rows, columns, "split");

      Assert.True(File.Exists(pdf));
      Assert.Equal(12, CountPdfImages(pdf));
      Assert.True(CountPdfPages(pdf) >= 2);
    }

    private string CreatePng(string fileName, Color fill)
    {
      string path = Path.Combine(_tempDir, fileName);
      using (var bitmap = new Bitmap(160, 140))
      using (Graphics graphics = Graphics.FromImage(bitmap))
      {
        graphics.Clear(fill);
        bitmap.SetPixel(0, 0, Color.FromArgb(fill.A, fill.R, fill.G, (byte)(fill.B ^ 0x5A)));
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

    private static int CountPdfPages(string path)
    {
      string text = Encoding.ASCII.GetString(File.ReadAllBytes(path));
      return Regex.Matches(text, @"/Type\s*/Page[^s]").Count;
    }
  }
}
