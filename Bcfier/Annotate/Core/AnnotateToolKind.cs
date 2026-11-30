namespace Bcfier.Annotate.Core
{
  /// <summary>
  /// Subset of Sitch ToolKind rail (no Sticker/Image/Spotlight/Crop in this pass).
  /// Source order: https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Editor/ToolIcons.cs RailOrder
  /// </summary>
  public enum AnnotateToolKind
  {
    Select,
    Arrow,
    Text,
    Rectangle,
    Ellipse,
    Line,
    Highlight,
    /// <summary>Sitch Obscure (pixelate).</summary>
    Blur,
    /// <summary>Sitch Stamp — auto-numbered markers.</summary>
    Number,
    Pen
  }
}
