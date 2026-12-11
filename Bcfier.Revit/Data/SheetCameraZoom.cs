using System;
using System.Collections.Generic;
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

      double halfHeight = halfMeters.ToFeet();
      double aspect = camera.AspectRatioSpecified && camera.AspectRatio > 0.05
        ? camera.AspectRatio
        : 1.0;
      double halfWidth = halfHeight * aspect;

      XYZ center = ProjectOntoViewPlane(view, eye);
      XYZ topLeft = center
        .Add(view.UpDirection.Multiply(halfHeight))
        .Subtract(view.RightDirection.Multiply(halfWidth));
      XYZ bottomRight = center
        .Subtract(view.UpDirection.Multiply(halfHeight))
        .Add(view.RightDirection.Multiply(halfWidth));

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
    /// Зум вкладки вида. Сразу; Idling только если UIView ещё не готов
    /// (после ActiveView, особенно Revit 2026).
    /// </summary>
    public static bool ZoomUiView(UIDocument uidoc, ElementId viewId, XYZ topLeft, XYZ bottomRight)
    {
      if (uidoc == null || viewId == null || topLeft == null || bottomRight == null)
        return false;

      if (TryZoomNow(uidoc, viewId, topLeft, bottomRight))
        return true;

      return ScheduleDeferredZoom(uidoc, viewId, topLeft, bottomRight);
    }

    private static bool TryZoomNow(UIDocument uidoc, ElementId viewId, XYZ topLeft, XYZ bottomRight)
    {
      UIView uiView = uidoc.GetOpenUIViews()?.FirstOrDefault(open => open.ViewId == viewId);
      if (uiView == null)
        return false;

      try
      {
        uiView.ZoomAndCenterRectangle(topLeft, bottomRight);
      }
      catch
      {
        return false;
      }

      View view = uidoc.Document?.GetElement(viewId) as View;
      return ZoomMatchesTarget(uiView, view, topLeft, bottomRight);
    }

    /// <summary>
    /// UIView принял зум: лимитирующая ось (высота или ширина) близка к целевой.
    /// Сравнение диагоналей нельзя — в широком окне видимая область шире квадрата цели.
    /// </summary>
    private static bool ZoomMatchesTarget(UIView uiView, View view, XYZ topLeft, XYZ bottomRight)
    {
      if (uiView == null || topLeft == null || bottomRight == null)
        return false;

      IList<XYZ> corners;
      try
      {
        corners = uiView.GetZoomCorners();
      }
      catch
      {
        return false;
      }

      if (corners == null || corners.Count < 2 || corners[0] == null || corners[1] == null)
        return false;

      XYZ up = view?.UpDirection;
      XYZ right = view?.RightDirection;
      if (up == null || right == null || up.IsZeroLength() || right.IsZeroLength())
      {
        double targetDiag = topLeft.DistanceTo(bottomRight);
        double actualDiag = corners[0].DistanceTo(corners[1]);
        if (targetDiag < 1e-6 || actualDiag < 1e-6)
          return false;
        double diagRatio = actualDiag / targetDiag;
        return diagRatio > 0.65 && diagRatio < 1.6;
      }

      up = up.Normalize();
      right = right.Normalize();
      XYZ targetDelta = topLeft.Subtract(bottomRight);
      XYZ actualDelta = corners[0].Subtract(corners[1]);

      double targetH = Math.Abs(targetDelta.DotProduct(up));
      double targetW = Math.Abs(targetDelta.DotProduct(right));
      double actualH = Math.Abs(actualDelta.DotProduct(up));
      double actualW = Math.Abs(actualDelta.DotProduct(right));
      if (targetH < 1e-6 && targetW < 1e-6)
        return false;
      if (actualH < 1e-6 && actualW < 1e-6)
        return false;

      double hRatio = targetH > 1e-6 ? actualH / targetH : double.MaxValue;
      double wRatio = targetW > 1e-6 ? actualW / targetW : double.MaxValue;
      double limiting = Math.Min(hRatio, wRatio);
      return limiting > 0.75 && limiting < 1.3;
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

      // После ActiveView UIView может стабилизироваться не на первом Idling (Revit 2026).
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
