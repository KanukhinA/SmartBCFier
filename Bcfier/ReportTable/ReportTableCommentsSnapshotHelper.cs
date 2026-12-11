using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.ReportTable
{
  /// <summary>
  /// Сегменты колонки «Комментарии + снимок»:
  /// общие комментарии → (снимок → комментарии viewpoint)…
  /// </summary>
  public static class ReportTableCommentsSnapshotHelper
  {
    public enum SegmentKind
    {
      Text,
      Image
    }

    public sealed class Segment
    {
      public SegmentKind Kind { get; set; }
      public string Text { get; set; }
      public string ImagePath { get; set; }
    }

    /// <summary>
    /// UI-блок: общие комментарии или один viewpoint (снимок + текст).
    /// </summary>
    public sealed class UiBlock
    {
      /// <summary>null/empty — блок общих комментариев.</summary>
      public string ViewpointGuid { get; set; }
      public string ImagePath { get; set; }
      public string Text { get; set; }

      public bool IsGeneral => string.IsNullOrWhiteSpace(ViewpointGuid);
    }

    /// <summary>
    /// Упорядоченные блоки для интерактивной ячейки:
    /// general (если есть текст) → для каждого VP: снимок и/или комментарии.
    /// </summary>
    public static IReadOnlyList<UiBlock> BuildUiBlocks(
      Markup issue,
      ReportTableColumnConfig config,
      IEnumerable<ReportTableUserGroup> groups)
    {
      var result = new List<UiBlock>();
      if (issue == null || config == null)
        return result;

      IReadOnlyList<string> authors = ReportTableCommentHelper.GetAuthors(config, groups);

      string generalText = FormatCommentBlock(
        GetGeneralComments(issue, authors),
        config);
      if (!string.IsNullOrWhiteSpace(generalText))
      {
        result.Add(new UiBlock
        {
          ViewpointGuid = null,
          Text = generalText
        });
      }

      IEnumerable<ViewPoint> viewpoints = issue.Viewpoints ?? Enumerable.Empty<ViewPoint>();
      IEnumerable<Comment> comments = issue.Comment ?? Enumerable.Empty<Comment>();

      foreach (ViewPoint viewpoint in viewpoints)
      {
        if (viewpoint == null)
          continue;

        string snapshotPath = ResolveExistingSnapshot(viewpoint);
        string vpText = FormatCommentBlock(
          GetViewpointComments(comments, viewpoint.Guid, authors),
          config);

        if (string.IsNullOrWhiteSpace(snapshotPath) && string.IsNullOrWhiteSpace(vpText))
          continue;

        result.Add(new UiBlock
        {
          ViewpointGuid = viewpoint.Guid,
          ImagePath = snapshotPath,
          Text = string.IsNullOrWhiteSpace(vpText) ? null : vpText
        });
      }

      return result;
    }

    /// <summary>
    /// Упорядоченные сегменты для UI/Excel/HTML/PDF.
    /// Пустые текстовые сегменты не добавляются; снимок без файла пропускается.
    /// </summary>
    public static IReadOnlyList<Segment> BuildSegments(
      Markup issue,
      ReportTableColumnConfig config,
      IEnumerable<ReportTableUserGroup> groups)
    {
      var result = new List<Segment>();
      foreach (UiBlock block in BuildUiBlocks(issue, config, groups))
      {
        if (!string.IsNullOrWhiteSpace(block.ImagePath))
        {
          result.Add(new Segment
          {
            Kind = SegmentKind.Image,
            ImagePath = block.ImagePath
          });
        }

        if (!string.IsNullOrWhiteSpace(block.Text))
        {
          result.Add(new Segment
          {
            Kind = SegmentKind.Text,
            Text = block.Text
          });
        }
      }

      return result;
    }

    /// <summary>Только текст (Sheets / fallback): general + per-VP комментарии, без картинок.</summary>
    public static string FormatPlainText(
      Markup issue,
      ReportTableColumnConfig config,
      IEnumerable<ReportTableUserGroup> groups)
    {
      var sb = new StringBuilder();
      foreach (Segment segment in BuildSegments(issue, config, groups))
      {
        if (segment.Kind != SegmentKind.Text || string.IsNullOrWhiteSpace(segment.Text))
          continue;
        if (sb.Length > 0)
          sb.AppendLine();
        sb.Append(segment.Text);
      }

      return sb.ToString();
    }

    public static string FormatCommentLine(Comment comment, ReportTableColumnConfig config)
    {
      if (comment == null || string.IsNullOrWhiteSpace(comment.Comment1))
        return string.Empty;

      var parts = new List<string>();
      bool showAuthor = config == null || config.ShowCommentAuthor;
      bool showDate = config != null && config.ShowCommentDate;
      bool showTime = config != null && config.ShowCommentTime;

      if (showAuthor)
      {
        string author = string.IsNullOrWhiteSpace(comment.Author) ? "?" : comment.Author.Trim();
        parts.Add(author);
      }

      if (showDate)
      {
        DateTime date = comment.Date;
        string dateText = showTime
          ? date.ToString("g", CultureInfo.CurrentCulture)
          : date.ToString("d", CultureInfo.CurrentCulture);
        parts.Add(dateText);
      }

      string meta = parts.Count == 0 ? string.Empty : string.Join(" · ", parts);
      string body = comment.Comment1.Trim();
      if (string.IsNullOrEmpty(meta))
        return body;
      return meta + ": " + body;
    }

    private static IEnumerable<Comment> GetGeneralComments(Markup issue, IReadOnlyList<string> authors)
    {
      HashSet<string> viewpointGuids = new HashSet<string>(
        (issue.Viewpoints ?? Enumerable.Empty<ViewPoint>())
          .Where(v => v != null && !string.IsNullOrWhiteSpace(v.Guid))
          .Select(v => v.Guid));

      foreach (Comment comment in FilterVisible(issue.Comment, authors))
      {
        if (comment.Viewpoint == null
            || string.IsNullOrWhiteSpace(comment.Viewpoint.Guid)
            || !viewpointGuids.Contains(comment.Viewpoint.Guid))
          yield return comment;
      }
    }

    private static IEnumerable<Comment> GetViewpointComments(
      IEnumerable<Comment> comments,
      string viewpointGuid,
      IReadOnlyList<string> authors)
    {
      if (string.IsNullOrWhiteSpace(viewpointGuid))
        yield break;

      foreach (Comment comment in FilterVisible(comments, authors))
      {
        if (comment.Viewpoint != null
            && string.Equals(comment.Viewpoint.Guid, viewpointGuid, StringComparison.Ordinal))
          yield return comment;
      }
    }

    private static IEnumerable<Comment> FilterVisible(
      IEnumerable<Comment> comments,
      IReadOnlyList<string> authors)
    {
      if (comments == null)
        yield break;

      foreach (Comment comment in comments)
      {
        if (comment == null || comment.IsDeleted)
          continue;
        if (string.IsNullOrWhiteSpace(comment.Comment1))
          continue;

        if (authors != null
            && !authors.Any(a =>
              string.Equals(a, comment.Author?.Trim(), StringComparison.OrdinalIgnoreCase)))
          continue;

        yield return comment;
      }
    }

    private static string FormatCommentBlock(
      IEnumerable<Comment> comments,
      ReportTableColumnConfig config)
    {
      var sb = new StringBuilder();
      foreach (Comment comment in comments)
      {
        string line = FormatCommentLine(comment, config);
        if (string.IsNullOrWhiteSpace(line))
          continue;
        if (sb.Length > 0)
          sb.AppendLine();
        sb.Append(line);
      }

      return sb.ToString();
    }

    private static string ResolveExistingSnapshot(ViewPoint viewpoint)
    {
      string path = viewpoint?.SnapshotPath;
      if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        return null;
      return path;
    }
  }
}
