using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using Bcfier.Annotate.Core;

namespace Bcfier.Annotate.Ui
{
  /// <summary>
  /// Vector glyphs for the tool rail.
  /// Source (MIT): https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Editor/ToolIcons.cs
  /// Undo/Redo paths from: https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Editor/EditorWindow.xaml
  /// </summary>
  public static class SitchToolIcons
  {
    /// <summary>Rail subset matching Sitch RailOrder (without Sticker/Image/Spotlight/Crop).</summary>
    public static readonly (AnnotateToolKind Kind, string Name)[] RailOrder =
    {
      (AnnotateToolKind.Select, "Select"),
      (AnnotateToolKind.Arrow, "Arrow"),
      (AnnotateToolKind.Text, "Text"),
      (AnnotateToolKind.Rectangle, "Rectangle"),
      (AnnotateToolKind.Ellipse, "Ellipse"),
      (AnnotateToolKind.Line, "Line"),
      (AnnotateToolKind.Highlight, "Highlight"),
      (AnnotateToolKind.Blur, "Obscure"),
      (AnnotateToolKind.Number, "Stamp"),
      (AnnotateToolKind.Pen, "Pen"),
    };

    /// <summary>Sitch WidthPresetValues from EditorWindow.xaml.cs.</summary>
    public static readonly double[] WidthPresetValues = { 2, 4, 8, 16, 28 };

    public static FrameworkElement Create(AnnotateToolKind kind) => kind switch
    {
      AnnotateToolKind.Select => Fill("M5,2 L16,10.2 L10.6,11.3 L13.4,17.2 L11.1,18.3 L8.4,12.4 L5,15.6 Z"),
      AnnotateToolKind.Arrow => Fill("M3.6,14.6 L11.2,7 L9.6,5.3 L16,4 L14.7,10.4 L13,8.8 L5.4,16.4 Z"),
      AnnotateToolKind.Text => Text("Aa"),
      AnnotateToolKind.Rectangle => Stroke("M4.5,5.5 H15.5 V14.5 H4.5 Z"),
      AnnotateToolKind.Ellipse => Stroke("M10,4.5 A5.5,5 0 1 1 9.99,4.5 Z"),
      AnnotateToolKind.Line => Stroke("M4.5,15.5 L15.5,4.5"),
      AnnotateToolKind.Highlight => Fill("M6,11.5 L11.5,4.5 L15.5,7.5 L10.5,14 L6.8,14 Z M4,16.5 H16 V18 H4 Z"),
      AnnotateToolKind.Blur => Fill("M4,4 H8 V8 H4 Z M12,4 H16 V8 H12 Z M8,8 H12 V12 H8 Z M4,12 H8 V16 H4 Z M12,12 H16 V16 H12 Z"),
      AnnotateToolKind.Number => StampGlyph(),
      AnnotateToolKind.Pen => Stroke("M3.5,15 C5.5,7 8,16.5 10.5,9 C12,5 14.5,7 16.5,5"),
      _ => Stroke("M4,4 L16,16"),
    };

    // Arrow style glyphs from Sitch ToolIcons.ArrowStyleIcon / DoubleArrowIcon
    // https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Editor/ToolIcons.cs
    public static FrameworkElement ArrowStyleIcon(ArrowStyle style) => style switch
    {
      ArrowStyle.Tapered => Fill("M3,17 L11,8.4 L9.6,7 L16,4 L13,10.4 L11.6,9 L3.8,17.6 Z"),
      ArrowStyle.Filled => Fill("M3,11.5 L10,11.5 L10,14.5 L17,10 L10,5.5 L10,8.5 L3,8.5 Z"),
      ArrowStyle.Open => Stroke("M3,16 L16,4 M16,4 V10 M16,4 H10"),
      // Filled shaft + tip with concave V-notch at the tail (matches ArrowStyle.Concave geometry).
      _ => Fill("M2.2,7 L11.2,7 L11.2,4.6 L17.6,10 L11.2,15.4 L11.2,13 L2.2,13 L5.4,10 Z"),
    };

    public static FrameworkElement DoubleArrowIcon() =>
      Stroke("M3,10 H17 M6.5,6 L3,10 L6.5,14 M13.5,6 L17,10 L13.5,14");

    // Paths copied from Sitch EditorWindow.xaml BtnUndo / BtnRedo
    public static FrameworkElement Undo() =>
      StrokeSized("M8,4 L4,8 L8,12 M4,8 H12 A4,4 0 0 1 16,12 V13", 20, 17, 1.7);

    public static FrameworkElement Redo() =>
      StrokeSized("M12,4 L16,8 L12,12 M16,8 H8 A4,4 0 0 0 4,12 V13", 20, 17, 1.7);

    // Cog / gear (readable as Settings; previous glyph looked like a sun).
    public static FrameworkElement Settings() =>
      Fill("M9.2,1.6 H10.8 L11.3,3.8 L13.2,4.5 L15,3.2 L16.8,5 L15.5,6.8 L16.2,8.7 L18.4,9.2 V10.8 L16.2,11.3 L15.5,13.2 L16.8,15 L15,16.8 L13.2,15.5 L11.3,16.2 L10.8,18.4 H9.2 L8.7,16.2 L6.8,15.5 L5,16.8 L3.2,15 L4.5,13.2 L3.8,11.3 L1.6,10.8 V9.2 L3.8,8.7 L4.5,6.8 L3.2,5 L5,3.2 L6.8,4.5 L8.7,3.8 Z M10,7.2 A2.8,2.8 0 1 1 9.99,7.2 Z");

    public static FrameworkElement Save() =>
      Stroke("M4.5,3.5 H13.5 L16.5,6.5 V16.5 H4.5 Z M7,3.5 V8 H13 V3.5 M7,12.5 H13", 1.6);

    public static FrameworkElement Copy() =>
      Stroke("M7,3.5 H15 V12.5 H7 Z M5,5.5 H4 V16.5 H12.5 V15.5", 1.6);

    public static FrameworkElement Close() =>
      Stroke("M5.5,5.5 L14.5,14.5 M14.5,5.5 L5.5,14.5", 1.7);

    /// <summary>
    /// 12-wedge rainbow color wheel (picker affordance), similar to common “Colors” toolbar icons.
    /// </summary>
    public static FrameworkElement ColorWheel(double size = 18)
    {
      // Clockwise from top: yellow → orange → red → magenta → violet → blue → cyan → greens.
      Color[] wedges =
      {
        Color.FromRgb(0xF5, 0xD0, 0x3B),
        Color.FromRgb(0xF0, 0xA0, 0x28),
        Color.FromRgb(0xE8, 0x5D, 0x2C),
        Color.FromRgb(0xD9, 0x2B, 0x4A),
        Color.FromRgb(0xC0, 0x2A, 0x8A),
        Color.FromRgb(0x7B, 0x2C, 0xBF),
        Color.FromRgb(0x2F, 0x4B, 0xC7),
        Color.FromRgb(0x1E, 0x88, 0xE5),
        Color.FromRgb(0x12, 0xA3, 0xA8),
        Color.FromRgb(0x1A, 0xA3, 0x5A),
        Color.FromRgb(0x4C, 0xAF, 0x50),
        Color.FromRgb(0x9C, 0xC9, 0x2F),
      };

      var canvas = new Canvas
      {
        Width = size,
        Height = size,
        IsHitTestVisible = false,
        SnapsToDevicePixels = true
      };

      double cx = size * 0.5;
      double cy = size * 0.5;
      double radius = size * 0.5 - 0.4;
      const int n = 12;
      double step = 2 * Math.PI / n;
      double start = -Math.PI / 2;

      for (int i = 0; i < n; i++)
      {
        double a0 = start + i * step;
        double a1 = a0 + step;
        var fig = new PathFigure
        {
          StartPoint = new Point(cx, cy),
          IsClosed = true,
          IsFilled = true
        };
        fig.Segments.Add(new LineSegment(Polar(cx, cy, radius, a0), true));
        fig.Segments.Add(new ArcSegment(
          Polar(cx, cy, radius, a1),
          new Size(radius, radius),
          0,
          isLargeArc: false,
          SweepDirection.Clockwise,
          isStroked: true));

        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        geo.Freeze();

        var brush = new SolidColorBrush(wedges[i]);
        brush.Freeze();
        canvas.Children.Add(new Path
        {
          Data = geo,
          Fill = brush,
          Stroke = brush,
          StrokeThickness = 0.4
        });
      }

      return canvas;
    }

    private static Point Polar(double cx, double cy, double r, double angle) =>
      new Point(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle));

    private static Path Fill(string data)
    {
      var p = new Path
      {
        Data = Geometry.Parse(data),
        Width = 20,
        Height = 20,
        Stretch = Stretch.None,
      };
      Bind(p, Path.FillProperty);
      return p;
    }

    private static Path Stroke(string data, double thickness = 1.7) =>
      StrokeSized(data, 20, 20, thickness);

    private static Path StrokeSized(string data, double width, double height, double thickness)
    {
      var p = new Path
      {
        Data = Geometry.Parse(data),
        Width = width,
        Height = height,
        Stretch = Stretch.None,
        StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
      };
      Bind(p, Shape.StrokeProperty);
      return p;
    }

    private static TextBlock Text(string s)
    {
      var t = new TextBlock
      {
        Text = s,
        FontSize = 13,
        FontWeight = FontWeights.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
      };
      Bind(t, TextBlock.ForegroundProperty);
      return t;
    }

    private static FrameworkElement StampGlyph()
    {
      var grid = new Grid { Width = 20, Height = 20 };
      var circle = new Path
      {
        Data = Geometry.Parse("M10,3.5 A6.5,6.5 0 1 1 9.99,3.5 Z"),
        StrokeThickness = 1.7,
        Stretch = Stretch.None,
      };
      Bind(circle, Shape.StrokeProperty);
      var check = new Path
      {
        Data = Geometry.Parse("M7,10.2 L9.2,12.4 L13.4,7.8"),
        StrokeThickness = 1.7,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Stretch = Stretch.None,
      };
      Bind(check, Shape.StrokeProperty);
      grid.Children.Add(circle);
      grid.Children.Add(check);
      return grid;
    }

    private static void Bind(FrameworkElement el, DependencyProperty prop)
    {
      el.SetBinding(prop, new Binding("Foreground")
      {
        RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ContentControl), 1),
      });
    }
  }
}
