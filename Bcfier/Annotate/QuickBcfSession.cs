using System;
using System.IO;
using System.Windows.Media.Imaging;
using Bcfier.Annotate.Capture;
using Bcfier.Annotate.Ui;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Localization;
using Microsoft.Win32;

namespace Bcfier.Annotate
{
  /// <summary>
  /// Orchestrates freeze overlay → region → annotate toolbar → BCF destinations.
  /// Viewpoint must already be captured by the Revit command before calling Run.
  /// </summary>
  public static class QuickBcfSession
  {
    public static void Run(VisualizationInfo visInfo, IQuickBcfDestinationHost host, IntPtr ownerHwnd = default)
    {
      if (host == null)
        throw new ArgumentNullException(nameof(host));

      IntPtr owner = ModalUiGuard.ResolveOwnerHwnd(ownerHwnd);
      using (ModalUiGuard.Scope(owner))
      {
        AnnotateOverlayResult result = AnnotateOverlaySession.RunQuickBcf(
          () => host.IsReadyForCurrentAppend(),
          owner,
          visInfo);

        if (result.Destination == AnnotateSaveDestination.Cancelled || result.Image == null)
          return;

        switch (result.Destination)
        {
          case AnnotateSaveDestination.CurrentList:
            host.AddIssueToCurrent(result.Image, visInfo, result.SuggestedName);
            break;
          case AnnotateSaveDestination.NewList:
            host.AddIssueToNewList(result.Image, visInfo, result.SuggestedName);
            break;
          case AnnotateSaveDestination.SaveFile:
            SaveToFile(result.Image, visInfo, owner, result.SuggestedName, saveImageAlongside: false);
            break;
          case AnnotateSaveDestination.SaveFileWithImage:
            SaveToFile(result.Image, visInfo, owner, result.SuggestedName, saveImageAlongside: true);
            break;
        }
      }
    }

    /// <summary>Annotate-only path used when replacing Paint — same overlay toolbar.</summary>
    public static bool TryAnnotateExisting(BitmapSource source, out BitmapSource result, IntPtr ownerHwnd = default)
    {
      result = null;
      if (source == null)
        return false;
      AnnotateOverlayResult r = AnnotateOverlaySession.RunAnnotateExisting(source, ownerHwnd);
      if (r.Destination == AnnotateSaveDestination.ConfirmedImageOnly && r.Image != null)
      {
        result = r.Image;
        return true;
      }
      return false;
    }

    private static void SaveToFile(
      BitmapSource snapshot,
      VisualizationInfo visInfo,
      IntPtr ownerHwnd = default,
      string suggestedName = null,
      bool saveImageAlongside = false)
    {
      var dialog = new SaveFileDialog
      {
        Title = Loc.Get("SaveBcf"),
        DefaultExt = ".bcf",
        Filter = Loc.Get("OpenBcfFilter"),
        FileName = Bcfier.Data.Utils.BcfFileNaming.WithDateIfDefault(suggestedName)
      };

      string folder = Bcfier.Data.Utils.UserSettings.Get("QuickBcfDefaultSaveFolder");
      if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
        dialog.InitialDirectory = folder;

      IntPtr owner = ModalUiGuard.ResolveOwnerHwnd(ownerHwnd);
      using (ModalUiGuard.Scope(owner))
      {
        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FileName))
          return;
      }

      try
      {
        string savedDir = Path.GetDirectoryName(dialog.FileName);
        if (!string.IsNullOrWhiteSpace(savedDir) && Directory.Exists(savedDir))
          Bcfier.Data.Utils.UserSettings.Set("QuickBcfDefaultSaveFolder", savedDir);
      }
      catch { /* best effort */ }

      BcfFile bcf = QuickBcfIssueBuilder.CreateSingleIssueFile(snapshot, visInfo, suggestedName);
      BcfWriter.Save(bcf, dialog.FileName);

      if (saveImageAlongside && snapshot != null)
      {
        try
        {
          string imagePath = Path.ChangeExtension(dialog.FileName, ".png");
          Bcfier.Data.Utils.ImagingUtils.SaveImageSource(snapshot, imagePath);
        }
        catch
        {
          // BCF already saved — image is best-effort
        }
      }

      try
      {
        if (File.Exists(dialog.FileName))
          System.Diagnostics.Process.Start("explorer.exe", "/select, \"" + dialog.FileName + "\"");
      }
      catch
      {
        // optional reveal
      }
    }
  }

  public interface IQuickBcfDestinationHost
  {
    bool IsReadyForCurrentAppend();
    void AddIssueToCurrent(BitmapSource snapshot, VisualizationInfo visInfo, string titleHint = null);
    void AddIssueToNewList(BitmapSource snapshot, VisualizationInfo visInfo, string titleHint = null);
  }
}
