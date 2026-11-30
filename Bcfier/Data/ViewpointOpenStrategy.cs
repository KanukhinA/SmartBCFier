namespace Bcfier.Data
{
  /// <summary>
  /// Откуда открывают viewpoint: клик по снимку или кнопка «3D».
  /// </summary>
  public enum ViewpointOpenMode
  {
    /// <summary>Клик по снимку: исходный вид / план по отметке / временный разрез.</summary>
    Associated = 0,

    /// <summary>Кнопка «3D»: всегда Ortho/Perspective + ClippingPlanes.</summary>
    Orthogonal3D = 1
  }

  /// <summary>
  /// Выбор способа открытия viewpoint в Revit без зависимости от Revit API.
  /// </summary>
  public enum ViewpointOpenAction
  {
    /// <summary>Открыть найденный 2D/лист по SheetCamera.</summary>
    OpenSheetView = 0,

    /// <summary>Открыть рабочий 3D по Orthogonal/Perspective + ClippingPlanes.</summary>
    OpenOrthogonal3D = 1,

    /// <summary>SheetCamera есть, вида нет, стандартной камеры нет — уведомить пользователя.</summary>
    NotifySheetViewMissing = 2,

    /// <summary>Нет достаточных данных для открытия.</summary>
    None = 3,

    /// <summary>В другой модели: выбрать план на той же отметке.</summary>
    PickPlanByElevation = 4,

    /// <summary>В другой модели: создать временный разрез из ClippingPlanes.</summary>
    CreateTemporarySection = 5
  }

  /// <summary>
  /// Приоритет открытия зависит от режима (снимок vs «3D»).
  /// </summary>
  public static class ViewpointOpenStrategy
  {
    /// <summary>
    /// Определяет действие при открытии viewpoint.
    /// </summary>
    public static ViewpointOpenAction Resolve(
      ViewpointOpenMode mode,
      bool hasSheetCamera,
      bool sheetViewFound,
      bool hasOrthogonalCamera,
      bool hasPerspectiveCamera,
      string viewKind = null,
      bool hasElevation = false,
      bool hasClippingPlanes = false)
    {
      if (mode == ViewpointOpenMode.Orthogonal3D)
        return ResolveOrthogonal3D(hasSheetCamera, hasOrthogonalCamera, hasPerspectiveCamera);

      return ResolveAssociated(
        hasSheetCamera,
        sheetViewFound,
        hasOrthogonalCamera,
        hasPerspectiveCamera,
        viewKind,
        hasElevation,
        hasClippingPlanes);
    }

    /// <summary>
    /// Совместимость со старыми вызовами: режим Associated (снимок).
    /// </summary>
    public static ViewpointOpenAction Resolve(
      bool hasSheetCamera,
      bool sheetViewFound,
      bool hasOrthogonalCamera,
      bool hasPerspectiveCamera)
    {
      return Resolve(
        ViewpointOpenMode.Associated,
        hasSheetCamera,
        sheetViewFound,
        hasOrthogonalCamera,
        hasPerspectiveCamera);
    }

    private static ViewpointOpenAction ResolveOrthogonal3D(
      bool hasSheetCamera,
      bool hasOrthogonalCamera,
      bool hasPerspectiveCamera)
    {
      if (hasOrthogonalCamera || hasPerspectiveCamera)
        return ViewpointOpenAction.OpenOrthogonal3D;

      if (hasSheetCamera)
        return ViewpointOpenAction.NotifySheetViewMissing;

      return ViewpointOpenAction.None;
    }

    private static ViewpointOpenAction ResolveAssociated(
      bool hasSheetCamera,
      bool sheetViewFound,
      bool hasOrthogonalCamera,
      bool hasPerspectiveCamera,
      string viewKind,
      bool hasElevation,
      bool hasClippingPlanes)
    {
      if (hasSheetCamera && sheetViewFound)
        return ViewpointOpenAction.OpenSheetView;

      if (IsPlanViewKind(viewKind) && hasElevation)
        return ViewpointOpenAction.PickPlanByElevation;

      // План без Elevation в файле, но есть Ortho — отметку возьмём из камеры при открытии.
      if (IsPlanViewKind(viewKind) && hasOrthogonalCamera)
        return ViewpointOpenAction.PickPlanByElevation;

      // Разрез и фасад в другой модели: временный разрез из ClippingPlanes
      // (у фасада плоскости пишутся из crop или из зума).
      if (IsSectionViewKind(viewKind) && hasClippingPlanes)
        return ViewpointOpenAction.CreateTemporarySection;

      if (hasOrthogonalCamera || hasPerspectiveCamera)
        return ViewpointOpenAction.OpenOrthogonal3D;

      if (hasSheetCamera)
        return ViewpointOpenAction.NotifySheetViewMissing;

      return ViewpointOpenAction.None;
    }

    /// <summary>План этажа / потолка / несущих.</summary>
    public static bool IsPlanViewKind(string viewKind)
    {
      if (string.IsNullOrWhiteSpace(viewKind))
        return false;

      switch (viewKind.Trim())
      {
        case "FloorPlan":
        case "CeilingPlan":
        case "EngineeringPlan":
          return true;
        default:
          return false;
      }
    }

    /// <summary>Разрез (фасад открываем тем же путём создания вида-сечения).</summary>
    public static bool IsSectionViewKind(string viewKind)
    {
      if (string.IsNullOrWhiteSpace(viewKind))
        return false;

      switch (viewKind.Trim())
      {
        case "Section":
        case "Elevation":
          return true;
        default:
          return false;
      }
    }
  }

  /// <summary>
  /// Имя временного разреза из BCF и санитизация имени пользователя Revit.
  /// </summary>
  public static class BcfTemporarySectionNaming
  {
    public const string NamePrefix = "Вр_Р_Разрез_Из BCF_";

    public const string SkipReplaceDialogSettingKey = "SkipBcfTemporarySectionReplaceDialog";

    /// <summary>Вр_Р_Разрез_Из BCF_&lt;username&gt;.</summary>
    public static string BuildName(string username)
    {
      return NamePrefix + SanitizeUsername(username);
    }

    public static string SanitizeUsername(string username)
    {
      if (string.IsNullOrWhiteSpace(username))
        return "Пользователь";

      int separator = username.LastIndexOf('\\');
      if (separator >= 0 && separator < username.Length - 1)
        username = username.Substring(separator + 1);

      char[] prohibited = { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };
      foreach (char prohibitedChar in prohibited)
        username = username.Replace(prohibitedChar.ToString(), "_");

      username = username.Trim();
      return string.IsNullOrWhiteSpace(username) ? "Пользователь" : username;
    }
  }
}
