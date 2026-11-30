using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Bcfier.Annotate
{
  /// <summary>
  /// Revit runs our ExternalCommand on its UI thread. WinForms/WPF <c>ShowDialog</c>
  /// calls EnableWindow(false) on every other top-level HWND on that thread (incl. Revit).
  /// If the modal exits via exception / kill / incomplete close, Revit stays disabled →
  /// appears "unclickable". Always restore in finally.
  /// </summary>
  internal static class ModalUiGuard
  {
    private delegate bool EnumThreadWndProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr hWnd, bool bEnable);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint dwThreadId, EnumThreadWndProc lpfn, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>Best-effort Revit (or host) main HWND when caller did not pass one.</summary>
    public static IntPtr ResolveOwnerHwnd(IntPtr preferred)
    {
      if (preferred != IntPtr.Zero && IsWindow(preferred))
        return preferred;
      try
      {
        IntPtr main = Process.GetCurrentProcess().MainWindowHandle;
        if (main != IntPtr.Zero && IsWindow(main))
          return main;
      }
      catch
      {
        // ignore
      }
      return preferred;
    }

    public static void AttachWpfOwner(Window window, IntPtr ownerHwnd)
    {
      if (window == null)
        return;
      IntPtr owner = ResolveOwnerHwnd(ownerHwnd);
      if (owner == IntPtr.Zero)
        return;
      try
      {
        new WindowInteropHelper(window) { Owner = owner };
      }
      catch
      {
        // Owner is best-effort
      }
    }

    /// <summary>Re-enable owner + any thread top-level windows left disabled by a broken modal.</summary>
    public static void Restore(IntPtr ownerHwnd)
    {
      try
      {
        IntPtr owner = ResolveOwnerHwnd(ownerHwnd);
        if (owner != IntPtr.Zero && IsWindow(owner) && !IsWindowEnabled(owner))
          EnableWindow(owner, true);

        uint tid = GetCurrentThreadId();
        EnumThreadWindows(tid, (hWnd, _) =>
        {
          try
          {
            if (hWnd != IntPtr.Zero && IsWindow(hWnd) && !IsWindowEnabled(hWnd))
              EnableWindow(hWnd, true);
          }
          catch
          {
            // continue enum
          }
          return true;
        }, IntPtr.Zero);
      }
      catch
      {
        // never throw from cleanup
      }
    }

    public static IDisposable Scope(IntPtr ownerHwnd) => new RestoreScope(ownerHwnd);

    private sealed class RestoreScope : IDisposable
    {
      private readonly IntPtr _owner;
      private bool _disposed;

      public RestoreScope(IntPtr ownerHwnd) => _owner = ownerHwnd;

      public void Dispose()
      {
        if (_disposed)
          return;
        _disposed = true;
        Restore(_owner);
      }
    }

    /// <summary>IWin32Window wrapper for WinForms ShowDialog(owner).</summary>
    internal sealed class Win32Window : System.Windows.Forms.IWin32Window
    {
      public Win32Window(IntPtr handle) => Handle = handle;
      public IntPtr Handle { get; }
    }
  }
}
