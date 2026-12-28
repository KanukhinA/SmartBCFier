using System;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Xunit;

namespace Bcfier.Tests
{
    public class IssueOptionalFieldPromotionTests
    {
        [Fact]
        public void EmptyReport_DoesNotPromoteFields()
        {
            Markup[] issues = { NewIssue(), NewIssue() };

            Assert.False(IssueOptionalFieldPromotion.ReportHasDescription(issues));
            Assert.False(IssueOptionalFieldPromotion.ReportHasLabels(issues));
            Assert.False(IssueOptionalFieldPromotion.ReportHasAttachments(issues));
            Assert.False(IssueOptionalFieldPromotion.ReportHasGeneralComments(issues));
        }

        [Fact]
        public void OneFilledIssue_PromotesFieldForWholeReport()
        {
            Markup filled = NewIssue();
            filled.Topic.Description = "есть описание";
            filled.Topic.Labels = new[] { "BIM" };
            filled.Topic.Attachments.Add(new TopicDocumentAttachment());
            filled.Comment.Add(new Comment { Comment1 = "общий комментарий" });

            Markup empty = NewIssue();
            Markup[] issues = { empty, filled };

            Assert.True(IssueOptionalFieldPromotion.ReportHasDescription(issues));
            Assert.True(IssueOptionalFieldPromotion.ReportHasLabels(issues));
            Assert.True(IssueOptionalFieldPromotion.ReportHasAttachments(issues));
            Assert.True(IssueOptionalFieldPromotion.ReportHasGeneralComments(issues));
            Assert.False(IssueOptionalFieldPromotion.HasDescription(empty.Topic));
            Assert.False(IssueOptionalFieldPromotion.HasLabels(empty.Topic));
        }

        [Fact]
        public void Labels_AreDetectedFromXmlArrayBeforeUiSync()
        {
            var topic = new Topic { Labels = new[] { "АР" } };
            topic.SelectedLabels.Clear();

            Assert.True(IssueOptionalFieldPromotion.HasLabels(topic));
        }

        [Fact]
        public void TopicDescription_RaisesPropertyChanged()
        {
            var topic = new Topic();
            string seen = null;
            topic.PropertyChanged += (_, e) => seen = e.PropertyName;

            topic.Description = "текст";

            Assert.Equal(nameof(Topic.Description), seen);
        }

        private static Markup NewIssue() => new Markup(DateTime.UtcNow);
    }
}
