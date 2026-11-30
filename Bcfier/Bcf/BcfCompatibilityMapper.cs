using System;
using System.Collections.Generic;
using System.Linq;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.Bcf
{
    /// <summary>
    /// Миграция Status/VerbalStatus комментариев в TopicType/TopicStatus по BCF 3.0.
    /// </summary>
    public static class BcfCompatibilityMapper
    {
        /// <summary>
        /// Нормализует topic после чтения markup.bcf с учётом версии BCF.
        /// </summary>
        public static void ApplyReadCompatibility(Markup issue, BcfFormatVersion formatVersion)
        {
            if (issue?.Topic == null)
                return;

            bool hasTopicType = !string.IsNullOrWhiteSpace(issue.Topic.TopicType);
            bool hasTopicStatus = !string.IsNullOrWhiteSpace(issue.Topic.TopicStatus);

            if (formatVersion == BcfFormatVersion.V10)
            {
                // BCF 1.0 хранит тип/статус только в комментарии
                Comment last = GetLastComment(issue);
                if (last != null)
                {
                    if (!hasTopicType && !string.IsNullOrWhiteSpace(last.Status))
                        issue.Topic.TopicType = last.Status;

                    if (!hasTopicStatus && !string.IsNullOrWhiteSpace(last.VerbalStatus))
                        issue.Topic.TopicStatus = last.VerbalStatus;
                }
            }
            else if (!hasTopicType && !hasTopicStatus)
            {
                // BCF 2.0+: Topic пуст — берём Status/VerbalStatus из последнего комментария
                Comment fallback = GetLastComment(issue);
                if (fallback != null)
                {
                    if (!string.IsNullOrWhiteSpace(fallback.Status))
                        issue.Topic.TopicType = fallback.Status;

                    if (!string.IsNullOrWhiteSpace(fallback.VerbalStatus))
                        issue.Topic.TopicStatus = fallback.VerbalStatus;
                }
            }

            StripEmptyBootstrapComments(issue);
        }

        /// <summary>
        /// Перед записью BCF 2.0+ дублирует TopicType/TopicStatus в последний комментарий.
        /// Пустой bootstrap-комментарий не создаём — он потом всплывает в UI как «пустой».
        /// </summary>
        public static void ApplyWriteCompatibility(Markup issue)
        {
            if (issue?.Topic == null)
                return;

            string topicType = issue.Topic.TopicType ?? string.Empty;
            string topicStatus = issue.Topic.TopicStatus ?? string.Empty;

            Comment target = GetLastComment(issue);
            if (target == null)
                return;

            target.Status = topicType;
            target.VerbalStatus = topicStatus;
        }

        /// <summary>
        /// Убирает пустые служебные комментарии (bootstrap Status/VerbalStatus) после переноса полей в Topic.
        /// Soft-deleted (tombstone) оставляем.
        /// </summary>
        public static void StripEmptyBootstrapComments(Markup issue)
        {
            if (issue?.Comment == null || issue.Comment.Count == 0)
                return;

            for (int i = issue.Comment.Count - 1; i >= 0; i--)
            {
                Comment c = issue.Comment[i];
                if (c == null)
                    continue;
                if (c.IsDeleted)
                    continue;
                if (!string.IsNullOrWhiteSpace(c.Comment1))
                    continue;
                issue.Comment.RemoveAt(i);
            }
        }

        private static Comment GetLastComment(Markup issue)
        {
            if (issue.Comment == null || issue.Comment.Count == 0)
                return null;

            return issue.Comment
                .OrderBy(c => c.Date)
                .LastOrDefault();
        }
    }
}
