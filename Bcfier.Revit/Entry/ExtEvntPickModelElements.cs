using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Bcfier.Localization;
using Bcfier.Revit.Data;

namespace Bcfier.Revit.Entry
{
  /// <summary>
  /// Интерактивный выбор элементов модели (хост и связи) через PickObjects.
  /// </summary>
  public class ExtEvntPickModelElements : IExternalEventHandler
  {
    /// <summary>
    /// Текст подсказки в строке статуса Revit.
    /// </summary>
    public string Prompt { get; set; }

    /// <summary>
    /// Колбэк с результатом выбора (null при отмене или ошибке).
    /// </summary>
    public Action<IList<Reference>> Completed { get; set; }

    /// <summary>
    /// Выполняет PickObjects вне WPF-контекста, чтобы не ловить «Cannot re-enter the pick operation».
    /// </summary>
    public void Execute(UIApplication app)
    {
      IList<Reference> result = null;
      try
      {
        UIDocument uidoc = app?.ActiveUIDocument;
        if (uidoc != null)
        {
          string prompt = string.IsNullOrWhiteSpace(Prompt)
            ? Loc.SelectModelElementsPrompt
            : Prompt;

          // PointOnElement: и хост, и элемент в связанном файле в одной операции.
          result = uidoc.Selection.PickObjects(
            ObjectType.PointOnElement,
            new ModelElementSelectionFilter(uidoc.Document),
            prompt);
        }
      }
      catch (Autodesk.Revit.Exceptions.OperationCanceledException)
      {
        result = null;
      }
      catch (Autodesk.Revit.Exceptions.InvalidOperationException)
      {
        // Повторный вход в pick или недоступный режим выбора
        result = null;
      }
      catch
      {
        result = null;
      }
      finally
      {
        Action<IList<Reference>> completed = Completed;
        Completed = null;
        Prompt = null;
        try
        {
          completed?.Invoke(result);
        }
        catch
        {
          // Ошибка UI-колбэка не должна ронять ExternalEvent
        }
      }
    }

    /// <summary>
    /// Имя обработчика для журнала Revit.
    /// </summary>
    public string GetName() => Loc.ProductName + " Pick Model Elements";

    /// <summary>
    /// Фильтр: хост по правилам viewpoint; связь — RevitLinkInstance + проверка элемента в linkDoc.
    /// </summary>
    private sealed class ModelElementSelectionFilter : ISelectionFilter
    {
      private readonly Document _hostDoc;

      public ModelElementSelectionFilter(Document hostDoc)
      {
        _hostDoc = hostDoc;
      }

      /// <summary>
      /// Хост-элемент или экземпляр связи (для пика LinkedElement).
      /// </summary>
      public bool AllowElement(Element element)
      {
        if (element is RevitLinkInstance)
          return true;

        // Как в ApplyPickedElements: достаточно модели, имена UI подставятся позже.
        return RevitView.IsModelElementEligible(element);
      }

      /// <summary>
      /// Для связи — элемент в linkDoc должен быть пригоден для viewpoint.
      /// </summary>
      public bool AllowReference(Reference reference, XYZ point)
      {
        if (reference == null || _hostDoc == null)
          return false;

        if (!RevitView.TryGetElementFromReference(
              _hostDoc,
              reference,
              out Element element,
              out _,
              out _))
        {
          return false;
        }

        return RevitView.IsModelElementEligible(element);
      }
    }
  }
}
