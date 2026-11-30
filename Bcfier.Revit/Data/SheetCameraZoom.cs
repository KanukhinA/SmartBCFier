using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Bcfier.Bcf.Bcf2;
using Point = Bcfier.Bcf.Bcf2.Point;

namespace Bcfier.Revit.Data
{
  /// <summary>
  /// Запись и восстановление прямоугольника зума SheetCamera (метры + Project Base Point).
  /// </summary>
  public static class SheetCameraZoom
  {
    /// <summary>Model feet → BCF Point (метры, shared), как у камеры.</summary>
    public static Point ToBcfPoint(Document doc, XYZ modelPoint)
    {
      if (modelPoint == null)
        return new Point();

      XYZ shared = RevitUtils.ConvertPointBasePoint(doc, modelPoint, false) ?? modelPoint;
      return new Point
      {
        X = shared.X.ToMeters(),
        Y = shared.Y.ToMeters(),
        Z = shared.Z.ToMeters()
      };
    }

    /// <summary>BCF Point → model feet с обратным Project Base Point.</summary>
    public static XYZ FromBcfPoint(Document doc, Point point)
    {
      if (point == null)
        return null;

      XYZ feet = RevitUtils.GetRevitXYZ(point);
      if (feet == null)
        return null;

      return RevitUtils.ConvertPointBasePoint(doc, feet, true) ?? feet;
    }

    public static bool HasValidCorners(SheetCamera sheetCamera)
    {
      if (sheetCamera?.TopLeft == null || sheetCamera.BottomRight == null)
        return false;

      XYZ a = new XYZ(sheetCamera.TopLeft.X, sheetCamera.TopLeft.Y, sheetCamera.TopLeft.Z);
      XYZ b = new XYZ(sheetCamera.BottomRight.X, sheetCamera.BottomRight.Y, sheetCamera.BottomRight.Z);
      return a.DistanceTo(b) > 1e-9;
    }

    /// <summary>
    /// Зум к сохранённому прямоугольнику; точки проецируются на плоскость целевого вида.
    /// </summary>
    public static bool TryApply(
      UIDocument uidoc,
      Document doc,
      View view,
      SheetCamera sheetCamera)
    {
      if (uidoc == null || doc == null || view == null || !HasValidCorners(sheetCamera))
        return false;

      XYZ topLeft = FromBcfPoint(doc, sheetCamera.TopLeft);
      XYZ bottomRight = FromBcfPoint(doc, sheetCamera.BottomRight);
      if (topLeft == null || bottomRight == null)
        return false;

      topLeft = ProjectOntoViewPlane(view, topLeft);
      bottomRight = ProjectOntoViewPlane(view, bottomRight);
      if (topLeft.DistanceTo(bottomRight) < 1e-6)
        return false;

      return ZoomUiView(uidoc, view.Id, topLeft, bottomRight);
    }

    /// <summary>
    /// Запасной зум по OrthogonalCamera (половина высоты кадра), если углов SheetCamera нет.
    /// </summary>
    public static bool TryApplyFromOrthogonalCamera(
      UIDocument uidoc,
      Document doc,
      View view,
      OrthogonalCamera camera)
    {
      if (uidoc == null || doc == null || view == null || camera?.CameraViewPoint == null)
        return false;

      XYZ eye = FromBcfPoint(doc, new Point
      {
        X = camera.CameraViewPoint.X,
        Y = camera.CameraViewPoint.Y,
        Z = camera.CameraViewPoint.Z
      });
      if (eye == null)
        return false;

      double halfMeters = camera.ViewToWorldScale;
      if (halfMeters < 0.05 || double.IsNaN(halfMeters))
        halfMeters = 5.0;

      double half = halfMeters.ToFeet();
      XYZ center = ProjectOntoViewPlane(view, eye);
      XYZ topLeft = center
        .Add(view.UpDirection.Multiply(half))
        .Subtract(view.RightDirection.Multiply(half));
      XYZ bottomRight = center
        .Subtract(view.UpDirection.Multiply(half))
        .Add(view.RightDirection.Multiply(half));

      return ZoomUiView(uidoc, view.Id, topLeft, bottomRight);
    }

    /// <summary>
    /// Проекция точки на плоскость вида (Right × Up), чтобы зум совпал на другом уровне/плане.
    /// </summary>
    public static XYZ ProjectOntoViewPlane(View view, XYZ point)
    {
      if (view == null || point == null)
        return point;

      try
      {
        XYZ origin = view.Origin ?? XYZ.Zero;
        XYZ right = view.RightDirection;
        XYZ up = view.UpDirection;
        if (right == null || up == null || right.IsZeroLength() || up.IsZeroLength())
          return point;

        right = right.Normalize();
        up = up.Normalize();
        XYZ delta = point.Subtract(origin);
        double u = delta.DotProduct(right);
        double v = delta.DotProduct(up);
        return origin.Add(right.Multiply(u)).Add(up.Multiply(v));
      }
      catch
      {
        return point;
      }
    }

    /// <summary>
    /// Зум вкладки вида. Сразу и ещё раз на ближайшем Idling:
    /// после смены ActiveView UIView часто ещё нет, а первый ZoomAndCenterRectangle игнорируется.
    /// </summary>
    public static bool ZoomUiView(UIDocument uidoc, ElementId viewId, XYZ topLeft, XYZ bottomRight)
    {
      if (uidoc == null || viewId == null || topLeft == null || bottomRight == null)
        return false;

      bool applied = TryZoomNow(uidoc, viewId, topLeft, bottomRight);
      if (ScheduleDeferredZoom(uidoc, viewId, topLeft, bottomRight))
        return true;

      return applied;
    }

    private static bool TryZoomNow(UIDocument uidoc, ElementId viewId, XYZ topLeft, XYZ bottomRight)
    {
      UIView uiView = uidoc.GetOpenUIViews()?.FirstOrDefault(open => open.ViewId == viewId);
      if (uiView == null)
        return false;

      uiView.ZoomAndCenterRectangle(topLeft, bottomRight);
      uiView.ZoomAndCenterRectangle(topLeft, bottomRight);
      return true;
    }

    private static bool ScheduleDeferredZoom(
      UIDocument uidoc,
      ElementId viewId,
      XYZ topLeft,
      XYZ bottomRight)
    {
      UIApplication app = uidoc.Application;
      if (app == null)
        return false;

      // Фасад/разрез: UIView может появиться не на первом Idling после смены ActiveView.
      int remainingAttempts = 4;
      EventHandler<IdlingEventArgs> handler = null;
      handler = (sender, args) =>
      {
        bool applied = TryZoomNow(uidoc, viewId, topLeft, bottomRight);
        remainingAttempts--;
        if (applied || remainingAttempts <= 0)
          app.Idling -= handler;
      };
      app.Idling += handler;
      return true;
    }
  }
}
