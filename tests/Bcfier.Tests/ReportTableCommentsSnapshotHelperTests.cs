using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Bcfier.Bcf.Bcf2;
using Bcfier.ReportTable;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportTableCommentsSnapshotHelperTests : IDisposable
  {
    private readonly string _tempDir;

    public ReportTableCommentsSnapshotHelperTests()
    {
      _tempDir = Path.Combine(Path.GetTempPath(), "bcfier-cs-" + Guid.NewGuid().ToString("N"));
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
    public void BuildSegments_Order_GeneralThenViewpointBlocks()
    {
      string snap1 = CreateTinyPng("v1.png");
      string snap2 = CreateTinyPng("v2.png");
      Markup issue = CreateIssue(
        new[]
        {
          Vp("vp1", snap1),
          Vp("vp2", snap2)
        },
        new[]
        {
          Cmt("Alice", "general note", null, new DateTime(2026, 1, 1)),
          Cmt("Bob", "on first", "vp1", new DateTime(2026, 1, 2)),
          Cmt("Carol", "on second", "vp2", new DateTime(2026, 1, 3))
        });

      var config = DefaultConfig();
      var segments = ReportTableCommentsSnapshotHelper.BuildSegments(issue, config, null);

      Assert.Equal(5, segments.Count);
      Assert.Equal(ReportTableCommentsSnapshotHelper.SegmentKind.Text, segments[0].Kind);
      Assert.Contains("general note", segments[0].Text);
      Assert.Equal(ReportTableCommentsSnapshotHelper.SegmentKind.Image, segments[1].Kind);
      Assert.Equal(snap1, segments[1].ImagePath);
      Assert.Equal(ReportTableCommentsSnapshotHelper.SegmentKind.Text, segments[2].Kind);
      Assert.Contains("on first", segments[2].Text);
      Assert.Equal(ReportTableCommentsSnapshotHelper.SegmentKind.Image, segments[3].Kind);
      Assert.Equal(snap2, segments[3].ImagePath);
      Assert.Equal(ReportTableCommentsSnapshotHelper.SegmentKind.Text, segments[4].Kind);
      Assert.Contains("on second", segments[4].Text);
    }

    [Fact]
    public void BuildSegments_ShowsBareSnapshot_WithoutComments()
    {
      string snap = CreateTinyPng("bare.png");
      Markup issue = CreateIssue(
        new[] { Vp("vp1", snap) },
        new[] { Cmt("Alice", "only general", null, DateTime.Now) });

      var segments = ReportTableCommentsSnapshotHelper.BuildSegments(issue, DefaultConfig(), null);

      Assert.Equal(2, segments.Count);
      Assert.Equal(ReportTableCommentsSnapshotHelper.SegmentKind.Text, segments[0].Kind);
      Assert.Equal(ReportTableCommentsSnapshotHelper.SegmentKind.Image, segments[1].Kind);
      Assert.Equal(snap, segments[1].ImagePath);
    }

    [Fact]
    public void BuildSegments_SkipsMissingSnapshotFile_KeepsComments()
    {
      Markup issue = CreateIssue(
        new[] { Vp("vp1", Path.Combine(_tempDir, "missing.png")) },
        new[] { Cmt("Bob", "linked", "vp1", DateTime.Now) });

      var segments = ReportTableCommentsSnapshotHelper.BuildSegments(issue, DefaultConfig(), null);

      Assert.Single(segments);
      Assert.Equal(ReportTableCommentsSnapshotHelper.SegmentKind.Text, segments[0].Kind);
      Assert.Contains("linked", segments[0].Text);
    }

    [Fact]
    public void BuildSegments_FiltersByUserScope()
    {
      string snap = CreateTinyPng("u.png");
      Markup issue = CreateIssue(
        new[] { Vp("vp1", snap) },
        new[]
        {
          Cmt("Alice", "a-gen", null, DateTime.Now),
          Cmt("Bob", "b-gen", null, DateTime.Now),
          Cmt("Alice", "a-vp", "vp1", DateTime.Now),
          Cmt("Bob", "b-vp", "vp1", DateTime.Now)
        });

      var config = DefaultConfig();
      config.CommentScope = ReportTableCommentScope.User;
      config.CommentUser = "Alice";

      var segments = ReportTableCommentsSnapshotHelper.BuildSegments(issue, config, null);
      string plain = string.Join("\n", segments.Where(s => s.Kind == ReportTableCommentsSnapshotHelper.SegmentKind.Text).Select(s => s.Text));

      Assert.Contains("a-gen", plain);
      Assert.Contains("a-vp", plain);
      Assert.DoesNotContain("b-gen", plain);
      Assert.DoesNotContain("b-vp", plain);
      Assert.Contains(segments, s => s.Kind == ReportTableCommentsSnapshotHelper.SegmentKind.Image);
    }

    [Fact]
    public void FormatCommentLine_RespectsFormatFlags()
    {
      var comment = Cmt("Dana", "hello", null, new DateTime(2026, 3, 15, 14, 30, 0));

      var all = new ReportTableColumnConfig
      {
        Kind = ReportTableColumnKind.CommentsAndSnapshot,
        ShowCommentAuthor = true,
        ShowCommentDate = true,
        ShowCommentTime = true
      };
      string withTime = ReportTableCommentsSnapshotHelper.FormatCommentLine(comment, all);
      Assert.Contains("Dana", withTime);
      Assert.Contains("hello", withTime);
      Assert.Contains(comment.Date.ToString("g", CultureInfo.CurrentCulture), withTime);

      var noMeta = new ReportTableColumnConfig
      {
        Kind = ReportTableColumnKind.CommentsAndSnapshot,
        ShowCommentAuthor = false,
        ShowCommentDate = false,
        ShowCommentTime = false
      };
      Assert.Equal("hello", ReportTableCommentsSnapshotHelper.FormatCommentLine(comment, noMeta));

      var dateOnly = new ReportTableColumnConfig
      {
        Kind = ReportTableColumnKind.CommentsAndSnapshot,
        ShowCommentAuthor = false,
        ShowCommentDate = true,
        ShowCommentTime = false
      };
      string dated = ReportTableCommentsSnapshotHelper.FormatCommentLine(comment, dateOnly);
      Assert.StartsWith(comment.Date.ToString("d", CultureInfo.CurrentCulture), dated);
      Assert.EndsWith(": hello", dated);
    }

    [Fact]
    public void FormatPlainText_OmitsImages()
    {
      string snap = CreateTinyPng("p.png");
      Markup issue = CreateIssue(
        new[] { Vp("vp1", snap) },
        new[]
        {
          Cmt("A", "g", null, DateTime.Now),
          Cmt("B", "v", "vp1", DateTime.Now)
        });

      string plain = ReportTableCommentsSnapshotHelper.FormatPlainText(issue, DefaultConfig(), null);
      Assert.Contains("g", plain);
      Assert.Contains("v", plain);
      Assert.DoesNotContain(snap, plain);
    }

    [Fact]
    public void BuildUiBlocks_Order_GeneralThenViewpointBlocks()
    {
      string snap1 = CreateTinyPng("b1.png");
      string snap2 = CreateTinyPng("b2.png");
      Markup issue = CreateIssue(
        new[]
        {
          Vp("vp1", snap1),
          Vp("vp2", snap2)
        },
        new[]
        {
          Cmt("Alice", "general note", null, new DateTime(2026, 1, 1)),
          Cmt("Bob", "on first", "vp1", new DateTime(2026, 1, 2)),
          Cmt("Carol", "on second", "vp2", new DateTime(2026, 1, 3))
        });

      var blocks = ReportTableCommentsSnapshotHelper.BuildUiBlocks(issue, DefaultConfig(), null);

      Assert.Equal(3, blocks.Count);
      Assert.True(blocks[0].IsGeneral);
      Assert.Contains("general note", blocks[0].Text);
      Assert.Equal("vp1", blocks[1].ViewpointGuid);
      Assert.Equal(snap1, blocks[1].ImagePath);
      Assert.Contains("on first", blocks[1].Text);
      Assert.Equal("vp2", blocks[2].ViewpointGuid);
      Assert.Equal(snap2, blocks[2].ImagePath);
      Assert.Contains("on second", blocks[2].Text);
    }

    [Fact]
    public void BuildUiBlocks_ShowsBareSnapshot_WithoutComments()
    {
      string snap = CreateTinyPng("bare-ui.png");
      Markup issue = CreateIssue(
        new[] { Vp("vp1", snap) },
        new[] { Cmt("Alice", "only general", null, DateTime.Now) });

      var blocks = ReportTableCommentsSnapshotHelper.BuildUiBlocks(issue, DefaultConfig(), null);

      Assert.Equal(2, blocks.Count);
      Assert.True(blocks[0].IsGeneral);
      Assert.Equal("vp1", blocks[1].ViewpointGuid);
      Assert.Equal(snap, blocks[1].ImagePath);
      Assert.True(string.IsNullOrWhiteSpace(blocks[1].Text));
    }

    private static ReportTableColumnConfig DefaultConfig()
    {
      return new ReportTableColumnConfig
      {
        Kind = ReportTableColumnKind.CommentsAndSnapshot,
        CommentScope = ReportTableCommentScope.All,
        ShowCommentAuthor = true,
        ShowCommentDate = true,
        ShowCommentTime = false
      };
    }

    private Markup CreateIssue(ViewPoint[] viewpoints, Comment[] comments)
    {
      var issue = new Markup
      {
        Viewpoints = new ObservableCollection<ViewPoint>(viewpoints),
        Comment = new ObservableCollection<Comment>(comments)
      };
      return issue;
    }

    private static ViewPoint Vp(string guid, string snapshotPath)
    {
      return new ViewPoint
      {
        Guid = guid,
        SnapshotPath = snapshotPath
      };
    }

    private static Comment Cmt(string author, string text, string viewpointGuid, DateTime date)
    {
      return new Comment
      {
        Guid = Guid.NewGuid().ToString(),
        Author = author,
        Comment1 = text,
        Date = date,
        Viewpoint = viewpointGuid == null
          ? null
          : new CommentViewpoint { Guid = viewpointGuid }
      };
    }

    private string CreateTinyPng(string fileName)
    {
      // 1x1 PNG
      byte[] png =
      {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41, 0x54, 0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
        0x00, 0x00, 0x03, 0x00, 0x01, 0x00, 0x05, 0xFE, 0x02, 0xFE, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45,
        0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
      };
      string path = Path.Combine(_tempDir, fileName);
      File.WriteAllBytes(path, png);
      return path;
    }
  }
}
