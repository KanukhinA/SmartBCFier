using System;
using Autodesk.Revit.UI;
using Bcfier.Data.Utils;
using Bcfier.Localization;

namespace Bcfier.Revit
{
  /// <summary>
  /// Диалоги ошибок Revit: копирует текст в буфер и показывает TaskDialog.
  /// </summary>
  internal static class RevitExceptionUi
  {
    /// <summary>
    /// Копирует исключение в буфер обмена и показывает TaskDialog.
    /// </summary>
    public static void Show(Exception ex, string title = "Error!")
    {
      Show(ExceptionUi.Format(ex), title);
    }

    /// <summary>
    /// Копирует текст ошибки в буфер обмена и показывает TaskDialog.
    /// </summary>
    public static void Show(string message, string title = "Error!")
    {
      if (string.IsNullOrWhiteSpace(message))
        return;

      bool copied = ExceptionUi.CopyToClipboard(message);
      string dialogText = message + "\n\n"
        + (copied ? Loc.Get("ErrorCopiedToClipboard") : Loc.Get("ErrorCopyFailed"));

      try
      {
        TaskDialog.Show(
          string.IsNullOrWhiteSpace(title) ? Loc.Error : title,
          dialogText);
      }
      catch
      {
        // Уже скопировали — MessageBox без повторного копирования/двойной пометки
        try
        {
          System.Windows.MessageBox.Show(
            dialogText,
            string.IsNullOrWhiteSpace(title) ? Loc.Error : title,
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Error);
        }
        catch
        {
          // UI недоступен
        }
      }
    }
  }
}
