using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data.Utils;

namespace Bcfier.Bcf
{
  /// <summary>
  /// Прикрепление внешней картинки к замечанию как viewpoint snapshot (без камеры).
  /// </summary>
  public static class BcfImageAttachment
  {
    /// <summary>
    /// Создаёт новый ViewPoint со snapshot PNG (≤ 1500 px) и пустым VisualizationInfo из файла.
    /// </summary>
    public static ViewPoint AttachFromFile(BcfFile bcf, Markup issue, string sourceImagePath)
    {
      if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
        throw new FileNotFoundException("Image file not found.", sourceImagePath);

      ImageSource image = ImagingUtils.ImageSourceFromPath(sourceImagePath);
      if (image == null)
        throw new InvalidOperationException("Failed to load image: " + sourceImagePath);

      return AttachFromImageSource(bcf, issue, image);
    }

    /// <summary>
    /// Создаёт новый ViewPoint со snapshot PNG (≤ 1500 px) и пустым VisualizationInfo из ImageSource.
    /// </summary>
    public static ViewPoint AttachFromImageSource(BcfFile bcf, Markup issue, ImageSource image)
    {
      if (bcf == null)
        throw new ArgumentNullException(nameof(bcf));
      if (issue?.Topic == null)
        throw new ArgumentNullException(nameof(issue));
      if (image == null)
        throw new ArgumentNullException(nameof(image));

      string topicDir = Path.Combine(bcf.TempPath ?? string.Empty, issue.Topic.Guid);
      Directory.CreateDirectory(topicDir);

      bool isFirst = issue.Viewpoints == null || !issue.Viewpoints.Any();
      var view = new ViewPoint(isFirst)
      {
        VisInfo = new VisualizationInfo { Guid = null }
      };
      // Guid viewpoint и VisInfo должны совпадать, если оба заданы
      if (view.VisInfo != null)
        view.VisInfo.Guid = view.Guid;

      string snapshotPath = Path.Combine(topicDir, view.Snapshot);
      // Всегда PNG для совместимости BCF 2.1 / 3.0
      if (!string.Equals(Path.GetExtension(snapshotPath), ".png", StringComparison.OrdinalIgnoreCase))
      {
        view.Snapshot = Path.ChangeExtension(view.Snapshot, ".png");
        snapshotPath = Path.Combine(topicDir, view.Snapshot);
      }

      ImagingUtils.SaveImageSource(image, snapshotPath);
      view.SnapshotPath = snapshotPath;

      if (issue.Viewpoints == null)
        issue.Viewpoints = new System.Collections.ObjectModel.ObservableCollection<ViewPoint>();
      issue.Viewpoints.Add(view);
      bcf.HasBeenSaved = false;
      return view;
    }
  }
}
