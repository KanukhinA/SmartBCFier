using System;
using System.Collections.Generic;
using System.Linq;
using Bcfier.Data.Utils;

namespace Bcfier.Data
{
    /// <summary>
    /// Глобальные списки для UI: из настроек + значения, встреченные в открытых BCF.
    /// Статусы, типы, приоритеты и метки хранятся как имя + цвет.
    /// </summary>
    public static class Globals
    {
        public static List<string> OpenStatuses = new List<string>();
        public static List<string> OpenTypes = new List<string>();
        public static List<string> OpenPriorities = new List<string>();
        public static List<string> OpenLabels = new List<string>();
        public static List<string> OpenAssignees = new List<string>();

        private static List<TopicStatusEntry> statusEntries = new List<TopicStatusEntry>();
        private static List<TopicStatusEntry> typeEntries = new List<TopicStatusEntry>();
        private static List<TopicStatusEntry> priorityEntries = new List<TopicStatusEntry>();
        private static List<TopicStatusEntry> labelEntries = new List<TopicStatusEntry>();
        private static IEnumerable<string> availAssignees = new List<string>();

        public static IReadOnlyList<TopicStatusEntry> StatusEntries => statusEntries;
        public static IReadOnlyList<TopicStatusEntry> TypeEntries => typeEntries;
        public static IReadOnlyList<TopicStatusEntry> PriorityEntries => priorityEntries;
        public static IReadOnlyList<TopicStatusEntry> LabelEntries => labelEntries;

        public static IEnumerable<string> AvailStatuses =>
            NamesOf(statusEntries).Union(OpenStatuses);

        public static IEnumerable<string> AvailTypes =>
            NamesOf(typeEntries).Union(OpenTypes);

        public static IEnumerable<string> AvailPriorities =>
            NamesOf(priorityEntries).Union(OpenPriorities);

        public static IEnumerable<string> AvailLabels =>
            NamesOf(labelEntries).Union(OpenLabels);

        public static IEnumerable<string> AvailAssignees => availAssignees.Union(OpenAssignees);

        public static void SetStatuses(string statusString) =>
            statusEntries = TopicStatusListCodec.Parse(statusString);

        public static void SetTypes(string typesString) =>
            typeEntries = TopicStatusListCodec.Parse(typesString);

        public static void SetPriorities(string prioritiesString) =>
            priorityEntries = TopicStatusListCodec.Parse(prioritiesString);

        public static void SetLabels(string labelsString) =>
            labelEntries = TopicStatusListCodec.Parse(labelsString);

        public static void SetStatusEntries(IEnumerable<TopicStatusEntry> entries) =>
            statusEntries = CloneList(entries);

        public static void SetTypeEntries(IEnumerable<TopicStatusEntry> entries) =>
            typeEntries = CloneList(entries);

        public static void SetPriorityEntries(IEnumerable<TopicStatusEntry> entries) =>
            priorityEntries = CloneList(entries);

        public static void SetLabelEntries(IEnumerable<TopicStatusEntry> entries) =>
            labelEntries = CloneList(entries);

        /// <summary>
        /// Накладывает цвета из tag-colors.xml поверх текущих записей (из настроек и extensions.xml),
        /// не удаляя остальные статусы/типы/приоритеты/метки.
        /// </summary>
        public static void MergeStatusEntries(IEnumerable<TopicStatusEntry> entries) =>
            statusEntries = MergeEntriesOverlay(statusEntries, entries);

        public static void MergeTypeEntries(IEnumerable<TopicStatusEntry> entries) =>
            typeEntries = MergeEntriesOverlay(typeEntries, entries);

        public static void MergePriorityEntries(IEnumerable<TopicStatusEntry> entries) =>
            priorityEntries = MergeEntriesOverlay(priorityEntries, entries);

        public static void MergeLabelEntries(IEnumerable<TopicStatusEntry> entries) =>
            labelEntries = MergeEntriesOverlay(labelEntries, entries);

        /// <summary>
        /// Подставляет имена из extensions.xml, сохраняя цвета уже известных записей;
        /// новым именам назначает цвет из палитры по индексу.
        /// </summary>
        public static void MergeStatusNames(IEnumerable<string> names) =>
            statusEntries = MergeNamesPreservingColors(statusEntries, names);

        public static void MergeTypeNames(IEnumerable<string> names) =>
            typeEntries = MergeNamesPreservingColors(typeEntries, names);

        public static void MergePriorityNames(IEnumerable<string> names) =>
            priorityEntries = MergeNamesPreservingColors(priorityEntries, names);

        public static void MergeLabelNames(IEnumerable<string> names) =>
            labelEntries = MergeNamesPreservingColors(labelEntries, names);

        public static string GetStatusColor(string name) => GetColor(statusEntries, OpenStatuses, name);
        public static string GetTypeColor(string name) => GetColor(typeEntries, OpenTypes, name);
        public static string GetPriorityColor(string name) => GetColor(priorityEntries, OpenPriorities, name);
        public static string GetLabelColor(string name) => GetColor(labelEntries, OpenLabels, name);

        /// <summary>Цвет по виду списка: status (по умолчанию), type, priority, label.</summary>
        public static string GetListColor(string listKind, string name)
        {
            if (string.Equals(listKind, "type", StringComparison.OrdinalIgnoreCase))
                return GetTypeColor(name);
            if (string.Equals(listKind, "priority", StringComparison.OrdinalIgnoreCase))
                return GetPriorityColor(name);
            if (string.Equals(listKind, "label", StringComparison.OrdinalIgnoreCase))
                return GetLabelColor(name);
            return GetStatusColor(name);
        }

        public static void SetAssignees(string assigneesString) =>
            availAssignees = SplitCsv(assigneesString);

        public static void ClearOpenValues()
        {
            OpenStatuses.Clear();
            OpenTypes.Clear();
            OpenPriorities.Clear();
            OpenLabels.Clear();
            OpenAssignees.Clear();
        }

        /// <summary>
        /// Возвращает актуальный список записей (из открытого документа/настроек + значения из замечаний),
        /// сохраняя цвета известных записей и назначая цвет из палитры новым.
        /// </summary>
        public static List<TopicStatusEntry> GetEffectiveStatusEntries() =>
            BuildEffectiveEntries(statusEntries, OpenStatuses);

        public static List<TopicStatusEntry> GetEffectiveTypeEntries() =>
            BuildEffectiveEntries(typeEntries, OpenTypes);

        public static List<TopicStatusEntry> GetEffectivePriorityEntries() =>
            BuildEffectiveEntries(priorityEntries, OpenPriorities);

        public static List<TopicStatusEntry> GetEffectiveLabelEntries() =>
            BuildEffectiveEntries(labelEntries, OpenLabels);

        public static string GetEffectiveAssigneesCsv()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (string raw in AvailAssignees)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                string name = raw.Trim();
                if (seen.Add(name))
                    list.Add(name);
            }

            return string.Join(", ", list);
        }

        private static List<TopicStatusEntry> BuildEffectiveEntries(
            IEnumerable<TopicStatusEntry> baseEntries,
            IEnumerable<string> openValues)
        {
            var result = new List<TopicStatusEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (baseEntries != null)
            {
                foreach (TopicStatusEntry entry in baseEntries)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Name))
                        continue;
                    string name = entry.Name.Trim();
                    if (seen.Add(name))
                        result.Add(new TopicStatusEntry(name, TopicStatusListCodec.NormalizeColor(entry.Color)));
                }
            }

            if (openValues != null)
            {
                foreach (string raw in openValues)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                        continue;
                    string name = raw.Trim();
                    if (seen.Add(name))
                        result.Add(new TopicStatusEntry(name, TopicStatusListCodec.ColorForIndex(result.Count)));
                }
            }

            return result;
        }

        public static void LoadFromUserSettings(string language = null)
        {
            SetStatuses(UserSettings.GetLanguageBound("Stauses", language));
            SetTypes(UserSettings.GetLanguageBound("Types", language));
            SetPriorities(UserSettings.GetLanguageBound("Priorities", language));
            SetLabels(UserSettings.GetLanguageBound("Labels", language));
            SetAssignees(UserSettings.GetLanguageBound("Assignees", language));
            EnsureDefaults(language);
        }

        public static void EnsureDefaults(string language = null)
        {
            string lang = UserSettings.NormalizeLanguage(language ?? UserSettings.Get("Language"));

            if (statusEntries == null || statusEntries.Count == 0)
                SetStatuses(UserSettings.GetDefaultTopicList("Stauses", lang));
            if (typeEntries == null || typeEntries.Count == 0)
                SetTypes(UserSettings.GetDefaultTopicList("Types", lang));
            if (priorityEntries == null || priorityEntries.Count == 0)
                SetPriorities(UserSettings.GetDefaultTopicList("Priorities", lang));
            if (labelEntries == null || labelEntries.Count == 0)
                SetLabels(UserSettings.GetDefaultTopicList("Labels", lang));
            if (!availAssignees.Any())
                SetAssignees(UserSettings.GetDefaultTopicList("Assignees", lang));
        }

        private static IEnumerable<string> NamesOf(IEnumerable<TopicStatusEntry> entries) =>
            entries == null
                ? Enumerable.Empty<string>()
                : entries.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n));

        private static List<TopicStatusEntry> CloneList(IEnumerable<TopicStatusEntry> entries) =>
            entries?
                .Where(e => e != null && !string.IsNullOrWhiteSpace(e.Name))
                .Select(e => e.Clone())
                .ToList()
            ?? new List<TopicStatusEntry>();

        private static List<TopicStatusEntry> MergeNamesPreservingColors(
            IEnumerable<TopicStatusEntry> current,
            IEnumerable<string> names)
        {
            var existing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (current != null)
            {
                foreach (TopicStatusEntry entry in current)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Name))
                        continue;
                    string key = entry.Name.Trim();
                    if (!existing.ContainsKey(key))
                        existing[key] = TopicStatusListCodec.NormalizeColor(entry.Color);
                }
            }

            var result = new List<TopicStatusEntry>();
            int index = 0;
            foreach (string raw in names ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                string name = raw.Trim();
                if (result.Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)))
                    continue;

                string color = existing.TryGetValue(name, out string known)
                    ? known
                    : TopicStatusListCodec.ColorForIndex(index);
                result.Add(new TopicStatusEntry(name, color));
                index++;
            }

            return result;
        }

        private static List<TopicStatusEntry> MergeEntriesOverlay(
            IEnumerable<TopicStatusEntry> current,
            IEnumerable<TopicStatusEntry> overlay)
        {
            var result = CloneList(current);
            var indexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < result.Count; i++)
            {
                string key = result[i].Name.Trim();
                if (!indexByName.ContainsKey(key))
                    indexByName[key] = i;
            }

            foreach (TopicStatusEntry entry in overlay ?? Enumerable.Empty<TopicStatusEntry>())
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Name))
                    continue;

                string name = entry.Name.Trim();
                string color = TopicStatusListCodec.NormalizeColor(entry.Color);
                if (indexByName.TryGetValue(name, out int idx))
                {
                    result[idx] = new TopicStatusEntry(name, color);
                }
                else
                {
                    indexByName[name] = result.Count;
                    result.Add(new TopicStatusEntry(name, color));
                }
            }

            return result;
        }

        private static string GetColor(List<TopicStatusEntry> entries, List<string> openValues, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return TopicStatusListCodec.FallbackColor;

            string trimmed = name.Trim();
            if (entries != null)
            {
                var match = entries.FirstOrDefault(s =>
                    string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    return TopicStatusListCodec.NormalizeColor(match.Color);
            }

            // Согласовано с BuildEffectiveEntries (окно «Настройки»): для значений,
            // встретившихся только в Open*, подбираем цвет из палитры по индексу.
            if (openValues != null && openValues.Count > 0)
            {
                int baseCount = entries?.Count(e => e != null && !string.IsNullOrWhiteSpace(e.Name)) ?? 0;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (entries != null)
                {
                    foreach (TopicStatusEntry e in entries)
                    {
                        if (e != null && !string.IsNullOrWhiteSpace(e.Name))
                            seen.Add(e.Name.Trim());
                    }
                }

                int idx = baseCount;
                foreach (string raw in openValues)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                        continue;
                    string candidate = raw.Trim();
                    if (!seen.Add(candidate))
                        continue;
                    if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
                        return TopicStatusListCodec.ColorForIndex(idx);
                    idx++;
                }
            }

            return TopicStatusListCodec.FallbackColor;
        }

        private static IEnumerable<string> SplitCsv(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return Enumerable.Empty<string>();

            return value
                .Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(o => o.Trim())
                .Where(o => o.Length > 0);
        }
    }
}
