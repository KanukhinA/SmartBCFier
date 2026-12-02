using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Bcfier.Annotate.Core;

namespace Bcfier.Annotate.Ui
{
  public sealed class AnnotateCanvas : FrameworkElement
  {
    private AnnotationDocument _doc;
    private AnnotateToolKind _tool = AnnotateToolKind.Arrow;
    private Annotation _draft;
    private bool _drawing;
    private Point _start;
    private PenAnnotation _penDraft;
    private Annotation _selected;
    private bool _moving;
    private Point _moveLast;
    private bool _movePushedUndo;

    private static readonly Pen SelectionOutlinePen;

    static AnnotateCanvas()
    {
      SelectionOutlinePen = new Pen(new SolidColorBrush(Color.FromRgb(0x0D, 0xA9, 0xCA)), 1.5)
      {
        DashStyle = DashStyles.Dash
      };
      SelectionOutlinePen.Freeze();
    }

    public AnnotateToolKind Tool
    {
      get => _tool;
      set => _tool = value;
    }

    public AnnotationDocument Document
    {
      get => _doc;
      set
      {
        if (_doc != null)
          _doc.Changed -= OnDocChanged;
        _doc = value;
        if (_doc != null)
          _doc.Changed += OnDocChanged;
        InvalidateVisual();
      }
    }

    /// <summary>Text currently edited inline — skipped in paint so EditBox is the only source.</summary>
    public TextAnnotation EditingText { get; set; }

    /// <summary>Doc-space click for Text tool (new or hit existing).</summary>
    public event Action<Point> RequestTextEdit;

    /// <summary>Double-click on an existing text annotation — edit in place.</summary>
    public event Action<TextAnnotation> RequestEditExistingText;

    public double ViewScale => GetScale();

    public Point DocToView(Point doc) =>
      new Point(doc.X * GetScale(), doc.Y * GetScale());

    protected override void OnRender(DrawingContext drawingContext)
    {
      base.OnRender(drawingContext);
      if (_doc == null)
        return;

      double scale = GetScale();
      drawingContext.PushTransform(new ScaleTransform(scale, scale));

      Annotation exclude = EditingText;
      bool redrawExclude = false;
      if (_moving && _selected != null && EditingText == null)
      {
        exclude = _selected;
        redrawExclude = true;
      }

      _doc.RenderPreview(drawingContext, _draft, exclude, redrawExclude);

      if (_selected != null && _tool == AnnotateToolKind.Select)
      {
        Rect b = _selected.Bounds;
        var pen = new Pen(SelectionOutlinePen.Brush, 1.5 / scale)
        {
          DashStyle = DashStyles.Dash
        };
        drawingContext.DrawRectangle(null, pen, b);
      }
      drawingContext.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
      base.OnMouseLeftButtonDown(e);
      if (_doc == null)
        return;

      Point p = ToDoc(e.GetPosition(this));

      // Double-click existing text → inline edit (any tool).
      if (e.ClickCount >= 2)
      {
        TextAnnotation hit = FindTextAt(p);
        if (hit != null)
        {
          _moving = false;
          _movePushedUndo = false;
          _drawing = false;
          _draft = null;
          _penDraft = null;
          if (IsMouseCaptured)
            ReleaseMouseCapture();

          _selected = hit;
          _doc.SetPreviewExclude(hit);
          RequestEditExistingText?.Invoke(hit);
          e.Handled = true;
          InvalidateVisual();
          return;
        }
      }

      _start = p;
      CaptureMouse();

      if (_tool == AnnotateToolKind.Select)
      {
        _selected = _doc.HitTest(p);
        _moving = _selected != null;
        _moveLast = p;
        _movePushedUndo = false;
        InvalidateVisual();
        return;
      }

      if (_tool == AnnotateToolKind.Text)
      {
        _drawing = false;
        ReleaseMouseCapture();
        RequestTextEdit?.Invoke(p);
        return;
      }

      _drawing = true;
      switch (_tool)
      {
        case AnnotateToolKind.Arrow:
          _draft = new ArrowAnnotation
          {
            Start = p,
            End = p,
            Stroke = _doc.Stroke,
            Thickness = _doc.Thickness,
            Style = _doc.ArrowStyle,
            DoubleHeaded = _doc.ArrowDoubleHeaded
          };
          break;
        case AnnotateToolKind.Rectangle:
          _draft = new ShapeAnnotation { Start = p, End = p, Stroke = _doc.Stroke, Thickness = _doc.Thickness };
          break;
        case AnnotateToolKind.Ellipse:
          _draft = new ShapeAnnotation { Start = p, End = p, IsEllipse = true, Stroke = _doc.Stroke, Thickness = _doc.Thickness };
          break;
        case AnnotateToolKind.Line:
          _draft = new ShapeAnnotation { Start = p, End = p, IsLine = true, Stroke = _doc.Stroke, Thickness = _doc.Thickness };
          break;
        case AnnotateToolKind.Pen:
          _penDraft = new PenAnnotation { Stroke = _doc.Stroke, Thickness = _doc.Thickness };
          _penDraft.Points.Add(p);
          _draft = _penDraft;
          break;
        case AnnotateToolKind.Highlight:
          _penDraft = new PenAnnotation { IsHighlight = true, Stroke = _doc.Stroke, Thickness = _doc.Thickness };
          _penDraft.Points.Add(p);
          _draft = _penDraft;
          break;
        case AnnotateToolKind.Blur:
          _draft = new BlurAnnotation { Start = p, End = p };
          break;
        case AnnotateToolKind.Number:
          _drawing = false;
          ReleaseMouseCapture();
          _doc.CommitDraft(new NumberAnnotation
          {
            Center = p,
            Stroke = _doc.Stroke,
            Thickness = _doc.Thickness
          });
          break;
      }
      InvalidateVisual();
    }

    private TextAnnotation FindTextAt(Point docPt)
    {
      if (_doc == null)
        return null;
      for (int i = _doc.Annotations.Count - 1; i >= 0; i--)
      {
        if (_doc.Annotations[i] is TextAnnotation t && t.HitTest(docPt))
          return t;
      }
      return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
      base.OnMouseMove(e);
      Point p = ToDoc(e.GetPosition(this));

      if (_moving && _selected != null)
      {
        if (!_movePushedUndo)
        {
          _doc.BeginMutate();
          _doc.SetPreviewExclude(_selected);
          _movePushedUndo = true;
        }
        Vector d = p - _moveLast;
        _selected.MoveBy(d);
        _moveLast = p;
        // Do not EndMutate/RaiseChanged each move — committed layer stays cached without this item.
        InvalidateVisual();
        return;
      }

      if (!_drawing || _draft == null)
        return;
      if (_draft is ArrowAnnotation arrow)
        arrow.End = p;
      else if (_draft is ShapeAnnotation shape)
        shape.End = p;
      else if (_draft is BlurAnnotation blur)
        blur.End = p;
      else if (_penDraft != null)
      {
        // Thin pen points: skip sub-pixel jitter that balloons StreamGeometry rebuilds.
        Point last = _penDraft.Points[_penDraft.Points.Count - 1];
        if ((p - last).LengthSquared < 1.0)
          return;
        _penDraft.Points.Add(p);
      }
      InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
      base.OnMouseLeftButtonUp(e);
      if (_moving)
      {
        bool didMove = _movePushedUndo;
        _moving = false;
        _movePushedUndo = false;
        if (didMove)
        {
          _doc?.SetPreviewExclude(null);
          _doc?.EndMutate();
        }
        ReleaseMouseCapture();
        InvalidateVisual();
        return;
      }

      if (!_drawing)
        return;
      _drawing = false;
      ReleaseMouseCapture();
      if (_draft != null)
      {
        if (_draft is ArrowAnnotation a && (a.End - a.Start).Length < 3)
          _draft = null;
        else if (_draft is ShapeAnnotation s)
        {
          if (s.IsLine)
          {
            if ((s.End - s.Start).Length < 3)
              _draft = null;
          }
          else
          {
            Rect b = s.Bounds;
            if (b.Width < 3 && b.Height < 3)
              _draft = null;
          }
        }
        else if (_draft is BlurAnnotation bl)
        {
          Rect b = bl.Bounds;
          if (b.Width < 4 || b.Height < 4)
            _draft = null;
        }
        else if (_draft is PenAnnotation pen && (pen.Points == null || pen.Points.Count < 2))
          _draft = null;

        if (_draft != null)
          _doc.CommitDraft(_draft);
      }
      _draft = null;
      _penDraft = null;
      InvalidateVisual();
    }

    private double GetScale()
    {
      if (_doc?.BaseImage == null || ActualWidth <= 0 || ActualHeight <= 0)
        return 1;
      double sx = ActualWidth / _doc.BaseImage.PixelWidth;
      double sy = ActualHeight / _doc.BaseImage.PixelHeight;
      return Math.Min(sx, sy);
    }

    private Point ToDoc(Point viewPoint)
    {
      double scale = GetScale();
      if (scale <= 0)
        return viewPoint;
      return new Point(viewPoint.X / scale, viewPoint.Y / scale);
    }

    private void OnDocChanged() => InvalidateVisual();
  }
}
