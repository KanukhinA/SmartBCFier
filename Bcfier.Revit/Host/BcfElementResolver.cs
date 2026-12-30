using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data.Utils;
using Bcfier.Revit.Data;

namespace Bcfier.Revit.Host
{
    /// <summary>
    /// Сопоставление компонентов BCF с элементами Revit:
    /// кэш → AuthoringToolId (GetElement) → IfcGuid → хвост имени.
    /// GetElement по Id дешёвый и закрывает Solibri-отчёты без GUID-скана модели.
    /// </summary>
    internal static class BcfElementResolver
    {
        /// <summary>Порог: при большем числе Id строим полный индекс имён за один проход.</summary>
        private const int FullNameTailIndexThreshold = 20;

        private static string _cacheKey;
        private static Dictionary<string, int> _guidToIdIndex;
        private static Dictionary<int, Dictionary<string, int>> _linkGuidToIdIndexes;
        private static HashSet<string> _guidMissCache;
        private static Dictionary<long, int> _nameTailIdIndex;
        private static HashSet<long> _nameTailMissCache;
        private static bool _nameTailIndexFullyBuilt;
        private static Dictionary<string, int?> _resolveCache;
        private static Dictionary<string, int> _resolveLinkInstanceCache;

        /// <summary>
        /// Сбрасывает кэш при смене документа Revit.
        /// </summary>
        public static void ResetForDocument(Document doc)
        {
            string key = BuildDocumentKey(doc);
            if (string.Equals(_cacheKey, key, StringComparison.Ordinal))
                return;

            _cacheKey = key;
            _guidToIdIndex = null;
            _linkGuidToIdIndexes = null;
            _guidMissCache = null;
            _nameTailIdIndex = null;
            _nameTailMissCache = null;
            _nameTailIndexFullyBuilt = false;
            _resolveCache = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
            _resolveLinkInstanceCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Пакетно сопоставляет компоненты BCF с элементами модели.
        /// Порядок: кэш → AuthoringToolId (O(1)) → при allowFullModelScan: IfcGuid и хвост имени.
        /// </summary>
        public static Dictionary<Component, ElementId> ResolveBatch(
            Document doc,
            IEnumerable<Component> components,
            bool allowFullModelScan = true)
        {
            var result = new Dictionary<Component, ElementId>();
            if (doc == null || components == null)
                return result;

            ResetForDocument(doc);

            List<Component> uniqueComponents = components
                .Where(c => c != null)
                .Distinct()
                .ToList();
            if (uniqueComponents.Count == 0)
                return result;

            InvalidateNegativeCacheEntries(uniqueComponents);

            var unresolved = new List<Component>(uniqueComponents.Count);
            foreach (Component component in uniqueComponents)
            {
                string cacheKey = BuildComponentKey(component);
                if (_resolveCache.TryGetValue(cacheKey, out int? cached) && cached.HasValue)
                {
                    int linkInstanceId = 0;
                    _resolveLinkInstanceCache?.TryGetValue(cacheKey, out linkInstanceId);

                    if (linkInstanceId > 0)
                    {
                        if (TryGetLinkedElementByIds(doc, linkInstanceId, cached.Value, out ElementId linkedEid))
                        {
                            AssignResolve(result, component, linkedEid, linkInstanceId);
                            continue;
                        }
                    }
                    else if (TryGetElementByNumericId(doc, cached.Value, out ElementId cachedEid))
                    {
                        AssignResolve(result, component, cachedEid, 0);
                        continue;
                    }
                }

                unresolved.Add(component);
            }

            if (unresolved.Count == 0)
                return result;

            // 0a) Прямая O(1)-проверка по уже известной паре (LinkedInstanceId, LinkedElementId).
            try
            {
                ResolveByDirectLinkIds(doc, unresolved, result);
            }
            catch
            {
                // Прямой resolve по связи не должен ронять пакетный resolve
            }

            unresolved = unresolved.Where(c => !result.ContainsKey(c)).ToList();
            if (unresolved.Count == 0)
            {
                CacheMisses(uniqueComponents, result);
                return result;
            }

            // 0b) O(1) AuthoringToolId → GetElement в хосте (при наличии IfcGuid сверяем совпадение).
            try
            {
                ResolveRemainingByAuthoringToolId(doc, unresolved, result);
            }
            catch
            {
                // Поиск по Id не должен ронять пакетный resolve
            }

            unresolved = unresolved.Where(c => !result.ContainsKey(c)).ToList();
            if (unresolved.Count == 0)
            {
                CacheMisses(uniqueComponents, result);
                return result;
            }

            // 0c) O(1) AuthoringToolId в загруженных связях (при наличии IfcGuid сверяем совпадение).
            try
            {
                ResolveRemainingByAuthoringToolIdInLinks(doc, unresolved, result);
            }
            catch
            {
                // Поиск в связях не должен ронять resolve
            }

            unresolved = unresolved.Where(c => !result.ContainsKey(c)).ToList();
            if (unresolved.Count == 0)
            {
                CacheMisses(uniqueComponents, result);
                return result;
            }

            // При автоматическом прогреве на открытии BCF ограничиваемся быстрыми O(1) проверками
            // (без полного скана модели и RVT-связей); полный GUID-скан идёт при клике на элемент/вид.
            if (!allowFullModelScan)
                return result;

            // 1) Полный скан IfcGuid в хосте — только для оставшихся без O(1)-совпадения.
            try
            {
                ResolveRemainingByIfcGuid(doc, unresolved, result, linkInstanceId: 0);
            }
            catch
            {
                // GUID-скан не должен ронять пакетный resolve
            }

            unresolved = unresolved.Where(c => !result.ContainsKey(c)).ToList();
            if (unresolved.Count == 0)
            {
                CacheMisses(uniqueComponents, result);
                return result;
            }

            // 2) Полный скан IfcGuid в загруженных связях (с кэшированием по связи).
            try
            {
                ResolveRemainingByIfcGuidInLinks(doc, unresolved, result);
            }
            catch
            {
                // Поиск в связях не должен ронять resolve
            }

            unresolved = unresolved.Where(c => !result.ContainsKey(c)).ToList();
            if (unresolved.Count == 0)
            {
                CacheMisses(uniqueComponents, result);
                return result;
            }

            // 3) Хвост имени — только для остатка без GUID и без GetElement по Id.
            try
            {
                ResolveByNameTailBatch(doc, unresolved, result);
            }
            catch
            {
                // Поиск по имени не должен ронять пакетный resolve
            }

            CacheMisses(uniqueComponents, result);
            return result;
        }

        private static void AssignResolve(
            Dictionary<Component, ElementId> result,
            Component component,
            ElementId elementId,
            int linkInstanceId)
        {
            if (result == null || component == null || elementId == null)
                return;

            result[component] = elementId;
            component.LinkedInstanceId = linkInstanceId > 0 ? linkInstanceId : 0;
            CacheResolve(component, elementId.GetValue(), linkInstanceId);
        }

        private static void CacheMisses(
            IEnumerable<Component> components,
            Dictionary<Component, ElementId> result)
        {
            foreach (Component component in components)
            {
                if (component != null && !result.ContainsKey(component))
                    CacheResolve(component, null);
            }
        }

        /// <summary>
        /// Возвращает ElementId для одного компонента, используя общий кэш документа.
        /// </summary>
        public static int? ResolveElementId(Document doc, Component component)
        {
            if (doc == null || component == null)
                return null;

            Dictionary<Component, ElementId> batch = ResolveBatch(doc, new[] { component });
            if (batch.TryGetValue(component, out ElementId elementId))
                return elementId.GetValue();

            return null;
        }

        /// <summary>
        /// Ищет pending GUID в активном документе по параметру IfcGUID / IFC_GUID.
        /// Без лимита 20k: для BCF с одними IfcGuid иначе отверстия в большой модели не находятся.
        /// </summary>
        private static void ResolvePendingGuids(Document doc, HashSet<string> pendingGuids)
        {
            if (doc == null || pendingGuids == null || pendingGuids.Count == 0)
                return;

            if (_guidToIdIndex == null)
                _guidToIdIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (_guidMissCache == null)
                _guidMissCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var unresolved = new HashSet<string>(
                pendingGuids.Where(g => !_guidToIdIndex.ContainsKey(g) && !_guidMissCache.Contains(g)),
                StringComparer.OrdinalIgnoreCase);

            if (unresolved.Count == 0)
                return;

            // 1) Быстрый путь: IFC_GUID filter по каждому pending (без полного обхода модели).
            TryResolveGuidsByIfcParameter(doc, unresolved);

            if (unresolved.Count == 0)
                return;

            // 2) Полный проход только если filter не закрыл GUID (UniqueId / другой параметр).
            ScanDocumentForGuids(doc, unresolved);

            foreach (string guid in unresolved)
                _guidMissCache.Add(guid);
        }

        /// <summary>
        /// Обходит элементы модели и сопоставляет pending GUID по параметру IfcGUID и UniqueId.
        /// ExportUtils.GetExportId здесь не вызываем: на части элементов это роняет процесс Revit.
        /// </summary>
        private static void ScanDocumentForGuids(Document doc, HashSet<string> unresolved)
        {
            if (doc == null || unresolved == null || unresolved.Count == 0)
                return;

            foreach (Element element in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                if (unresolved.Count == 0)
                    break;

                if (!RevitComponentListHost.IsSearchableModelElement(element))
                    continue;

                try
                {
                    TryIndexElementGuidKeys(element, unresolved);
                }
                catch
                {
                    // Один элемент не должен ронять весь GUID-скан
                }
            }
        }

        /// <summary>
        /// Индексирует GUID элемента и снимает совпавшие ключи из pending.
        /// </summary>
        private static void TryIndexElementGuidKeys(Element element, HashSet<string> unresolved)
        {
            if (element == null || unresolved == null || unresolved.Count == 0)
                return;

            foreach (string raw in EnumerateElementGuidKeys(element))
            {
                string key = NormalizeGuidKey(raw);
                if (string.IsNullOrWhiteSpace(key) || !unresolved.Contains(key))
                    continue;

                _guidToIdIndex[key] = element.Id.GetValue();
                unresolved.Remove(key);
                if (unresolved.Count == 0)
                    return;
            }
        }

        /// <summary>
        /// Возможные GUID элемента: параметр IFC_GUID и UniqueId. Без GetExportId.
        /// </summary>
        private static IEnumerable<string> EnumerateElementGuidKeys(Element element)
        {
            if (element == null)
                yield break;

            string paramGuid = ReadIfcGuidParam(element);
            if (!string.IsNullOrWhiteSpace(paramGuid))
                yield return paramGuid;

            if (!TryGetUniqueIdGuid(element, out Guid uniqueGuid))
                yield break;

            yield return uniqueGuid.ToString("D");
            string uniqueIfc = null;
            try
            {
                uniqueIfc = IfcGuid.ToIfcGuid(uniqueGuid);
            }
            catch
            {
                uniqueIfc = null;
            }

            if (!string.IsNullOrWhiteSpace(uniqueIfc))
                yield return uniqueIfc;
        }

        /// <summary>
        /// Берёт GUID из UniqueId Revit (первые 36 символов, без хвоста ElementId).
        /// </summary>
        private static bool TryGetUniqueIdGuid(Element element, out Guid guid)
        {
            guid = Guid.Empty;
            try
            {
                string uniqueId = element?.UniqueId;
                if (string.IsNullOrWhiteSpace(uniqueId) || uniqueId.Length < 36)
                    return false;

                return Guid.TryParse(uniqueId.Substring(0, 36), out guid);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Читает IFC_GUID / IfcGUID у элемента.
        /// </summary>
        private static string ReadIfcGuidParam(Element element)
        {
            if (element == null)
                return null;

            try
            {
                Parameter p = element.get_Parameter(BuiltInParameter.IFC_GUID);
                if (p != null && p.HasValue)
                {
                    string value = p.AsString();
                    if (!string.IsNullOrWhiteSpace(value))
                        return value.Trim();
                }

                p = element.LookupParameter("IfcGUID");
                if (p != null && p.HasValue && p.StorageType == StorageType.String)
                {
                    string value = p.AsString();
                    if (!string.IsNullOrWhiteSpace(value))
                        return value.Trim();
                }
            }
            catch
            {
                return null;
            }

            return null;
        }

        /// <summary>
        /// Быстрый поиск через ElementParameterFilter по BuiltInParameter.IFC_GUID.
        /// </summary>
        private static void TryResolveGuidsByIfcParameter(Document doc, HashSet<string> unresolved)
        {
            if (doc == null || unresolved == null || unresolved.Count == 0)
                return;

            foreach (string guid in unresolved.ToList())
            {
                try
                {
                    // Revit 2022: CreateEqualsRule(id, value, caseSensitive).
                    // С 2023 аргумент caseSensitive убран, в 2026 старый overload уже не компилируется.
#if R2022
                    FilterRule rule = ParameterFilterRuleFactory.CreateEqualsRule(
                        new ElementId(BuiltInParameter.IFC_GUID),
                        guid,
                        false);
#else
                    FilterRule rule = ParameterFilterRuleFactory.CreateEqualsRule(
                        new ElementId(BuiltInParameter.IFC_GUID),
                        guid);
#endif

                    Element element = new FilteredElementCollector(doc)
                        .WherePasses(new ElementParameterFilter(rule))
                        .WhereElementIsNotElementType()
                        .FirstElement();

                    if (element == null)
                        continue;

                    _guidToIdIndex[guid] = element.Id.GetValue();
                    unresolved.Remove(guid);
                }
                catch
                {
                    // Фильтр может быть недоступен в части моделей
                }
            }
        }

        /// <summary>
        /// Ищет компоненты по IfcGuid в указанном документе (хост или linkDoc).
        /// </summary>
        private static void ResolveRemainingByIfcGuid(
            Document doc,
            IEnumerable<Component> components,
            Dictionary<Component, ElementId> result,
            int linkInstanceId)
        {
            if (doc == null || result == null)
                return;

            var pendingGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var componentsByGuid = new Dictionary<string, List<Component>>(StringComparer.OrdinalIgnoreCase);

            foreach (Component component in components ?? Enumerable.Empty<Component>())
            {
                if (component == null || result.ContainsKey(component))
                    continue;

                string guid = NormalizeGuidKey(component.IfcGuid);
                if (string.IsNullOrWhiteSpace(guid))
                    continue;

                if (_guidToIdIndex != null && _guidToIdIndex.TryGetValue(guid, out int knownId)
                    && TryGetElementByNumericId(doc, knownId, out ElementId knownEid)
                    && ElementMatchesIfcGuid(doc, knownEid, guid))
                {
                    AssignResolve(result, component, knownEid, linkInstanceId);
                    continue;
                }

                if (_guidMissCache != null && _guidMissCache.Contains(guid))
                    continue;

                pendingGuids.Add(guid);
                if (!componentsByGuid.TryGetValue(guid, out var list))
                {
                    list = new List<Component>();
                    componentsByGuid[guid] = list;
                }

                list.Add(component);
            }

            if (pendingGuids.Count == 0)
                return;

            try
            {
                ResolvePendingGuids(doc, pendingGuids);
            }
            catch
            {
                // GUID-скан не должен ронять пакетный resolve
            }

            foreach (var pair in componentsByGuid)
            {
                if (_guidToIdIndex == null || !_guidToIdIndex.TryGetValue(pair.Key, out int idValue))
                    continue;

                if (!TryGetElementByNumericId(doc, idValue, out ElementId eid))
                    continue;

                foreach (Component component in pair.Value)
                {
                    if (result.ContainsKey(component))
                        continue;
                    AssignResolve(result, component, eid, linkInstanceId);
                }
            }
        }

        /// <summary>
        /// Прямой O(1)-резолв по уже известной паре (LinkedInstanceId, LinkedElementId),
        /// чтобы только что выбранный элемент связи не запускал полный GUID-скан модели.
        /// </summary>
        private static void ResolveByDirectLinkIds(
            Document hostDoc,
            IEnumerable<Component> components,
            Dictionary<Component, ElementId> result)
        {
            if (hostDoc == null || result == null)
                return;

            foreach (Component component in components ?? Enumerable.Empty<Component>())
            {
                if (component == null || result.ContainsKey(component))
                    continue;

                if (component.LinkedInstanceId <= 0 || component.LinkedElementId <= 0)
                    continue;

                try
                {
                    if (!RevitIdHelper.TryFromLong(component.LinkedInstanceId, out ElementId linkId))
                        continue;

                    var link = hostDoc.GetElement(linkId) as RevitLinkInstance;
                    Document linkDoc = link?.GetLinkDocument();
                    if (linkDoc == null)
                        continue;

                    if (!TryGetElementByNumericId(linkDoc, component.LinkedElementId, out ElementId linkedEid))
                        continue;

                    string expectedGuid = NormalizeGuidKey(component.IfcGuid);
                    if (!string.IsNullOrWhiteSpace(expectedGuid)
                        && !ElementMatchesIfcGuid(linkDoc, linkedEid, expectedGuid))
                    {
                        continue;
                    }

                    AssignResolve(result, component, linkedEid, component.LinkedInstanceId);
                }
                catch
                {
                    // Некорректная ссылка не должна ронять пакетный resolve
                }
            }
        }

        /// <summary>
        /// Ищет IfcGuid во всех загруженных RevitLinkInstance с кэшем по каждой связи.
        /// </summary>
        private static void ResolveRemainingByIfcGuidInLinks(
            Document hostDoc,
            IEnumerable<Component> components,
            Dictionary<Component, ElementId> result)
        {
            if (hostDoc == null || result == null)
                return;

            List<Component> pending = (components ?? Enumerable.Empty<Component>())
                .Where(c => c != null && !result.ContainsKey(c) && !string.IsNullOrWhiteSpace(c.IfcGuid))
                .ToList();
            if (pending.Count == 0)
                return;

            if (_linkGuidToIdIndexes == null)
                _linkGuidToIdIndexes = new Dictionary<int, Dictionary<string, int>>();

            foreach (RevitLinkInstance link in EnumerateLoadedLinks(hostDoc))
            {
                Document linkDoc = null;
                try { linkDoc = link.GetLinkDocument(); }
                catch { linkDoc = null; }
                if (linkDoc == null)
                    continue;

                int linkInstanceId = link.Id.GetValue();

                // Сначала проверяем уже кэшированный GUID-индекс этой связи.
                if (_linkGuidToIdIndexes.TryGetValue(linkInstanceId, out var cachedLinkIndex))
                {
                    foreach (Component component in pending)
                    {
                        if (component == null || result.ContainsKey(component))
                            continue;
                        string guid = NormalizeGuidKey(component.IfcGuid);
                        if (!string.IsNullOrWhiteSpace(guid)
                            && cachedLinkIndex.TryGetValue(guid, out int knownId)
                            && TryGetElementByNumericId(linkDoc, knownId, out ElementId knownEid))
                        {
                            AssignResolve(result, component, knownEid, linkInstanceId);
                        }
                    }

                    pending = pending.Where(c => !result.ContainsKey(c)).ToList();
                    if (pending.Count == 0)
                        return;
                }

                // Хост уже мог пометить GUID как miss — для связей снимаем, иначе поиск не начнётся.
                ClearGuidMisses(pending);

                ResolveRemainingByIfcGuid(linkDoc, pending, result, linkInstanceId);

                // Переносим найденные GUID связи в её собственный кэш и убираем из общего индекса хоста.
                if (!_linkGuidToIdIndexes.TryGetValue(linkInstanceId, out var linkIndex))
                {
                    linkIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    _linkGuidToIdIndexes[linkInstanceId] = linkIndex;
                }
                foreach (Component component in pending)
                {
                    if (component == null || !result.TryGetValue(component, out ElementId foundId) || foundId == null)
                        continue;
                    string guid = NormalizeGuidKey(component.IfcGuid);
                    if (!string.IsNullOrWhiteSpace(guid))
                        linkIndex[guid] = foundId.GetValue();
                }

                RemoveResolvedGuidsFromSharedIndex(pending, result);

                pending = pending.Where(c => !result.ContainsKey(c)).ToList();
                if (pending.Count == 0)
                    return;
            }

            // После всех связей снова помечаем оставшиеся GUID как miss.
            foreach (Component component in pending)
            {
                string guid = NormalizeGuidKey(component?.IfcGuid);
                if (string.IsNullOrWhiteSpace(guid))
                    continue;
                if (_guidMissCache == null)
                    _guidMissCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _guidMissCache.Add(guid);
            }
        }

        private static void ClearGuidMisses(IEnumerable<Component> components)
        {
            if (_guidMissCache == null || components == null)
                return;

            foreach (Component component in components)
            {
                string guid = NormalizeGuidKey(component?.IfcGuid);
                if (!string.IsNullOrWhiteSpace(guid))
                    _guidMissCache.Remove(guid);
            }
        }

        private static void RemoveResolvedGuidsFromSharedIndex(
            IEnumerable<Component> candidates,
            Dictionary<Component, ElementId> result)
        {
            if (_guidToIdIndex == null || candidates == null || result == null)
                return;

            foreach (Component component in candidates)
            {
                if (component == null || !result.ContainsKey(component))
                    continue;

                string guid = NormalizeGuidKey(component.IfcGuid);
                if (!string.IsNullOrWhiteSpace(guid))
                    _guidToIdIndex.Remove(guid);
            }
        }

        /// <summary>
        /// Для компонентов без GUID-совпадения ищет элемент через GetElement по AuthoringToolId.
        /// Если задан IfcGuid — принимаем только при совпадении GUID элемента.
        /// </summary>
        private static void ResolveRemainingByAuthoringToolId(
            Document doc,
            IEnumerable<Component> components,
            Dictionary<Component, ElementId> result)
        {
            if (doc == null || result == null)
                return;

            foreach (Component component in components ?? Enumerable.Empty<Component>())
            {
                if (component == null || result.ContainsKey(component))
                    continue;

                try
                {
                    if (!TryResolveByAuthoringToolId(doc, component.AuthoringToolId, out ElementId byId))
                        continue;

                    string expectedGuid = NormalizeGuidKey(component.IfcGuid);
                    if (!string.IsNullOrWhiteSpace(expectedGuid)
                        && !ElementMatchesIfcGuid(doc, byId, expectedGuid))
                    {
                        continue;
                    }

                    AssignResolve(result, component, byId, 0);
                }
                catch
                {
                    // Один неверный Id не должен ронять поиск остальных
                }
            }
        }

        /// <summary>
        /// AuthoringToolId в загруженных связях (после неудачи в хосте).
        /// </summary>
        private static void ResolveRemainingByAuthoringToolIdInLinks(
            Document hostDoc,
            IEnumerable<Component> components,
            Dictionary<Component, ElementId> result)
        {
            if (hostDoc == null || result == null)
                return;

            List<Component> pending = (components ?? Enumerable.Empty<Component>())
                .Where(c => c != null && !result.ContainsKey(c))
                .ToList();
            if (pending.Count == 0)
                return;

            foreach (RevitLinkInstance link in EnumerateLoadedLinks(hostDoc))
            {
                Document linkDoc = null;
                try { linkDoc = link.GetLinkDocument(); }
                catch { linkDoc = null; }
                if (linkDoc == null)
                    continue;

                int linkInstanceId = link.Id.GetValue();
                foreach (Component component in pending)
                {
                    if (component == null || result.ContainsKey(component))
                        continue;

                    try
                    {
                        if (!TryResolveByAuthoringToolId(linkDoc, component.AuthoringToolId, out ElementId byId))
                            continue;

                        string expectedGuid = NormalizeGuidKey(component.IfcGuid);
                        if (!string.IsNullOrWhiteSpace(expectedGuid)
                            && !ElementMatchesIfcGuid(linkDoc, byId, expectedGuid))
                        {
                            continue;
                        }

                        AssignResolve(result, component, byId, linkInstanceId);
                    }
                    catch
                    {
                        // Один Id не должен ронять поиск
                    }
                }

                pending = pending.Where(c => !result.ContainsKey(c)).ToList();
                if (pending.Count == 0)
                    return;
            }
        }

        private static IEnumerable<RevitLinkInstance> EnumerateLoadedLinks(Document hostDoc)
        {
            if (hostDoc == null)
                yield break;

            IList<Element> links;
            try
            {
                links = new FilteredElementCollector(hostDoc)
                    .OfClass(typeof(RevitLinkInstance))
                    .ToElements();
            }
            catch
            {
                yield break;
            }

            foreach (Element element in links)
            {
                if (element is RevitLinkInstance link)
                    yield return link;
            }
        }

        private static bool TryGetLinkedElementByIds(
            Document hostDoc,
            int linkInstanceId,
            int linkedElementId,
            out ElementId elementId)
        {
            elementId = ElementId.InvalidElementId;
            if (hostDoc == null || linkInstanceId <= 0 || linkedElementId <= 0)
                return false;

            try
            {
                if (!RevitIdHelper.TryFromLong(linkInstanceId, out ElementId linkId))
                    return false;

                var link = hostDoc.GetElement(linkId) as RevitLinkInstance;
                Document linkDoc = link?.GetLinkDocument();
                if (linkDoc == null)
                    return false;

                return TryGetElementByNumericId(linkDoc, linkedElementId, out elementId);
            }
            catch
            {
                return false;
            }
        }

        private static bool ElementMatchesIfcGuid(Document doc, ElementId elementId, string expectedGuidKey)
        {
            if (doc == null || elementId == null || string.IsNullOrWhiteSpace(expectedGuidKey))
                return true;

            try
            {
                Element element = doc.GetElement(elementId);
                if (element == null)
                    return false;

                foreach (string raw in EnumerateElementGuidKeys(element))
                {
                    string key = NormalizeGuidKey(raw);
                    if (string.Equals(key, expectedGuidKey, StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                try
                {
                    string exportGuid = IfcGuid.ToIfcGuid(ExportUtils.GetExportId(doc, elementId));
                    if (string.Equals(NormalizeGuidKey(exportGuid), expectedGuidKey, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch
                {
                    // GetExportId на части элементов роняет процесс — уже обошли Enumerate
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Для компонентов без GUID-совпадения ищет Id в хвосте имени элемента модели.
        /// Нужен, когда ElementId из BCF принадлежит другой модели, но в имени ещё старый номер.
        /// </summary>
        private static void ResolveByNameTailBatch(
            Document doc,
            IEnumerable<Component> components,
            Dictionary<Component, ElementId> result)
        {
            var neededIds = new HashSet<long>();
            var componentsByTailId = new Dictionary<long, List<Component>>();

            foreach (Component component in components ?? Enumerable.Empty<Component>())
            {
                if (component == null || result.ContainsKey(component))
                    continue;

                if (!TryGetSearchIdFromAuthoringTool(component.AuthoringToolId, out long parsedId))
                    continue;

                neededIds.Add(parsedId);
                if (!componentsByTailId.TryGetValue(parsedId, out List<Component> list))
                {
                    list = new List<Component>();
                    componentsByTailId[parsedId] = list;
                }

                list.Add(component);
            }

            if (neededIds.Count == 0)
                return;

            EnsureNameTailIndex(doc, neededIds);

            if (_nameTailIdIndex == null)
                return;

            foreach (KeyValuePair<long, List<Component>> pair in componentsByTailId)
            {
                if (!_nameTailIdIndex.TryGetValue(pair.Key, out int currentId)
                    || !TryGetElementByNumericId(doc, currentId, out ElementId elementId))
                {
                    continue;
                }

                foreach (Component component in pair.Value)
                {
                    if (result.ContainsKey(component))
                        continue;

                    AssignResolve(result, component, elementId, 0);
                }
            }
        }

        /// <summary>
        /// Строит индекс «Id из имени → ElementId текущей модели» лениво, только для нужных Id.
        /// </summary>
        private static void EnsureNameTailIndex(Document doc, HashSet<long> neededIds)
        {
            if (doc == null || neededIds == null || neededIds.Count == 0)
                return;

            if (_nameTailIdIndex == null)
                _nameTailIdIndex = new Dictionary<long, int>();
            if (_nameTailMissCache == null)
                _nameTailMissCache = new HashSet<long>();

            var pending = new HashSet<long>(
                neededIds.Where(id => !_nameTailIdIndex.ContainsKey(id) && !_nameTailMissCache.Contains(id)));
            if (pending.Count == 0)
                return;

            bool buildFull = _nameTailIndexFullyBuilt || pending.Count >= FullNameTailIndexThreshold;

            foreach (Element element in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                if (!buildFull && pending.Count == 0)
                    break;

                if (!RevitComponentListHost.IsSearchableModelElement(element))
                    continue;

                try
                {
                    if (!TryParseIdFromElementName(element.Name, out long nameId))
                        continue;

                    if (!_nameTailIdIndex.ContainsKey(nameId))
                        _nameTailIdIndex[nameId] = element.Id.GetValue();

                    if (!buildFull)
                        pending.Remove(nameId);
                }
                catch
                {
                    // Имя недоступно у части служебных элементов
                }
            }

            if (buildFull)
            {
                _nameTailIndexFullyBuilt = true;
                return;
            }

            foreach (long missedId in pending)
                _nameTailMissCache.Add(missedId);
        }

        /// <summary>
        /// Берёт числовой Id из AuthoringToolId: целое число, хвост после ':' или hex UniqueId.
        /// </summary>
        private static bool TryGetSearchIdFromAuthoringTool(string authoringToolId, out long id)
        {
            id = 0;
            if (string.IsNullOrWhiteSpace(authoringToolId))
                return false;

            string trimmed = authoringToolId.Trim();
            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                return true;

            return TryParseIdAfterSeparator(trimmed, out id);
        }

        /// <summary>
        /// Берёт числовой Id из имени элемента: вся строка или хвост после последнего двоеточия.
        /// </summary>
        private static bool TryParseIdFromElementName(string name, out long id)
        {
            id = 0;
            if (string.IsNullOrWhiteSpace(name))
                return false;

            string trimmed = name.Trim();
            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                return true;

            int colon = trimmed.LastIndexOf(':');
            if (colon < 0 || colon >= trimmed.Length - 1)
                return false;

            return long.TryParse(
                trimmed.Substring(colon + 1).Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out id);
        }

        /// <summary>
        /// Ищет элемент по AuthoringToolId через GetElement: целое число или хвост после ':'/'-'.
        /// Безопасно для любой категории, без обхода модели.
        /// </summary>
        private static bool TryResolveByAuthoringToolId(Document doc, string authoringToolId, out ElementId elementId)
        {
            elementId = ElementId.InvalidElementId;
            if (doc == null || string.IsNullOrWhiteSpace(authoringToolId))
                return false;

            try
            {
                string trimmed = authoringToolId.Trim();
                if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long directId)
                    && TryGetElementByNumericId(doc, directId, out elementId))
                {
                    return true;
                }

                if (TryParseIdAfterSeparator(trimmed, out long tailId)
                    && TryGetElementByNumericId(doc, tailId, out elementId))
                {
                    return true;
                }
            }
            catch
            {
                elementId = ElementId.InvalidElementId;
                return false;
            }

            elementId = ElementId.InvalidElementId;
            return false;
        }

        /// <summary>
        /// Берёт элемент документа по числовому Id. GetElement не роняет Revit, если элемента нет.
        /// </summary>
        private static bool TryGetElementByNumericId(Document doc, long id, out ElementId elementId)
        {
            elementId = ElementId.InvalidElementId;
            if (doc == null || id <= 0)
                return false;

            try
            {
                if (!RevitIdHelper.TryFromLong(id, out elementId))
                    return false;

                return doc.GetElement(elementId) != null;
            }
            catch
            {
                elementId = ElementId.InvalidElementId;
                return false;
            }
        }

        /// <summary>
        /// Берёт числовой Id из хвоста после ':' (decimal) или hex-хвоста UniqueId.
        /// </summary>
        private static bool TryParseIdAfterSeparator(string value, out long id)
        {
            id = 0;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            int colon = value.LastIndexOf(':');
            if (colon >= 0 && colon < value.Length - 1)
            {
                string colonTail = value.Substring(colon + 1).Trim();
                if (long.TryParse(colonTail, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                    return true;
            }

            int dash = value.LastIndexOf('-');
            if (dash >= 0 && dash < value.Length - 1)
            {
                string dashTail = value.Substring(dash + 1).Trim();
                if (dashTail.Length > 0
                    && dashTail.Length <= 8
                    && long.TryParse(dashTail, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Нормализует ключ GUID для словарей: стандартный GUID → D/upper, IFC compressed → trim.
        /// </summary>
        private static string NormalizeGuidKey(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            string trimmed = value.Trim().Trim('"').Trim('{', '}');
            if (string.IsNullOrWhiteSpace(trimmed))
                return null;

            if (Guid.TryParse(trimmed, out Guid guid))
                return guid.ToString("D").ToUpperInvariant();

            return trimmed;
        }

        /// <summary>
        /// Удаляет только отрицательные записи resolve-кэша.
        /// GUID-miss не сбрасываем: иначе каждый Refresh снова гоняет полный скан модели.
        /// </summary>
        private static void InvalidateNegativeCacheEntries(IEnumerable<Component> components)
        {
            if (_resolveCache == null || components == null)
                return;

            foreach (Component component in components)
            {
                if (component == null)
                    continue;

                string key = BuildComponentKey(component);
                if (_resolveCache.TryGetValue(key, out int? cached) && !cached.HasValue)
                    _resolveCache.Remove(key);
            }
        }

        /// <summary>
        /// Помечает компоненты как не найденные без сканирования модели.
        /// </summary>
        public static void MarkUnresolved(IEnumerable<Component> components)
        {
            if (components == null)
                return;

            if (_resolveCache == null)
                _resolveCache = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);

            foreach (Component component in components)
            {
                if (component == null)
                    continue;

                CacheResolve(component, null);
            }
        }

        /// <summary>
        /// Возвращает закэшированный ElementId без обращения к Revit API.
        /// </summary>
        public static bool TryGetCachedResolve(Component component, out int? elementId)
        {
            return TryGetCachedResolve(component, out elementId, out _);
        }

        /// <summary>
        /// Возвращает закэшированный ElementId и Id связи (0 — хост).
        /// </summary>
        public static bool TryGetCachedResolve(Component component, out int? elementId, out int linkInstanceId)
        {
            elementId = null;
            linkInstanceId = 0;
            if (component == null || _resolveCache == null)
                return false;

            string key = BuildComponentKey(component);
            if (!_resolveCache.TryGetValue(key, out elementId))
                return false;

            _resolveLinkInstanceCache?.TryGetValue(key, out linkInstanceId);
            return true;
        }

        /// <summary>
        /// Формирует ключ кэша по AuthoringToolId и IfcGuid.
        /// </summary>
        public static string BuildComponentResolveKey(Component component)
        {
            return BuildComponentKey(component);
        }

        /// <summary>
        /// Сохраняет результат сопоставления в кэше.
        /// </summary>
        private static void CacheResolve(Component component, int? elementId)
        {
            CacheResolve(component, elementId, linkInstanceId: 0);
        }

        /// <summary>
        /// Сохраняет результат сопоставления и Id связи (0 — хост).
        /// </summary>
        private static void CacheResolve(Component component, int? elementId, int linkInstanceId)
        {
            if (component == null)
                return;

            if (_resolveCache == null)
                _resolveCache = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
            if (_resolveLinkInstanceCache == null)
                _resolveLinkInstanceCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            string key = BuildComponentKey(component);
            _resolveCache[key] = elementId;
            if (elementId.HasValue && linkInstanceId > 0)
                _resolveLinkInstanceCache[key] = linkInstanceId;
            else
                _resolveLinkInstanceCache.Remove(key);
        }

        /// <summary>
        /// Формирует ключ кэша по AuthoringToolId и IfcGuid.
        /// </summary>
        private static string BuildComponentKey(Component component)
        {
            string authoringId = component?.AuthoringToolId?.Trim() ?? string.Empty;
            string ifcGuid = component?.IfcGuid?.Trim() ?? string.Empty;
            return authoringId + "|" + ifcGuid;
        }

        /// <summary>
        /// Формирует ключ активного документа Revit для инвалидации кэша.
        /// </summary>
        private static string BuildDocumentKey(Document doc)
        {
            return (doc?.PathName ?? string.Empty) + "|" + doc?.GetHashCode();
        }
    }
}
