using System.Windows;

namespace Bcfier.Themes
{
  /// <summary>
  /// Пометка вкладки BCF, входящей в множественный выбор (Ctrl/Shift).
  /// </summary>
  public static class BcfTabSelection
  {
    public static readonly DependencyProperty IsInSelectionProperty =
      DependencyProperty.RegisterAttached(
        "IsInSelection",
        typeof(bool),
        typeof(BcfTabSelection),
        new FrameworkPropertyMetadata(false));

    public static void SetIsInSelection(DependencyObject element, bool value) =>
      element.SetValue(IsInSelectionProperty, value);

    public static bool GetIsInSelection(DependencyObject element) =>
      (bool)element.GetValue(IsInSelectionProperty);
  }
}
