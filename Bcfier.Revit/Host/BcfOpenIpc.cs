using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using Autodesk.Revit.UI;

namespace Bcfier.Revit.Host
{
  /// <summary>
  /// Локальный named pipe для открытия .bcf / .bcfzip из Explorer (SmartBcfier.Open.exe)
  /// без глобального WH_MOUSE_LL. Имя: SmartBcfier.Revit.{pid}.
  /// </summary>
  public static class BcfOpenIpc
  {
    public const string PipeNamePrefix = "SmartBcfier.Revit.";
    public const string OpenCommand = "OPEN";

    private static readonly ConcurrentQueue<string> PendingPaths = new ConcurrentQueue<string>();
    private static readonly object Gate = new object();

    private static ExternalEvent _externalEvent;
    private static CancellationTokenSource _cts;
    private static Thread _listenerThread;
    private static string _pipeName;

    /// <summary>Создаёт ExternalEvent и фоновый accept-loop. Вызывать из OnStartup.</summary>
    public static void Start()
    {
      lock (Gate)
      {
        if (_externalEvent == null)
          _externalEvent = ExternalEvent.Create(new OpenHandler());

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
        PipeDirection.In,
        1,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
#else
      return new NamedPipeServerStream(
        _pipeName,
        PipeDirection.In,
        1,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous);
#endif
    }

    private static void HandleClient(NamedPipeServerStream server)
    {
      using (var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, 1024, leaveOpen: true))
      {
        string command = reader.ReadLine();
        if (!string.Equals(command, OpenCommand, StringComparison.OrdinalIgnoreCase))
        {
          Log("Ignore command: " + (command ?? "(null)"));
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

    private static bool IsBcfPath(string path)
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

    private sealed class OpenHandler : IExternalEventHandler
    {
      public void Execute(UIApplication app)
      {
        try
        {
          if (app == null)
            return;

          BcfierRevitHost.EnsurePrivateAssemblyResolve();

          List<string> paths = TakePending();
          Log("OpenHandler Execute paths=" + paths.Count);
          if (paths.Count == 0)
            return;

          IntPtr owner = app.MainWindowHandle;
          BcfierRevitHost.OpenPanelAndLoadFiles(app, owner, paths);
        }
        catch (Exception ex)
        {
          Log("OpenHandler exception: " + ex);
          BcfierRevitHost.ShowRevitError("BCF", ex.Message);
        }
      }

      public string GetName() => "BcfOpenIpc.OpenHandler";
    }
  }
}
