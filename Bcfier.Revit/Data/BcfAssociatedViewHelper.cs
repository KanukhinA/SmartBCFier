using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.Windows;
using Point = Bcfier.Bcf.Bcf2.Point;

namespace Bcfier.Revit.Data
{
  /// <summary>
  /// Результат открытия ассоциированного плана.
  /// </summary>
  public enum PlanOpenOutcome
  {
    Failed = 0,
    OpenedPlan = 1,
    RequestOpen3D = 2,
    Cancelled = 3
  }

  /// <summary>
  /// Открытие ассоциированного плана/разреза в другой модели (клик по снимку).
  /// </summary>
  public static class BcfAssociatedViewHelper
  {
    /// <summary>
    /// Все нешаблонные планы с GenLevel (отметки в метрах через UnitUtils).
    /// </summary>
    public static List<PlanElevationCandidate> CollectPlanCandidates(Document doc)
    {
      if (doc == null)
        return new List<PlanElevationCandidate>();

      return new FilteredElementCollector(doc)
        .OfClass(typeof(ViewPlan))
        .Cast<ViewPlan>()
        .Where(plan => !plan.IsTemplate && plan.GenLevel != null)
        .Select(plan => new PlanElevationCandidate
        {
          Key = plan.Id.GetValue().ToString(),
          Name = plan.Name,
          ElevationMeters = plan.GenLevel.Elevation.ToMeters()
        })
        .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();
    }

    /// <summary>
    /// Планы в пределах точного совпадения (±50 мм).
    /// </summary>
    public static List<ViewPlan> FindPlansAtElevation(Document doc, double elevationMeters)
    {
      if (doc == null)
        return new List<ViewPlan>();

      HashSet<string> exactKeys = new HashSet<string>(
        PlanElevationPickerLogic.FindExactMatches(CollectPlanCandidates(doc), elevationMeters)
          .Select(p => p.Key),
        StringComparer.Ordinal);

      return new FilteredElementCollector(doc)
        .OfClass(typeof(ViewPlan))
        .Cast<ViewPlan>()
        .Where(plan => !plan.IsTemplate && plan.GenLevel != null
          && exactKeys.Contains(plan.Id.GetValue().ToString()))
        .OrderBy(plan => Math.Abs(plan.GenLevel.Elevation.ToMeters() - elevationMeters))
        .ThenBy(plan => plan.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();
    }

    /// <summary>
    /// Выбор плана по отметке или запрос открытия 3D.
    /// </summary>
    public static PlanOpenOutcome TryOpenPlanByElevation(
      UIDocument uidoc,
      Document doc,
      VisualizationInfo viewpoint)
    {
      if (uidoc == null || doc == null || viewpoint?.SheetCamera == null)
        return PlanOpenOutcome.Failed;

      if (!TryResolvePlanElevationMeters(doc, viewpoint, out double elevationMeters))
      {
        TaskDialog.Show(
          Loc.Get("PlanAtElevationNotFoundTitle"),
          Loc.Get("PlanAtElevationNotFoundMessage").Replace("{0}", "?"));
        return PlanOpenOutcome.Failed;
      }

      List<PlanElevationCandidate> allPlans = CollectPlanCandidates(doc);
      IReadOnlyList<PlanElevationListItem> exact = PlanElevationPickerLogic.FindExactMatches(
        allPlans, elevationMeters);

      if (exact.Count == 1)
      {
        ViewPlan only = FindViewPlanByKey(doc, exact[0].Key);
        if (only != null && ActivatePlan(uidoc, doc, only, viewpoint))
          return PlanOpenOutcome.OpenedPlan;
      }

      bool canOpen3D = viewpoint.OrthogonalCamera != null
        || viewpoint.PerspectiveCamera != null
        || (viewpoint.ClippingPlanes != null && viewpoint.ClippingPlanes.Length > 0);

      PlanElevationPickerResultKind kind;
      string selectedKey;
      try
      {
        var window = new PlanElevationPickerWindow(elevationMeters, allPlans, canOpen3D);
        bool? dialogResult = window.ShowDialog();
        kind = dialogResult == true
          ? window.ResultKind
          : PlanElevationPickerResultKind.Cancel;
        selectedKey = window.SelectedPlanKey;
      }
      catch (Exception ex)
      {
        TaskDialog.Show(
          Loc.Get("PlanAtElevationPickTitle"),
          Loc.Format("PlanElevationPickerError", ex.Message));
        return PlanOpenOutcome.Failed;
      }

      if (kind == PlanElevationPickerResultKind.Open3D)
        return PlanOpenOutcome.RequestOpen3D;

      if (kind != PlanElevationPickerResultKind.OpenPlan || string.IsNullOrEmpty(selectedKey))
        return PlanOpenOutcome.Cancelled;

      ViewPlan selected = FindViewPlanByKey(doc, selectedKey);
      if (selected == null)
        return PlanOpenOutcome.Failed;

      return ActivatePlan(uidoc, doc, selected, viewpoint)
        ? PlanOpenOutcome.OpenedPlan
        : PlanOpenOutcome.Failed;
    }

    /// <summary>
    /// Отметка плана в метрах: SheetCamera.Elevation (проектная), иначе Z камеры/плоскостей
    /// после обратного ConvertPointBasePoint → ToMeters.
    /// </summary>
    public static bool TryResolvePlanElevationMeters(
      Document doc,
      VisualizationInfo viewpoint,
      out double elevationMeters)
    {
      elevationMeters = 0;
      if (viewpoint?.SheetCamera != null && viewpoint.SheetCamera.ElevationSpecified)
      {
        elevationMeters = viewpoint.SheetCamera.Elevation;
        return true;
      }

      if (TryElevationFromClippingPlanes(doc, viewpoint?.ClippingPlanes, out elevationMeters))
        return true;

      if (viewpoint?.OrthogonalCamera?.CameraViewPoint != null)
      {
        elevationMeters = BcfPointZToProjectElevationMeters(doc, viewpoint.OrthogonalCamera.CameraViewPoint);
        return true;
      }

      return false;
    }

    /// <summary>Совместимость: без документа fallback без PBP (только SheetCamera.Elevation).</summary>
    public static bool TryResolvePlanElevationMeters(VisualizationInfo viewpoint, out double elevationMeters)
    {
      return TryResolvePlanElevationMeters(null, viewpoint, out elevationMeters);
    }

    private static bool TryElevationFromClippingPlanes(
      Document doc,
      ClippingPlane[] planes,
      out double elevationMeters)
    {
      elevationMeters = 0;
      if (planes == null || planes.Length == 0)
        return false;

      var zs = new List<double>();
      foreach (ClippingPlane plane in planes)
      {
        if (plane?.Location == null || plane.Direction == null)
          continue;

        double mag = Math.Sqrt(
          plane.Direction.X * plane.Direction.X
          + plane.Direction.Y * plane.Direction.Y
          + plane.Direction.Z * plane.Direction.Z);
        if (mag < 1e-9)
          continue;

        if (Math.Abs(plane.Direction.Z) / mag < 0.85)
          continue;

        zs.Add(BcfPointZToProjectElevationMeters(doc, plane.Location));
      }

      if (zs.Count == 0)
        return false;

      elevationMeters = zs.Average();
      return true;
    }

    /// <summary>
    /// BCF-точка (метры, shared) → проектная отметка Z в метрах (как GenLevel.Elevation.ToMeters()).
    /// </summary>
    private static double BcfPointZToProjectElevationMeters(Document doc, Point location)
    {
      if (location == null)
        return 0;

      XYZ feet = RevitUtils.GetRevitXYZ(location);
      if (doc != null)
        feet = RevitUtils.ConvertPointBasePoint(doc, feet, true);
      return feet.Z.ToMeters();
    }

    private static ViewPlan FindViewPlanByKey(Document doc, string key)
    {
      if (doc == null || string.IsNullOrEmpty(key) || !int.TryParse(key, out int idValue))
        return null;

      ElementId id = RevitIdHelper.FromInt(idValue);
      return doc.GetElement(id) as ViewPlan;
    }

    private static bool ActivatePlan(
      UIDocument uidoc,
      Document doc,
      ViewPlan plan,
      VisualizationInfo viewpoint)
    {
      if (uidoc == null || plan == null)
        return false;

      uidoc.ActiveView = plan;
      try { uidoc.RefreshActiveView(); } catch { /* не во всех версиях Revit */ }

      SheetCamera sheetCamera = viewpoint?.SheetCamera;
      if (SheetCameraZoom.TryApply(uidoc, doc, plan, sheetCamera))
        return true;

      // Нет углов / старый формат — та же область по Ortho-камере.
      SheetCameraZoom.TryApplyFromOrthogonalCamera(
        uidoc, doc, plan, viewpoint?.OrthogonalCamera);
      return true;
    }

    /// <summary>
    /// Создаёт или заменяет временный разрез Вр_Р_Разрез_Из BCF_&lt;user&gt; из ClippingPlanes.
    /// </summary>
    public static bool TryCreateTemporarySection(
      UIDocument uidoc,
      Document doc,
      VisualizationInfo viewpoint)
    {
      if (uidoc == null || doc == null || viewpoint == null)
        return false;

      BoundingBoxXYZ sectionBox = SectionBoxClipping.TryToSectionBox(doc, viewpoint.ClippingPlanes);
      if (sectionBox == null)
      {
        TaskDialog.Show(
          Loc.Get("BcfTemporarySectionErrorTitle"),
          Loc.Get("BcfTemporarySectionNoClippingMessage"));
        return false;
      }

      TryGetCameraLookAndUp(doc, viewpoint, out XYZ lookDir, out XYZ upDir);
      BoundingBoxXYZ createBox = CreateSectionBoxFromClippingObb(sectionBox, lookDir, upDir);
      if (createBox == null)
      {
        TaskDialog.Show(
          Loc.Get("BcfTemporarySectionErrorTitle"),
          Loc.Get("BcfTemporarySectionGeometryMessage"));
        return false;
      }

      string sectionName = BcfTemporarySectionNaming.BuildName(doc.Application?.Username);
      List<View> existing = new FilteredElementCollector(doc)
        .OfClass(typeof(View))
        .Cast<View>()
        .Where(v => !v.IsTemplate && string.Equals(v.Name, sectionName, StringComparison.OrdinalIgnoreCase))
        .ToList();

      if (existing.Count > 0)
      {
        if (!UserSettings.Get(BcfTemporarySectionNaming.SkipReplaceDialogSettingKey)
              .Equals("True", StringComparison.OrdinalIgnoreCase))
        {
          bool? confirmed = TryConfirmTemporarySectionReplace(out bool doNotShowAgain);
          if (confirmed != true)
            return false;

          if (doNotShowAgain)
            UserSettings.Set(BcfTemporarySectionNaming.SkipReplaceDialogSettingKey, "True");
        }
      }

      ViewFamilyType sectionType = FindSectionViewFamilyType(doc);
      if (sectionType == null)
      {
        TaskDialog.Show(
          Loc.Get("BcfTemporarySectionErrorTitle"),
          Loc.Get("BcfTemporarySectionNoTypeMessage"));
        return false;
      }

      double farClipFeet = Math.Abs(createBox.Max.Z - createBox.Min.Z);
      ViewSection section = null;
      using (TryPauseViewsUpdater())
      {
        using (var trans = new Transaction(doc, "BCF temporary section"))
        {
          if (trans.Start() != TransactionStatus.Started)
            return false;

          foreach (View old in existing)
            doc.Delete(old.Id);

          section = ViewSection.CreateSection(doc, sectionType.Id, createBox);
          section.Name = sectionName;
          TryApplyFarClip(section, farClipFeet);
          trans.Commit();
        }
      }

      if (section == null)
        return false;

      uidoc.ActiveView = section;
      try { uidoc.RefreshActiveView(); } catch { /* ignore */ }

      if (!SheetCameraZoom.TryApply(uidoc, doc, section, viewpoint.SheetCamera))
        SheetCameraZoom.TryApplyFromOrthogonalCamera(uidoc, doc, section, viewpoint.OrthogonalCamera);

      return true;
    }

    /// <summary>
    /// TaskDialog как в ViewsApp: Да/Нет + «больше не показывать».
    /// </summary>
    public static bool? TryConfirmTemporarySectionReplace(out bool doNotShowAgain)
    {
      doNotShowAgain = false;
      try
      {
        var dialog = new TaskDialog(Loc.Get("BcfTemporarySectionDialogTitle"))
        {
          MainInstruction = Loc.Get("BcfTemporarySectionDialogInstruction"),
          MainContent = Loc.Get("BcfTemporarySectionDialogContent"),
          CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
          DefaultButton = TaskDialogResult.Yes,
          VerificationText = Loc.Get("BcfTemporarySectionDialogDoNotShow")
        };

        TaskDialogResult result = dialog.Show();
        if (result != TaskDialogResult.Yes)
          return false;

        doNotShowAgain = dialog.WasVerificationChecked();
        return true;
      }
      catch
      {
        return null;
      }
    }

    private static ViewFamilyType FindSectionViewFamilyType(Document doc)
    {
      List<ViewFamilyType> types = new FilteredElementCollector(doc)
        .OfClass(typeof(ViewFamilyType))
        .Cast<ViewFamilyType>()
        .Where(t => t.ViewFamily == ViewFamily.Section)
        .ToList();

      return types.FirstOrDefault(t =>
               !string.IsNullOrEmpty(t.Name)
               && t.Name.IndexOf("Временный", StringComparison.OrdinalIgnoreCase) >= 0)
             ?? types.FirstOrDefault();
    }

    /// <summary>
    /// 3D OBB из ClippingPlanes → BoundingBox для ViewSection.CreateSection
    /// (ось глубины по look, высота по up; после roundtrip оси OBB могут быть переставлены).
    /// </summary>
    private static BoundingBoxXYZ CreateSectionBoxFromClippingObb(
      BoundingBoxXYZ box3d,
      XYZ lookDirection,
      XYZ upDirection)
    {
      if (box3d == null)
        return null;

      Transform t = box3d.Transform ?? Transform.Identity;
      var oriented = new ModelViewClipMath.OrientedBox
      {
        Origin = new ModelViewClipMath.Vec3(t.Origin.X, t.Origin.Y, t.Origin.Z),
        BasisX = new ModelViewClipMath.Vec3(t.BasisX.X, t.BasisX.Y, t.BasisX.Z),
        BasisY = new ModelViewClipMath.Vec3(t.BasisY.X, t.BasisY.Y, t.BasisY.Z),
        BasisZ = new ModelViewClipMath.Vec3(t.BasisZ.X, t.BasisZ.Y, t.BasisZ.Z),
        Min = new ModelViewClipMath.Vec3(box3d.Min.X, box3d.Min.Y, box3d.Min.Z),
        Max = new ModelViewClipMath.Vec3(box3d.Max.X, box3d.Max.Y, box3d.Max.Z)
      };

      ModelViewClipMath.Vec3 look = lookDirection == null
        ? default
        : new ModelViewClipMath.Vec3(lookDirection.X, lookDirection.Y, lookDirection.Z);
      ModelViewClipMath.Vec3 up = upDirection == null
        ? ModelViewClipMath.Vec3.UnitZ
        : new ModelViewClipMath.Vec3(upDirection.X, upDirection.Y, upDirection.Z);

      ModelViewClipMath.OrientedBox sectionBox = ModelViewClipMath.CreateSectionOrientedBoxFrom3DBox(
        oriented, look, up);
      if (sectionBox == null)
        return null;

      Transform trf = Transform.Identity;
      trf.Origin = new XYZ(sectionBox.Origin.X, sectionBox.Origin.Y, sectionBox.Origin.Z);
      trf.BasisX = new XYZ(sectionBox.BasisX.X, sectionBox.BasisX.Y, sectionBox.BasisX.Z);
      trf.BasisY = new XYZ(sectionBox.BasisY.X, sectionBox.BasisY.Y, sectionBox.BasisY.Z);
      trf.BasisZ = new XYZ(sectionBox.BasisZ.X, sectionBox.BasisZ.Y, sectionBox.BasisZ.Z);

      return new BoundingBoxXYZ
      {
        Transform = trf,
        Min = new XYZ(sectionBox.Min.X, sectionBox.Min.Y, sectionBox.Min.Z),
        Max = new XYZ(sectionBox.Max.X, sectionBox.Max.Y, sectionBox.Max.Z)
      };
    }

    private static void TryApplyFarClip(ViewSection section, double farClipFeet)
    {
      if (section == null || farClipFeet <= 1e-9)
        return;

      try
      {
        Parameter far = section.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
        if (far != null && !far.IsReadOnly)
          far.Set(farClipFeet);
      }
      catch
      {
        // параметр недоступен — глубина уже в CreateSection box
      }
    }

    /// <summary>
    /// Направление взгляда и up из Ortho-камеры BCF (с учётом Project Base Point).
    /// </summary>
    private static void TryGetCameraLookAndUp(
      Document doc,
      VisualizationInfo viewpoint,
      out XYZ lookDirection,
      out XYZ upDirection)
    {
      lookDirection = null;
      upDirection = null;

      Direction dir = viewpoint?.OrthogonalCamera?.CameraDirection
        ?? viewpoint?.PerspectiveCamera?.CameraDirection;
      if (dir == null)
        return;

      try
      {
        XYZ look = RevitUtils.GetBcfDirection(dir);
        if (look == null || look.IsZeroLength())
          return;

        XYZ up = RevitUtils.GetBcfDirectionOrDefault(
          viewpoint.OrthogonalCamera?.CameraUpVector
            ?? viewpoint.PerspectiveCamera?.CameraUpVector,
          XYZ.BasisZ);

        ViewOrientation3D oriented = RevitUtils.ConvertBasePoint(
          doc, XYZ.Zero, look, up, true);
        if (oriented?.ForwardDirection != null && !oriented.ForwardDirection.IsZeroLength())
        {
          lookDirection = oriented.ForwardDirection.Normalize();
          upDirection = oriented.UpDirection != null && !oriented.UpDirection.IsZeroLength()
            ? oriented.UpDirection.Normalize()
            : up.Normalize();
          return;
        }

        lookDirection = look.Normalize();
        upDirection = up.Normalize();
      }
      catch
      {
        lookDirection = null;
        upDirection = null;
      }
    }

    /// <summary>
    /// Опционально приостанавливает views-updater соседнего add-in (если загружен).
    /// Имена типов задаются ниже; для публичной сборки список пуст.
    /// </summary>
    private static readonly string[] OptionalViewsAppTypeNames = { };

    private static IDisposable TryPauseViewsUpdater()
    {
      if (OptionalViewsAppTypeNames.Length == 0)
        return null;

      try
      {
        Type type = AppDomain.CurrentDomain.GetAssemblies()
          .Select(a =>
          {
            try
            {
              foreach (string typeName in OptionalViewsAppTypeNames)
              {
                Type t = a.GetType(typeName);
                if (t != null)
                  return t;
              }
              return null;
            }
            catch { return null; }
          })
          .FirstOrDefault(t => t != null);

        MethodInfo method = type?.GetMethod(
          "PauseUpdater",
          BindingFlags.Public | BindingFlags.Static,
          null,
          Type.EmptyTypes,
          null);

        return method?.Invoke(null, null) as IDisposable;
      }
      catch
      {
        return null;
      }
    }
  }
}
