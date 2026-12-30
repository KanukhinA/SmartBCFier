using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using Autodesk.Revit.UI;
using Bcfier.Data;

namespace Bcfier.Revit.Host
{
  /// <summary>
  /// Локальный named pipe Smart BCFier (<c>SmartBcfier.Revit.{pid}</c>):
  /// 1) Устаревшая текстовая команда <c>OPEN\n&lt;path&gt;</c> из Explorer (SmartBcfier.Open.exe).
  /// 2) Публичный однострочный JSON-протокол автоматизации (<c>ping</c>, <c>open_bcf</c>,
  ///    <c>reload_bcf</c>, <c>capture_viewpoint</c>, <c>open_viewpoint</c>).
  /// </summary>
  public static class BcfOpenIpc
  {
    public const string PipeNamePrefix = "SmartBcfier.Revit.";
    public const string OpenCommand = "OPEN";

    private const int RequestTimeoutMs = 30000;

    private static readonly ConcurrentQueue<string> PendingPaths = new ConcurrentQueue<string>();
    private static readonly ConcurrentQueue<PendingJsonCall> PendingJsonCalls = new ConcurrentQueue<PendingJsonCall>();
    private static readonly object Gate = new object();

    private static ExternalEvent _externalEvent;
    private static CancellationTokenSource _cts;
    private static Thread _listenerThread;
    private static string _pipeName;

    private sealed class PendingJsonCall
    {
      public BcfAutomationRequest Request { get; set; }
      public BcfAutomationResponse Response { get; set; }
      public ManualResetEventSlim Done { get; } = new ManualResetEventSlim(false);
    }

    /// <summary>Создаёт ExternalEvent и фоновый accept-loop. Вызывать из OnStartup.</summary>
    public static void Start()
    {
      lock (Gate)
      {
        if (_externalEvent == null)
          _externalEvent = ExternalEvent.Create(new IpcHandler());

        if (_listenerThread != null && _listenerThread.IsAlive)
          return;

        _cts = new CancellationTokenSource();
        _pipeName = PipeNamePrefix + Process.GetCurrentProcess().Id;
        var token = _cts.Token;
        _listenerThread = new Thread(() => ListenLoop(token))
        {
          IsBackground = true,
          Name = "BCFier.BcfOpenIpc"
        };
        _listenerThread.Start();
        Bcfier.Data.Utils.BcfFileAssociation.EnsureRegistered();
        Log("Start pipe=" + _pipeName);
      }
    }

    /// <summary>Останавливает listener. Вызывать из OnShutdown.</summary>
    public static void Stop()
    {
      lock (Gate)
      {
        try
        {
          _cts?.Cancel();
        }
        catch
        {
        }

        // Разбудить WaitForConnection фиктивным клиентом.
        try
        {
          if (!string.IsNullOrEmpty(_pipeName))
          {
            using (var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out))
            {
              client.Connect(200);
            }
          }
        }
        catch
        {
        }

        if (_listenerThread != null && _listenerThread.IsAlive)
        {
          if (!_listenerThread.Join(2000))
            Log("Stop: listener join timeout");
        }

        _listenerThread = null;
        _cts?.Dispose();
        _cts = null;
        _pipeName = null;

        while (PendingPaths.TryDequeue(out _))
        {
        }

        while (PendingJsonCalls.TryDequeue(out PendingJsonCall pending))
        {
          pending.Response = BcfAutomationResponse.Fail(pending.Request?.Id, "SHUTDOWN", "Revit is shutting down.");
          pending.Done.Set();
        }

        Log("Stop done");
      }
    }

    private static void ListenLoop(CancellationToken token)
    {
      while (!token.IsCancellationRequested)
      {
        NamedPipeServerStream server = null;
        try
        {
          server = CreateServer();
          server.WaitForConnection();
          if (token.IsCancellationRequested)
            break;

          HandleClient(server);
        }
        catch (Exception ex)
        {
          if (!token.IsCancellationRequested)
            Log("ListenLoop: " + ex.Message);
        }
        finally
        {
          try
          {
            server?.Dispose();
          }
          catch
          {
          }
        }
      }
    }

    private static NamedPipeServerStream CreateServer()
    {
#if NET
      return new NamedPipeServerStream(
        _pipeName,
        PipeDirection.InOut,
        4,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
#else
      return new NamedPipeServerStream(
        _pipeName,
        PipeDirection.InOut,
        4,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous);
#endif
    }

    private static void HandleClient(NamedPipeServerStream server)
    {
      using (var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, 4096, leaveOpen: true))
      {
        string firstLine = reader.ReadLine();
        if (string.IsNullOrWhiteSpace(firstLine))
          return;

        if (BcfAutomationProtocol.IsJsonCommand(firstLine))
        {
          HandleJsonClient(server, firstLine);
          return;
        }

        if (!string.Equals(firstLine, OpenCommand, StringComparison.OrdinalIgnoreCase))
        {
          Log("Ignore command: " + firstLine);
          return;
        }

        var paths = new List<string>();
        string line;
        while ((line = reader.ReadLine()) != null)
        {
          if (string.IsNullOrWhiteSpace(line))
            continue;
          if (IsBcfPath(line) && File.Exists(line))
            paths.Add(line);
          else
            Log("Skip path: " + line);
        }

        if (paths.Count == 0)
        {
          Log("OPEN with no valid paths");
          return;
        }

        EnqueueAndRaise(paths);
      }
    }

    private static void HandleJsonClient(NamedPipeServerStream server, string jsonLine)
    {
      BcfAutomationResponse response;
      if (!BcfAutomationProtocol.TryParseRequest(jsonLine, out BcfAutomationRequest request, out string parseError))
      {
        response = BcfAutomationResponse.Fail(null, "INVALID_JSON", parseError);
      }
      else
      {
        Log("JSON cmd=" + request.Cmd + " id=" + (request.Id ?? "-"));
        response = DispatchJsonToRevit(request);
      }

      try
      {
        string payload = BcfAutomationProtocol.SerializeResponse(response);
        using (var writer = new StreamWriter(server, new UTF8Encoding(false), 4096, leaveOpen: true))
        {
          writer.WriteLine(payload);
          writer.Flush();
        }
        server.WaitForPipeDrain();
      }
      catch (Exception ex)
      {
        Log("JSON write failed: " + ex.Message);
      }
    }

    private static BcfAutomationResponse DispatchJsonToRevit(BcfAutomationRequest request)
    {
      if (_externalEvent == null)
        return BcfAutomationResponse.Fail(request.Id, "NOT_READY", "Smart BCFier ExternalEvent is not initialized.");

      var call = new PendingJsonCall { Request = request };
      PendingJsonCalls.Enqueue(call);

      try
      {
        ExternalEventRequest reqStatus = _externalEvent.Raise();
        if (reqStatus != ExternalEventRequest.Accepted && reqStatus != ExternalEventRequest.Pending)
          return BcfAutomationResponse.Fail(request.Id, "REVIT_BUSY", "Revit rejected ExternalEvent: " + reqStatus);
      }
      catch (Exception ex)
      {
        return BcfAutomationResponse.Fail(request.Id, "RAISE_FAILED", ex.Message);
      }

      if (!call.Done.Wait(RequestTimeoutMs))
        return BcfAutomationResponse.Fail(request.Id, "TIMEOUT", "Timed out waiting for Revit API execution (Revit may have a modal dialog open).");

      return call.Response ?? BcfAutomationResponse.Fail(request.Id, "INTERNAL_ERROR", "No response produced.");
    }

    private static void EnqueueAndRaise(IEnumerable<string> paths)
    {
      bool any = false;
      foreach (string path in paths)
      {
        if (Array.Exists(PendingPaths.ToArray(), p =>
              string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
          continue;

        PendingPaths.Enqueue(path);
        any = true;
        Log("Enqueue: " + path);
      }

      if (!any)
        return;

      try
      {
        if (_externalEvent == null)
        {
          Log("Raise skipped: ExternalEvent is null");
          return;
        }

        _externalEvent.Raise();
        Log("Raise ExternalEvent: ok");
      }
      catch (Exception ex)
      {
        Log("Raise failed: " + ex.Message);
      }
    }

    private static List<string> TakePending()
    {
      var paths = new List<string>();
      while (PendingPaths.TryDequeue(out string path))
        paths.Add(path);
      return paths;
    }

    internal static bool IsBcfPath(string path)
    {
      if (string.IsNullOrWhiteSpace(path))
        return false;

      string extension = Path.GetExtension(path);
      return extension.Equals(".bcf", StringComparison.OrdinalIgnoreCase)
          || extension.Equals(".bcfzip", StringComparison.OrdinalIgnoreCase);
    }

    private static void Log(string message)
    {
      try
      {
        string dir = Path.Combine(
          Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
          "BCFier");
        Directory.CreateDirectory(dir);
        File.AppendAllText(
          Path.Combine(dir, "bcf-open-ipc.log"),
          DateTime.Now.ToString("HH:mm:ss.fff") + " [IPC] " + message + Environment.NewLine);
      }
      catch
      {
      }
    }

    private sealed class IpcHandler : IExternalEventHandler
    {
      public void Execute(UIApplication app)
      {
        try
        {
          if (app == null)
            return;

          BcfierRevitHost.EnsurePrivateAssemblyResolve();

          // 1) Legacy OPEN paths from SmartBcfier.Open.exe
          List<string> paths = TakePending();
          if (paths.Count > 0)
          {
            Log("IpcHandler Execute OPEN paths=" + paths.Count);
            IntPtr owner = app.MainWindowHandle;
            BcfierRevitHost.OpenPanelAndLoadFiles(app, owner, paths);
          }

          // 2) Public JSON automation calls
          while (PendingJsonCalls.TryDequeue(out PendingJsonCall call))
          {
            try
            {
              call.Response = BcfAutomationHandler.Execute(app, call.Request, _pipeName);
            }
            catch (Exception ex)
            {
              call.Response = BcfAutomationResponse.Fail(call.Request?.Id, "EXECUTION_ERROR", ex.Message);
            }
            finally
            {
              call.Done.Set();
            }
          }
        }
        catch (Exception ex)
        {
          Log("IpcHandler exception: " + ex);
          while (PendingJsonCalls.TryDequeue(out PendingJsonCall call))
          {
            call.Response = BcfAutomationResponse.Fail(call.Request?.Id, "EXECUTION_ERROR", ex.Message);
            call.Done.Set();
          }
        }
      }

      public string GetName() => "BcfOpenIpc.IpcHandler";
    }
  }
}
