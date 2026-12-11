using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.Bcf.Bcf2
{
  //I store the deserialized VisualizationInfo here (inside the markup) so there is a 1 to 1 corrispondence
  //betweeen the Markup/Viewpoints tag and the actual viewpoints
  //and I don't need to add any new class
  //could be improved by creating a proper Model View / View Model class
  public partial class ViewPoint
  {
    private VisualizationInfo _visInfoField;

    [System.Xml.Serialization.XmlIgnoreAttribute()]
    public VisualizationInfo VisInfo
    {
      get
      {
        return this._visInfoField;
      }
      set
      {
        this._visInfoField = value;
        NotifyPropertyChanged("VisInfo");
        NotifyPropertyChanged("HasCamera");
        NotifyPropertyChanged("OriginatingSystemDisplay");
      }
    }

    private string _snapshotPath;

    //used for an easier binding in the UI
    [System.Xml.Serialization.XmlIgnoreAttribute()]
    public string SnapshotPath
    {
      get
      {
        return this._snapshotPath;
      }
      set
      {
        this._snapshotPath = value;
        NotifyPropertyChanged("SnapshotPath");
        NotifyPropertyChanged("HasSnapshot");
      }
    }

    /// <summary>True, если у этого viewpoint есть существующий файл снимка (для галереи в табличном режиме).</summary>
    [System.Xml.Serialization.XmlIgnoreAttribute()]
    public bool HasSnapshot =>
      !string.IsNullOrWhiteSpace(SnapshotPath) && System.IO.File.Exists(SnapshotPath);

    /// <summary>
    /// True, если есть 3D/лист-камера. False у приложенных картинок (Attach image) — без камеры.
    /// </summary>
    [System.Xml.Serialization.XmlIgnoreAttribute()]
    public bool HasCamera
    {
      get
      {
        VisualizationInfo vis = VisInfo;
        return vis != null
          && (vis.OrthogonalCamera != null
              || vis.PerspectiveCamera != null
              || vis.SheetCamera != null);
      }
    }

    [System.Xml.Serialization.XmlIgnoreAttribute()]
    public string OriginatingSystemDisplay
    {
      get
      {
        try
        {
          IEnumerable<Component> components =
            VisInfo?.Components?.DisplayComponents
            ?? VisInfo?.Components?.Selection
            ?? VisInfo?.Components?.Visibility?.Exceptions
            ?? Array.Empty<Component>();

          string originatingSystem = components
            .Select(component => component?.OriginatingSystem)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

          return string.IsNullOrWhiteSpace(originatingSystem)
            ? string.Empty
            : originatingSystem.Trim();
        }
        catch
        {
          return string.Empty;
        }
      }
      // WPF Run.Text по умолчанию TwoWay — пустой set, чтобы не ронять хост.
      set { }
    }
  }
}
