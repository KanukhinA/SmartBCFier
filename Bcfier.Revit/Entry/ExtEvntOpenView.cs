using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.Revit.Data;
using Bcfier.Revit.Host;

namespace Bcfier.Revit.Entry
{
  /// <summary>
  /// Obfuscation Ignore for External Interface
  /// </summary>
  public class ExtEvntOpenView : IExternalEventHandler
  {
    public VisualizationInfo v;
    public bool ApplyVisibilityIsolation { get; set; }
    public ViewpointOpenMode OpenMode { get; set; } = ViewpointOpenMode.Associated;

    /// <summary>
    /// External Event Implementation
    /// </summary>
    /// <param name="app"></param>
    public void Execute(UIApplication app)
    {
      bool applyVisibilityIsolation = ApplyVisibilityIsolation;
      ViewpointOpenMode openMode = OpenMode;
      ApplyVisibilityIsolation = false;
      OpenMode = ViewpointOpenMode.Associated;
      VisualizationInfo viewpoint = v;

      try
      {
        if (app == null)
          return;

        UIDocument uidoc = app.ActiveUIDocument;
        if (uidoc?.Document == null)
          return;

        Document doc = uidoc.Document;

        // Нет VisInfo (повреждённый/неполный BCF) — не падаем на v.OrthogonalCamera.
        if (viewpoint == null)
        {
          RevitExceptionUi.Show(
            Loc.Get("ViewpointNull"),
            Loc.Error);
          return;
        }

        // Solibri и др. часто пишут PerspectiveCamera: приводим к OrthogonalCamera,
        // чтобы Revit открыл изометрию, а не создавал вид «Камера».
        EnsureOrthogonalCameraFromPerspective(viewpoint);

        bool hasSheetCamera = viewpoint.SheetCamera != null;
        bool sheetViewFound = hasSheetCamera
          && TryFindSheetView(doc, viewpoint.SheetCamera, out _);
        string viewKind = viewpoint.SheetCamera?.ViewKind;
        bool hasElevation = viewpoint.SheetCamera != null && viewpoint.SheetCamera.ElevationSpecified;
        // Эвристика только для старых BCF с SheetCamera без ViewKind.
        // Чистый 3D-viewpoint (нет SheetCamera) часто имеет ClippingPlanes от рамки 3D —
        // Infer давал Section/FloorPlan и открывал временный разрез/план вместо 3D.
        if (string.IsNullOrWhiteSpace(viewKind) && hasSheetCamera)
          viewKind = InferViewKindFromCamera(viewpoint);
        if (!hasElevation && ViewpointOpenStrategy.IsPlanViewKind(viewKind))
          hasElevation = BcfAssociatedViewHelper.TryResolvePlanElevationMeters(doc, viewpoint, out _);

        ViewpointOpenAction openAction = ViewpointOpenStrategy.Resolve(
          openMode,
          hasSheetCamera,
          sheetViewFound,
          viewpoint.OrthogonalCamera != null,
          viewpoint.PerspectiveCamera != null,
          viewKind,
          hasElevation,
          viewpoint.ClippingPlanes != null && viewpoint.ClippingPlanes.Length > 0);

        if (openAction == ViewpointOpenAction.None
            && viewpoint.OrthogonalCamera == null
            && viewpoint.PerspectiveCamera == null
            && !hasSheetCamera)
        {
          // VisInfo есть (Selection со связями), но камера не снялась при создании вида.
          RevitExceptionUi.Show(Loc.Get("ViewpointNoCamera"), Loc.Warning);
          return;
        }

        if (openAction == ViewpointOpenAction.NotifySheetViewMissing)
        {
          string viewName = string.IsNullOrWhiteSpace(viewpoint.SheetCamera?.SheetName)
            ? viewpoint.SheetCamera?.SheetID.ToString() ?? string.Empty
            : viewpoint.SheetCamera.SheetName;
          RevitExceptionUi.Show(
            Loc.Format("SheetViewNotInModelMessage", viewName),
            Loc.Get("SheetViewNotInModelTitle"));
          return;
        }

        if (openAction == ViewpointOpenAction.PickPlanByElevation)
        {
          PlanOpenOutcome planOutcome = BcfAssociatedViewHelper.TryOpenPlanByElevation(
            uidoc, doc, viewpoint);
          if (planOutcome != PlanOpenOutcome.RequestOpen3D)
            return;
          openAction = ViewpointOpenAction.OpenOrthogonal3D;
        }

        if (openAction == ViewpointOpenAction.CreateTemporarySection)
        {
          BcfAssociatedViewHelper.TryCreateTemporarySection(uidoc, doc, viewpoint);
          return;
        }

        // Один общий 3D-вид пользователя; uniqueView оставляем для отладки.
        bool uniqueView = false;

        // Section box: сначала ClippingPlanes из BCF.
        BoundingBoxXYZ resolvedSectionBox = SectionBoxClipping.TryToSectionBox(doc, viewpoint.ClippingPlanes);

        // Элементы нужны для изоляции и/или для «Границы 3D», если плоскостей обрезки в BCF нет.
        bool needElementResolve = applyVisibilityIsolation || resolvedSectionBox == null;
        List<Component> unresolvedComponents = null;
        Dictionary<Component, ElementId> resolvedComponents = needElementResolve
          ? ResolveComponents(doc, viewpoint.Components, out unresolvedComponents)
          : new Dictionary<Component, ElementId>();
        List<ElementId> elementsToSelect = needElementResolve
          ? GetResolvedIds(viewpoint.Components?.Selection, resolvedComponents)
          : new List<ElementId>();
        List<ElementId> visibilityExceptions = needElementResolve
          ? GetResolvedIds(viewpoint.Components?.Visibility?.Exceptions, resolvedComponents)
          : new List<ElementId>();
        List<ElementId> sectionBoxTargets = needElementResolve
          ? (elementsToSelect.Any()
            ? elementsToSelect
            : viewpoint.Components?.Visibility?.DefaultVisibility == false
              ? visibilityExceptions
              : new List<ElementId>())
          : new List<ElementId>();

        // Нет ClippingPlanes → строим «Границу 3D» по bbox найденных элементов
        // (и для обычного «3D», и для «3D с изоляцией»).
        bool sectionBoxFromClippingPlanes = resolvedSectionBox != null;
        if (resolvedSectionBox == null)
          resolvedSectionBox = BuildElementsBoundingBox(doc, sectionBoxTargets);

        XYZ cameraViewPoint = null;
        XYZ cameraDirection = null;
        XYZ cameraUpVector = null;
        bool cameraViewOpened = false;
        View3D openedView3D = null;

        // Сначала исходный 2D/лист в этой модели (dual-write: Ortho тоже может быть).
        if (openAction == ViewpointOpenAction.OpenSheetView
            && TryOpenSheetView(uidoc, doc, viewpoint))
        {
          cameraViewOpened = true;
        }
        // IS ORTHOGONAL (приоритетнее perspective)
        else if (viewpoint.OrthogonalCamera != null)
        {
          ViewOrientation3D orthoOrient = null;
          if (TryGetCameraVectors(
            viewpoint.OrthogonalCamera.CameraViewPoint,
            viewpoint.OrthogonalCamera.CameraDirection,
            viewpoint.OrthogonalCamera.CameraUpVector,
            out cameraViewPoint,
            out cameraDirection,
            out cameraUpVector))
          {
            orthoOrient = RevitUtils.ConvertBasePoint(doc, cameraViewPoint, cameraDirection, cameraUpVector, true);
          }

          if (orthoOrient != null)
          {
            cameraViewOpened = true;
            var zoom = viewpoint.OrthogonalCamera.ViewToWorldScale.ToFeet();

            // Если ClippingPlanes из BCF не пересекают кадр камеры (например, застрявший SectionBox из MCP),
            // отбрасываем чужой SectionBox, чтобы не отрезать модель в точке взгляда камеры.
            if (sectionBoxFromClippingPlanes
                && resolvedSectionBox != null
                && !IsSectionBoxInCameraFrame(resolvedSectionBox, orthoOrient, viewpoint.OrthogonalCamera, zoom))
            {
              resolvedSectionBox = BuildElementsBoundingBox(doc, sectionBoxTargets);
            }

            View3D orthoView = null;
            using (var trans = new Transaction(uidoc.Document))
            {
              if (trans.Start("Open orthogonal view") == TransactionStatus.Started)
              {
                orthoView = GetOrCreateWorking3DView(uidoc, doc, uniqueView);
                if (orthoView == null)
                {
                  trans.RollBack();
                }
                else
                {
                  orthoView.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
                  orthoView.SetOrientation(orthoOrient);
                  ApplySectionBox(orthoView, resolvedSectionBox);
                  trans.Commit();
                }
              }
            }

            if (orthoView != null)
            {
              openedView3D = orthoView;
              if (uidoc.ActiveView == null || uidoc.ActiveView.Id != orthoView.Id)
                uidoc.ActiveView = orthoView;
              try { uidoc.RefreshActiveView(); } catch { /* не во всех версиях Revit */ }

              // Снимок: зум по ViewToWorldScale. Section box только подрезает модель;
              // зум к её габариту отдаляет кадр относительно screenshot.
              // Запасной ZoomToBoundingBox — если масштаба камеры нет (типичный Solibri).
              if (!TryZoomOrthogonalCamera(
                    uidoc,
                    orthoView,
                    orthoOrient,
                    viewpoint.OrthogonalCamera,
                    zoom)
                  && resolvedSectionBox != null)
              {
                ZoomToBoundingBox(uidoc, orthoView, resolvedSectionBox);
              }

              if (applyVisibilityIsolation
                  && sectionBoxTargets.Count > 0
                  && sectionBoxTargets.Count <= 300)
                uidoc.ShowElements(sectionBoxTargets);
            }
          }
          else if (TryOpenFallback3DView(
            uidoc,
            doc,
            uniqueView,
            viewpoint,
            resolvedSectionBox,
            sectionBoxTargets,
            out openedView3D))
          {
            // OrthogonalCamera задана, но координаты неполные — остаёмся в ортогональном 3D.
            cameraViewOpened = true;
          }
        }
        // Камера не задана — открываем 3D и зумим к рамке / точке из BCF (элементы — только при изоляции)
        else if (TryOpenFallback3DView(
          uidoc,
          doc,
          uniqueView,
          viewpoint,
          resolvedSectionBox,
          sectionBoxTargets,
          out openedView3D))
        {
          cameraViewOpened = true;
        }
        else if (viewpoint.Components == null)
          return;

        if (!cameraViewOpened && viewpoint.Components == null)
          return;

        // Обычный «3D»: камера + обрезка, без временной изоляции Revit.
        if (!applyVisibilityIsolation)
        {
          try { uidoc.RefreshActiveView(); } catch { /* ignore */ }
          return;
        }

        // «3D с изоляцией»: обрезка уже применена выше + Temporary Hide/Isolate Revit.
        View isolationView = openedView3D ?? uidoc.ActiveView;
        ApplyTemporaryIsolation(uidoc, isolationView, viewpoint, elementsToSelect, visibilityExceptions);
        try { uidoc.RefreshActiveView(); } catch { /* ignore */ }

        // Один диалог после ориентации, изоляции и выделения
        if (unresolvedComponents != null && unresolvedComponents.Count > 0)
          ShowUnresolvedComponentsDialog(unresolvedComponents);
      }
      catch (Exception ex)
      {
        RevitExceptionUi.Show(ex);
      }
    }

    /// <summary>
    /// Временная изоляция/скрытие через инструменты Revit (внутри Transaction).
    /// </summary>
    private static void ApplyTemporaryIsolation(
      UIDocument uidoc,
      View view,
      VisualizationInfo viewpoint,
      IList<ElementId> elementsToSelect,
      IList<ElementId> visibilityExceptions)
    {
      if (uidoc == null || view == null)
        return;

      Document doc = uidoc.Document;
      List<ElementId> selection = (elementsToSelect ?? Array.Empty<ElementId>())
        .Where(id => id != null && id != ElementId.InvalidElementId)
        .Distinct()
        .ToList();
      List<ElementId> exceptions = (visibilityExceptions ?? Array.Empty<ElementId>())
        .Where(id => id != null && id != ElementId.InvalidElementId)
        .Distinct()
        .ToList();

      try
      {
        using (var trans = new Transaction(doc, "BCF temporary isolation"))
        {
          if (trans.Start() != TransactionStatus.Started)
            return;

          ComponentVisibility visibility = viewpoint?.Components?.Visibility;
          if (visibility != null && visibility.DefaultVisibilitySpecified)
          {
            if (visibility.DefaultVisibility)
            {
              // Default visible → временно скрыть Exceptions
              List<ElementId> elementsToHide = exceptions
                .Where(id => doc.GetElement(id)?.CanBeHidden(view) == true)
                .ToList();
              if (elementsToHide.Count > 0)
                view.HideElementsTemporary(elementsToHide);
            }
            else
            {
              // Default hidden → временно изолировать Exceptions ∪ Selection
              List<ElementId> elementsToShow = exceptions
                .Concat(selection)
                .Where(id => doc.GetElement(id)?.CanBeHidden(view) == true)
                .Distinct()
                .ToList();
              if (elementsToShow.Count > 0)
                view.IsolateElementsTemporary(elementsToShow);
            }
          }
          else if (selection.Count > 0)
          {
            // Нет явного Visibility → изолируем Selection
            List<ElementId> elementsToShow = selection
              .Where(id => doc.GetElement(id)?.CanBeHidden(view) == true)
              .ToList();
            if (elementsToShow.Count > 0)
              view.IsolateElementsTemporary(elementsToShow);
          }
          else if (exceptions.Count > 0)
          {
            // Только Exceptions без флага DefaultVisibility → считаем их целевыми
            List<ElementId> elementsToShow = exceptions
              .Where(id => doc.GetElement(id)?.CanBeHidden(view) == true)
              .ToList();
            if (elementsToShow.Count > 0)
              view.IsolateElementsTemporary(elementsToShow);
          }

          trans.Commit();
        }

        if (selection.Count > 0)
          uidoc.Selection.SetElementIds(selection);
      }
      catch (Exception ex)
      {
        RevitExceptionUi.Show(
          "Не удалось применить временную изоляцию Revit.\n" + ExceptionUi.Format(ex));
      }
    }

    /// <summary>
    /// Читает векторы камеры из BCF. Если up не указан — берём мировую ось Z вверх.
    /// </summary>
    private static bool TryGetCameraVectors(
      Bcfier.Bcf.Bcf2.Point cameraViewPoint,
      Direction cameraDirection,
      Direction cameraUpVector,
      out XYZ viewPoint,
      out XYZ direction,
      out XYZ upVector)
    {
      viewPoint = null;
      direction = null;
      upVector = null;

      if (cameraViewPoint == null)
        return false;

      BcfCoordinateMode coordinateMode = GetCoordinateModeFromSettings();

      // Direction обязателен; Up по умолчанию — Z вверх (Revit Z-up).
      direction = RevitUtils.MapBcfVectorToRevit(
        RevitUtils.GetBcfDirection(cameraDirection),
        coordinateMode);
      if (direction == null)
        return false;

      upVector = RevitUtils.MapBcfVectorToRevit(
        RevitUtils.GetBcfDirectionOrDefault(cameraUpVector, XYZ.BasisZ),
        coordinateMode);
      viewPoint = RevitUtils.MapBcfPointToRevit(
        RevitUtils.GetRevitXYZ(cameraViewPoint),
        coordinateMode);
      return viewPoint != null && upVector != null;
    }

    /// <summary>
    /// Читает пользовательский пресет осей для импорта BCF-камеры.
    /// </summary>
    private static BcfCoordinateMode GetCoordinateModeFromSettings()
    {
      string raw = Bcfier.Data.BcfCoordinateSettings.GetMode();
      switch (raw)
      {
        case "SourceYUp":
          return BcfCoordinateMode.SourceYUp;
        case "SourceXUp":
          return BcfCoordinateMode.SourceXUp;
        default:
          return BcfCoordinateMode.RevitZUp;
      }
    }

    /// <summary>
    /// Открывает лист с зумом, если в BCF заданы координаты SheetCamera и вид есть в документе.
    /// </summary>
    private static bool TryOpenSheetView(UIDocument uidoc, Document doc, VisualizationInfo viewpoint)
    {
      SheetCamera sheetCamera = viewpoint?.SheetCamera;
      if (!TryFindSheetView(doc, sheetCamera, out View sheetView))
        return false;

      if (!TryActivateView(uidoc, sheetView))
        return false;

      bool zoomed = false;
      if (HasValidSheetZoomCorners(sheetCamera))
      {
        zoomed = SheetCameraZoom.TryApply(uidoc, doc, sheetView, sheetCamera);
        if (!zoomed)
        {
          // Legacy: углы могли быть в сырых футах без перевода в метры.
          XYZ legacyTl = new XYZ(sheetCamera.TopLeft.X, sheetCamera.TopLeft.Y, sheetCamera.TopLeft.Z);
          XYZ legacyBr = new XYZ(sheetCamera.BottomRight.X, sheetCamera.BottomRight.Y, sheetCamera.BottomRight.Z);
          legacyTl = SheetCameraZoom.ProjectOntoViewPlane(sheetView, legacyTl);
          legacyBr = SheetCameraZoom.ProjectOntoViewPlane(sheetView, legacyBr);
          zoomed = SheetCameraZoom.ZoomUiView(uidoc, sheetView.Id, legacyTl, legacyBr);
        }
      }

      if (!zoomed)
      {
        SheetCameraZoom.TryApplyFromOrthogonalCamera(
          uidoc, doc, sheetView, viewpoint?.OrthogonalCamera);
      }

      return true;
    }

    /// <summary>
    /// Делает вид активным. Системные/internal виды Revit отклоняет —
    /// тогда false, чтобы открыть Ortho/план/разрез по запасной стратегии.
    /// </summary>
    private static bool TryActivateView(UIDocument uidoc, View view)
    {
      if (uidoc == null || !CanActivateView(view))
        return false;

      try
      {
        if (uidoc.ActiveView == null || uidoc.ActiveView.Id != view.Id)
          uidoc.ActiveView = view;
        try { uidoc.RefreshActiveView(); } catch { /* не во всех версиях Revit */ }
        return true;
      }
      catch (Autodesk.Revit.Exceptions.ArgumentException)
      {
        // «Cannot make an internal view active» и др. ArgumentException API.
        return false;
      }
      catch (InvalidOperationException)
      {
        return false;
      }
    }

    /// <summary>
    /// Вид можно сделать ActiveView: не шаблон и не системный/internal.
    /// </summary>
    private static bool CanActivateView(View view)
    {
      if (view == null || view.IsTemplate)
        return false;

      switch (view.ViewType)
      {
        case ViewType.Internal:
        case ViewType.ProjectBrowser:
        case ViewType.SystemBrowser:
        case ViewType.Undefined:
          return false;
      }

      try
      {
        return view.CanBePrinted;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Ищет вид по SheetCamera: Id+имя, иначе имя, иначе Id только если имя пустое.
    /// Для разреза/фасада имя без Id не принимаем — в другой модели часты
    /// одноимённые фасады («Север»), нужен временный разрез как у ViewKind=Section.
    /// </summary>
    private static bool TryFindSheetView(Document doc, SheetCamera sheetCamera, out View sheetView)
    {
      sheetView = null;
      if (doc == null || sheetCamera == null)
        return false;

      string sheetName = sheetCamera.SheetName;
      int sheetId = sheetCamera.SheetID;
      string viewKind = sheetCamera.ViewKind;
      bool requireIdAndName = ViewpointOpenStrategy.IsSectionViewKind(viewKind);

      View idAndNameMatch = null;
      View nameMatch = null;
      View idOnlyMatch = null;

      foreach (View view in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
      {
        if (!CanActivateView(view))
          continue;

        int viewId = view.Id.GetValue();
        if (!SheetCameraViewMatch.IsSameView(viewId, view.Name, sheetId, sheetName))
          continue;

        if (!SheetCameraViewMatch.MatchesViewKind(viewKind, view.ViewType.ToString()))
          continue;

        bool nameEquals = SheetCameraViewMatch.NamesEqual(view.Name, sheetName);
        bool idEquals = viewId == sheetId;

        if (idEquals && nameEquals)
        {
          idAndNameMatch = view;
          break;
        }

        if (!requireIdAndName && nameEquals && nameMatch == null)
          nameMatch = view;
        else if (idEquals && string.IsNullOrWhiteSpace(sheetName) && idOnlyMatch == null)
          idOnlyMatch = view;
      }

      sheetView = idAndNameMatch ?? nameMatch ?? idOnlyMatch;
      return sheetView != null;
    }

    /// <summary>
    /// Проверяет, что у SheetCamera задан прямоугольник зума.
    /// </summary>
    private static bool HasValidSheetZoomCorners(SheetCamera sheetCamera)
    {
      if (sheetCamera?.TopLeft == null || sheetCamera.BottomRight == null)
        return false;

      var topLeft = new XYZ(sheetCamera.TopLeft.X, sheetCamera.TopLeft.Y, sheetCamera.TopLeft.Z);
      var bottomRight = new XYZ(sheetCamera.BottomRight.X, sheetCamera.BottomRight.Y, sheetCamera.BottomRight.Z);
      return topLeft.DistanceTo(bottomRight) > 1e-6;
    }

    /// <summary>
    /// Открывает 3D без камеры BCF и зумит к элементам, section box или точке из viewpoint.
    /// </summary>
    private static bool TryOpenFallback3DView(
      UIDocument uidoc,
      Document doc,
      bool uniqueView,
      VisualizationInfo viewpoint,
      BoundingBoxXYZ sectionBox,
      IList<ElementId> elementTargets,
      out View3D openedView3D)
    {
      openedView3D = null;
      if (!HasFallbackZoomTarget(viewpoint, sectionBox, elementTargets, doc, out XYZ focusPoint))
        return false;

      View3D view3D = null;
      using (var trans = new Transaction(doc))
      {
        if (trans.Start("Open BCF fallback 3D view") != TransactionStatus.Started)
          return false;

        view3D = GetOrCreateWorking3DView(uidoc, doc, uniqueView);
        if (view3D == null)
        {
          trans.RollBack();
          return false;
        }

        view3D.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
        ApplySectionBox(view3D, sectionBox);
        trans.Commit();
      }

      openedView3D = view3D;
      if (uidoc.ActiveView == null || uidoc.ActiveView.Id != view3D.Id)
        uidoc.ActiveView = view3D;
      try { uidoc.RefreshActiveView(); } catch { /* не во всех версиях Revit */ }

      ZoomToFallbackTargets(uidoc, view3D, elementTargets, sectionBox, focusPoint);
      return true;
    }

    /// <summary>
    /// Есть ли к чему зумить без камеры: элементы, рамка или точка из BCF.
    /// </summary>
    private static bool HasFallbackZoomTarget(
      VisualizationInfo viewpoint,
      BoundingBoxXYZ sectionBox,
      IList<ElementId> elementTargets,
      Document doc,
      out XYZ focusPoint)
    {
      focusPoint = null;
      if (elementTargets != null && elementTargets.Any())
        return true;
      if (sectionBox != null)
        return true;
      return TryGetFocusPointFromViewpoint(doc, viewpoint, out focusPoint);
    }

    /// <summary>
    /// Зум без камеры: сначала элементы, затем рамка, затем точка.
    /// </summary>
    private static void ZoomToFallbackTargets(
      UIDocument uidoc,
      View3D view3D,
      IList<ElementId> elementTargets,
      BoundingBoxXYZ sectionBox,
      XYZ focusPoint)
    {
      if (elementTargets != null && elementTargets.Count > 0 && elementTargets.Count <= 300)
      {
        uidoc.ShowElements(elementTargets);
        return;
      }

      if (sectionBox != null)
      {
        ZoomToBoundingBox(uidoc, view3D, sectionBox);
        return;
      }

      if (focusPoint != null)
        ZoomAroundPoint(uidoc, view3D, focusPoint);
    }

    /// <summary>
    /// Извлекает точку фокуса из ClippingPlanes, Lines или CameraViewPoint без направления.
    /// </summary>
    private static bool TryGetFocusPointFromViewpoint(Document doc, VisualizationInfo viewpoint, out XYZ focusPoint)
    {
      focusPoint = null;
      if (doc == null || viewpoint == null)
        return false;

      var points = new List<XYZ>();

      if (viewpoint.ClippingPlanes != null)
      {
        foreach (ClippingPlane plane in viewpoint.ClippingPlanes)
        {
          if (plane?.Location == null)
            continue;
          try
          {
            XYZ feet = RevitUtils.GetRevitXYZ(plane.Location);
            points.Add(RevitUtils.ConvertPointBasePoint(doc, feet, true));
          }
          catch
          {
            // ignore invalid plane point
          }
        }
      }

      if (viewpoint.Lines != null)
      {
        foreach (Bcfier.Bcf.Bcf2.Line line in viewpoint.Lines)
        {
          TryAddBcfPoint(doc, line?.StartPoint, points);
          TryAddBcfPoint(doc, line?.EndPoint, points);
        }
      }

      TryAddBcfPoint(doc, viewpoint.OrthogonalCamera?.CameraViewPoint, points);
      TryAddBcfPoint(doc, viewpoint.PerspectiveCamera?.CameraViewPoint, points);

      if (!points.Any())
        return false;

      focusPoint = new XYZ(
        points.Average(p => p.X),
        points.Average(p => p.Y),
        points.Average(p => p.Z));
      return true;
    }

    /// <summary>
    /// Добавляет точку BCF в список, если координаты заданы.
    /// </summary>
    private static void TryAddBcfPoint(Document doc, Bcfier.Bcf.Bcf2.Point point, ICollection<XYZ> target)
    {
      if (doc == null || point == null || target == null)
        return;
      if (Math.Abs(point.X) < 1e-9 && Math.Abs(point.Y) < 1e-9 && Math.Abs(point.Z) < 1e-9)
        return;

      try
      {
        XYZ feet = RevitUtils.GetRevitXYZ(point);
        target.Add(RevitUtils.ConvertPointBasePoint(doc, feet, true));
      }
      catch
      {
        // ignore invalid point
      }
    }

    /// <summary>
    /// Проверяет, пересекает ли SectionBox (из ClippingPlanes) кадр ортогональной камеры.
    /// Если нет — ClippingPlanes относится к другому месту (например, застрявший SectionBox из MCP).
    /// </summary>
    private static bool IsSectionBoxInCameraFrame(
      BoundingBoxXYZ sectionBox,
      ViewOrientation3D orientation,
      OrthogonalCamera camera,
      double halfHeightFeet)
    {
      if (sectionBox == null || orientation?.EyePosition == null
          || orientation.UpDirection == null || orientation.ForwardDirection == null)
        return true;

      if (halfHeightFeet < 1e-6 || double.IsNaN(halfHeightFeet))
        return true;

      XYZ up = orientation.UpDirection.Normalize();
      XYZ forward = orientation.ForwardDirection.Normalize();
      XYZ right = forward.CrossProduct(up);
      if (right.IsZeroLength())
        return true;
      right = right.Normalize();

      double aspect = 1.0;
      if (camera != null && camera.AspectRatioSpecified && camera.AspectRatio > 0.05)
        aspect = camera.AspectRatio;

      double halfWidthFeet = halfHeightFeet * aspect;
      if (!TryProjectBoundingBoxToViewPlane(sectionBox, up, right, out XYZ boxCenter, out double boxHalfUp, out double boxHalfRight))
        return true;

      XYZ delta = boxCenter.Subtract(orientation.EyePosition);
      double offsetRight = Math.Abs(delta.DotProduct(right));
      double offsetUp = Math.Abs(delta.DotProduct(up));
      return offsetRight <= halfWidthFeet + boxHalfRight
          && offsetUp <= halfHeightFeet + boxHalfUp;
    }

    /// <summary>
    /// Зум орто-камеры: центр = EyePosition после SetOrientation,
    /// полувысота = ViewToWorldScale, ширина — по AspectRatio если есть.
    /// </summary>
    private static bool TryZoomOrthogonalCamera(
      UIDocument uidoc,
      View3D view3D,
      ViewOrientation3D orientation,
      OrthogonalCamera camera,
      double halfHeightFeet)
    {
      if (uidoc == null || view3D == null || halfHeightFeet < 1e-6 || double.IsNaN(halfHeightFeet))
        return false;

      XYZ center = orientation?.EyePosition
        ?? view3D.GetOrientation()?.EyePosition
        ?? view3D.Origin;
      if (center == null)
        return false;

      XYZ up = view3D.UpDirection;
      XYZ right = view3D.RightDirection;
      if (up == null || right == null || up.IsZeroLength() || right.IsZeroLength())
        return false;

      up = up.Normalize();
      right = right.Normalize();

      double aspect = 1.0;
      if (camera != null && camera.AspectRatioSpecified && camera.AspectRatio > 0.05)
        aspect = camera.AspectRatio;

      double halfWidthFeet = halfHeightFeet * aspect;
      XYZ topLeft = center.Add(up.Multiply(halfHeightFeet)).Subtract(right.Multiply(halfWidthFeet));
      XYZ bottomRight = center.Subtract(up.Multiply(halfHeightFeet)).Add(right.Multiply(halfWidthFeet));
      return SheetCameraZoom.ZoomUiView(uidoc, view3D.Id, topLeft, bottomRight);
    }

    private static bool TryProjectBoundingBoxToViewPlane(
      BoundingBoxXYZ box,
      XYZ up,
      XYZ right,
      out XYZ center,
      out double halfUp,
      out double halfRight)
    {
      center = null;
      halfUp = 0;
      halfRight = 0;
      if (box == null || box.Min == null || box.Max == null)
        return false;

      Transform transform = box.Transform ?? Transform.Identity;
      XYZ min = box.Min;
      XYZ max = box.Max;
      center = transform.OfPoint(new XYZ(
        (min.X + max.X) * 0.5,
        (min.Y + max.Y) * 0.5,
        (min.Z + max.Z) * 0.5));

      for (int i = 0; i < 8; i++)
      {
        XYZ corner = transform.OfPoint(new XYZ(
          (i & 1) == 0 ? min.X : max.X,
          (i & 2) == 0 ? min.Y : max.Y,
          (i & 4) == 0 ? min.Z : max.Z));
        XYZ rel = corner.Subtract(center);
        halfUp = Math.Max(halfUp, Math.Abs(rel.DotProduct(up)));
        halfRight = Math.Max(halfRight, Math.Abs(rel.DotProduct(right)));
      }

      return true;
    }

    /// <summary>
    /// Зум UIView по ограничивающей рамке section box в model space.
    /// </summary>
    private static void ZoomToBoundingBox(UIDocument uidoc, View3D view3D, BoundingBoxXYZ box)
    {
      if (uidoc == null || view3D == null || box == null)
        return;

      Transform transform = box.Transform ?? Transform.Identity;
      XYZ min = box.Min;
      XYZ max = box.Max;
      XYZ worldMin = null;
      XYZ worldMax = null;

      for (int i = 0; i < 8; i++)
      {
        XYZ corner = new XYZ(
          (i & 1) == 0 ? min.X : max.X,
          (i & 2) == 0 ? min.Y : max.Y,
          (i & 4) == 0 ? min.Z : max.Z);
        corner = transform.OfPoint(corner);

        if (worldMin == null)
        {
          worldMin = corner;
          worldMax = corner;
          continue;
        }

        worldMin = new XYZ(
          Math.Min(worldMin.X, corner.X),
          Math.Min(worldMin.Y, corner.Y),
          Math.Min(worldMin.Z, corner.Z));
        worldMax = new XYZ(
          Math.Max(worldMax.X, corner.X),
          Math.Max(worldMax.Y, corner.Y),
          Math.Max(worldMax.Z, corner.Z));
      }

      if (worldMin == null || worldMax == null)
        return;

      SheetCameraZoom.ZoomUiView(uidoc, view3D.Id, worldMax, worldMin);
    }

    /// <summary>
    /// Зум к точке небольшим прямоугольником вокруг неё в плоскости текущего 3D-вида.
    /// </summary>
    private static void ZoomAroundPoint(UIDocument uidoc, View3D view3D, XYZ center, double halfSizeFeet = 10.0)
    {
      if (uidoc == null || view3D == null || center == null)
        return;

      if (halfSizeFeet <= 0)
        halfSizeFeet = 10.0;

      XYZ topLeft = center
        .Add(view3D.UpDirection.Multiply(halfSizeFeet))
        .Subtract(view3D.RightDirection.Multiply(halfSizeFeet));
      XYZ bottomRight = center
        .Subtract(view3D.UpDirection.Multiply(halfSizeFeet))
        .Add(view3D.RightDirection.Multiply(halfSizeFeet));
      SheetCameraZoom.ZoomUiView(uidoc, view3D.Id, topLeft, bottomRight);
    }

    /// <summary>
    /// Переводит PerspectiveCamera BCF в OrthogonalCamera.
    /// Revit открывает только изометрию (CreateIsometric), вид «Камера» не создаём.
    /// </summary>
    private static void EnsureOrthogonalCameraFromPerspective(VisualizationInfo viewpoint)
    {
      if (viewpoint == null)
        return;

      // Уже есть орто — перспективную ветку не оставляем, чтобы нигде не открыть «Камеру».
      if (viewpoint.OrthogonalCamera != null)
      {
        viewpoint.PerspectiveCamera = null;
        return;
      }

      PerspectiveCamera perspective = viewpoint.PerspectiveCamera;
      if (perspective?.CameraViewPoint == null
          || perspective.CameraDirection == null
          || perspective.CameraUpVector == null)
      {
        return;
      }

      double fov = perspective.FieldOfView;
      if (fov <= 1 || fov >= 179 || double.IsNaN(fov))
        fov = 60;

      // Половина высоты кадра на дистанции ~10 м (метры) — аналог прежнего ZoomPerspectiveAsOrthogonal.
      const double distanceMeters = 10;
      double viewHeightMeters = 2.0 * distanceMeters * Math.Tan(fov * Math.PI / 360.0);
      if (viewHeightMeters <= 1e-3 || double.IsNaN(viewHeightMeters))
        viewHeightMeters = 10;

      viewpoint.OrthogonalCamera = new OrthogonalCamera
      {
        CameraViewPoint =
        {
          X = perspective.CameraViewPoint.X,
          Y = perspective.CameraViewPoint.Y,
          Z = perspective.CameraViewPoint.Z
        },
        CameraDirection =
        {
          X = perspective.CameraDirection.X,
          Y = perspective.CameraDirection.Y,
          Z = perspective.CameraDirection.Z
        },
        CameraUpVector =
        {
          X = perspective.CameraUpVector.X,
          Y = perspective.CameraUpVector.Y,
          Z = perspective.CameraUpVector.Z
        },
        ViewToWorldScale = Math.Max(viewHeightMeters * 0.5, 0.1)
      };
      viewpoint.PerspectiveCamera = null;
    }

    /// <summary>
    /// Сопоставляет компоненты BCF с элементами модели.
    /// Ненайденные компоненты возвращает в unresolved (без показа диалога).
    /// </summary>
    private static Dictionary<Component, ElementId> ResolveComponents(
      Document doc,
      Components components,
      out List<Component> unresolved)
    {
      unresolved = new List<Component>();
      if (doc == null || components == null)
        return new Dictionary<Component, ElementId>();

      List<Component> allComponents = (components.Selection ?? Array.Empty<Component>())
        .Concat(components.Visibility?.Exceptions ?? Array.Empty<Component>())
        .Where(component => component != null)
        .Distinct()
        .ToList();

      Dictionary<Component, ElementId> result = BcfElementResolver.ResolveBatch(doc, allComponents);

      List<Component> stillMissing = allComponents
        .Where(component => !result.ContainsKey(component)
          && (!string.IsNullOrWhiteSpace(component.IfcGuid) || !string.IsNullOrWhiteSpace(component.AuthoringToolId)))
        .ToList();

      List<Component> selectionMissing = (components.Selection ?? Array.Empty<Component>())
        .Where(component => component != null && stillMissing.Contains(component))
        .Distinct()
        .ToList();

      unresolved = selectionMissing.Any() ? selectionMissing : stillMissing;
      return result;
    }

    /// <summary>
    /// Сообщает, что компоненты BCF не удалось сопоставить ни по GUID, ни по Id.
    /// </summary>
    private static void ShowUnresolvedComponentsDialog(IList<Component> missing)
    {
      if (missing == null || missing.Count == 0)
        return;

      try
      {
        const int maxLines = 15;
        var lines = missing
          .Take(maxLines)
          .Select(component =>
          {
            string guid = string.IsNullOrWhiteSpace(component.IfcGuid) ? "—" : component.IfcGuid;
            string id = string.IsNullOrWhiteSpace(component.AuthoringToolId) ? "—" : component.AuthoringToolId;
            return "IfcGuid: " + guid + ", Id: " + id;
          });

        string list = string.Join("\n", lines);
        if (missing.Count > maxLines)
          list += "\n…";

        string message = Loc.Format("ComponentsNotFoundMessage", missing.Count, list);
        RevitExceptionUi.Show(message, Loc.Get("ComponentsNotFoundTitle"));
      }
      catch
      {
        // Диалог не должен срывать открытие вида
      }
    }

    private static List<ElementId> GetResolvedIds(
      IEnumerable<Component> components,
      IReadOnlyDictionary<Component, ElementId> resolvedComponents)
    {
      if (components == null)
        return new List<ElementId>();

      return components
        .Where(component => component != null && resolvedComponents.ContainsKey(component))
        .Select(component => resolvedComponents[component])
        .Distinct()
        .ToList();
    }

    /// <summary>
    /// Рабочий 3D-вид: текущий ортогональный 3D, иначе существующий/новый 3D_BCF_ИмяПользователя.
    /// Виды «Камера» (perspective) не берём и не создаём — только CreateIsometric.
    /// Вызывать внутри открытой Transaction при создании вида.
    /// </summary>
    private static View3D GetOrCreateWorking3DView(UIDocument uidoc, Document doc, bool uniqueView)
    {
      if (!uniqueView && TryGetCurrentOrtho3DView(uidoc, out View3D current3D))
        return current3D;

      string userViewName = BuildUser3DViewName(doc);
      View3D existing = uniqueView ? null : Find3DView(doc, userViewName, false);
      if (existing != null && !existing.IsPerspective)
        return existing;

      ViewFamilyType familyType = getFamilyViews(doc).FirstOrDefault();
      if (familyType == null)
        return null;

      View3D created = View3D.CreateIsometric(doc, familyType.Id);
      created.Name = GetUniqueViewName(
        doc,
        uniqueView
          ? userViewName + " - BCF " + DateTime.Now.ToString("yyyyMMdd-HHmmss")
          : userViewName);
      return created;
    }

    /// <summary>
    /// Возвращает текущий ортогональный 3D-вид, если он активен.
    /// </summary>
    private static bool TryGetCurrentOrtho3DView(UIDocument uidoc, out View3D view3D)
    {
      view3D = null;
      if (uidoc?.ActiveView is View3D active3D
          && !active3D.IsTemplate
          && !active3D.IsPerspective)
      {
        view3D = active3D;
        return true;
      }

      return false;
    }

    /// <summary>
    /// Проверяет, что целевой вид уже является активным ортогональным 3D.
    /// </summary>
    private static bool IsCurrentOrtho3DView(UIDocument uidoc, View3D view3D)
    {
      return view3D != null
        && uidoc?.ActiveView != null
        && uidoc.ActiveView.Id == view3D.Id;
    }

    /// <summary>
    /// Имя рабочего вида: 3D_BCF_ИмяПользователя Revit.
    /// </summary>
    private static string BuildUser3DViewName(Document doc)
    {
      string username = doc?.Application?.Username;
      if (string.IsNullOrWhiteSpace(username))
        username = "Пользователь";

      int separator = username.LastIndexOf('\\');
      if (separator >= 0 && separator < username.Length - 1)
        username = username.Substring(separator + 1);

      char[] prohibited = { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };
      foreach (char prohibitedChar in prohibited)
        username = username.Replace(prohibitedChar.ToString(), "_");

      username = username.Trim();
      return "3D_BCF_" + (string.IsNullOrWhiteSpace(username) ? "Пользователь" : username);
    }

    private static View3D Find3DView(Document doc, string name, bool perspective)
    {
      return new FilteredElementCollector(doc)
        .OfClass(typeof(View3D))
        .Cast<View3D>()
        .FirstOrDefault(view =>
          !view.IsTemplate
          && view.IsPerspective == perspective
          && string.Equals(view.Name?.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string GetUniqueViewName(Document doc, string requestedName)
    {
      var occupiedNames = new HashSet<string>(
        new FilteredElementCollector(doc)
          .OfClass(typeof(View))
          .Cast<View>()
          .Select(view => view.Name),
        StringComparer.OrdinalIgnoreCase);

      if (!occupiedNames.Contains(requestedName))
        return requestedName;

      int suffix = 2;
      while (occupiedNames.Contains(requestedName + " (" + suffix + ")"))
        suffix++;
      return requestedName + " (" + suffix + ")";
    }

    /// <summary>
    /// Строит 3D-рамку по выбранным компонентам так же, как ClashViewer.
    /// </summary>
    private static BoundingBoxXYZ BuildElementsBoundingBox(Document doc, IEnumerable<ElementId> ids)
    {
      BoundingBoxXYZ result = null;
      foreach (ElementId id in ids ?? Enumerable.Empty<ElementId>())
      {
        BoundingBoxXYZ elementBox = doc.GetElement(id)?.get_BoundingBox(null);
        if (elementBox == null)
          continue;

        if (result == null)
        {
          result = new BoundingBoxXYZ { Min = elementBox.Min, Max = elementBox.Max };
          continue;
        }

        result.Min = new XYZ(
          Math.Min(result.Min.X, elementBox.Min.X),
          Math.Min(result.Min.Y, elementBox.Min.Y),
          Math.Min(result.Min.Z, elementBox.Min.Z));
        result.Max = new XYZ(
          Math.Max(result.Max.X, elementBox.Max.X),
          Math.Max(result.Max.Y, elementBox.Max.Y),
          Math.Max(result.Max.Z, elementBox.Max.Z));
      }

      return result;
    }

    /// <summary>
    /// Включает section box из BCF ClippingPlanes; если плоскостей нет — выключает рамку.
    /// </summary>
    private static void ApplySectionBox(View3D view, BoundingBoxXYZ sectionBox)
    {
      if (view == null)
        return;

      if (sectionBox == null)
      {
        view.IsSectionBoxActive = false;
        return;
      }

      // Сначала задаём геометрию, затем активируем (порядок важен в части версий Revit).
      view.SetSectionBox(sectionBox);
      view.IsSectionBoxActive = true;
    }

    private static IEnumerable<ViewFamilyType> getFamilyViews(Document doc)
    {

      return from elem in new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType))
             let type = elem as ViewFamilyType
             where type.ViewFamily == ViewFamily.ThreeDimensional
             select type;
    }

    /// <summary>
    /// Эвристика для старых BCF с SheetCamera без ViewKind:
    /// направление Ortho ≈ вертикаль → план, иначе разрез.
    /// Не вызывать для viewpoint без SheetCamera (снимок с 3D).
    /// </summary>
    private static string InferViewKindFromCamera(VisualizationInfo viewpoint)
    {
      Direction dir = viewpoint?.OrthogonalCamera?.CameraDirection;
      if (dir == null)
        return null;

      double mag = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y + dir.Z * dir.Z);
      if (mag < 1e-9)
        return null;

      double nz = Math.Abs(dir.Z) / mag;
      if (nz > 0.85)
        return "FloorPlan";
      if (nz < 0.35)
        return "Section";
      return null;
    }

    public string GetName()
    {
      return "Open 3D View";
    }
    // returns XYZ and ZOOM/FOV value
  }

}