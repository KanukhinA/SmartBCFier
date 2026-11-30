using System;
using System.Windows;
using Bcfier.Localization;

namespace Bcfier.Data.Utils
{
  /// <summary>
  /// Показ ошибок с автоматическим копированием текста в буфер обмена.
  /// </summary>
  public static class ExceptionUi
  {
    /// <summary>
    /// Копирует текст в буфер. Не бросает наружу при занятости clipboard.
    /// Сначала WPF, при неудаче — Windows Forms (часто надёжнее в Revit).
    /// </summary>
    public static bool CopyToClipboard(string text)
    {
      if (string.IsNullOrEmpty(text))
        return false;

      try
      {
        Clipboard.SetDataObject(text, true);
        return true;
      }
      catch
      {
        // WPF clipboard может быть недоступен из контекста Revit
      }

      try
      {
        Clipboard.SetText(text);
        return true;
      }
      catch
      {
        // fallback ниже
      }

      try
      {
        System.Windows.Forms.Clipboard.SetText(text);
        return true;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Форматирует исключение для диалога и буфера.
    /// </summary>
    public static string Format(Exception ex)
    {
      return ex == null ? string.Empty : ex.ToString();
    }

    /// <summary>
    /// Копирует ошибку в буфер и показывает MessageBox.
    /// </summary>
    public static void Show(Exception ex, string title = null)
    {
      Show(Format(ex), title);
    }

    /// <summary>
    /// Копирует текст ошибки в буфер и показывает MessageBox.
    /// В диалоге кратко сообщает, удалось ли скопировать.
    /// </summary>
    public static void Show(string message, string title = null)
    {
      if (string.IsNullOrWhiteSpace(message))
        return;

      bool copied = CopyToClipboard(message);
      string dialogText = message + "\n\n"
        + (copied ? Loc.Get("ErrorCopiedToClipboard") : Loc.Get("ErrorCopyFailed"));

      try
      {
        MessageBox.Show(
          dialogText,
          string.IsNullOrWhiteSpace(title) ? Loc.Error : title,
          MessageBoxButton.OK,
          MessageBoxImage.Error);
      }
      catch
      {
        // UI хост может быть недоступен
      }
    }
  }
}
