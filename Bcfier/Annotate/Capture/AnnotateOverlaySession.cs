using System;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Media.Imaging;
using Bcfier.Annotate.Ui;

namespace Bcfier.Annotate.Capture
{
  /// <summary>
  /// Future Cap–style flow: one pixel-accurate WinForms freeze overlay on a single monitor
  /// (under cursor for Quick BCF). Other monitors stay uncovered and usable by other apps.
  /// After region select the Sitch toolbar appears on the same overlay (no second window).
  /// </summary>
  public static class AnnotateOverlaySession
  {
    public static AnnotateOverlayResult RunQuickBcf(
      Func<bool> canAppendCurrent,
      IntPtr ownerHwnd = default,
      Bcfier.Bcf.Bcf2.VisualizationInfo visInfo = null)
    {
      return Run(quickBcfMode: true, canAppendCurrent, skipSelect: false, existingImage: null, ownerHwnd, visInfo);
    }

    public static AnnotateOverlayResult RunAnnotateExisting(
      BitmapSource image,
      IntPtr ownerHwnd = default)
    {
      return Run(quickBcfMode: false, canAppendCurrent: null, skipSelect: true, existingImage: image, ownerHwnd, visInfo: null);
    }

    private static AnnotateOverlayResult Run(
      bool quickBcfMode,
      Func<bool> canAppendCurrent,
      bool skipSelect,
      BitmapSource existingImage,
      IntPtr ownerHwnd,
      Bcfier.Bcf.Bcf2.VisualizationInfo visInfo)
    {
      IntPtr owner = ModalUiGuard.ResolveOwnerHwnd(ownerHwnd);
      using (ModalUiGuard.Scope(owner))
      {
        // One monitor only: dim/capture that screen; other monitors stay free for other apps.
        // Quick BCF: monitor under cursor. Annotate-existing: owner window's monitor.
        Rectangle overlayBounds = skipSelect
          ? GetOwnerMonitorBounds(owner)
          : GetCursorMonitorBounds();

        BitmapSource freeze = existingImage
          ?? ScreenFreezer.CaptureRegion(
            overlayBounds.X, overlayBounds.Y, overlayBounds.Width, overlayBounds.Height);
        if (freeze == null)
          return AnnotateOverlayResult.Cancelled();

        using (var form = new OverlayHostForm(overlayBounds))
        {
          var root = new AnnotateOverlayRoot();
          root.BeginSession(freeze, quickBcfMode, canAppendCurrent, skipSelect, visInfo);
          form.BindRoot(root);
          root.RequestClose += () =>
          {
            form.DialogResult = root.Destination == AnnotateSaveDestination.Cancelled
              ? DialogResult.Cancel
              : DialogResult.OK;
            form.Close();
          };

          var host = new ElementHost
          {
            Dock = DockStyle.Fill,
            Child = root
          };
          form.Controls.Add(host);

          if (owner != IntPtr.Zero)
            form.ShowDialog(new ModalUiGuard.Win32Window(owner));
          else
            form.ShowDialog();

          return new AnnotateOverlayResult(root.Destination, root.ResultImage, root.SuggestedName);
        }
      }
    }

    private static Rectangle GetCursorMonitorBounds()
    {
      try
      {
        Screen screen = Screen.FromPoint(Cursor.Position);
        if (screen != null)
          return screen.Bounds;
      }
      catch { /* fall through */ }

      return GetOwnerMonitorBounds(IntPtr.Zero);
    }

    private static Rectangle GetOwnerMonitorBounds(IntPtr owner)
    {
      try
      {
        Screen screen = owner != IntPtr.Zero
          ? Screen.FromHandle(owner)
          : Screen.FromPoint(Cursor.Position);
        if (screen != null)
          return screen.Bounds;
      }
      catch { /* fall through */ }

      try
      {
        return Screen.PrimaryScreen.Bounds;
      }
      catch
      {
        return ToRectangle(NativeScreen.GetVirtualScreenBounds());
      }
    }

    private static Rectangle ToRectangle(System.Windows.Int32Rect r) =>
      new Rectangle(r.X, r.Y, r.Width, r.Height);

    private sealed class OverlayHostForm : Form
    {
      private AnnotateOverlayRoot _root;

      public OverlayHostForm(Rectangle bounds)
      {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        KeyPreview = true;
        BackColor = Color.Black;
        DoubleBuffered = true;

        Shown += (_, __) =>
        {
          try
          {
            NativeScreen.SetWindowPos(
              Handle,
              NativeScreen.HWND_TOPMOST,
              bounds.X, bounds.Y, bounds.Width, bounds.Height,
              NativeScreen.SWP_SHOWWINDOW);
          }
          catch { /* best effort */ }
          Activate();
        };

        FormClosing += (_, e) =>
        {
          if (DialogResult == DialogResult.None)
            DialogResult = DialogResult.Cancel;
        };
      }

      public void BindRoot(AnnotateOverlayRoot root) => _root = root;

      protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
      {
        if (keyData == Keys.Escape)
        {
          DialogResult = DialogResult.Cancel;
          Close();
          return true;
        }
        if (keyData == (Keys.Control | Keys.S) && _root != null && _root.TryApplySaveShortcut())
          return true;
        if (keyData == (Keys.Control | Keys.C) && _root != null && _root.TryApplyCopyShortcut())
          return true;
        return base.ProcessCmdKey(ref msg, keyData);
      }
    }
  }

  public sealed class AnnotateOverlayResult
  {
    public AnnotateOverlayResult(
      AnnotateSaveDestination destination,
      BitmapSource image,
      string suggestedName = null)
    {
      Destination = destination;
      Image = image;
      SuggestedName = suggestedName;
    }

    public AnnotateSaveDestination Destination { get; }
    public BitmapSource Image { get; }
    /// <summary>First ~20 chars from annotation text for BCF auto-naming, or null.</summary>
    public string SuggestedName { get; }

    public static AnnotateOverlayResult Cancelled() =>
      new AnnotateOverlayResult(AnnotateSaveDestination.Cancelled, null);
  }
}
