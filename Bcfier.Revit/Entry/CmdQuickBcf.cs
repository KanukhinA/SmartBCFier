using System;
using System.Reflection;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Bcfier.Annotate;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.Revit.Data;
using Bcfier.Revit.Host;

namespace Bcfier.Revit.Entry
{
  /// <summary>
  /// Quick BCF: capture viewpoint, region screenshot, annotate, save destinations.
  /// </summary>
  [Obfuscation(Exclude = true, ApplyToMembers = false)]
  [Transaction(TransactionMode.Manual)]
  [Regeneration(RegenerationOption.Manual)]
  public class CmdQuickBcf : IExternalCommand
  {
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
      try
      {
        UIApplication uiapp = commandData.Application;
        UIDocument uidoc = uiapp?.ActiveUIDocument;
        if (uidoc?.Document == null)
        {
          message = "No active document.";
          return Result.Failed;
        }

        BcfierRevitHost.EnsureQuickBcfUi(uiapp);

        // Viewpoint MUST be captured while still in the ExternalCommand API context.
        VisualizationInfo vis = RevitView.GenerateViewpoint(uidoc)
          ?? RevitView.BuildSelectionOnlyViewpoint(null);

        string docTitle = uidoc.Document.Title;
        var host = new QuickBcfDestinationHost(uiapp);
        // Pass Revit HWND so modal capture/annotate can re-EnableWindow if aborted badly.
        QuickBcfSession.Run(vis, host, uiapp.MainWindowHandle);

        // Stamp header filename on the latest issue if panel is open
        try
        {
          RevitWindow win = BcfierRevitHost.TryGetOpenWindow();
          var issue = win?.Bcfier?.SelectedBcf()?.SelectedIssue;
          if (issue?.Header != null && issue.Header.Count > 0 && !string.IsNullOrWhiteSpace(docTitle))
            issue.Header[0].Filename = docTitle;
        }
        catch
        {
          // non-critical
        }

        return Result.Succeeded;
      }
      catch (Exception ex)
      {
        // Broken modal can leave Revit EnableWindow(false) — unblock UI before message box.
        try { ModalUiGuard.Restore(commandData?.Application?.MainWindowHandle ?? IntPtr.Zero); }
        catch { /* ignore */ }
        message = ex.Message;
        try { ExceptionUi.Show(ex); }
        catch { /* ignore */ }
        return Result.Failed;
      }
    }
  }
}
