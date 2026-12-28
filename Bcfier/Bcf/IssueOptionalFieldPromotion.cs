using System;
using System.Collections.Generic;
using System.Linq;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.Bcf
{
    /// <summary>
    /// Какие опциональные поля замечания уже заполнены в отчёте
    /// и поэтому выносятся из «Дополнительно» на всех карточках.
    /// </summary>
    public static class IssueOptionalFieldPromotion
    {
        public static bool HasDescription(Topic topic) =>
            topic != null && !string.IsNullOrWhiteSpace(topic.Description);

        public static bool HasLabels(Topic topic)
        {
            if (topic == null)
                return false;

            if (topic.SelectedLabels != null
                && topic.SelectedLabels.Any(l => !string.IsNullOrWhiteSpace(l)))
                return true;

            return topic.Labels != null
                   && topic.Labels.Any(l => !string.IsNullOrWhiteSpace(l));
        }

        public static bool HasAttachments(Topic topic) =>
            topic?.Attachments != null && topic.Attachments.Count > 0;

        public static bool HasGeneralComments(Markup issue)
        {
            var comments = issue?.GeneralCommentsBlock?.Comments;
            return comments != null && comments.Count > 0;
        }

        public static bool ReportHasDescription(IEnumerable<Markup> issues) =>
            issues != null && issues.Any(i => HasDescription(i?.Topic));

        public static bool ReportHasLabels(IEnumerable<Markup> issues) =>
            issues != null && issues.Any(i => HasLabels(i?.Topic));

        public static bool ReportHasAttachments(IEnumerable<Markup> issues) =>
            issues != null && issues.Any(i => HasAttachments(i?.Topic));

        public static bool ReportHasGeneralComments(IEnumerable<Markup> issues) =>
            issues != null && issues.Any(HasGeneralComments);
    }
}
