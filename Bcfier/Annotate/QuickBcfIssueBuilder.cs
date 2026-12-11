using System;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;

namespace Bcfier.Annotate
{
  public static class QuickBcfIssueBuilder
  {
    public static Markup CreateIssueWithSnapshot(
      BcfFile bcf,
      BitmapSource snapshot,
      VisualizationInfo visInfo,
      string titleHint = null)
    {
      if (bcf == null)
        throw new ArgumentNullException(nameof(bcf));
      if (snapshot == null)
        throw new ArgumentNullException(nameof(snapshot));

      var issue = new Markup(DateTime.UtcNow);
      BcfIssueHelper.InitializeNewIssue(issue, BcfAuthorContext.ResolveAuthor());

      issue.Topic.Title = ResolveIssueTitle(titleHint);
      BcfIssueHelper.ApplyUniqueTitle(issue.Topic, bcf.Issues);

      string status = UserSettings.Get("QuickBcfDefaultStatus");
      if (!string.IsNullOrWhiteSpace(status))
        issue.Topic.TopicStatus = status;

      string topicDir = Path.Combine(bcf.TempPath ?? string.Empty, issue.Topic.Guid);
      Directory.CreateDirectory(topicDir);

      var view = new ViewPoint(isFirst: true);
      string snapshotPath = Path.Combine(topicDir, view.Snapshot);
      ImagingUtils.SaveImageSource(snapshot, snapshotPath);
      view.SnapshotPath = snapshotPath;

      if (visInfo != null)
      {
        visInfo.Guid = view.Guid;
        view.VisInfo = visInfo;
      }
      else
      {
        view.VisInfo = new VisualizationInfo { Guid = view.Guid };
      }

      issue.Viewpoints.Add(view);
      return issue;
    }

    public static BcfFile CreateSingleIssueFile(
      BitmapSource snapshot,
      VisualizationInfo visInfo,
      string titleHint = null)
    {
      var bcf = new BcfFile();
      Markup issue = CreateIssueWithSnapshot(bcf, snapshot, CloneVis(visInfo), titleHint);
      bcf.Issues.Add(issue);
      bcf.SelectedIssue = issue;
      return bcf;
    }

    /// <summary>
    /// Prefer annotation text (already truncated/sanitized), else Quick BCF default title.
    /// </summary>
    public static string ResolveIssueTitle(string titleHint)
    {
      if (!string.IsNullOrWhiteSpace(titleHint))
        return titleHint.Trim();
      string title = UserSettings.Get("QuickBcfDefaultTitle");
      return string.IsNullOrWhiteSpace(title) ? Loc.NewIssue : title.Trim();
    }

    /// <summary>First 30 chars of annotation text, safe for a .bcf file name (no extension).</summary>
    public static string MakeSuggestedName(string rawText)
    {
      if (string.IsNullOrWhiteSpace(rawText))
        return null;

      string text = rawText.Trim().Replace('\r', ' ').Replace('\n', ' ');
      while (text.Contains("  "))
        text = text.Replace("  ", " ");

      if (text.Length > 30)
        text = text.Substring(0, 30).TrimEnd();

      foreach (char c in Path.GetInvalidFileNameChars())
        text = text.Replace(c, '_');

      text = text.Trim(' ', '.', '_');
      return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>
    /// VisInfo may be reused; clone via round-trip is heavy — callers pass fresh capture once.
    /// For dual destinations we serialize once per issue by assigning the same instance only once.
    /// </summary>
    public static VisualizationInfo CloneVis(VisualizationInfo source)
    {
      return source;
    }
  }
}
