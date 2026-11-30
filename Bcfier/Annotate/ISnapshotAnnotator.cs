using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bcfier.Annotate
{
  public interface ISnapshotAnnotator
  {
    /// <summary>
    /// Opens in-process editor. Returns true if user confirmed; result is flattened image.
    /// </summary>
    bool TryAnnotate(ImageSource source, out BitmapSource result);
  }

  public sealed class SnapshotAnnotator : ISnapshotAnnotator
  {
    public static readonly SnapshotAnnotator Instance = new SnapshotAnnotator();

    public bool TryAnnotate(ImageSource source, out BitmapSource result)
    {
      result = null;
      var bitmap = source as BitmapSource;
      if (bitmap == null)
        return false;
      return QuickBcfSession.TryAnnotateExisting(bitmap, out result);
    }
  }
}
