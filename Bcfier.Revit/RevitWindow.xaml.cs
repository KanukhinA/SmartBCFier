using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Revit.Data;
using Bcfier.Revit.Entry;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows.Threading;
using Component = Bcfier.Bcf.Bcf2.Component;
using Point = Bcfier.Bcf.Bcf2.Point;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.Themes;

namespace Bcfier.Revit
{
  /// <summary>
  /// Interaction logic for MainWindow.xaml
  /// </summary>
  public partial class RevitWindow : Window
  {
    private ExternalEvent ExtEvent;
    private ExtEvntOpenView Handler;
    private UIApplication uiapp;
    private HwndSource _hwndSource;
    private const int WmKeyDown = 0x0100;
    private const int VkS = 0x53;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkShift = 0x10;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    /// <summary>
    /// Constructor
    /// </summary>
    /// <param name="_uiapp"></param>
    /// <param name="exEvent"></param>
    /// <param name="handler"></param>
    public RevitWindow(UIApplication _uiapp, ExternalEvent exEvent, ExtEvntOpenView handler)
    {
      // Культура до InitializeComponent — иначе {x:Static loc:...} берёт дефолт потока
      Loc.ApplyCultureFromSettings();
      InitializeComponent();
      TryBindOpenViewIsolatedCommand();

      Dispatcher.UnhandledException += OnDispatcherUnhandledException;

      try
      {
        ExtEvent = exEvent;
        Handler = handler;
        uiapp = _uiapp;
      }
      catch (Exception ex1)
      {
        RevitExceptionUi.Show(ex1);
      }
    }

    /// <summary>
    /// Загружает BCF-файлы в уже открытую панель.
    /// Старт через Dispatcher.ApplicationIdle: вызов идёт из ExternalEvent
    /// (drop / IPC), и await OpenBcfFilesAsync с ConfigureAwait(true) иначе
    /// может навсегда остаться на «Чтение BCF…» — continuation не доезжает до UI.
    /// </summary>
    public void OpenDroppedBcfFiles(IEnumerable<string> paths)
    {
      if (paths == null || Bcfier == null)
        return;

      var list = paths
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();
      if (list.Count == 0)
        return;

      Dispatcher.BeginInvoke(
        new Action(() => Bcfier.OpenBcfFiles(list)),
        DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// Перехватывает ошибки WPF в modeless-окне, чтобы они не закрывали Revit.
    /// </summary>
    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
      try
      {
        e.Handled = true;
        RevitExceptionUi.Show(e.Exception, Loc.Error);
      }
      catch
      {
        e.Handled = true;
      }
    }

    #region commands
    /// <summary>
    /// Подключает OpenViewIsolated без прямой ссылки на поле:
    /// при уже загруженном старом Bcfier.dll MissingFieldException не роняет окно.
    /// </summary>
    private void TryBindOpenViewIsolatedCommand()
    {
      try
      {
        FieldInfo field = typeof(Commands).GetField(
            "OpenViewIsolated",
            BindingFlags.Public | BindingFlags.Static);
        if (field?.GetValue(null) is ICommand command)
          CommandBindings.Add(new CommandBinding(command, OnOpenViewIsolated));
      }
      catch
      {
        // Старый Bcfier.dll — кнопка изоляции просто не будет обработана хостом
      }
    }

    /// <summary>
    /// Raises the External Event to accomplish a transaction in a modeless window
    /// http://help.autodesk.com/view/RVT/2014/ENU/?guid=GUID-0A0D656E-5C44-49E8-A891-6C29F88E35C0
    /// http://matteocominetti.com/starting-a-transaction-from-an-external-application-running-outside-of-api-context-is-not-allowed/
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void OnOpenView(object sender, ExecutedRoutedEventArgs e)
    {
      OpenViewInternal(e, ViewpointOpenMode.Orthogonal3D, false);
    }

    /// <summary>
    /// Клик по снимку: исходный план/разрез или восстановление в другой модели.
    /// </summary>
    private void OnOpenAssociatedView(object sender, ExecutedRoutedEventArgs e)
    {
      OpenViewInternal(e, ViewpointOpenMode.Associated, false);
    }

    /// <summary>
    /// Открывает viewpoint с временной изоляцией элементов по правилам BCF.
    /// </summary>
    private void OnOpenViewIsolated(object sender, ExecutedRoutedEventArgs e)
    {
      OpenViewInternal(e, ViewpointOpenMode.Orthogonal3D, true);
    }

    /// <summary>
    /// Открывает viewpoint в модели: снимок → ассоциированный вид, «3D» → Ortho + обрезка.
    /// </summary>
    private void OpenViewInternal(ExecutedRoutedEventArgs e, ViewpointOpenMode openMode, bool applyIsolation)
    {
      try
      {
        if (Bcfier.SelectedBcf() == null)
          return;
        var view = e.Parameter as ViewPoint;
        if (view == null)
          return;

        UIDocument uidoc = uiapp?.ActiveUIDocument;
        if (uidoc?.ActiveView == null)
          return;

        if (uidoc.ActiveView.ViewType == ViewType.Schedule)
        {
          MessageBox.Show(Loc.Get("ScheduleSnapshotWarning"),
              Loc.Warning, MessageBoxButton.OK, MessageBoxImage.Warning);
          return;
        }

        if (view.VisInfo == null)
        {
          RevitExceptionUi.Show(Loc.Get("ViewpointNull"), Loc.Error);
          return;
        }

        Handler.v = view.VisInfo;
        Handler.OpenMode = openMode;
        Handler.ApplyVisibilityIsolation = applyIsolation;
        ExtEvent.Raise();
      }
      catch (System.Exception ex1)
      {
        RevitExceptionUi.Show(ex1, "Error opening a View!");
      }
    }
    /// <summary>
    /// Same as in the windows app, but here we generate a VisInfo that is attached to the view
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void OnAddView(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        if (Bcfier.SelectedBcf() == null)
          return;
        var issue = e.Parameter as Markup;
        if (issue == null)
        {
          MessageBox.Show(Loc.Get("NoIssueSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }

        if (!EnsureTemporaryHideIsolateOffForAddView())
          return;

        // Выбор области скриншота как в Quick BCF; на время захвата скрываем панель, чтобы не загораживать модель.
        System.Windows.Media.Imaging.BitmapSource capturedSnapshot = null;
        bool wasVisible = IsVisible;
        try
        {
          if (wasVisible)
          {
            Hide();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            System.Threading.Thread.Sleep(120);
          }

          capturedSnapshot = global::Bcfier.Annotate.Capture.RegionCaptureService.CaptureRegionInteractive(
            uiapp?.MainWindowHandle ?? IntPtr.Zero);
        }
        finally
        {
          if (wasVisible && !IsVisible)
            Show();
        }

        // Пользователь отменил выделение области (Esc) — не открываем диалог добавления вида.
        if (capturedSnapshot == null)
          return;

        // Modeless: ShowDialog + PickObjects / GenerateViewpoint даёт вложенную модалку и зависание Revit.
        var dialog = new AddViewRevit(
          issue,
          Bcfier.SelectedBcf().TempPath,
          uiapp.ActiveUIDocument,
          editingViewpoint: null,
          preCapturedSnapshot: capturedSnapshot)
        {
          Owner = this,
          WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        dialog.Closed += (_, __) => CompleteAddOrEditView(dialog, issue, editingView: null);
        dialog.Show();
      }
      catch (System.Exception ex1)
      {
        RevitExceptionUi.Show(ex1, "Error adding a View!");
      }
    }

    /// <summary>
    /// Редактирует существующий viewpoint: то же меню, что «Добавить вид».
    /// </summary>
    private void OnEditView(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        if (Bcfier.SelectedBcf() == null)
          return;

        var values = e.Parameter as object[];
        ViewPoint view = values != null && values.Length > 0 ? values[0] as ViewPoint : e.Parameter as ViewPoint;
        Markup issue = values != null && values.Length > 1 ? values[1] as Markup : null;

        if (issue == null)
        {
          MessageBox.Show(Loc.Get("NoIssueSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }
        if (view == null)
        {
          MessageBox.Show(Loc.Get("NoViewSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }

        if (!EnsureTemporaryHideIsolateOffForAddView())
          return;

        var dialog = new AddViewRevit(issue, Bcfier.SelectedBcf().TempPath, uiapp.ActiveUIDocument, view)
        {
          Owner = this,
          WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        dialog.Closed += (_, __) => CompleteAddOrEditView(dialog, issue, view);
        dialog.Show();
      }
      catch (System.Exception ex1)
      {
        RevitExceptionUi.Show(ex1, Loc.EditView);
      }
    }
    #endregion

    #region private methods

    /// <summary>
    /// После закрытия modeless «Добавить/править вид»: камера + Selection.
    /// Выполняется через ExternalEvent в валидном контексте Revit API.
    /// </summary>
    private void CompleteAddOrEditView(AddViewRevit dialog, Markup issue, ViewPoint editingView)
    {
      try
      {
        if (dialog == null || issue == null || !dialog.AddViewConfirmed)
          return;

        Component[] selected = dialog.GetSelectedComponents();
        if (selected.Length > 1000)
        {
          MessageBox.Show(
            Loc.TooManyComponents,
            Loc.RibbonPanel,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        }

        ViewPoint target = editingView ?? issue.Viewpoints.LastOrDefault();
        if (target == null)
          return;

        bool snapshotChanged = editingView != null
          && dialog.AddViewControl != null
          && dialog.AddViewControl.SnapshotWasChanged;
        bool elementsChanged = editingView != null && dialog.ElementsWereChanged;

        Action<UIApplication> completeAction = app =>
        {
          try
          {
            UIDocument uidoc = app?.ActiveUIDocument ?? uiapp?.ActiveUIDocument;

            // Правка только элементов: не переснимаем камеру с текущего вида Revit
            // (после «Выбрать элементы» активный вид/зум уже другие).
            if (editingView != null
                && !snapshotChanged
                && HasCameraData(editingView.VisInfo))
            {
              target.VisInfo = UpdateSelectionKeepingCamera(
                editingView.VisInfo, selected, target.Guid);
            }
            else
            {
              target.VisInfo = AttachGeneratedVisInfo(
                uidoc, selected, target.Guid);
            }

            target.IsServerDirty = true;

            if (issue.Header != null && issue.Header.Count > 0)
            {
              issue.Header[0].Filename = uidoc?.Document?.Title != null
                ? uidoc.Document.Title
                : Loc.Get("UnknownFilename");
            }

            if (editingView != null)
            {
              ViewpointEditAudit.AppendChangeComment(issue, editingView, snapshotChanged, elementsChanged);
              string snapPath = editingView.SnapshotPath;
              editingView.SnapshotPath = null;
              editingView.SnapshotPath = snapPath;
            }

            BcfFile activeBcf = Bcfier.SelectedBcf();
            if (activeBcf != null)
              activeBcf.HasBeenSaved = false;
            Bcfier.ScheduleRefreshComponentLinks();
            Bcfier.RefreshTableIfVisible();
          }
          catch (Exception ex)
          {
            RevitExceptionUi.Show(ex, editingView == null ? "Error adding a View!" : Loc.EditView);
          }
        };

        if (!Host.RevitComponentListHost.TryRunInRevitContext(completeAction))
          completeAction(uiapp);
      }
      catch (Exception ex)
      {
        RevitExceptionUi.Show(ex, editingView == null ? "Error adding a View!" : Loc.EditView);
      }
    }

    /// <summary>
    /// Камера + Selection из диалога. Selection всегда пишется (в т.ч. элементы связей);
    /// при сбое камеры остаётся VisInfo только с компонентами — список элементов не пустеет.
    /// </summary>
    private static VisualizationInfo AttachGeneratedVisInfo(
      UIDocument uidoc,
      Component[] selected,
      string viewpointGuid)
    {
      VisualizationInfo vis = RevitView.GenerateViewpoint(uidoc, selected)
        ?? RevitView.BuildSelectionOnlyViewpoint(selected);

      if (vis.Components == null)
        vis.Components = new Components();
      vis.Components.Selection = selected ?? Array.Empty<Component>();

      if (!string.IsNullOrWhiteSpace(viewpointGuid))
        vis.Guid = viewpointGuid;

      if (!HasCameraData(vis))
      {
        RevitExceptionUi.Show(
          Loc.Get("ViewpointCameraMissing"),
          Loc.Warning);
      }

      return vis;
    }

    /// <summary>
    /// Обновляет только Selection, оставляя Orthogonal/Perspective/SheetCamera и ClippingPlanes.
    /// </summary>
    private static VisualizationInfo UpdateSelectionKeepingCamera(
      VisualizationInfo existing,
      Component[] selected,
      string viewpointGuid)
    {
      VisualizationInfo vis = existing ?? new VisualizationInfo();
      if (vis.Components == null)
        vis.Components = new Components();

      vis.Components.Selection = selected ?? Array.Empty<Component>();

      if (!string.IsNullOrWhiteSpace(viewpointGuid))
        vis.Guid = viewpointGuid;

      return vis;
    }

    private static bool HasCameraData(VisualizationInfo vis)
    {
      return vis != null
        && (vis.OrthogonalCamera != null
            || vis.PerspectiveCamera != null
            || vis.SheetCamera != null);
    }

    /// <summary>
    /// Блокирует добавление/правку вида при активном Temporary Hide/Isolate.
    /// </summary>
    private bool EnsureTemporaryHideIsolateOffForAddView()
    {
      View activeView = uiapp?.ActiveUIDocument?.ActiveView;
      if (activeView == null)
        return true;

      try
      {
        if (!activeView.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate))
          return true;
      }
      catch
      {
        return true;
      }

      TaskDialog.Show(
        Loc.Warning,
        Loc.Get("TemporaryHideIsolateAddViewWarning"));
      return false;
    }

    /// <summary>
    /// passing event to the user control
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Window_Closing(object sender, CancelEventArgs e)
    {
      e.Cancel = Bcfier.onClosing(e);
    }

    /// <summary>Ctrl+S / Ctrl+C, в том числе когда фокус в поле ввода.</summary>
    private void RevitWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      Bcfier?.TryHandlePreviewKeyDown(e);
    }

    /// <summary>
    /// Revit часто забирает Ctrl+S у modeless-окна, поэтому ловим клавишу на HWND.
    /// </summary>
    private IntPtr RevitWindowWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
      if (msg != WmKeyDown || wParam.ToInt32() != VkS || !IsActive)
        return IntPtr.Zero;

      if (!IsKeyDown(VkControl) || IsKeyDown(VkMenu) || IsKeyDown(VkShift))
        return IntPtr.Zero;

      if (Bcfier != null && Bcfier.TrySaveFromShortcut())
        handled = true;

      return IntPtr.Zero;
    }

    private static bool IsKeyDown(int virtualKey) => (GetKeyState(virtualKey) & 0x8000) != 0;

    private void RevitWindow_Closed(object sender, EventArgs e)
    {
      Dispatcher.UnhandledException -= OnDispatcherUnhandledException;

      if (_hwndSource == null)
        return;
      _hwndSource.RemoveHook(RevitWindowWndProc);
      _hwndSource = null;
    }
    #endregion

    //stats
    /// <summary>Подключает frameless chrome SP после загрузки окна.</summary>
    private void RevitWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
      try
      {
        AppWindowChrome.Apply(this);
        AppWindowChrome.EnsureHittableBackground(this);
        ApplyChromeClip();
        _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
        _hwndSource?.AddHook(RevitWindowWndProc);
      }
      catch (Exception ex)
      {
        RevitExceptionUi.Show(ex);
      }
    }

    /// <summary>В развёрнутом окне радиус 0, иначе 10 как AppRadius.Window.</summary>
    private void Window_StateChanged(object sender, EventArgs e)
    {
      ApplyChromeClip();
    }

    /// <summary>Подклипляем внутренний chrome как в SP.</summary>
    private void ApplyChromeClip()
    {
      try
      {
        double radius = AppWindowChrome.GetWindowClipRadius(this);
        AppWindowChrome.ClipToRoundedRect(ChromeRoot, radius);
      }
      catch
      {
        // клип не критичен
      }
    }

    /// <summary>Клип при любом изменении размеров.</summary>
    private void ChromeRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
      ApplyChromeClip();
    }

    /// <summary>Перетаскивание окна за шапку.</summary>
    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      try
      {
        if (IsCaptionButtonSource(e.OriginalSource as DependencyObject))
          return;

        if (e.ClickCount == 2)
        {
          WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
          return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
          AppWindowChrome.DragMove(this);
      }
      catch
      {
        // DragMove может бросить, если кнопка уже отпущена
      }
    }

    /// <summary>Клик по кнопкам шапки не должен начинать drag / maximize.</summary>
    private static bool IsCaptionButtonSource(DependencyObject source)
    {
      while (source != null)
      {
        if (source is Button)
          return true;
        source = VisualTreeHelper.GetParent(source);
      }
      return false;
    }

    /// <summary>Закрывает окно кнопкой шапки SP.</summary>
    private void HeaderClose_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        Close();
      }
      catch (Exception ex)
      {
        RevitExceptionUi.Show(ex);
      }
    }

        private void Bcfier_Loaded(object sender, RoutedEventArgs e)
        {

        }
    }
}