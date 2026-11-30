using System.Windows;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using Bcfier.Annotate;
using Bcfier.Bcf.Bcf2;
namespace Bcfier.Revit.Host
{
  /// <summary>
  /// Bridges Quick BCF destinations to the open (or newly opened) Revit BCFier window.
  /// </summary>
  public sealed class QuickBcfDestinationHost : IQuickBcfDestinationHost
  {
    private readonly UIApplication _uiApp;

    public QuickBcfDestinationHost(UIApplication uiApp)
    {
      _uiApp = uiApp;
    }

    public bool IsReadyForCurrentAppend()
    {
      RevitWindow win = BcfierRevitHost.TryGetOpenWindow();
      return win?.Bcfier != null && win.Bcfier.IsReadyForCurrentAppend();
    }

    public void AddIssueToCurrent(BitmapSource snapshot, VisualizationInfo visInfo, string titleHint = null)
    {
      RevitWindow win = EnsurePanel();
      if (win?.Bcfier == null)
        return;
      ApplyDocumentHeader(visInfo);
      win.Bcfier.AddIssueWithViewpoint(snapshot, visInfo, titleHint);
      Focus(win);
    }

    public void AddIssueToNewList(BitmapSource snapshot, VisualizationInfo visInfo, string titleHint = null)
    {
      RevitWindow win = EnsurePanel();
      if (win?.Bcfier == null)
        return;
      ApplyDocumentHeader(visInfo);
      win.Bcfier.CreateNewBcfWithIssue(snapshot, visInfo, titleHint);
      Focus(win);
    }

    private RevitWindow EnsurePanel()
    {
      Window opened = BcfierRevitHost.OpenPanel(_uiApp, System.IntPtr.Zero);
      return opened as RevitWindow ?? BcfierRevitHost.TryGetOpenWindow();
    }

    private void ApplyDocumentHeader(VisualizationInfo visInfo)
    {
      _ = visInfo;
    }

    private static void Focus(RevitWindow win)
    {
      try
      {
        if (win.WindowState == WindowState.Minimized)
          win.WindowState = WindowState.Normal;
        win.Activate();
        win.Focus();
      }
      catch
      {
        // ignore
      }
    }
  }
}
