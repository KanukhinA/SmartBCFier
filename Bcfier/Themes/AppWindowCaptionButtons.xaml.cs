using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Bcfier.Themes
{
  /// <summary>Свернуть / развернуть / закрыть для frameless-окон.</summary>
  public partial class AppWindowCaptionButtons : UserControl
  {
    private Window _window;

    public AppWindowCaptionButtons()
    {
      InitializeComponent();
      Loaded += OnLoaded;
      Unloaded += OnUnloaded;
    }

    /// <summary>Если подписаны — закрытие на стороне окна; иначе DialogResult=false / Close().</summary>
    public event RoutedEventHandler CloseClick;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
      _window = Window.GetWindow(this);
      if (_window == null)
        return;

      _window.StateChanged -= Window_StateChanged;
      _window.StateChanged += Window_StateChanged;
      UpdateMaximizeGlyph();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
      if (_window != null)
        _window.StateChanged -= Window_StateChanged;
      _window = null;
    }

    private void Window_StateChanged(object sender, EventArgs e) => UpdateMaximizeGlyph();

    private void UpdateMaximizeGlyph()
    {
      try
      {
        if (MaximizeButton == null || _window == null)
          return;

        bool maximized = _window.WindowState == WindowState.Maximized;
        MaximizeButton.Style = (Style)FindResource(
          maximized ? "SpSettingsHeaderRestore" : "SpSettingsHeaderMaximize");
        AutomationProperties.SetName(
          MaximizeButton,
          maximized ? "Восстановить" : "Развернуть");
      }
      catch
      {
        // стиль шапки не критичен
      }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        Window w = _window ?? Window.GetWindow(this);
        if (w != null)
          w.WindowState = WindowState.Minimized;
      }
      catch
      {
        // ignore
      }
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        Window w = _window ?? Window.GetWindow(this);
        if (w == null)
          return;

        w.WindowState = w.WindowState == WindowState.Maximized
          ? WindowState.Normal
          : WindowState.Maximized;
      }
      catch
      {
        // ignore
      }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
      if (CloseClick != null)
      {
        CloseClick(this, e);
        return;
      }

      try
      {
        Window w = _window ?? Window.GetWindow(this);
        if (w == null)
          return;

        try
        {
          w.DialogResult = false;
        }
        catch
        {
          // не ShowDialog
        }

        w.Close();
      }
      catch
      {
        // ignore
      }
    }
  }
}
