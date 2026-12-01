using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bcfier.Annotate.Core
{
  public sealed class AnnotationDocument
  {
    private readonly List<Annotation> _annotations = new List<Annotation>();
    private readonly Stack<List<Annotation>> _undo = new Stack<List<Annotation>>();
    private readonly Stack<List<Annotation>> _redo = new Stack<List<Annotation>>();
    private int _nextNumber = 1;

    public AnnotationDocument(BitmapSource baseImage)
    {
      BaseImage = baseImage ?? throw new ArgumentNullException(nameof(baseImage));
      if (BaseImage.CanFreeze && !BaseImage.IsFrozen)
        BaseImage.Freeze();
    }

    public BitmapSource BaseImage { get; private set; }
    public IReadOnlyList<Annotation> Annotations => _annotations;
    public int NextNumber => _nextNumber;
    public event Action Changed;

    /// <summary>
    /// Replace the cropped base image and shift annotations so they stay glued to the freeze
    /// content. <paramref name="shiftX"/>/<paramref name="shiftY"/> are oldOrigin - newOrigin
    /// in document pixels. Undo history is cleared (base image is not in the undo stack).
    /// </summary>
    public void RebaseCrop(BitmapSource newBase, double shiftX, double shiftY)
    {
      if (newBase == null)
        throw new ArgumentNullException(nameof(newBase));

      if (newBase.CanFreeze && !newBase.IsFrozen)
        newBase.Freeze();

      BaseImage = newBase;
      _undo.Clear();
      _redo.Clear();

      if (Math.Abs(shiftX) > 0.01 || Math.Abs(shiftY) > 0.01)
      {
        var delta = new Vector(shiftX, shiftY);
        foreach (Annotation a in _annotations)
          a.MoveBy(delta);
      }

      var visible = new Rect(0, 0, newBase.PixelWidth, newBase.PixelHeight);
      for (int i = _annotations.Count - 1; i >= 0; i--)
      {
        Rect b = _annotations[i].Bounds;
        if (b.IsEmpty || !b.IntersectsWith(visible))
          _annotations.RemoveAt(i);
      }

      RaiseChanged();
    }

    public Color Stroke { get; set; } = Color.FromRgb(0x00, 0x5E, 0x96);
    /// <summary>Sitch WidthPresetValues: 2, 4, 8, 16, 28 — default mid.</summary>
    public double Thickness { get; set; } = 4;
    public ArrowStyle ArrowStyle { get; set; } = ArrowStyle.Tapered;
    public bool ArrowDoubleHeaded { get; set; }
    /// <summary>Sitch default text size (App.Settings.TextSize / FontSizeCombo).</summary>
    public double FontSize { get; set; } = 28;

    public void Remove(Annotation annotation)
    {
      if (annotation == null || !_annotations.Contains(annotation))
        return;
      PushUndo();
      _annotations.Remove(annotation);
      RaiseChanged();
    }

    public void ReplaceText(TextAnnotation annotation, string newText)
    {
      if (annotation == null)
        return;
      PushUndo();
      annotation.Text = newText ?? string.Empty;
      RaiseChanged();
    }

    public void CommitDraft(Annotation draft)
    {
      if (draft == null)
        return;
      PushUndo();
      draft.Stroke = Stroke;
      draft.Thickness = Thickness;
      if (draft is NumberAnnotation num)
      {
        num.Number = _nextNumber;
        _nextNumber++;
      }
      _annotations.Add(draft);
      RaiseChanged();
    }

    public void BeginMutate() => PushUndo();

    public void EndMutate() => RaiseChanged();

    public Annotation HitTest(Point docPoint, double pad = 6)
    {
      for (int i = _annotations.Count - 1; i >= 0; i--)
      {
        Rect b = _annotations[i].Bounds;
        b.Inflate(pad, pad);
        if (b.Contains(docPoint))
          return _annotations[i];
      }
      return null;
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Undo()
    {
      if (_undo.Count == 0)
        return;
      _redo.Push(CloneList(_annotations));
      Restore(_undo.Pop());
    }

    public void Redo()
    {
      if (_redo.Count == 0)
        return;
      _undo.Push(CloneList(_annotations));
      Restore(_redo.Pop());
    }

    /// <summary>First non-empty text annotation, trimmed — used for BCF auto-name.</summary>
    public string TryGetPrimaryText()
    {
      for (int i = 0; i < _annotations.Count; i++)
      {
        if (_annotations[i] is TextAnnotation t && !string.IsNullOrWhiteSpace(t.Text))
          return t.Text.Trim();
      }
      return null;
    }

    public BitmapSource Flatten()
    {
      int w = BaseImage.PixelWidth;
      int h = BaseImage.PixelHeight;
      // Always 96 DPI: DrawingContext uses DIPs (pixels×96/Dpi). If BaseImage was saved
      // with SnapshotDpi (300), using that DPI here crops to the top-left ~96/300 of the image.
      // Annotation coords and DrawImage rect are in pixel space; 96 DPI keeps them 1:1.
      const double dpi = 96;

      var dv = new DrawingVisual();
      using (DrawingContext dc = dv.RenderOpen())
      {
        dc.DrawImage(BaseImage, new Rect(0, 0, w, h));
        foreach (Annotation a in _annotations)
          a.Render(dc, BaseImage);
      }

      var rtb = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
      rtb.Render(dv);
      rtb.Freeze();
      return rtb;
    }

    public void RenderPreview(DrawingContext dc, Annotation draft, Annotation skip = null)
    {
      dc.DrawImage(BaseImage, new Rect(0, 0, BaseImage.PixelWidth, BaseImage.PixelHeight));
      foreach (Annotation a in _annotations)
      {
        if (skip != null && ReferenceEquals(a, skip))
          continue;
        a.Render(dc, BaseImage);
      }
      draft?.Render(dc, BaseImage);
    }

    private void Restore(List<Annotation> snap)
    {
      _annotations.Clear();
      _annotations.AddRange(snap);
      _nextNumber = 1;
      foreach (Annotation a in _annotations)
      {
        if (a is NumberAnnotation n)
          _nextNumber = Math.Max(_nextNumber, n.Number + 1);
      }
      RaiseChanged();
    }

    private void PushUndo()
    {
      _undo.Push(CloneList(_annotations));
      _redo.Clear();
      while (_undo.Count > 40)
      {
        var trim = _undo.ToArray();
        _undo.Clear();
        for (int i = 0; i < 40; i++)
          _undo.Push(trim[i]);
      }
    }

    private static List<Annotation> CloneList(List<Annotation> source)
    {
      var snap = new List<Annotation>(source.Count);
      foreach (Annotation a in source)
        snap.Add(a.Clone());
      return snap;
    }

    private void RaiseChanged() => Changed?.Invoke();
  }
}
