using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data.Utils;
using Point = Bcfier.Bcf.Bcf2.Point;

namespace Bcfier.Revit.Data
{
    /// <summary>
    /// Генерация viewpoint из текущего вида Revit.
    /// </summary>
    public static class RevitView
    {
        public static VisualizationInfo GenerateViewpoint(UIDocument uidoc)
        {
            return GenerateViewpoint(uidoc, uidoc?.Selection?.GetElementIds(), selectionComponents: null);
        }

        public static VisualizationInfo GenerateViewpoint(UIDocument uidoc, ICollection<ElementId> selectedElementIds)
        {
            return GenerateViewpoint(uidoc, selectedElementIds, selectionComponents: null);
        }

        /// <summary>
        /// Камера/видимость из активного вида; Selection — из компонентов диалога
        /// (хост и связи с IfcGuid/LinkedInstanceId), а не только из хост-ElementId.
        /// </summary>
        public static VisualizationInfo GenerateViewpoint(UIDocument uidoc, Component[] selectionComponents)
        {
            return GenerateViewpoint(uidoc, selectedElementIds: null, selectionComponents);
        }

        private static VisualizationInfo GenerateViewpoint(
            UIDocument uidoc,
            ICollection<ElementId> selectedElementIds,
            Component[] selectionComponents)
        {
            if (uidoc?.Document == null)
                return BuildSelectionOnlyViewpoint(selectionComponents);

            Document doc = uidoc.Document;
            ElementId previousViewId = null;
            bool switchedTo3dForViewpoint = false;
            try
            {
                var v = new VisualizationInfo();
                previousViewId = uidoc.ActiveView?.Id;

                // Камера: при сбое всё равно сохраняем Selection (хост + связи),
                // иначе Confirm уже добавил снимок без VisInfo → ViewpointNull при открытии.
                bool hasCamera = TryCaptureCamera(uidoc, doc, v, ref switchedTo3dForViewpoint);

                string versionName = doc.Application.VersionName;
                v.Components = new Components { Visibility = new ComponentVisibility() };

                if (hasCamera && uidoc.ActiveView != null)
                {
                    try
                    {
                        ApplyVisibilityComponents(doc, uidoc.ActiveView, versionName, v.Components);
                    }
                    catch
                    {
                        // Visibility не обязательна для Selection
                    }
                }

                ApplySelectionComponents(doc, versionName, selectedElementIds, selectionComponents, v.Components);

                RestorePreviousView(uidoc, doc, switchedTo3dForViewpoint, previousViewId);
                return v;
            }
            catch (Exception ex)
            {
                RestorePreviousView(uidoc, doc, switchedTo3dForViewpoint, previousViewId);
                RevitExceptionUi.Show(ex, "Error generating viewpoint");
                // Selection не теряем даже при ошибке камеры/видимости.
                return BuildSelectionOnlyViewpoint(selectionComponents);
            }
        }

        /// <summary>
        /// VisInfo только с Selection — чтобы элементы связей не пропадали при сбое камеры.
        /// </summary>
        public static VisualizationInfo BuildSelectionOnlyViewpoint(Component[] selectionComponents)
        {
            return new VisualizationInfo
            {
                Components = new Components
                {
                    Selection = (selectionComponents ?? Array.Empty<Component>())
                        .Where(c => c != null)
                        .ToArray()
                }
            };
        }

        private static bool TryCaptureCamera(
            UIDocument uidoc,
            Document doc,
            VisualizationInfo v,
            ref bool switchedTo3dForViewpoint)
        {
            XYZ topLeft;
            XYZ bottomRight;

            if (!TryGetZoomCorners(uidoc, out topLeft, out bottomRight))
            {
                try
                {
                    View3D temp3d = EnsureUsable3DView(doc);
                    if (temp3d == null)
                        return false;

                    uidoc.ActiveView = temp3d;
                    try { uidoc.RefreshActiveView(); } catch { /* не во всех версиях Revit */ }

                    if (!TryGetZoomCorners(uidoc, out topLeft, out bottomRight))
                        return false;

                    switchedTo3dForViewpoint = true;
                }
                catch
                {
                    return false;
                }
            }

            if (uidoc.ActiveView.ViewType != ViewType.ThreeD)
            {
                View activeView = uidoc.ActiveView;
                v.SheetCamera = new SheetCamera
                {
                    SheetID = activeView.Id.GetValue(),
                    SheetName = activeView.Name,
                    TopLeft = SheetCameraZoom.ToBcfPoint(doc, topLeft),
                    BottomRight = SheetCameraZoom.ToBcfPoint(doc, bottomRight),
                    ViewKind = activeView.ViewType.ToString()
                };
                TryApplyPlanElevation(activeView, v.SheetCamera);

                ModelViewClipping.TryApplyInteropCamera(
                  doc,
                  activeView,
                  topLeft,
                  bottomRight,
                  v);
            }
            else
            {
                BuildCamera(uidoc, v, topLeft, bottomRight, doc);
                var view3D = uidoc.ActiveView as View3D;
                ClippingPlane[] planes = SectionBoxClipping.TryFromView3D(doc, view3D);
                if (planes != null)
                    v.ClippingPlanes = planes;
            }

            return true;
        }

        /// <summary>
        /// Порог числа исключений видимости: выше него не перебираем/не сериализуем десятки тысяч элементов,
        /// чтобы не подвешивать Revit и не раздувать .bcfv.
        /// </summary>
        private const int MaxVisibilityExceptions = 500;

        private static void ApplyVisibilityComponents(
            Document doc,
            View activeView,
            string versionName,
            Components components)
        {
            components.Visibility = new ComponentVisibility
            {
                DefaultVisibility = true,
                DefaultVisibilitySpecified = true
            };

            if (doc == null || activeView == null)
                return;

            // 1) Ищем скрытые элементы хоста с ранним выходом по порогу (без чтения ElementType/имён).
            var hiddenIds = new List<ElementId>();
            bool hiddenExceedsLimit = false;
            var allModelElems = new FilteredElementCollector(doc)
                .WhereElementIsNotElementType()
                .WhereElementIsViewIndependent();

            foreach (Element elem in allModelElems)
            {
                if (!IsModelElementEligible(elem))
                    continue;

                bool hidden = false;
                try
                {
                    hidden = elem.IsHidden(activeView)
                        || !activeView.IsElementVisibleInTemporaryViewMode(
                            TemporaryViewMode.TemporaryHideIsolate,
                            elem.Id);
                }
                catch
                {
                    hidden = false;
                }

                if (!hidden)
                    continue;

                hiddenIds.Add(elem.Id);
                if (hiddenIds.Count > MaxVisibilityExceptions)
                {
                    hiddenExceedsLimit = true;
                    break;
                }
            }

            if (!hiddenExceedsLimit)
            {
                if (hiddenIds.Count > 0)
                {
                    components.Visibility.Exceptions = hiddenIds
                        .Select(x => ToComponent(doc, x, versionName))
                        .ToArray();
                }
                return;
            }

            // 2) Скрытых > порога (например, изолирована малая часть модели): пробуем записать видимые.
            var visibleIds = new List<ElementId>();
            var viewElems = new FilteredElementCollector(doc, activeView.Id)
                .WhereElementIsNotElementType()
                .WhereElementIsViewIndependent();

            foreach (Element elem in viewElems)
            {
                if (!IsModelElementEligible(elem))
                    continue;

                visibleIds.Add(elem.Id);
                if (visibleIds.Count > MaxVisibilityExceptions)
                    return; // Слишком много и скрытых, и видимых — оставляем DefaultVisibility=true без исключений.
            }

            components.Visibility.DefaultVisibility = false;
            components.Visibility.DefaultVisibilitySpecified = true;
            components.Visibility.Exceptions = visibleIds
                .Select(x => ToComponent(doc, x, versionName))
                .ToArray();
        }

        private static void ApplySelectionComponents(
            Document doc,
            string versionName,
            ICollection<ElementId> selectedElementIds,
            Component[] selectionComponents,
            Components components)
        {
            if (selectionComponents != null)
            {
                components.Selection = selectionComponents
                    .Where(c => c != null)
                    .ToArray();
                return;
            }

            var selectedElems = (selectedElementIds ?? new List<ElementId>())
                .Where(id => doc != null && doc.GetElement(id) != null)
                .ToList();
            components.Selection = selectedElems
                .Select(x => ToComponent(doc, x, versionName))
                .ToArray();
        }

        private static void RestorePreviousView(
            UIDocument uidoc,
            Document doc,
            bool switchedTo3dForViewpoint,
            ElementId previousViewId)
        {
            if (!switchedTo3dForViewpoint || previousViewId == null || uidoc == null || doc == null)
                return;

            try
            {
                var prev = doc.GetElement(previousViewId) as View;
                if (prev != null)
                    uidoc.ActiveView = prev;
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>
        /// Пытается извлечь top-left и bottom-right углы прямоугольника зума из активного интерфейса.
        /// Для schedule/specifications Revit иногда не возвращает UIView/zoom-corners, поэтому возвращается false.
        /// </summary>
        private static bool TryGetZoomCorners(UIDocument uidoc, out XYZ topLeft, out XYZ bottomRight)
        {
            topLeft = null;
            bottomRight = null;

            if (uidoc?.ActiveView == null)
                return false;

            var openViews = uidoc.GetOpenUIViews();
            if (openViews == null || !openViews.Any())
                return false;

            ElementId activeId = uidoc.ActiveView.Id;
            UIView uiView = openViews.FirstOrDefault(v => v != null && v.ViewId == activeId)
              ?? openViews.FirstOrDefault();
            if (uiView == null)
                return false;

            var corners = uiView.GetZoomCorners();
            if (corners == null || corners.Count < 2)
                return false;

            topLeft = corners[0];
            bottomRight = corners[1];
            return topLeft != null && bottomRight != null;
        }

        /// <summary>
        /// Находит ортогональный 3D-вид или создаёт изометрический.
        /// Виды «Камера» (perspective) не используем: в них нельзя задать ортопроекцию.
        /// </summary>
        private static View3D EnsureUsable3DView(Document doc)
        {
            if (doc == null)
                return null;

            try
            {
                var existing = new FilteredElementCollector(doc)
                    .OfClass(typeof(View3D))
                    .Cast<View3D>()
                    .Where(x => !x.IsTemplate && !x.IsPerspective)
                    .OrderBy(x => string.Equals(x.Name, "{3D}", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .FirstOrDefault();
                if (existing != null)
                    return existing;

                ViewFamilyType familyType = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewFamilyType))
                    .Cast<ViewFamilyType>()
                    .FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional);

                if (familyType == null)
                    return null;

                View3D created = null;
                using (var trans = new Transaction(doc, "Create temporary 3D view"))
                {
                    if (trans.Start() == TransactionStatus.Started)
                    {
                        created = View3D.CreateIsometric(doc, familyType.Id);
                        if (created != null)
                            created.Name = GetUniqueTemporaryViewName(doc, "3D - BCFier temp");

                        trans.Commit();
                    }
                }

                return created;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Генерирует имя временного вида, чтобы избежать конфликта имен в проекте.
        /// </summary>
        private static string GetUniqueTemporaryViewName(Document doc, string baseName)
        {
            if (doc == null || string.IsNullOrWhiteSpace(baseName))
                return "3D - BCFier temp";

            var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var view in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
                occupied.Add(view?.Name);

            if (!occupied.Contains(baseName))
                return baseName;

            int suffix = 2;
            while (occupied.Contains(baseName + " (" + suffix + ")"))
                suffix++;

            return baseName + " (" + suffix + ")";
        }

        /// <summary>Максимум элементов в раскрывающемся списке «Элементы вида».</summary>
        public const int MaxCandidateComponents = 100;

        /// <summary>
        /// Собирает кандидатов вида, попадающих в видимую область скриншота (GetZoomCorners).
        /// При превышении лимита возвращает пустой массив и exceedsLimit = true.
        /// </summary>
        public static Component[] BuildCandidateComponents(
            UIDocument uidoc,
            out Dictionary<string, string> familyNames,
            out Dictionary<string, string> typeNames,
            out bool exceedsLimit)
        {
            Document doc = uidoc.Document;
            View view = uidoc.ActiveView;
            string versionName = doc.Application.VersionName;
            familyNames = new Dictionary<string, string>();
            typeNames = new Dictionary<string, string>();
            exceedsLimit = false;
            var components = new List<Component>();

            UIView uiView = GetActiveUiView(uidoc);
            if (uiView == null)
                return Array.Empty<Component>();

            IList<XYZ> zoomCorners = uiView.GetZoomCorners();
            if (zoomCorners == null || zoomCorners.Count < 2)
                return Array.Empty<Component>();

            TryGetZoomUvBounds(view, zoomCorners[0], zoomCorners[1],
                out double zoomUMin, out double zoomUMax, out double zoomVMin, out double zoomVMax);

            XYZ right = view.RightDirection;
            XYZ up = view.UpDirection;
            XYZ origin = zoomCorners[0];

            foreach (Element element in new FilteredElementCollector(doc, view.Id)
                .WhereElementIsNotElementType()
                .WhereElementIsViewIndependent())
            {
                if (!IsSelectableViewpointElement(element))
                    continue;

                if (!IntersectsVisibleScreenshotRegion(
                        element, view, origin, right, up, zoomUMin, zoomUMax, zoomVMin, zoomVMax))
                    continue;

                Component component = ToComponent(doc, element.Id, versionName);
                GetElementDisplayNames(element, out string familyName, out string typeName);

                components.Add(component);
                familyNames[component.AuthoringToolId] = familyName;
                typeNames[component.AuthoringToolId] = typeName;

                // Ранний выход: полный список не нужен, достаточно знать о переполнении.
                if (components.Count > MaxCandidateComponents)
                {
                    exceedsLimit = true;
                    familyNames.Clear();
                    typeNames.Clear();
                    return Array.Empty<Component>();
                }
            }

            return components.ToArray();
        }

        /// <summary>
        /// Считает UV-границы прямоугольника зума в плоскости вида.
        /// </summary>
        private static void TryGetZoomUvBounds(
            View view,
            XYZ corner0,
            XYZ corner1,
            out double uMin,
            out double uMax,
            out double vMin,
            out double vMax)
        {
            XYZ right = view.RightDirection;
            XYZ up = view.UpDirection;
            double u0 = 0;
            double v0 = 0;
            XYZ delta = corner1 - corner0;
            double u1 = delta.DotProduct(right);
            double v1 = delta.DotProduct(up);
            uMin = Math.Min(u0, u1);
            uMax = Math.Max(u0, u1);
            vMin = Math.Min(v0, v1);
            vMax = Math.Max(v0, v1);
        }

        /// <summary>
        /// Проверяет, пересекается ли проекция bbox элемента с видимой областью скриншота.
        /// </summary>
        private static bool IntersectsVisibleScreenshotRegion(
            Element element,
            View view,
            XYZ origin,
            XYZ right,
            XYZ up,
            double zoomUMin,
            double zoomUMax,
            double zoomVMin,
            double zoomVMax)
        {
            BoundingBoxXYZ bb = element.get_BoundingBox(view) ?? element.get_BoundingBox(null);
            if (bb == null)
                return false;

            XYZ min = bb.Min;
            XYZ max = bb.Max;
            // Transform bbox, если у элемента задан локальный Transform.
            Transform transform = bb.Transform;
            bool hasTransform = transform != null && !transform.IsIdentity;

            double elemUMin = double.MaxValue;
            double elemUMax = double.MinValue;
            double elemVMin = double.MaxValue;
            double elemVMax = double.MinValue;

            for (int i = 0; i < 8; i++)
            {
                XYZ corner = new XYZ(
                    (i & 1) == 0 ? min.X : max.X,
                    (i & 2) == 0 ? min.Y : max.Y,
                    (i & 4) == 0 ? min.Z : max.Z);
                if (hasTransform)
                    corner = transform.OfPoint(corner);

                XYZ relative = corner - origin;
                double u = relative.DotProduct(right);
                double v = relative.DotProduct(up);
                if (u < elemUMin) elemUMin = u;
                if (u > elemUMax) elemUMax = u;
                if (v < elemVMin) elemVMin = v;
                if (v > elemVMax) elemVMax = v;
            }

            return elemUMin <= zoomUMax && elemUMax >= zoomUMin
                && elemVMin <= zoomVMax && elemVMax >= zoomVMin;
        }

        public static ICollection<ElementId> ParseSelectedIds(Document doc, Component[] selected)
        {
            if (selected == null || selected.Length == 0)
                return new List<ElementId>();

            var ids = new List<ElementId>();
            foreach (var component in selected)
            {
                if (string.IsNullOrWhiteSpace(component?.AuthoringToolId))
                    continue;

                if (!int.TryParse(component.AuthoringToolId, out int intId))
                    continue;

                ElementId elementId = RevitIdHelper.FromInt(intId);
                // Не гоняем IsSelectableViewpointElement повторно: элементы уже прошли
                // фильтр в dual-list / pick; иначе при сбое имён Selection обнуляется.
                if (doc.GetElement(elementId) != null)
                    ids.Add(elementId);
            }

            return ids;
        }

        /// <summary>
        /// Разбирает Reference (хост или LinkedElement) как SP_GetLinkedElementID.
        /// </summary>
        public static bool TryGetElementFromReference(
            Document hostDoc,
            Reference reference,
            out Element element,
            out Document elementDoc,
            out ElementId linkInstanceId)
        {
            element = null;
            elementDoc = null;
            linkInstanceId = ElementId.InvalidElementId;

            if (hostDoc == null || reference == null)
                return false;

            try
            {
                ElementId linkedId = reference.LinkedElementId;
                if (linkedId != null && linkedId != ElementId.InvalidElementId)
                {
                    Element linkInstanceElem = hostDoc.GetElement(reference.ElementId);
                    var linkInstance = linkInstanceElem as RevitLinkInstance;
                    if (linkInstance == null)
                        return false;

                    Document linkDoc = linkInstance.GetLinkDocument();
                    if (linkDoc == null)
                        return false;

                    Element linkedElem = linkDoc.GetElement(linkedId);
                    if (linkedElem == null)
                        return false;

                    element = linkedElem;
                    elementDoc = linkDoc;
                    linkInstanceId = linkInstance.Id;
                    return true;
                }

                // PointOnElement: сначала по Reference, иначе по ElementId (надёжнее на части версий Revit).
                Element hostElement = null;
                try
                {
                    hostElement = hostDoc.GetElement(reference);
                }
                catch
                {
                    hostElement = null;
                }

                if (hostElement == null)
                    hostElement = hostDoc.GetElement(reference.ElementId);

                if (hostElement == null || hostElement is RevitLinkInstance)
                    return false;

                element = hostElement;
                elementDoc = hostDoc;
                linkInstanceId = ElementId.InvalidElementId;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Формирует BCF-компонент из элемента модели со ссылкой на Revit Id.
        /// </summary>
        public static Component ToComponent(Document doc, ElementId id, string versionName)
        {
            return ToComponent(doc, id, versionName, linkInstanceId: 0);
        }

        /// <summary>
        /// Формирует BCF-компонент; для связи linkInstanceId — Id RevitLinkInstance в хосте.
        /// </summary>
        public static Component ToComponent(
            Document doc,
            ElementId id,
            string versionName,
            int linkInstanceId)
        {
            int intId = id.GetValue();
            string ifcGuid = null;
            try
            {
                ifcGuid = IfcGuid.ToIfcGuid(ExportUtils.GetExportId(doc, id));
            }
            catch
            {
                // IfcGuid не обязателен для связи по Id
            }

            return new Component
            {
                OriginatingSystem = versionName,
                IfcGuid = ifcGuid,
                AuthoringToolId = intId.ToString(),
                HasModelLink = true,
                LinkedElementId = intId,
                LinkedInstanceId = linkInstanceId > 0 ? linkInstanceId : 0
            };
        }

        /// <summary>
        /// UIView активного вида (не первый из открытых — иначе zoom кандидатов «прыгает»).
        /// </summary>
        public static UIView GetActiveUiView(UIDocument uidoc)
        {
            if (uidoc?.ActiveView == null)
                return null;

            IList<UIView> openViews = uidoc.GetOpenUIViews();
            if (openViews == null || openViews.Count == 0)
                return null;

            ElementId activeId = uidoc.ActiveView.Id;
            return openViews.FirstOrDefault(v => v != null && v.ViewId == activeId)
                ?? openViews.FirstOrDefault();
        }

        /// <summary>
        /// Элемент модели, пригодный для viewpoint / GUID-скана:
        /// без связей, импортов, групп, осей, уровней и view-specific.
        /// </summary>
        public static bool IsModelElementEligible(Element element)
        {
            try
            {
                if (element == null || element.ViewSpecific)
                    return false;

                if (element is RevitLinkInstance || element is ImportInstance || element is Group)
                    return false;

                Category category = element.Category;
                if (category == null || category.CategoryType != CategoryType.Model)
                    return false;

                int categoryId = category.Id.GetValue();
                if (categoryId == (int)BuiltInCategory.OST_Levels
                    || categoryId == (int)BuiltInCategory.OST_Grids
                    || categoryId == (int)BuiltInCategory.OST_CLines
                    || categoryId == (int)BuiltInCategory.OST_ReferenceLines
                    || categoryId == (int)BuiltInCategory.OST_Cameras
                    || categoryId == (int)BuiltInCategory.OST_Views
                    || categoryId == (int)BuiltInCategory.OST_RvtLinks)
                {
                    return false;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Элемент можно выбрать в UI viewpoint: модель + семейство и тип.
        /// </summary>
        public static bool IsSelectableViewpointElement(Element element)
        {
            return IsModelElementEligible(element) && HasUiComponentNames(element);
        }

        /// <summary>
        /// Критерий UI «Элементы вида»: у элемента заданы семейство и тип.
        /// Связи (RevitLinkInstance) и прочие объекты без семейства/типа отсекаются.
        /// </summary>
        public static bool HasUiComponentNames(Element element)
        {
            if (element == null)
                return false;

            GetElementDisplayNames(element, out string familyName, out string typeName);
            return !string.IsNullOrWhiteSpace(familyName) && !string.IsNullOrWhiteSpace(typeName);
        }

        /// <summary>
        /// Возвращает имена семейства и типа элемента для отображения в списке.
        /// </summary>
        public static void GetElementDisplayNames(Element element, out string familyName, out string typeName)
        {
            familyName = string.Empty;
            typeName = string.Empty;
            if (element == null)
                return;

            try
            {
                Element typeElement = element.Document?.GetElement(element.GetTypeId());
                familyName = (typeElement as ElementType)?.FamilyName ?? string.Empty;
                typeName = typeElement?.Name ?? string.Empty;
                if (element is FamilyInstance familyInstance)
                {
                    familyName = familyInstance.Symbol?.Family?.Name ?? familyName;
                    typeName = familyInstance.Symbol?.Name ?? typeName;
                }
            }
            catch
            {
                // Имена нужны только для UI, отсутствие не блокирует связь
            }
        }

        /// <summary>
        /// Записывает ортогональную камеру BCF. Перспективный вид Revit («Камера»)
        /// приводится к ортопроекции с тем же направлением взгляда.
        /// </summary>
        private static void BuildCamera(UIDocument uidoc, VisualizationInfo v, XYZ topLeft, XYZ bottomRight, Document doc)
        {
            try
            {
                var view3D = uidoc?.ActiveView as View3D;
                if (view3D == null || v == null)
                    return;

                if (!TryGetViewCenterAndScale(view3D, topLeft, bottomRight, out XYZ viewCenter, out double zoomValue))
                    return;

                ViewOrientation3D t = RevitUtils.ConvertBasePoint(
                    doc,
                    viewCenter,
                    view3D.ViewDirection,
                    view3D.UpDirection,
                    false);
                if (t == null)
                    return;

                XYZ c = t.EyePosition;
                XYZ vi = t.ForwardDirection;
                XYZ up = t.UpDirection;

                v.OrthogonalCamera = new OrthogonalCamera
                {
                    CameraViewPoint = { X = c.X.ToMeters(), Y = c.Y.ToMeters(), Z = c.Z.ToMeters() },
                    CameraUpVector = { X = up.X, Y = up.Y, Z = up.Z },
                    CameraDirection = { X = vi.X * -1, Y = vi.Y * -1, Z = vi.Z * -1 },
                    ViewToWorldScale = zoomValue,
                    AspectRatio = ResolveAspectRatio(view3D, topLeft, bottomRight),
                    AspectRatioSpecified = true
                };
                v.PerspectiveCamera = null;
            }
            catch
            {
                // Камера viewpoint не должна ронять создание замечания
            }
        }

        private static double ResolveAspectRatio(View view, XYZ topLeft, XYZ bottomRight)
        {
            if (view != null && topLeft != null && bottomRight != null)
            {
                XYZ diag = topLeft.Subtract(bottomRight);
                double height = Math.Abs(diag.DotProduct(view.UpDirection));
                double width = Math.Abs(diag.DotProduct(view.RightDirection));
                if (height > 1e-6 && width > 1e-6)
                    return width / height;
            }

            return 1.0;
        }

        /// <summary>
        /// Центр и масштаб ортогональной камеры: зум экрана, иначе CropBox, иначе Origin.
        /// </summary>
        private static bool TryGetViewCenterAndScale(
            View3D view3D,
            XYZ topLeft,
            XYZ bottomRight,
            out XYZ viewCenter,
            out double zoomMeters)
        {
            viewCenter = null;
            zoomMeters = 1;
            if (view3D == null)
                return false;

            try
            {
                if (TryGetScaleFromZoomCorners(view3D, topLeft, bottomRight, out viewCenter, out zoomMeters))
                    return true;

                if (TryGetScaleFromCropBox(view3D, out viewCenter, out zoomMeters))
                    return true;

                viewCenter = view3D.Origin;
                zoomMeters = 10;
                return viewCenter != null;
            }
            catch
            {
                viewCenter = null;
                zoomMeters = 1;
                return false;
            }
        }

        /// <summary>
        /// Масштаб по углам текущего зума UIView.
        /// </summary>
        private static bool TryGetScaleFromZoomCorners(
            View3D view3D,
            XYZ topLeft,
            XYZ bottomRight,
            out XYZ viewCenter,
            out double zoomMeters)
        {
            viewCenter = null;
            zoomMeters = 1;
            if (view3D == null || topLeft == null || bottomRight == null)
                return false;

            double distance = topLeft.DistanceTo(bottomRight);
            if (distance < 1e-6)
                return false;

            viewCenter = new XYZ(
                (topLeft.X + bottomRight.X) / 2,
                (topLeft.Y + bottomRight.Y) / 2,
                (topLeft.Z + bottomRight.Z) / 2);

            XYZ diagVector = topLeft.Subtract(bottomRight);
            zoomMeters = (distance / 2) * Math.Sin(diagVector.AngleTo(view3D.RightDirection)).ToMeters();
            return zoomMeters > 1e-6 && !double.IsNaN(zoomMeters);
        }

        /// <summary>
        /// Масштаб по CropBox: для перспективной «Камеры» это высота кадра в плоскости вида.
        /// </summary>
        private static bool TryGetScaleFromCropBox(View3D view3D, out XYZ viewCenter, out double zoomMeters)
        {
            viewCenter = null;
            zoomMeters = 1;
            if (view3D == null)
                return false;

            BoundingBoxXYZ crop = view3D.CropBox;
            if (crop == null)
                return false;

            Transform transform = crop.Transform ?? Transform.Identity;
            XYZ min = crop.Min;
            XYZ max = crop.Max;
            viewCenter = transform.OfPoint((min + max) * 0.5);

            // Как у зума UIView: ViewToWorldScale = половина высоты кадра.
            double height = Math.Abs(max.Y - min.Y);
            if (height < 1e-6)
                height = Math.Abs(max.X - min.X);

            zoomMeters = (height * 0.5).ToMeters();
            return viewCenter != null && zoomMeters > 1e-6 && !double.IsNaN(zoomMeters);
        }

        /// <summary>
        /// Пишет отметку плана в SheetCamera в метрах для открытия в другой модели.
        /// Сначала GenLevel, иначе плоскость сечения ViewRange.
        /// </summary>
        private static void TryApplyPlanElevation(View view, SheetCamera sheetCamera)
        {
            if (view == null || sheetCamera == null)
                return;

            if (!(view is ViewPlan viewPlan))
                return;

            Level level = viewPlan.GenLevel;
            if (level != null)
            {
                sheetCamera.Elevation = level.Elevation.ToMeters();
                sheetCamera.ElevationSpecified = true;
                return;
            }

            try
            {
                PlanViewRange range = viewPlan.GetViewRange();
                ElementId cutLevelId = range.GetLevelId(PlanViewPlane.CutPlane);
                if (cutLevelId == null || cutLevelId == ElementId.InvalidElementId
                    || cutLevelId == PlanViewRange.Unlimited
                    || cutLevelId == PlanViewRange.LevelAbove
                    || cutLevelId == PlanViewRange.LevelBelow)
                    return;

                Level cutLevel = view.Document?.GetElement(cutLevelId) as Level;
                if (cutLevel == null)
                    return;

                double offset = range.GetOffset(PlanViewPlane.CutPlane);
                sheetCamera.Elevation = (cutLevel.Elevation + offset).ToMeters();
                sheetCamera.ElevationSpecified = true;
            }
            catch
            {
                // ViewRange недоступен — Elevation не пишем
            }
        }
    }
}
