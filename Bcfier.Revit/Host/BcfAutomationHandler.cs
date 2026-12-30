using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Revit.Data;
using Bcfier.Revit.Entry;
using BcfComponent = Bcfier.Bcf.Bcf2.Component;

namespace Bcfier.Revit.Host
{
  /// <summary>
  /// Исполнитель публичных JSON-команд автоматизации Smart BCFier в контексте Revit API (ExternalEvent).
  /// </summary>
  internal static class BcfAutomationHandler
  {
    public static BcfAutomationResponse Execute(UIApplication app, BcfAutomationRequest request, string pipeName)
    {
      if (request == null)
        return BcfAutomationResponse.Fail(null, "INVALID_REQUEST", "Request is null.");

      try
      {
        switch (request.Cmd)
        {
          case BcfAutomationProtocol.CmdPing:
            return HandlePing(app, request, pipeName);
          case BcfAutomationProtocol.CmdOpenBcf:
            return HandleOpenBcf(app, request);
          case BcfAutomationProtocol.CmdReloadBcf:
            return HandleReloadBcf(request);
          case BcfAutomationProtocol.CmdCaptureViewpoint:
            return HandleCaptureViewpoint(app, request);
          case BcfAutomationProtocol.CmdOpenViewpoint:
            return HandleOpenViewpoint(app, request);
          default:
            return BcfAutomationResponse.Fail(request.Id, "UNKNOWN_COMMAND", "Unknown command: " + request.Cmd);
        }
      }
      catch (Exception ex)
      {
        return BcfAutomationResponse.Fail(request.Id, "EXECUTION_ERROR", ex.InnerException?.Message ?? ex.Message);
      }
    }

    private static BcfAutomationResponse HandlePing(UIApplication app, BcfAutomationRequest request, string pipeName)
    {
      string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0.0";
      string revitVersion = app?.Application?.VersionName ?? string.Empty;
      RevitWindow openWin = BcfierRevitHost.TryGetOpenWindow();
      List<BcfAutomationOpenFileInfo> openFiles = openWin?.Bcfier != null
        ? openWin.Bcfier.GetOpenFilesSnapshot()
        : new List<BcfAutomationOpenFileInfo>();

      object activeDocInfo = null;
      UIDocument uidoc = app?.ActiveUIDocument;
      if (uidoc?.Document != null)
      {
        activeDocInfo = new
        {
          title = uidoc.Document.Title ?? string.Empty,
          pathName = uidoc.Document.PathName ?? string.Empty,
          activeViewName = uidoc.ActiveView?.Name ?? string.Empty,
          activeViewType = uidoc.ActiveView?.ViewType.ToString() ?? string.Empty
        };
      }

      return BcfAutomationResponse.Success(request.Id, new
      {
        product = "Smart BCFier",
        version,
        revitVersion,
        pid = Process.GetCurrentProcess().Id,
        pipeName,
        panelOpen = openWin != null,
        activeDocument = activeDocInfo,
        openFiles,
        commands = new[]
        {
          BcfAutomationProtocol.CmdPing,
          BcfAutomationProtocol.CmdOpenBcf,
          BcfAutomationProtocol.CmdReloadBcf,
          BcfAutomationProtocol.CmdCaptureViewpoint,
          BcfAutomationProtocol.CmdOpenViewpoint
        }
      });
    }

    private static BcfAutomationResponse HandleOpenBcf(UIApplication app, BcfAutomationRequest request)
    {
      var rawPaths = new List<string>();
      if (!string.IsNullOrWhiteSpace(request.Path))
        rawPaths.Add(request.Path);
      if (request.Paths != null)
        rawPaths.AddRange(request.Paths);

      var validPaths = rawPaths
        .Where(p => !string.IsNullOrWhiteSpace(p) && BcfOpenIpc.IsBcfPath(p) && File.Exists(p))
        .Select(Path.GetFullPath)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

      if (validPaths.Count == 0)
        return BcfAutomationResponse.Fail(request.Id, "FILE_NOT_FOUND", "No valid existing .bcf / .bcfzip paths provided.");

      IntPtr owner = app?.MainWindowHandle ?? IntPtr.Zero;
      BcfierRevitHost.OpenPanelAndLoadFiles(app, owner, validPaths);

      return BcfAutomationResponse.Success(request.Id, new
      {
        openedPaths = validPaths
      });
    }

    private static BcfAutomationResponse HandleReloadBcf(BcfAutomationRequest request)
    {
      if (string.IsNullOrWhiteSpace(request.Path))
        return BcfAutomationResponse.Fail(request.Id, "INVALID_ARGUMENT", "Missing required 'path' parameter.");

      if (!File.Exists(request.Path))
        return BcfAutomationResponse.Fail(request.Id, "FILE_NOT_FOUND", "BCF file not found: " + request.Path);

      RevitWindow openWin = BcfierRevitHost.TryGetOpenWindow();
      if (openWin?.Bcfier == null)
      {
        return BcfAutomationResponse.Success(request.Id, new
        {
          reloaded = false,
          wasOpen = false
        });
      }

      if (!openWin.Bcfier.TryReloadBcfFile(
            request.Path,
            request.Force,
            out bool wasOpen,
            out string errorCode,
            out string errorMessage))
      {
        return BcfAutomationResponse.Fail(request.Id, errorCode ?? "RELOAD_FAILED", errorMessage ?? "Reload failed.");
      }

      return BcfAutomationResponse.Success(request.Id, new
      {
        reloaded = wasOpen,
        wasOpen,
        path = Path.GetFullPath(request.Path)
      });
    }

    private static BcfAutomationResponse HandleCaptureViewpoint(UIApplication app, BcfAutomationRequest request)
    {
      UIDocument uidoc = app?.ActiveUIDocument;
      if (uidoc?.Document == null)
        return BcfAutomationResponse.Fail(request.Id, "NO_ACTIVE_DOCUMENT", "No active Revit document.");

      Document doc = uidoc.Document;
      View activeView = uidoc.ActiveView;
      if (activeView == null)
        return BcfAutomationResponse.Fail(request.Id, "NO_ACTIVE_VIEW", "No active Revit view.");

      VisualizationInfo visInfo;
      if (request.Elements != null && request.Elements.Count > 0)
      {
        BcfComponent[] components = ResolveComponents(doc, request.Elements);
        visInfo = RevitView.GenerateViewpoint(uidoc, components);
      }
      else
      {
        visInfo = RevitView.GenerateViewpoint(uidoc);
      }

      if (visInfo == null)
        return BcfAutomationResponse.Fail(request.Id, "CAPTURE_FAILED", "Failed to generate viewpoint for active view.");

      string viewpointGuid = Guid.NewGuid().ToString();
      string outDir = string.IsNullOrWhiteSpace(request.OutputDir)
        ? Path.Combine(Path.GetTempPath(), "BCFier", "automation", viewpointGuid)
        : Path.GetFullPath(request.OutputDir);
      Directory.CreateDirectory(outDir);

      string bcfvXml = SerializeVisualizationInfo(visInfo);
      string bcfvPath = Path.Combine(outDir, "viewpoint.bcfv");
      File.WriteAllText(bcfvPath, bcfvXml, new UTF8Encoding(false));

      string snapshotPath = null;
      bool captureSnapshot = request.CaptureSnapshot ?? true;
      if (captureSnapshot)
      {
        int pixelSize = request.PixelSize ?? ImagingUtils.BcfMaxPixelSize;
        if (pixelSize < 256)
          pixelSize = 256;
        else if (pixelSize > 4096)
          pixelSize = 4096;

        snapshotPath = ExportActiveViewPng(doc, outDir, pixelSize);
      }

      string cameraType = visInfo.OrthogonalCamera != null
        ? "OrthogonalCamera"
        : (visInfo.PerspectiveCamera != null ? "PerspectiveCamera" : "None");
      int elementCount = visInfo.Components?.Selection?.Length ?? 0;

      return BcfAutomationResponse.Success(request.Id, new
      {
        viewpointGuid,
        bcfvPath,
        bcfvXml,
        snapshotPath,
        cameraType,
        hasSheetCamera = visInfo.SheetCamera != null,
        clippingPlaneCount = visInfo.ClippingPlanes?.Length ?? 0,
        elementCount,
        viewName = activeView.Name ?? string.Empty,
        viewType = activeView.ViewType.ToString()
      });
    }

    private static BcfAutomationResponse HandleOpenViewpoint(UIApplication app, BcfAutomationRequest request)
    {
      UIDocument uidoc = app?.ActiveUIDocument;
      if (uidoc?.Document == null)
        return BcfAutomationResponse.Fail(request.Id, "NO_ACTIVE_DOCUMENT", "No active Revit document.");

      VisualizationInfo visInfo = null;
      if (!string.IsNullOrWhiteSpace(request.BcfvXml))
      {
        visInfo = DeserializeVisualizationInfo(request.BcfvXml);
      }
      else if (!string.IsNullOrWhiteSpace(request.BcfvPath))
      {
        if (!File.Exists(request.BcfvPath))
          return BcfAutomationResponse.Fail(request.Id, "FILE_NOT_FOUND", "Viewpoint file not found: " + request.BcfvPath);
        visInfo = DeserializeVisualizationInfo(File.ReadAllText(request.BcfvPath, Encoding.UTF8));
      }
      else
      {
        RevitWindow openWin = BcfierRevitHost.TryGetOpenWindow();
        if (openWin?.Bcfier != null)
          visInfo = openWin.Bcfier.TryFindOpenViewpoint(request.Path, request.TopicGuid, request.ViewpointGuid);
      }

      if (visInfo == null)
        return BcfAutomationResponse.Fail(request.Id, "VIEWPOINT_NOT_FOUND", "Provide 'bcfvXml', 'bcfvPath', or an open report 'path'/'topicGuid'/'viewpointGuid'.");

      ViewpointOpenMode openMode = string.Equals(request.OpenMode, "3d", StringComparison.OrdinalIgnoreCase)
        ? ViewpointOpenMode.Orthogonal3D
        : ViewpointOpenMode.Associated;

      var openHandler = new ExtEvntOpenView
      {
        v = visInfo,
        ApplyVisibilityIsolation = request.Isolate,
        OpenMode = openMode
      };
      openHandler.Execute(app);

      return BcfAutomationResponse.Success(request.Id, new
      {
        opened = true,
        isolate = request.Isolate,
        openMode = openMode.ToString()
      });
    }

    private static BcfComponent[] ResolveComponents(Document hostDoc, List<BcfAutomationElementRef> refs)
    {
      string versionName = hostDoc.Application.VersionName;
      var result = new List<BcfComponent>();
      var linkCache = new Dictionary<int, Document>();

      foreach (BcfAutomationElementRef item in refs)
      {
        if (item == null || item.ElementId <= 0)
          continue;

        Document targetDoc = hostDoc;
        int linkInstanceId = item.LinkInstanceId;
        if (linkInstanceId > 0)
        {
          if (!linkCache.TryGetValue(linkInstanceId, out targetDoc))
          {
            var linkInst = hostDoc.GetElement(RevitIdHelper.FromInt(linkInstanceId)) as RevitLinkInstance;
            targetDoc = linkInst?.GetLinkDocument();
            linkCache[linkInstanceId] = targetDoc;
          }

          if (targetDoc == null)
            continue;
        }

        ElementId elemId = RevitIdHelper.FromInt(item.ElementId);
        Element element = targetDoc.GetElement(elemId);
        if (element == null)
          continue;

        result.Add(RevitView.ToComponent(targetDoc, elemId, versionName, linkInstanceId));
      }

      return result.ToArray();
    }

    private static string ExportActiveViewPng(Document doc, string outputDir, int pixelSize)
    {
      string tempBase = Path.Combine(outputDir, "snapshot");
      string expectedPng = tempBase + ".png";
      if (File.Exists(expectedPng))
        File.Delete(expectedPng);

      var options = new ImageExportOptions
      {
        FilePath = tempBase,
        HLRandWFViewsFileType = ImageFileType.PNG,
        ShadowViewsFileType = ImageFileType.PNG,
        ExportRange = ExportRange.VisibleRegionOfCurrentView,
        ZoomType = ZoomFitType.FitToPage,
        ImageResolution = ImageResolution.DPI_300,
        PixelSize = pixelSize
      };
      doc.ExportImage(options);

      if (File.Exists(expectedPng))
        return expectedPng;

      string fallback = Directory.GetFiles(outputDir, "snapshot*.png")
        .OrderByDescending(File.GetLastWriteTimeUtc)
        .FirstOrDefault();
      if (!string.IsNullOrEmpty(fallback) && !string.Equals(fallback, expectedPng, StringComparison.OrdinalIgnoreCase))
      {
        File.Copy(fallback, expectedPng, overwrite: true);
        try { File.Delete(fallback); } catch { }
        return expectedPng;
      }

      return fallback;
    }

    private static string SerializeVisualizationInfo(VisualizationInfo visInfo)
    {
      var serializer = new XmlSerializer(typeof(VisualizationInfo));
      var settings = new XmlWriterSettings
      {
        Encoding = new UTF8Encoding(false),
        Indent = true,
        OmitXmlDeclaration = false
      };

      using (var ms = new MemoryStream())
      using (var writer = XmlWriter.Create(ms, settings))
      {
        serializer.Serialize(writer, visInfo);
        return Encoding.UTF8.GetString(ms.ToArray());
      }
    }

    private static VisualizationInfo DeserializeVisualizationInfo(string xml)
    {
      if (string.IsNullOrWhiteSpace(xml))
        return null;

      var serializer = new XmlSerializer(typeof(VisualizationInfo));
      using (var reader = new StringReader(xml))
        return serializer.Deserialize(reader) as VisualizationInfo;
    }
  }
}
