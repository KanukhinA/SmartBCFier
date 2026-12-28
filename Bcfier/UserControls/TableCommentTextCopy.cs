using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Bcfier.UserControls
{
  /// <summary>Копирование текста комментария из ячейки табличного режима.</summary>
  internal static class TableCommentTextCopy
  {
    public static void CopyFrom(object sender)
    {
      string text = ResolveText(sender as DependencyObject);
      if (string.IsNullOrEmpty(text))
        return;

      try
      {
        Clipboard.SetText(text);
      }
      catch
      {
        // Буфер может быть занят другим процессом
      }
    }

    /// <summary>
    /// Первый клик по полю в DataGrid часто только выделяет строку.
    /// Фокус нужен, чтобы выделить текст и скопировать его через Ctrl+C.
    /// </summary>
    public static void FocusOnClick(object sender)
    {
      if (sender is TextBox box && !box.IsKeyboardFocusWithin)
        box.Focus();
    }

    private static string ResolveText(DependencyObject source)
    {
      TextBox box = FindTextBox(source);
      if (box == null)
        return null;

      if (!string.IsNullOrEmpty(box.SelectedText))
        return box.SelectedText;

      return box.Text;
    }

    private static TextBox FindTextBox(DependencyObject source)
    {
      if (source is TextBox box)
        return box;

      if (source is MenuItem menuItem && menuItem.Parent is ContextMenu menu)
        return menu.PlacementTarget as TextBox;

      return null;
    }
  }
}
