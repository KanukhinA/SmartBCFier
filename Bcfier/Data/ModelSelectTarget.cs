using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.Data
{
  /// <summary>
  /// Цель выделения в Revit: хост-элемент или элемент связанного файла.
  /// </summary>
  public sealed class ModelSelectTarget
  {
    /// <summary>ElementId элемента (в хосте или в linkDoc).</summary>
    public int ElementId { get; set; }

    /// <summary>Id RevitLinkInstance в хосте; 0 — элемент хост-документа.</summary>
    public int LinkInstanceId { get; set; }

    public static ModelSelectTarget Host(int elementId)
    {
      return new ModelSelectTarget { ElementId = elementId, LinkInstanceId = 0 };
    }

    public static ModelSelectTarget FromComponent(Component component)
    {
      if (component == null)
        return null;

      if (!BcfViewpointComponents.TryGetSelectableElementId(component, out int elementId))
        return null;

      return new ModelSelectTarget
      {
        ElementId = elementId,
        LinkInstanceId = component.LinkedInstanceId > 0 ? component.LinkedInstanceId : 0
      };
    }
  }
}
