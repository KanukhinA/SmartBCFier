using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Bcfier.Data;
using Bcfier.Revit.Data;

namespace Bcfier.Revit.Entry
{
    /// <summary>
    /// Выделение элементов в модели по Id из viewpoint (хост и связанные файлы).
    /// </summary>
    public class ExtEvntSelectElements : IExternalEventHandler
    {
        public List<ModelSelectTarget> Targets { get; set; } = new List<ModelSelectTarget>();
        /// <summary>true — добавить Id к текущему выделению Revit, false — заменить его.</summary>
        public bool Append { get; set; }

        public void Execute(UIApplication app)
        {
            try
            {
                UIDocument uiDoc = app.ActiveUIDocument;
                if (uiDoc == null || Targets == null || Targets.Count == 0)
                    return;

                Document doc = uiDoc.Document;
                var hostIds = new List<ElementId>();
#if !R2022
                var references = new List<Reference>();
#endif

                foreach (ModelSelectTarget target in Targets)
                {
                    if (target == null || target.ElementId <= 0)
                        continue;

                    try
                    {
                        if (target.LinkInstanceId > 0)
                        {
#if !R2022
                            // SetReferences есть с Revit 2023; в 2022 связи программно не выделяем.
                            if (TryCreateLinkedReference(doc, target.LinkInstanceId, target.ElementId, out Reference linkRef))
                                AddUniqueReference(references, linkRef);
#endif
                            continue;
                        }

                        if (!RevitIdHelper.TryFromLong(target.ElementId, out ElementId elementId))
                            continue;

                        if (doc.GetElement(elementId) == null)
                            continue;

                        hostIds.Add(elementId);
                    }
                    catch
                    {
                        // Один неверный Id не должен ронять выделение остальных
                    }
                }

#if R2022
                if (hostIds.Count == 0)
                    return;

                ApplyHostSelection(uiDoc, hostIds);
#else
                bool hasLinks = references.Count > 0;
                if (!hasLinks && hostIds.Count == 0)
                    return;

                if (hasLinks)
                {
                    // Связи выделяются только через SetReferences; хост тоже переводим в Reference.
                    foreach (ElementId hostId in hostIds)
                    {
                        Element element = doc.GetElement(hostId);
                        if (element == null)
                            continue;
                        AddUniqueReference(references, new Reference(element));
                    }

                    if (Append)
                        MergeCurrentSelectionAsReferences(uiDoc, doc, references);

                    if (references.Count == 0)
                        return;

                    uiDoc.Selection.SetReferences(references);
                    return;
                }

                ApplyHostSelection(uiDoc, hostIds);
#endif
            }
            catch
            {
                // Ошибка выделения не должна ронять Revit
            }
        }

        private void ApplyHostSelection(UIDocument uiDoc, List<ElementId> hostIds)
        {
            if (Append)
            {
                var merged = new List<ElementId>(uiDoc.Selection.GetElementIds());
                foreach (ElementId elementId in hostIds)
                {
                    if (!merged.Contains(elementId))
                        merged.Add(elementId);
                }

                uiDoc.Selection.SetElementIds(merged);
            }
            else
            {
                uiDoc.Selection.SetElementIds(hostIds);
            }
        }

#if !R2022
        private static bool TryCreateLinkedReference(
            Document hostDoc,
            int linkInstanceId,
            int linkedElementId,
            out Reference reference)
        {
            reference = null;
            if (hostDoc == null || linkInstanceId <= 0 || linkedElementId <= 0)
                return false;

            if (!RevitIdHelper.TryFromLong(linkInstanceId, out ElementId linkId))
                return false;

            var linkInstance = hostDoc.GetElement(linkId) as RevitLinkInstance;
            Document linkDoc = linkInstance?.GetLinkDocument();
            if (linkInstance == null || linkDoc == null)
                return false;

            if (!RevitIdHelper.TryFromLong(linkedElementId, out ElementId linkedId))
                return false;

            Element linkedElement = linkDoc.GetElement(linkedId);
            if (linkedElement == null)
                return false;

            reference = new Reference(linkedElement).CreateLinkReference(linkInstance);
            return reference != null;
        }

        private static void MergeCurrentSelectionAsReferences(
            UIDocument uiDoc,
            Document doc,
            List<Reference> references)
        {
            if (uiDoc == null || doc == null || references == null)
                return;

            try
            {
                foreach (ElementId id in uiDoc.Selection.GetElementIds())
                {
                    Element element = doc.GetElement(id);
                    if (element == null)
                        continue;
                    AddUniqueReference(references, new Reference(element));
                }
            }
            catch
            {
                // Текущее выделение хоста недоступно — продолжаем с новыми refs
            }

            try
            {
                foreach (Reference existing in uiDoc.Selection.GetReferences())
                    AddUniqueReference(references, existing);
            }
            catch
            {
                // GetReferences может быть пустым или недоступным
            }
        }

        private static void AddUniqueReference(List<Reference> references, Reference reference)
        {
            if (references == null || reference == null)
                return;

            for (int i = 0; i < references.Count; i++)
            {
                Reference existing = references[i];
                if (existing == null)
                    continue;
                if (existing.ElementId == reference.ElementId
                    && existing.LinkedElementId == reference.LinkedElementId)
                    return;
            }

            references.Add(reference);
        }
#endif

        public string GetName() => Bcfier.Localization.Loc.ProductName + " Select Elements";
    }
}
