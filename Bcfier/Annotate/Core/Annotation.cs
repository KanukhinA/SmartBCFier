using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bcfier.Annotate.Core
{
  public abstract class Annotation
  {
    public Color Stroke { get; set; } = Color.FromRgb(0x00, 0x5E, 0x96);
    public double Thickness { get; set; } = 3;

    public abstract Annotation Clone();
    /// <param name="highQuality">
    /// False for live draft preview (e.g. cheap blur placeholder). True for committed layer / Flatten.
    /// </param>
    public abstract void Render(DrawingContext dc, BitmapSource baseImage, bool highQuality = true);
    public abstract Rect Bounds { get; }
    public virtual void MoveBy(Vector delta) { }
  }

  /// <summary>
  /// Arrow styles from Sitch (MIT):
  /// https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Core/AnnotationShapes.cs
  /// </summary>
  public enum ArrowStyle
  {
    Tapered,
    Filled,
    Open,
    Concave
  }

  /// <summary>
  /// Skitch-style arrow (A=Start tail, B=End tip). Geometry ported from Sitch ArrowAnnotation.
  /// Source: https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Core/AnnotationShapes.cs
  /// </summary>
  public sealed class ArrowAnnotation : Annotation
  {
    public Point Start { get; set; }
    public Point End { get; set; }
    public ArrowStyle Style { get; set; } = ArrowStyle.Tapered;
    public bool DoubleHeaded { get; set; }

    public override Rect Bounds
    {
      get
      {
        double x1 = Math.Min(Start.X, End.X);
        double y1 = Math.Min(Start.Y, End.Y);
        double pad = Math.Max(8, Thickness * 2);
        return new Rect(x1 - pad, y1 - pad, Math.Abs(End.X - Start.X) + pad * 2, Math.Abs(End.Y - Start.Y) + pad * 2);
      }
    }

    public override Annotation Clone() =>
      new ArrowAnnotation
      {
        Start = Start,
        End = End,
        Stroke = Stroke,
        Thickness = Thickness,
        Style = Style,
        DoubleHeaded = DoubleHeaded
      };

    public override void MoveBy(Vector delta)
    {
      Start += delta;
      End += delta;
    }

    public override void Render(DrawingContext dc, BitmapSource baseImage, bool highQuality = true)
    {
      Vector v = End - Start;
      double len = v.Length;
      if (len < 2)
        return;
      Vector dir = v / len;
      Vector perp = new Vector(-dir.Y, dir.X);
      double w = Math.Max(2, Thickness);
      var brush = new SolidColorBrush(Stroke);

      // Head scales with drag length; lo/hi stay ordered; maxHead keeps head < shaft.
      double ratio = DoubleHeaded ? 0.24 : 0.30;
      double lo = Math.Max(6, w * 1.05);
      double hi = Math.Max(lo, w * 3.4);
      double headLen = Clamp(len * ratio, lo, hi);
      double maxHead = DoubleHeaded ? len * 0.22 : len * 0.42;
      if (headLen > maxHead)
        headLen = Math.Max(2, maxHead);
      double headHalf = headLen * 0.42;

      switch (Style)
      {
        case ArrowStyle.Tapered:
          dc.DrawGeometry(brush, null, TaperedGeometry(Start, End, dir, perp, w, headLen, headHalf, DoubleHeaded));
          break;

        case ArrowStyle.Filled:
        {
          double shaft = w * 0.42;
          var geo = new StreamGeometry();
          using (StreamGeometryContext g = geo.Open())
          {
            Point tail = DoubleHeaded ? Start + dir * headLen : Start;
            Point headBase = End - dir * headLen;
            g.BeginFigure(tail + perp * shaft, true, true);
            g.LineTo(headBase + perp * shaft, false, false);
            g.LineTo(headBase + perp * headHalf, false, false);
            g.LineTo(End, false, false);
            g.LineTo(headBase - perp * headHalf, false, false);
            g.LineTo(headBase - perp * shaft, false, false);
            g.LineTo(tail - perp * shaft, false, false);
            if (DoubleHeaded)
            {
              g.LineTo(Start + dir * headLen - perp * headHalf, false, false);
              g.LineTo(Start, false, false);
              g.LineTo(Start + dir * headLen + perp * headHalf, false, false);
            }
          }
          geo.Freeze();
          dc.DrawGeometry(brush, null, geo);
          break;
        }

        case ArrowStyle.Open:
        {
          var pen = new Pen(brush, Math.Max(2, w * 0.45))
          {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
          };
          dc.DrawLine(pen, Start, End);
          DrawOpenHead(dc, pen, End, dir, perp, headLen, headHalf * 1.2);
          if (DoubleHeaded)
            DrawOpenHead(dc, pen, Start, -dir, perp, headLen, headHalf * 1.2);
          break;
        }

        case ArrowStyle.Concave:
        {
          // Filled shaft + tip; concave V-notch at the tail (Skitch/Sitch style).
          double shaft = w * 0.55;
          Point headBase = End - dir * headLen;
          double notchDepth = Math.Min(headLen * 0.28, Math.Max(shaft * 2.2, len * 0.08));
          var geo = new StreamGeometry();
          using (StreamGeometryContext g = geo.Open())
          {
            if (DoubleHeaded)
            {
              Point tailBase = Start + dir * headLen;
              g.BeginFigure(Start, true, true);
              g.LineTo(tailBase + perp * headHalf, false, false);
              g.LineTo(tailBase + perp * shaft, false, false);
              g.LineTo(headBase + perp * shaft, false, false);
              g.LineTo(headBase + perp * headHalf, false, false);
              g.LineTo(End, false, false);
              g.LineTo(headBase - perp * headHalf, false, false);
              g.LineTo(headBase - perp * shaft, false, false);
              g.LineTo(tailBase - perp * shaft, false, false);
              g.LineTo(tailBase - perp * headHalf, false, false);
            }
            else
            {
              Point notch = Start + dir * notchDepth;
              g.BeginFigure(Start + perp * shaft, true, true);
              g.LineTo(headBase + perp * shaft, false, false);
              g.LineTo(headBase + perp * headHalf, false, false);
              g.LineTo(End, false, false);
              g.LineTo(headBase - perp * headHalf, false, false);
              g.LineTo(headBase - perp * shaft, false, false);
              g.LineTo(Start - perp * shaft, false, false);
              g.LineTo(notch, false, false);
            }
          }
          geo.Freeze();
          dc.DrawGeometry(brush, null, geo);
          break;
        }
      }
    }

    private static Geometry TaperedGeometry(
      Point a, Point b, Vector dir, Vector perp,
      double w, double headLen, double headHalf, bool doubleHeaded)
    {
      double tailHalf = w * 0.5;
      double neck = Math.Max(1.4, w * 0.17);
      Point headBase = b - dir * headLen;
      Point barbBack = headBase - dir * (headLen * 0.10);

      var geo = new StreamGeometry();
      using (StreamGeometryContext g = geo.Open())
      {
        if (doubleHeaded)
        {
          Point tailBase = a + dir * headLen;
          Point tailBarb = tailBase + dir * (headLen * 0.10);
          Point mid = tailBase + (headBase - tailBase) * 0.5;
          double belly = Math.Max(neck * 1.6, tailHalf * 0.5);

          g.BeginFigure(tailBase + perp * neck, true, true);
          g.QuadraticBezierTo(mid + perp * belly, headBase + perp * neck, false, false);
          g.LineTo(barbBack + perp * headHalf, false, false);
          g.LineTo(b, false, false);
          g.LineTo(barbBack - perp * headHalf, false, false);
          g.LineTo(headBase - perp * neck, false, false);
          g.QuadraticBezierTo(mid - perp * belly, tailBase - perp * neck, false, false);
          g.LineTo(tailBarb - perp * headHalf, false, false);
          g.LineTo(a, false, false);
          g.LineTo(tailBarb + perp * headHalf, false, false);
        }
        else
        {
          Point ctrlBase = a + (headBase - a) * 0.58;
          double ctrlOff = neck + (tailHalf - neck) * 0.22;

          g.BeginFigure(a + perp * tailHalf, true, true);
          g.QuadraticBezierTo(ctrlBase + perp * ctrlOff, headBase + perp * neck, false, false);
          g.LineTo(barbBack + perp * headHalf, false, false);
          g.LineTo(b, false, false);
          g.LineTo(barbBack - perp * headHalf, false, false);
          g.LineTo(headBase - perp * neck, false, false);
          g.QuadraticBezierTo(ctrlBase - perp * ctrlOff, a - perp * tailHalf, false, false);
        }
      }
      geo.Freeze();
      return geo;
    }

    private static void DrawOpenHead(
      DrawingContext dc, Pen pen, Point tip, Vector dir, Vector perp,
      double headLen, double headHalf)
    {
      Point back = tip - dir * headLen;
      dc.DrawLine(pen, tip, back + perp * headHalf);
      dc.DrawLine(pen, tip, back - perp * headHalf);
    }

    private static double Clamp(double v, double min, double max) =>
      v < min ? min : (v > max ? max : v);
  }

  public sealed class ShapeAnnotation : Annotation
  {
    public Point Start { get; set; }
    public Point End { get; set; }
    public bool IsEllipse { get; set; }
    public bool IsLine { get; set; }

    public override Rect Bounds
    {
      get
      {
        double x1 = Math.Min(Start.X, End.X);
        double y1 = Math.Min(Start.Y, End.Y);
        return new Rect(x1, y1, Math.Abs(End.X - Start.X), Math.Abs(End.Y - Start.Y));
      }
    }

    public override Annotation Clone() =>
      new ShapeAnnotation
      {
        Start = Start,
        End = End,
        IsEllipse = IsEllipse,
        IsLine = IsLine,
        Stroke = Stroke,
        Thickness = Thickness
      };

    public override void MoveBy(Vector delta)
    {
      Start += delta;
      End += delta;
    }

    public override void Render(DrawingContext dc, BitmapSource baseImage, bool highQuality = true)
    {
      var pen = new Pen(new SolidColorBrush(Stroke), Thickness)
      {
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round
      };
      if (IsLine)
      {
        dc.DrawLine(pen, Start, End);
        return;
      }
      Rect r = Bounds;
      if (IsEllipse)
        dc.DrawEllipse(null, pen, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2);
      else
        dc.DrawRectangle(null, pen, r);
    }
  }

  public sealed class PenAnnotation : Annotation
  {
    public bool IsHighlight { get; set; }
    public PointCollection Points { get; set; } = new PointCollection();

    public override Rect Bounds
    {
      get
      {
        if (Points == null || Points.Count == 0)
          return Rect.Empty;
        double minX = Points[0].X, maxX = Points[0].X, minY = Points[0].Y, maxY = Points[0].Y;
        foreach (Point p in Points)
        {
          minX = Math.Min(minX, p.X);
          maxX = Math.Max(maxX, p.X);
          minY = Math.Min(minY, p.Y);
          maxY = Math.Max(maxY, p.Y);
        }
        return new Rect(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
      }
    }

    public override Annotation Clone()
    {
      var c = new PenAnnotation { Stroke = Stroke, Thickness = Thickness, IsHighlight = IsHighlight };
      foreach (Point p in Points)
        c.Points.Add(p);
      return c;
    }

    public override void MoveBy(Vector delta)
    {
      for (int i = 0; i < Points.Count; i++)
        Points[i] = Points[i] + delta;
    }

    public override void Render(DrawingContext dc, BitmapSource baseImage, bool highQuality = true)
    {
      if (Points == null || Points.Count < 2)
        return;
      var geo = new StreamGeometry();
      using (StreamGeometryContext ctx = geo.Open())
      {
        ctx.BeginFigure(Points[0], false, false);
        for (int i = 1; i < Points.Count; i++)
          ctx.LineTo(Points[i], true, true);
      }
      geo.Freeze();
      Color c = Stroke;
      if (IsHighlight)
        c = Color.FromArgb(0x88, c.R, c.G, c.B);
      double thick = IsHighlight ? Math.Max(Thickness * 3, 12) : Thickness;
      var pen = new Pen(new SolidColorBrush(c), thick)
      {
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round,
        LineJoin = PenLineJoin.Round
      };
      dc.DrawGeometry(null, pen, geo);
    }
  }

  public sealed class TextAnnotation : Annotation
  {
    public Point Origin { get; set; }
    public string Text { get; set; } = string.Empty;
    /// <summary>Document pixels — same meaning as Sitch TextAnnotation.FontSize.</summary>
    public double FontSize { get; set; } = 28;

    public override Rect Bounds
    {
      get
      {
        var ft = CreateFormatted();
        double w = Math.Max(24, ft.Width + 4);
        double h = Math.Max(FontSize * 1.2, ft.Height + 4);
        return new Rect(Origin, new Size(w, h));
      }
    }

    public override Annotation Clone() =>
      new TextAnnotation
      {
        Origin = Origin,
        Text = Text,
        FontSize = FontSize,
        Stroke = Stroke,
        Thickness = Thickness
      };

    public override void MoveBy(Vector delta) => Origin += delta;

    public override void Render(DrawingContext dc, BitmapSource baseImage, bool highQuality = true)
    {
      if (string.IsNullOrEmpty(Text))
        return;
      dc.DrawText(CreateFormatted(), Origin);
    }

    public bool HitTest(Point p)
    {
      Rect b = Bounds;
      b.Inflate(4, 4);
      return b.Contains(p);
    }

    private FormattedText CreateFormatted()
    {
      string sample = string.IsNullOrEmpty(Text) ? " " : Text;
      return new FormattedText(
        sample,
        System.Globalization.CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight,
        new Typeface("Segoe UI"),
        Math.Max(6, FontSize),
        new SolidColorBrush(Stroke),
        1.25);
    }
  }

  public sealed class NumberAnnotation : Annotation
  {
    public Point Center { get; set; }
    public int Number { get; set; } = 1;
    public double Radius { get; set; } = 14;

    public override Rect Bounds =>
      new Rect(Center.X - Radius, Center.Y - Radius, Radius * 2, Radius * 2);

    public override Annotation Clone() =>
      new NumberAnnotation
      {
        Center = Center,
        Number = Number,
        Radius = Radius,
        Stroke = Stroke,
        Thickness = Thickness
      };

    public override void MoveBy(Vector delta) => Center += delta;

    public override void Render(DrawingContext dc, BitmapSource baseImage, bool highQuality = true)
    {
      var fill = new SolidColorBrush(Stroke);
      dc.DrawEllipse(fill, null, Center, Radius, Radius);
      var ft = new FormattedText(
        Number.ToString(),
        System.Globalization.CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight,
        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
        Math.Max(10, Radius),
        Brushes.White,
        1.25);
      dc.DrawText(ft, new Point(Center.X - ft.Width / 2, Center.Y - ft.Height / 2));
    }
  }

  public sealed class BlurAnnotation : Annotation
  {
    public Point Start { get; set; }
    public Point End { get; set; }

    public override Rect Bounds
    {
      get
      {
        double x1 = Math.Min(Start.X, End.X);
        double y1 = Math.Min(Start.Y, End.Y);
        return new Rect(x1, y1, Math.Abs(End.X - Start.X), Math.Abs(End.Y - Start.Y));
      }
    }

    public override Annotation Clone() =>
      new BlurAnnotation { Start = Start, End = End, Stroke = Stroke, Thickness = Thickness };

    public override void MoveBy(Vector delta)
    {
      Start += delta;
      End += delta;
    }

    public override void Render(DrawingContext dc, BitmapSource baseImage, bool highQuality = true)
    {
      Rect r = Bounds;
      if (r.Width < 2 || r.Height < 2 || baseImage == null)
        return;

      // Live draft: flat placeholder — CroppedBitmap/TransformedBitmap every mouse move is too costly.
      if (!highQuality)
      {
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(160, 90, 101, 112)), null, r);
        return;
      }

      // Pixelate: draw scaled-down crop stretched back
      int px = Math.Max(1, (int)(r.Width / 12));
      int py = Math.Max(1, (int)(r.Height / 12));
      try
      {
        var cropped = new CroppedBitmap(baseImage, new Int32Rect(
          (int)Math.Max(0, Math.Min(baseImage.PixelWidth - 1, r.X)),
          (int)Math.Max(0, Math.Min(baseImage.PixelHeight - 1, r.Y)),
          (int)Math.Max(1, Math.Min(baseImage.PixelWidth - r.X, r.Width)),
          (int)Math.Max(1, Math.Min(baseImage.PixelHeight - r.Y, r.Height))));
        var scaled = new TransformedBitmap(cropped, new ScaleTransform(
          (double)px / cropped.PixelWidth,
          (double)py / cropped.PixelHeight));
        scaled.Freeze();
        var back = new TransformedBitmap(scaled, new ScaleTransform(
          r.Width / px,
          r.Height / py));
        back.Freeze();
        dc.DrawImage(back, r);
      }
      catch
      {
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(160, 90, 101, 112)), null, r);
      }
    }
  }
}
