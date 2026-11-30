using System;
using System.Drawing;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Forms;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Drawing.Size;

namespace Bcfier.Annotate.Capture
{
  /// <summary>
  /// Freeze virtual screen and let the user drag a region.
  /// WinForms overlay (pixel Bounds) — avoids WPF DIP/physical mismatch that resizes Revit.
  /// </summary>
  public static class RegionCaptureService
  {
    public static BitmapSource CaptureRegionInteractive(IntPtr ownerHwnd = default)
    {
      IntPtr owner = ModalUiGuard.ResolveOwnerHwnd(ownerHwnd);
      using (ModalUiGuard.Scope(owner))
      {
        BitmapSource freeze = ScreenFreezer.CaptureVirtualScreen();
        Int32Rect virtualBounds = NativeScreen.GetVirtualScreenBounds();

        using (var overlay = new RegionOverlayForm(freeze, virtualBounds))
        {
          DialogResult result;
          if (owner != IntPtr.Zero)
            result = overlay.ShowDialog(new ModalUiGuard.Win32Window(owner));
          else
            result = overlay.ShowDialog();

          if (result != DialogResult.OK || overlay.SelectedPhysical.IsEmpty)
            return null;

          Rectangle sel = overlay.SelectedPhysical;
          var crop = new Int32Rect(
            sel.X - virtualBounds.X,
            sel.Y - virtualBounds.Y,
            sel.Width,
            sel.Height);
          return ScreenFreezer.Crop(freeze, crop);
        }
      }
    }

    private sealed class RegionOverlayForm : Form
    {
      private readonly Bitmap _freezeGdi;
      private readonly Int32Rect _virtualBounds;
      private Point? _start;
      private Rectangle _sel;
      private bool _dragging;

      public Rectangle SelectedPhysical { get; private set; }

      public RegionOverlayForm(BitmapSource freeze, Int32Rect virtualBounds)
      {
        _virtualBounds = virtualBounds;
        _freezeGdi = BitmapFromSource(freeze);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        // Pixel bounds of the virtual screen — no WPF DIP conversion.
        Bounds = new Rectangle(virtualBounds.X, virtualBounds.Y, virtualBounds.Width, virtualBounds.Height);
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = Color.Black;

        Paint += OnPaint;
        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
        KeyDown += OnKeyDown;
        FormClosing += OnFormClosing;
        Shown += (_, __) =>
        {
          try
          {
            NativeScreen.SetWindowPos(
              Handle,
              NativeScreen.HWND_TOPMOST,
              virtualBounds.X,
              virtualBounds.Y,
              virtualBounds.Width,
              virtualBounds.Height,
              NativeScreen.SWP_SHOWWINDOW);
          }
          catch { /* best effort */ }
          Activate();
          Focus();
        };
      }

      protected override void Dispose(bool disposing)
      {
        if (disposing)
          _freezeGdi?.Dispose();
        base.Dispose(disposing);
      }

      protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
      {
        // Escape even if a child somehow steals KeyPreview.
        if (keyData == Keys.Escape)
        {
          CancelAndClose();
          return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
      }

      private void OnFormClosing(object sender, FormClosingEventArgs e)
      {
        // Alt+F4 / taskbar close without DialogResult would leave ShowDialog hanging oddly;
        // ensure a definite result so EnableWindow restore runs.
        if (DialogResult == DialogResult.None)
          DialogResult = DialogResult.Cancel;
      }

      private void OnKeyDown(object sender, KeyEventArgs e)
      {
        if (e.KeyCode == Keys.Escape)
        {
          CancelAndClose();
          e.Handled = true;
        }
      }

      private void CancelAndClose()
      {
        DialogResult = DialogResult.Cancel;
        Close();
      }

      private void OnMouseDown(object sender, MouseEventArgs e)
      {
        if (e.Button == MouseButtons.Right)
        {
          CancelAndClose();
          return;
        }
        if (e.Button != MouseButtons.Left)
          return;
        _start = e.Location;
        _dragging = true;
        _sel = new Rectangle(e.Location, Size.Empty);
        Invalidate();
      }

      private void OnMouseMove(object sender, MouseEventArgs e)
      {
        if (!_dragging || _start == null)
          return;
        _sel = NormalizeRect(_start.Value, e.Location);
        Invalidate();
      }

      private void OnMouseUp(object sender, MouseEventArgs e)
      {
        if (!_dragging || _start == null)
          return;
        _dragging = false;
        _sel = NormalizeRect(_start.Value, e.Location);
        if (_sel.Width < 4 || _sel.Height < 4)
        {
          CancelAndClose();
          return;
        }

        SelectedPhysical = new Rectangle(
          _virtualBounds.X + _sel.X,
          _virtualBounds.Y + _sel.Y,
          _sel.Width,
          _sel.Height);
        DialogResult = DialogResult.OK;
        Close();
      }

      private void OnPaint(object sender, PaintEventArgs e)
      {
        Graphics g = e.Graphics;
        if (_freezeGdi != null)
          g.DrawImage(_freezeGdi, 0, 0, Width, Height);

        using (var dim = new SolidBrush(Color.FromArgb(100, 26, 35, 48)))
          g.FillRectangle(dim, ClientRectangle);

        if (_sel.Width > 0 && _sel.Height > 0)
        {
          // Clear dim inside selection by redrawing freeze crop
          g.SetClip(_sel);
          if (_freezeGdi != null)
            g.DrawImage(_freezeGdi, 0, 0, Width, Height);
          g.ResetClip();

          using (var pen = new Pen(Color.FromArgb(255, 13, 169, 202), 2))
            g.DrawRectangle(pen, _sel.X, _sel.Y, _sel.Width - 1, _sel.Height - 1);
        }
      }

      private static Rectangle NormalizeRect(Point a, Point b)
      {
        int x1 = Math.Min(a.X, b.X);
        int y1 = Math.Min(a.Y, b.Y);
        int x2 = Math.Max(a.X, b.X);
        int y2 = Math.Max(a.Y, b.Y);
        return Rectangle.FromLTRB(x1, y1, x2, y2);
      }

      private static Bitmap BitmapFromSource(BitmapSource source)
      {
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
        using (var ms = new System.IO.MemoryStream())
        {
          encoder.Save(ms);
          ms.Position = 0;
          // Clone so stream can be disposed
          using (var tmp = new Bitmap(ms))
            return new Bitmap(tmp);
        }
      }
    }
  }
}
