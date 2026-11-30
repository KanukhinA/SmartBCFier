using System.Collections.Generic;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Localization;
using Xunit;

namespace Bcfier.Tests
{
    public class BcfIssueUniqueTitleTests
    {
        public BcfIssueUniqueTitleTests()
        {
            Loc.ApplyCultureFromSettings();
        }

        [Fact]
        public void MakeUniqueTitle_Empty_YieldsNumberedDefault()
        {
            string title = BcfIssueHelper.MakeUniqueTitle(null, new string[0]);
            Assert.Equal(Loc.NewIssue + " 1", title);
        }

        [Fact]
        public void MakeUniqueTitle_Default_SkipsTakenNumbers()
        {
            var existing = new[]
            {
                Loc.NewIssue + " 1",
                Loc.NewIssue + " 2"
            };

            string title = BcfIssueHelper.MakeUniqueTitle(Loc.NewIssue, existing);
            Assert.Equal(Loc.NewIssue + " 3", title);
        }

        [Fact]
        public void MakeUniqueTitle_Custom_KeepsWhenFree()
        {
            string title = BcfIssueHelper.MakeUniqueTitle("Стена", new[] { "Пол" });
            Assert.Equal("Стена", title);
        }

        [Fact]
        public void MakeUniqueTitle_Custom_AppendsNumberOnConflict()
        {
            string title = BcfIssueHelper.MakeUniqueTitle("Стена", new[] { "Стена", "Стена 2" });
            Assert.Equal("Стена 3", title);
        }

        [Fact]
        public void ApplyUniqueTitle_IgnoresSelfByGuid()
        {
            var existing = new Markup(System.DateTime.UtcNow);
            existing.Topic.Title = "A";

            var issue = new Markup(System.DateTime.UtcNow);
            issue.Topic.Title = "A";

            BcfIssueHelper.ApplyUniqueTitle(issue.Topic, new List<Markup> { existing, issue });
            Assert.Equal("A 2", issue.Topic.Title);
        }
    }
}
