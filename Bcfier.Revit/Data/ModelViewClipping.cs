using System;
using System.Linq;
using Autodesk.Revit.DB;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Point = Bcfier.Bcf.Bcf2.Point;
using Vec3 = Bcfier.Data.ModelViewClipMath.Vec3;

namespace Bcfier.Revit.Data
{
  /// <summary>
  /// Dual-write для модельных видов: OrthogonalCamera + ClippingPlanes из crop / секущего диапазона.
  /// </summary>
  public static class ModelViewClipping
  {
    /// <summary>
    /// План / разрез / фасад / план несущих — виды, для которых пишем стандартную BCF-камеру.
    /// </summary>
    public static bool IsModelViewForInterop(View view)
    {
      if (view == null || view.IsTemplate)
        return false;

      switch (view.ViewType)
      {
        case ViewType.FloorPlan:
        case ViewType.CeilingPlan:
        case ViewType.EngineeringPlan:
        case ViewType.AreaPlan:
        case ViewType.Section:
        case ViewType.Elevation:
          return true;
      }

      if (view is ViewPlan || view is ViewSection)
        return true;

      try
      {
        ElementId typeId = view.GetTypeId();
        if (typeId == null || typeId == ElementId.InvalidElementId)
          return false;

        if (view.Document?.GetElement(typeId) is ViewFamilyType familyType)
        {
          return familyType.ViewFamily == ViewFamily.Section
            || familyType.ViewFamily == ViewFamily.Elevation
            || familyType.ViewFamily == ViewFamily.FloorPlan
            || familyType.ViewFamily == ViewFamily.CeilingPlan
            || familyType.ViewFamily == ViewFamily.StructuralPlan
            || familyType.ViewFamily == ViewFamily.AreaPlan;
        }
      }
      catch
      {
        // Тип вида недоступен — не считаем model interop
      }

      return false;
    }

    /// <summary>
    /// Заполняет OrthogonalCamera и при возможности ClippingPlanes по активному модельному виду.
    /// </summary>
    public static bool TryApplyInteropCamera(
      Document doc,
      View view,
      XYZ zoomTopLeft,
      XYZ zoomBottomRight,
      VisualizationInfo target)
    {
      if (doc == null || view == null || target == null || !IsModelViewForInterop(view))
        return false;

      try
      {
        ModelViewClipMath.OrientedBox box = TryBuildOrientedBox(view, zoomTopLeft, zoomBottomRight);
        double viewHeight = ResolveViewHeight(view, zoomTopLeft, zoomBottomRight, box);

        // Без crop пишем только ориентацию и зум; ClippingPlanes — только при активной подрезке.
        ModelViewClipMath.OrientedBox poseBox = box ?? BuildFallbackBoxAroundView(view, viewHeight);

        ModelViewClipMath.CameraPose pose = ModelViewClipMath.AlignCameraLikeSection(
          ToVec3(view.ViewDirection),
          ToVec3(view.UpDirection),
          ToVec3(view.Origin),
          poseBox,
          viewHeight);

        if (pose != null && TryWriteOrthogonalCamera(doc, pose, zoomTopLeft, zoomBottomRight, view, target))
        {
          if (box != null)
          {
            BoundingBoxXYZ revitBox = ToBoundingBox(box);
            ClippingPlane[] planes = SectionBoxClipping.TryFromBoundingBox(doc, revitBox);
            if (planes != null)
              target.ClippingPlanes = planes;
          }

          return true;
        }
      }
      catch
      {
        // Ниже — упрощённая камера без clip box
      }

      // Запасной путь: камера строго по виду Revit (взгляд вниз для плана — нормально для Zoom).
      return TryWriteSimpleOrthogonalCamera(doc, view, zoomTopLeft, zoomBottomRight, target);
    }

    /// <summary>
    /// Строит OBB для ClippingPlanes.
    /// Разрез — только при активном crop (+ far clip).
    /// План — глубина из секущего диапазона (View Range); XY всегда из текущего зума.
    /// Секущий диапазон учитывается и без рамки обрезки.
    /// </summary>
    private static ModelViewClipMath.OrientedBox TryBuildOrientedBox(
      View view,
      XYZ zoomTopLeft,
      XYZ zoomBottomRight)
    {
      if (view == null)
        return null;

      if (IsSectionLike(view))
      {
        ModelViewClipMath.OrientedBox fromCrop = TryBuildSectionOrientedBoxFromCrop(view);
        if (fromCrop != null)
          return fromCrop;

        // Фасад часто без активной подрезки / с нулевым far clip — тогда box из зума,
        // иначе в другой модели не создастся временный разрез.
        return TryBuildSectionOrientedBoxFromZoom(view, zoomTopLeft, zoomBottomRight);
      }

      return TryBuildPlanOrientedBox(view, zoomTopLeft, zoomBottomRight);
    }

    /// <summary>OBB разреза/фасада из CropBox + far clip.</summary>
    private static ModelViewClipMath.OrientedBox TryBuildSectionOrientedBoxFromCrop(View view)
    {
      if (view == null || !view.CropBoxActive)
        return null;

      BoundingBoxXYZ sectionCrop = view.CropBox;
      if (sectionCrop == null)
        return null;

      Transform cropTrf = sectionCrop.Transform ?? Transform.Identity;
      double farClip = Math.Abs(
        view.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)?.AsDouble() ?? 0.0);
      if (farClip <= 1e-9)
      {
        // Дальняя подрезка 0 — берём толщину CropBox по локальной Z.
        farClip = Math.Abs(sectionCrop.Max.Z - sectionCrop.Min.Z);
      }

      if (farClip <= 1e-9)
        return null;

      return ModelViewClipMath.CreateSectionBoxFromCrop(
        ToVec3(cropTrf.Origin),
        ToVec3(cropTrf.BasisX),
        ToVec3(cropTrf.BasisY),
        ToVec3(cropTrf.BasisZ),
        ToVec3(sectionCrop.Min),
        ToVec3(sectionCrop.Max),
        farClip);
    }

    /// <summary>
    /// OBB из текущего зума UI и глубины вдоль ViewDirection (для фасада без crop).
    /// </summary>
    private static ModelViewClipMath.OrientedBox TryBuildSectionOrientedBoxFromZoom(
      View view,
      XYZ zoomTopLeft,
      XYZ zoomBottomRight)
    {
      if (view?.RightDirection == null || view.UpDirection == null || view.ViewDirection == null
          || view.Origin == null || zoomTopLeft == null || zoomBottomRight == null)
        return null;

      XYZ right = view.RightDirection.Normalize();
      XYZ up = view.UpDirection.Normalize();
      XYZ depth = view.ViewDirection.Normalize();

      XYZ d0 = zoomTopLeft.Subtract(view.Origin);
      XYZ d1 = zoomBottomRight.Subtract(view.Origin);
      double u0 = d0.DotProduct(right);
      double u1 = d1.DotProduct(right);
      double v0 = d0.DotProduct(up);
      double v1 = d1.DotProduct(up);

      double uMin = Math.Min(u0, u1);
      double uMax = Math.Max(u0, u1);
      double vMin = Math.Min(v0, v1);
      double vMax = Math.Max(v0, v1);
      if (uMax - uMin < 1e-6 || vMax - vMin < 1e-6)
        return null;

      double farClip = Math.Abs(
        view.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)?.AsDouble() ?? 0.0);
      if (farClip <= 1e-9 && view.CropBox != null)
        farClip = Math.Abs(view.CropBox.Max.Z - view.CropBox.Min.Z);
      if (farClip <= 1e-9)
        farClip = Math.Max((vMax - vMin) * 0.5, 10.0);

      // Локальный crop: X=Right, Y=Up, Z=ViewDirection — как у CreateSection.
      return ModelViewClipMath.CreateSectionBoxFromCrop(
        ToVec3(view.Origin),
        ToVec3(right),
        ToVec3(up),
        ToVec3(depth),
        new Vec3(uMin, vMin, 0),
        new Vec3(uMax, vMax, 0),
        farClip);
    }

    /// <summary>
    /// План/потолок: глубина из View Range; XY — из текущего зума UI.
    /// </summary>
    private static ModelViewClipMath.OrientedBox TryBuildPlanOrientedBox(
      View view,
      XYZ zoomTopLeft,
      XYZ zoomBottomRight)
    {
      if (!TryGetPlanLocalFrameFromZoom(
            view,
            zoomTopLeft,
            zoomBottomRight,
            out Transform localTrf,
            out double xMin,
            out double xMax,
            out double yMin,
            out double yMax))
        return null;

      if (!TryGetPlanDepthRange(view, localTrf, out double depthMin, out double depthMax))
        return null;

      return ModelViewClipMath.CreatePlanBoxFromCrop(
        ToVec3(localTrf.Origin),
        ToVec3(localTrf.BasisX),
        ToVec3(localTrf.BasisY),
        ToVec3(localTrf.BasisZ),
        new Vec3(xMin, yMin, 0),
        new Vec3(xMax, yMax, 0),
        depthMin,
        depthMax);
    }

    /// <summary>
    /// Локальная система плана и XY-границы строго по углам текущего зума.
    /// </summary>
    private static bool TryGetPlanLocalFrameFromZoom(
      View view,
      XYZ zoomTopLeft,
      XYZ zoomBottomRight,
      out Transform localTrf,
      out double xMin,
      out double xMax,
      out double yMin,
      out double yMax)
    {
      localTrf = null;
      xMin = xMax = yMin = yMax = 0;

      if (view == null || zoomTopLeft == null || zoomBottomRight == null)
        return false;

      localTrf = BuildPlanViewTransform(view);
      if (localTrf == null)
        return false;

      try
      {
        Transform inv = localTrf.Inverse;
        XYZ tl = inv.OfPoint(zoomTopLeft);
        XYZ br = inv.OfPoint(zoomBottomRight);
        xMin = Math.Min(tl.X, br.X);
        xMax = Math.Max(tl.X, br.X);
        yMin = Math.Min(tl.Y, br.Y);
        yMax = Math.Max(tl.Y, br.Y);
        return xMax - xMin > 1e-6 && yMax - yMin > 1e-6;
      }
      catch
      {
        return false;
      }
    }

    private static Transform BuildPlanViewTransform(View view)
    {
      if (view?.Origin == null || view.RightDirection == null || view.UpDirection == null
          || view.ViewDirection == null)
        return null;

      try
      {
        var trf = Transform.Identity;
        trf.Origin = view.Origin;
        trf.BasisX = view.RightDirection.Normalize();
        trf.BasisY = view.UpDirection.Normalize();
        trf.BasisZ = view.ViewDirection.Normalize();
        return trf;
      }
      catch
      {
        return null;
      }
    }

    /// <summary>
    /// Глубина плана: ViewRange (Top…View Depth) в локальных Z.
    /// </summary>
    private static bool TryGetPlanDepthRange(
      View view,
      Transform localTrf,
      out double depthMin,
      out double depthMax)
    {
      depthMin = 0;
      depthMax = 0;

      if (view is ViewPlan viewPlan)
      {
        try
        {
          PlanViewRange range = viewPlan.GetViewRange();
          if (TryProjectViewRangeToLocalZ(view, localTrf, range, out depthMin, out depthMax))
            return depthMax - depthMin > 1e-6;
        }
        catch
        {
          // ViewRange недоступен — fallback
        }
      }

      // Нет осмысленной глубины — небольшой объём вокруг плоскости вида
      depthMin = -5.0;
      depthMax = 5.0;
      return true;
    }

    /// <summary>
    /// Проецирует Top/ViewDepth ViewRange на локальную ось Z (футы).
    /// Unlimited на Top → Cut; на View Depth → Bottom, затем Cut.
    /// </summary>
    private static bool TryProjectViewRangeToLocalZ(
      View view,
      Transform localTrf,
      PlanViewRange range,
      out double depthMin,
      out double depthMax)
    {
      depthMin = 0;
      depthMax = 0;
      if (view?.Document == null || localTrf == null || range == null)
        return false;

      if (!TryResolveViewRangeWorldElevation(view, range, PlanViewPlane.TopClipPlane, out double topWorld)
          || !TryResolveViewRangeWorldElevation(view, range, PlanViewPlane.ViewDepthPlane, out double depthWorld))
        return false;

      try
      {
        Transform inv = localTrf.Inverse;
        XYZ origin = localTrf.Origin ?? XYZ.Zero;
        XYZ topLocal = inv.OfPoint(new XYZ(origin.X, origin.Y, topWorld));
        XYZ depthLocal = inv.OfPoint(new XYZ(origin.X, origin.Y, depthWorld));

        depthMin = Math.Min(topLocal.Z, depthLocal.Z);
        depthMax = Math.Max(topLocal.Z, depthLocal.Z);
        ModelViewClipMath.EnsureMinLessThanMax(ref depthMin, ref depthMax);
        return depthMax - depthMin > 1e-6;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Мировая отметка плоскости View Range; при Unlimited подставляет Cut/Bottom.
    /// </summary>
    private static bool TryResolveViewRangeWorldElevation(
      View view,
      PlanViewRange range,
      PlanViewPlane plane,
      out double elevation)
    {
      if (TryGetPlaneWorldElevation(view, range, plane, out elevation))
        return true;

      // Unlimited / недоступный уровень — запасные плоскости секущего диапазона.
      if (plane == PlanViewPlane.TopClipPlane)
        return TryGetPlaneWorldElevation(view, range, PlanViewPlane.CutPlane, out elevation);

      if (plane == PlanViewPlane.ViewDepthPlane)
      {
        if (TryGetPlaneWorldElevation(view, range, PlanViewPlane.BottomClipPlane, out elevation))
          return true;
        return TryGetPlaneWorldElevation(view, range, PlanViewPlane.CutPlane, out elevation);
      }

      elevation = 0;
      return false;
    }

    /// <summary>
    /// Мировая отметка плоскости ViewRange с учётом Level Above/Below и Unlimited.
    /// </summary>
    private static bool TryGetPlaneWorldElevation(
      View view,
      PlanViewRange range,
      PlanViewPlane plane,
      out double elevation)
    {
      elevation = 0;
      Document doc = view?.Document;
      if (doc == null || range == null)
        return false;

      ElementId levelId = range.GetLevelId(plane);
      if (levelId == null || levelId == ElementId.InvalidElementId)
        return false;

      // Unlimited не даёт конечной отметки — вызывающий код возьмёт fallback.
      if (levelId == PlanViewRange.Unlimited)
        return false;

      double offset = range.GetOffset(plane);
      Level level = null;

      if (levelId == PlanViewRange.LevelAbove || levelId == PlanViewRange.LevelBelow)
      {
        Level baseLevel = (view as ViewPlan)?.GenLevel;
        if (baseLevel == null)
          return false;

        bool wantAbove = levelId == PlanViewRange.LevelAbove;
        level = FindAdjacentLevel(doc, baseLevel, wantAbove);
      }
      else
      {
        level = doc.GetElement(levelId) as Level;
      }

      if (level == null)
        return false;

      elevation = level.Elevation + offset;
      return true;
    }

    /// <summary>Соседний уровень выше или ниже относительно базового.</summary>
    private static Level FindAdjacentLevel(Document doc, Level baseLevel, bool above)
    {
      if (doc == null || baseLevel == null)
        return null;

      try
      {
        var levels = new FilteredElementCollector(doc)
          .OfClass(typeof(Level))
          .Cast<Level>()
          .OrderBy(l => l.Elevation)
          .ToList();

        if (levels.Count == 0)
          return null;

        if (above)
        {
          return levels
            .Where(l => l.Id != baseLevel.Id && l.Elevation > baseLevel.Elevation + 1e-6)
            .OrderBy(l => l.Elevation)
            .FirstOrDefault();
        }

        return levels
          .Where(l => l.Id != baseLevel.Id && l.Elevation < baseLevel.Elevation - 1e-6)
          .OrderByDescending(l => l.Elevation)
          .FirstOrDefault();
      }
      catch
      {
        return null;
      }
    }

    private static bool IsSectionLike(View view)
    {
      if (view == null)
        return false;

      if (view.ViewType == ViewType.Section || view.ViewType == ViewType.Elevation)
        return true;

      if (view is ViewSection)
        return true;

      try
      {
        if (view.Document?.GetElement(view.GetTypeId()) is ViewFamilyType familyType)
        {
          return familyType.ViewFamily == ViewFamily.Section
            || familyType.ViewFamily == ViewFamily.Elevation;
        }
      }
      catch
      {
        // ignore
      }

      return false;
    }

    private static double ResolveViewHeight(
      View view,
      XYZ zoomTopLeft,
      XYZ zoomBottomRight,
      ModelViewClipMath.OrientedBox box)
    {
      if (zoomTopLeft != null && zoomBottomRight != null)
      {
        XYZ diag = zoomTopLeft.Subtract(zoomBottomRight);
        double alongUp = Math.Abs(diag.DotProduct(view.UpDirection));
        if (alongUp > 1e-6)
          return alongUp;
      }

      if (box != null)
      {
        double h = Math.Abs(box.Max.Y - box.Min.Y);
        if (h > 1e-6)
          return h;
        double w = Math.Abs(box.Max.X - box.Min.X);
        if (w > 1e-6)
          return w;
      }

      return 20.0;
    }

    private static ModelViewClipMath.OrientedBox BuildFallbackBoxAroundView(View view, double viewHeight)
    {
      double half = Math.Max(viewHeight * 0.5, 5.0);
      Vec3 origin = ToVec3(view.Origin);
      Vec3 right = ToVec3(view.RightDirection);
      Vec3 up = ToVec3(view.UpDirection);
      Vec3 dir = ToVec3(view.ViewDirection);
      return new ModelViewClipMath.OrientedBox
      {
        Origin = origin,
        BasisX = ModelViewClipMath.NormalizeOrFallback(right, Vec3.UnitX),
        BasisY = ModelViewClipMath.NormalizeOrFallback(up, Vec3.UnitZ),
        BasisZ = ModelViewClipMath.NormalizeOrFallback(dir, Vec3.UnitY),
        Min = new Vec3(-half, -half, -half),
        Max = new Vec3(half, half, half)
      };
    }

    private static bool TryWriteOrthogonalCamera(
      Document doc,
      ModelViewClipMath.CameraPose pose,
      XYZ zoomTopLeft,
      XYZ zoomBottomRight,
      View view,
      VisualizationInfo target)
    {
      var eye = new XYZ(pose.Eye.X, pose.Eye.Y, pose.Eye.Z);
      // BCF CameraDirection = направление взгляда; Forward из Align = −ViewDirection
      var look = new XYZ(pose.Forward.X, pose.Forward.Y, pose.Forward.Z);
      var up = new XYZ(pose.Up.X, pose.Up.Y, pose.Up.Z);

      // Как BuildCamera: в ConvertBasePoint передаём ViewDirection (−Forward), затем инвертируем Forward
      ViewOrientation3D oriented = RevitUtils.ConvertBasePoint(doc, eye, look.Negate(), up, false);
      if (oriented == null)
        return false;

      XYZ c = oriented.EyePosition;
      XYZ vi = oriented.ForwardDirection;
      XYZ upVec = oriented.UpDirection;

      target.OrthogonalCamera = new OrthogonalCamera
      {
        CameraViewPoint = { X = c.X.ToMeters(), Y = c.Y.ToMeters(), Z = c.Z.ToMeters() },
        CameraUpVector = { X = upVec.X, Y = upVec.Y, Z = upVec.Z },
        CameraDirection = { X = vi.X * -1, Y = vi.Y * -1, Z = vi.Z * -1 },
        ViewToWorldScale = Math.Max(pose.ViewHeight.ToMeters() * 0.5, 0.1),
        AspectRatio = ResolveAspectRatio(view, zoomTopLeft, zoomBottomRight),
        AspectRatioSpecified = true
      };
      target.PerspectiveCamera = null;
      return true;
    }

    /// <summary>
    /// Упрощённая OrthogonalCamera: eye над/перед origin вида, look = −ViewDirection, Up = UpDirection.
    /// Без clip box — чтобы план/разрез не остались без 3D-камеры для Zoom.
    /// </summary>
    private static bool TryWriteSimpleOrthogonalCamera(
      Document doc,
      View view,
      XYZ zoomTopLeft,
      XYZ zoomBottomRight,
      VisualizationInfo target)
    {
      if (view?.ViewDirection == null || view.UpDirection == null || view.Origin == null)
        return false;

      try
      {
        double viewHeight = ResolveViewHeight(view, zoomTopLeft, zoomBottomRight, box: null);
        double eyeDistance = Math.Max(viewHeight * 2.5, 15.0);
        XYZ eye = view.Origin.Add(view.ViewDirection.Multiply(eyeDistance));

        ViewOrientation3D oriented = RevitUtils.ConvertBasePoint(
          doc,
          eye,
          view.ViewDirection,
          view.UpDirection,
          false);
        if (oriented == null)
          return false;

        XYZ c = oriented.EyePosition;
        XYZ vi = oriented.ForwardDirection;
        XYZ upVec = oriented.UpDirection;

        target.OrthogonalCamera = new OrthogonalCamera
        {
          CameraViewPoint = { X = c.X.ToMeters(), Y = c.Y.ToMeters(), Z = c.Z.ToMeters() },
          CameraUpVector = { X = upVec.X, Y = upVec.Y, Z = upVec.Z },
          CameraDirection = { X = vi.X * -1, Y = vi.Y * -1, Z = vi.Z * -1 },
          ViewToWorldScale = Math.Max(viewHeight.ToMeters() * 0.5, 0.1),
          AspectRatio = ResolveAspectRatio(view, zoomTopLeft, zoomBottomRight),
          AspectRatioSpecified = true
        };
        target.PerspectiveCamera = null;
        return true;
      }
      catch
      {
        return false;
      }
    }

    private static double ResolveAspectRatio(View view, XYZ zoomTopLeft, XYZ zoomBottomRight)
    {
      if (view != null && zoomTopLeft != null && zoomBottomRight != null)
      {
        XYZ diag = zoomTopLeft.Subtract(zoomBottomRight);
        double height = Math.Abs(diag.DotProduct(view.UpDirection));
        double width = Math.Abs(diag.DotProduct(view.RightDirection));
        if (height > 1e-6 && width > 1e-6)
          return width / height;
      }

      return 1.0;
    }

    private static BoundingBoxXYZ ToBoundingBox(ModelViewClipMath.OrientedBox box)
    {
      var transform = Transform.Identity;
      transform.Origin = new XYZ(box.Origin.X, box.Origin.Y, box.Origin.Z);
      transform.BasisX = new XYZ(box.BasisX.X, box.BasisX.Y, box.BasisX.Z);
      transform.BasisY = new XYZ(box.BasisY.X, box.BasisY.Y, box.BasisY.Z);
      transform.BasisZ = new XYZ(box.BasisZ.X, box.BasisZ.Y, box.BasisZ.Z);

      return new BoundingBoxXYZ
      {
        Transform = transform,
        Min = new XYZ(box.Min.X, box.Min.Y, box.Min.Z),
        Max = new XYZ(box.Max.X, box.Max.Y, box.Max.Z)
      };
    }

    private static Vec3 ToVec3(XYZ p)
    {
      if (p == null)
        return Vec3.Zero;
      return new Vec3(p.X, p.Y, p.Z);
    }
  }
}
