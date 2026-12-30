using System;
using System.Collections.Concurrent;
using Autodesk.Revit.UI;
using Bcfier.Localization;

namespace Bcfier.Revit.Entry
{
  /// <summary>
  /// Выполняет завершение добавления/правки viewpoint в валидном контексте Revit API
  /// (после закрытия modeless-окна AddViewRevit).
  /// </summary>
  public class ExtEvntCompleteAddView : IExternalEventHandler
  {
    private readonly ConcurrentQueue<Action<UIApplication>> _queue =
      new ConcurrentQueue<Action<UIApplication>>();

    public void Enqueue(Action<UIApplication> action)
    {
      if (action != null)
        _queue.Enqueue(action);
    }

    public void Execute(UIApplication app)
    {
      while (_queue.TryDequeue(out Action<UIApplication> action))
      {
        try
        {
          action?.Invoke(app);
        }
        catch (Exception ex)
        {
          RevitExceptionUi.Show(ex, Loc.Error);
        }
      }
    }

    public string GetName() => Loc.ProductName + " Complete Add View";
  }
}
