using System;
using System.IO;
using System.Xml;
using System.Xml.Serialization;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.Bcf
{
  /// <summary>
  /// SheetCamera вне VisualizationInfo: в .bcfv только схема BCF
  /// (иначе BIMcollab Zoom помечает viewpoint как 2D и не зумит 3D-камеру).
  /// </summary>
  public static class SheetCameraStore
  {
    public const string SidecarSuffix = ".sheetcam.xml";

    private static readonly Lazy<XmlSerializer> Serializer =
      new Lazy<XmlSerializer>(() => new XmlSerializer(typeof(SheetCamera)));

    public static string SidecarPathForViewpoint(string viewpointPath)
    {
      if (string.IsNullOrWhiteSpace(viewpointPath))
        return null;

      return viewpointPath + SidecarSuffix;
    }

    /// <summary>
    /// Пишет SheetCamera рядом с .bcfv; без SheetCamera удаляет sidecar.
    /// </summary>
    public static void WriteSidecar(string viewpointPath, SheetCamera sheetCamera)
    {
      string sidecar = SidecarPathForViewpoint(viewpointPath);
      if (string.IsNullOrWhiteSpace(sidecar))
        return;

      if (sheetCamera == null)
      {
        if (File.Exists(sidecar))
          File.Delete(sidecar);
        return;
      }

      using (var stream = new FileStream(sidecar, FileMode.Create))
      {
        Serializer.Value.Serialize(stream, sheetCamera);
      }
    }

    /// <summary>
    /// Подмешивает SheetCamera из sidecar, если в VisualizationInfo его ещё нет
    /// (старые BCF с SheetCamera внутри .bcfv продолжают читаться как раньше).
    /// </summary>
    public static void TryAttachFromSidecar(string viewpointPath, VisualizationInfo vis)
    {
      if (vis == null || vis.SheetCamera != null)
        return;

      string sidecar = SidecarPathForViewpoint(viewpointPath);
      if (string.IsNullOrWhiteSpace(sidecar) || !File.Exists(sidecar))
        return;

      try
      {
        using (var stream = new FileStream(sidecar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
          DtdProcessing = DtdProcessing.Prohibit,
          XmlResolver = null
        }))
        {
          vis.SheetCamera = Serializer.Value.Deserialize(reader) as SheetCamera;
        }
      }
      catch
      {
        // sidecar опционален
      }
    }
  }
}
