using System;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.ReportTable;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportTableCommentHelperTests : IDisposable
  {
    private readonly string _prevUsername;
    private readonly Func<string> _prevHostAuthor;

    public ReportTableCommentHelperTests()
    {
      _prevUsername = UserSettings.Get("BCFusername");
      _prevHostAuthor = BcfAuthorContext.GetCurrentAuthor;
      UserSettings.Set("BCFusername", string.Empty);
      BcfAuthorContext.GetCurrentAuthor = () => "Alice";
    }

    public void Dispose()
    {
      UserSettings.Set("BCFusername", _prevUsername ?? string.Empty);
      BcfAuthorContext.GetCurrentAuthor = _prevHostAuthor;
    }

    [Fact]
    public void CanCurrentUserContribute_AllowsCommentsAndSnapshot_ForUserScope()
    {
      var config = new ReportTableColumnConfig
      {
        Kind = ReportTableColumnKind.CommentsAndSnapshot,
        CommentScope = ReportTableCommentScope.User,
        CommentUser = "Alice"
      };

      Assert.True(ReportTableCommentHelper.CanCurrentUserContribute(config, null));
    }

    [Fact]
    public void CanCurrentUserContribute_AllowsAllScope_WhenAuthorResolved()
    {
      var config = new ReportTableColumnConfig
      {
        Kind = ReportTableColumnKind.CommentsAndSnapshot,
        CommentScope = ReportTableCommentScope.All
      };

      Assert.True(ReportTableCommentHelper.CanCurrentUserContribute(config, null));
    }

    [Fact]
    public void CanCurrentUserContribute_AllowsAllScope_WhenHostAuthorEmpty()
    {
      BcfAuthorContext.GetCurrentAuthor = () => string.Empty;
      var config = new ReportTableColumnConfig
      {
        Kind = ReportTableColumnKind.CommentsAndSnapshot,
        CommentScope = ReportTableCommentScope.All
      };

      // Пустые настройки и хост дают запасное имя пользователя Windows.
      Assert.False(string.IsNullOrWhiteSpace(BcfAuthorContext.ResolveAuthor()));
      Assert.True(ReportTableCommentHelper.CanCurrentUserContribute(config, null));
    }

    [Fact]
    public void CanCurrentUserContribute_RejectsOtherUser()
    {
      var config = new ReportTableColumnConfig
      {
        Kind = ReportTableColumnKind.CommentsAndSnapshot,
        CommentScope = ReportTableCommentScope.User,
        CommentUser = "Bob"
      };

      Assert.False(ReportTableCommentHelper.CanCurrentUserContribute(config, null));
    }

    [Fact]
    public void CreateComment_BindsViewpointGuid()
    {
      var comment = ReportTableCommentHelper.CreateComment("hello", "vp-123");

      Assert.Equal("hello", comment.Comment1);
      Assert.Equal("Alice", comment.Author);
      Assert.NotNull(comment.Viewpoint);
      Assert.Equal("vp-123", comment.Viewpoint.Guid);
    }

    [Fact]
    public void CreateComment_EmptyViewpoint_WhenGuidNull()
    {
      var comment = ReportTableCommentHelper.CreateComment("general");

      Assert.Equal("general", comment.Comment1);
      Assert.NotNull(comment.Viewpoint);
      Assert.Equal(string.Empty, comment.Viewpoint.Guid);
    }
  }
}
