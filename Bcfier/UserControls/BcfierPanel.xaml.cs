using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data.Utils;
using Bcfier.Windows;
using Bcfier.Data;
using Bcfier.Localization;
using Bcfier.BcfServer;
using Bcfier.ReportTable;
using Bcfier.Themes;
using Version = System.Version;
using BcfComponent = Bcfier.Bcf.Bcf2.Component;

namespace Bcfier.UserControls
{
  /// <summary>
  /// Main panel UI and logic that need to be used by all modules
  /// </summary>
  public partial class BcfierPanel : UserControl
  {
    //my data context
    private readonly BcfContainer _bcf = new BcfContainer();
    private int _loadingOverlayCounter;
    private readonly DispatcherTimer _loadingMessageTimer;
    private string _pendingLoadingMessage;
    private string _lastAppliedLoadingMessage;
    private DispatcherTimer _autoSyncTimer;
    private bool _isAutoSyncing;
    private DispatcherTimer _autoSaveTimer;
    private bool _isAutoSaving;
    private DispatcherTimer _externalFileCheckTimer;
    private bool _isCheckingExternalFile;
    private bool _externalBannerDismissed;
    private const int AutoSaveIntervalSeconds = 5;
    private const string AutoSaveByDefaultSettingKey = "autoSaveByDefault";
    private bool _isTableMode;
    private int _saveShortcutTick;
    private bool _suppressCoordinateModeChange;
    private readonly HashSet<Guid> _multiSelectedTabIds = new HashSet<Guid>();
    private int _tabSelectionAnchorIndex = -1;

    public static readonly DependencyProperty AutoSyncEnabledProperty =
      DependencyProperty.Register(
        nameof(AutoSyncEnabled),
        typeof(bool),
        typeof(BcfierPanel),
        new PropertyMetadata(false, OnAutoSyncEnabledChanged));

    public static readonly DependencyProperty AutoSyncVisibilityProperty =
      DependencyProperty.Register(
        nameof(AutoSyncVisibility),
        typeof(Visibility),
        typeof(BcfierPanel),
        new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty AutoSaveEnabledProperty =
      DependencyProperty.Register(
        nameof(AutoSaveEnabled),
        typeof(bool),
        typeof(BcfierPanel),
        new PropertyMetadata(false, OnAutoSaveEnabledChanged));

    public static readonly DependencyProperty AutoSaveVisibilityProperty =
      DependencyProperty.Register(
        nameof(AutoSaveVisibility),
        typeof(Visibility),
        typeof(BcfierPanel),
        new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty ManualSaveVisibilityProperty =
      DependencyProperty.Register(
        nameof(ManualSaveVisibility),
        typeof(Visibility),
        typeof(BcfierPanel),
        new PropertyMetadata(Visibility.Collapsed));

    /// <summary>Автосинхронизация с БД (галочки в классическом и табличном режимах).</summary>
    public bool AutoSyncEnabled
    {
      get => (bool)GetValue(AutoSyncEnabledProperty);
      set => SetValue(AutoSyncEnabledProperty, value);
    }

    /// <summary>Видимость галочки автосинка (только для отчёта с сервера).</summary>
    public Visibility AutoSyncVisibility
    {
      get => (Visibility)GetValue(AutoSyncVisibilityProperty);
      set => SetValue(AutoSyncVisibilityProperty, value);
    }

    /// <summary>Автосохранение локального отчёта на диск.</summary>
    public bool AutoSaveEnabled
    {
      get => (bool)GetValue(AutoSaveEnabledProperty);
      set => SetValue(AutoSaveEnabledProperty, value);
    }

    /// <summary>Видимость галочки автосохранения (только для локального отчёта).</summary>
    public Visibility AutoSaveVisibility
    {
      get => (Visibility)GetValue(AutoSaveVisibilityProperty);
      set => SetValue(AutoSaveVisibilityProperty, value);
    }

    /// <summary>Кнопка «Сохранить» рядом с «Сохранить как», когда автосохранение выключено.</summary>
    public Visibility ManualSaveVisibility
    {
      get => (Visibility)GetValue(ManualSaveVisibilityProperty);
      set => SetValue(ManualSaveVisibilityProperty, value);
    }

    private static void OnAutoSyncEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
      if (d is not BcfierPanel panel)
        return;
      panel.UpdateServerSyncUi();
      if ((bool)e.NewValue)
        panel.EnsureAutoSyncTimer();
      else
        panel.UpdateAutoSyncTimerState();
    }

    private static void OnAutoSaveEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
      if (d is not BcfierPanel panel)
        return;
      panel.UpdateServerSyncUi();
      if ((bool)e.NewValue)
        panel.EnsureAutoSaveTimer();
      else
        panel.UpdateAutoSaveTimerState();
      panel.UpdateManualSaveVisibility();
    }

    public BcfierPanel()
    {
      // Культура должна применяться до разбора XAML со {x:Static loc:...}
      Loc.ApplyCultureFromSettings();
      InitializeComponent();
      DataContext = _bcf;
      _loadingMessageTimer = CreateLoadingMessageTimer();
      ComponentListHost.ReportProgress = UpdateLoadingOverlayMessage;
      BcfReader.ReportProgress = UpdateLoadingOverlayMessage;
      _bcf.UpdateDropdowns();
      //top menu buttons and events
      NewBcfBtn.Click += delegate
      {
        _bcf.NewFile();
        OnAddIssue(null, null);
        ScheduleRefreshComponentLinks();
        UpdateServerSyncUi();
      };
      OpenBcfBtn.Click += delegate
      {
        _ = OpenBcfFilesFromDialogAsync();
      };
      OpenFromDbBtn.Click += delegate
      {
        _ = OpenBcfFromDatabaseAsync();
      };
      //OpenProjectBtn.Click += OnOpenWebProject;
      SaveBcfBtn.Click += SaveBcfBtn_OnClick;
      SendToDbBtn.Click += delegate
      {
        _ = SendSelectedToDatabaseAsync(interactive: true);
      };
      SettingsBtn.Click += delegate
      {
        var s = new Settings(useLoadedDocumentLists: _bcf.BcfFiles.Count > 0);
        s.ShowDialog();
        //update bcfs with new statuses and types
        if (s.DialogResult.HasValue && s.DialogResult.Value)
        {
          _bcf.UpdateDropdowns(reloadFromSettings: true);
          foreach (BcfFile bcf in _bcf.BcfFiles)
          {
            if (bcf == null)
              continue;
            if (s.IssueSortModeChanged)
            {
              IssueOrderXmlStore.ApplySortInPlace(bcf, s.SelectedIssueSortMode);
              bcf.HasBeenSaved = false;
            }
            bcf.RefreshReportMetadata();
          }
          if (s.IssueSortModeChanged && _isTableMode)
            TablePanel.RefreshRows();
          ApplyAutoSyncIntervalFromSettings();
          ApplyAutoSaveDefaultFromSettings();
          UpdateServerSyncUi();
        }

      };
      HelpBtn.Click += HelpBtnOnClick;
      TableModeBtn.Click += delegate { SetTableMode(!_isTableMode); };
      BcfTabControl.PreviewMouseLeftButtonDown += BcfTabControl_PreviewMouseLeftButtonDown;
      BcfTabControl.PreviewMouseRightButtonDown += BcfTabControl_PreviewMouseRightButtonDown;
      BcfTabControl.SelectionChanged += delegate
      {
        SyncMultiSelectionWithActiveTab();
        UpdateServerSyncUi();
        UpdateAutoSyncTimerState();
        UpdateAutoSaveTimerState();
        _externalBannerDismissed = false;
        UpdateExternalChangeBanner();
      };
      _bcf.BcfFiles.CollectionChanged += delegate
      {
        PruneMultiSelectedTabs();
        UpdateServerSyncUi();
        UpdateAutoSyncTimerState();
        UpdateAutoSaveTimerState();
        UpdateExternalChangeBanner();
        if (_isTableMode)
          TablePanel.RefreshRows();
        UpdateEmptyHintVisibility();
      };
      //set version
      LabelVersion.Content = Loc.ProductName + " " +
                         System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
      ApplyAutoSyncIntervalFromSettings();
      ApplyAutoSaveDefaultFromSettings();
      EnsureExternalFileCheckTimer();
      UpdateServerSyncUi();
      TablePanel.AttachContainer(_bcf);
      SetTableMode(ReportTableSettings.IsTableMode(), persist: false);
      SelectCoordinateMode(BcfCoordinateSettings.GetMode());
    }

    /// <summary>Переключает классический и табличный режимы отображения.</summary>
    private void SetTableMode(bool tableMode, bool persist = true)
    {
      _isTableMode = tableMode;
      if (persist)
        ReportTableSettings.SetDisplayMode(tableMode);

      BcfTabControl.Visibility = tableMode ? Visibility.Collapsed : Visibility.Visible;
      TablePanel.Visibility = tableMode ? Visibility.Visible : Visibility.Collapsed;

      // Лейбл и иконка — текущий режим; цвет иконки разный, чтобы режим читался сразу.
      TableModeBtn.Content = tableMode ? Loc.TableMode : Loc.ClassicMode;
      TableModeBtn.ToolTip = tableMode ? Loc.ClassicModeTip : Loc.TableModeTip;
      TableModeBtn.IconPath = TryFindResource(tableMode ? "IconList" : "IconCards") as Geometry;
      TableModeBtn.IconColor = tableMode
        ? TryFindResource("SpBrush.Primary") as System.Windows.Media.Brush
        : TryFindResource("SpBrush.Accent") as System.Windows.Media.Brush;

      if (tableMode)
      {
        TablePanel.RefreshRows();
      }
      else if (_bcf.SelectedReportIndex >= 0
               && _bcf.SelectedReportIndex < _bcf.BcfFiles.Count
               && BcfTabControl.SelectedIndex != _bcf.SelectedReportIndex)
      {
        // Вернуть выбор вкладки из контейнера — TabControl мог остаться на -1, пока был скрыт.
        BcfTabControl.SelectedIndex = _bcf.SelectedReportIndex;
      }

      UpdateEmptyHintVisibility();
    }

    private void UpdateEmptyHintVisibility()
    {
      if (EmptyDropHint == null)
        return;

      bool hasFiles = _bcf.BcfFiles != null && _bcf.BcfFiles.Count > 0;
      // В табличном режиме пустой hint скрываем — его показывает сам TablePanel
      EmptyDropHint.Visibility = (!hasFiles && !_isTableMode) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Сохраняет выбранную ориентацию осей BCF и обновляет отображение в отчёте.
    /// </summary>
    private void BcfCoordinateModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (_suppressCoordinateModeChange || BcfCoordinateModeCombo == null)
        return;

      try
      {
        string mode = BcfCoordinateSettings.DefaultMode;
        if (BcfCoordinateModeCombo.SelectedItem is ComboBoxItem item
            && item.Tag is string tag
            && !string.IsNullOrWhiteSpace(tag))
        {
          mode = tag;
        }

        BcfCoordinateSettings.SetMode(mode);
        if (SelectedBcf() is BcfFile bcf)
          bcf.RefreshReportMetadata();
      }
      catch
      {
        // Ошибка сохранения пресета осей не должна ломать UI
      }
    }

    /// <summary>
    /// Выбирает пресет осей BCF в комбобоксе нижней полоски.
    /// </summary>
    private void SelectCoordinateMode(string mode)
    {
      if (BcfCoordinateModeCombo == null)
        return;

      string normalized = BcfCoordinateSettings.Normalize(mode);
      _suppressCoordinateModeChange = true;
      try
      {
        foreach (var item in BcfCoordinateModeCombo.Items)
        {
          if (item is ComboBoxItem comboItem
              && string.Equals(comboItem.Tag as string, normalized, StringComparison.Ordinal))
          {
            BcfCoordinateModeCombo.SelectedItem = comboItem;
            return;
          }
        }

        BcfCoordinateModeCombo.SelectedIndex = 0;
      }
      finally
      {
        _suppressCoordinateModeChange = false;
      }
    }

    private void SaveBcfBtn_OnClick(object sender, RoutedEventArgs e)
    {
      SaveSelectedBcfWithDefaultFormat();
    }

    private void SaveBcfMenuBtn_OnClick(object sender, RoutedEventArgs e)
    {
      ContextMenu menu = SaveBcfMenuBtn.ContextMenu;
      if (menu == null)
        return;

      menu.PlacementTarget = SaveBcfMenuBtn;
      menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
      menu.IsOpen = true;
    }

    private void SaveBcfMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
      _bcf.SaveFile(SelectedBcf());
    }

    private void SaveBcfWithImageMenuItem_OnClick(object sender, RoutedEventArgs e)
    {
      _bcf.SaveFile(SelectedBcf(), saveImageAlongside: true);
    }

    private void SaveSelectedBcfWithDefaultFormat()
    {
      _bcf.SaveFile(SelectedBcf(), BcfExportFormatSettings.SaveWithImageByDefault());
    }

    /// <summary>Сохраняет выбранный локальный отчёт: в текущий файл или через диалог.</summary>
    private void SaveSelectedLocalReport()
    {
      BcfFile bcf = SelectedBcf();
      if (bcf == null)
        return;
      _bcf.SaveLocalFile(bcf, BcfExportFormatSettings.SaveWithImageByDefault());
    }

    private void ManualSaveBtn_OnClick(object sender, RoutedEventArgs e)
    {
      SaveSelectedLocalReport();
    }

    /// <summary>Ctrl+S: сохранить выбранный отчёт. true, если сочетание обработано.</summary>
    public bool TrySaveFromShortcut()
    {
      if (SelectedBcf() == null)
        return false;

      // HWND-хук Revit и PreviewKeyDown могут прийти подряд на одно нажатие.
      int now = Environment.TickCount;
      if (_saveShortcutTick != 0 && unchecked(now - _saveShortcutTick) < 400)
        return true;

      _saveShortcutTick = now;
      SaveSelectedLocalReport();
      return true;
    }

    /// <summary>Обрабатывает Ctrl+S / Ctrl+C панели. true, если событие закрыто.</summary>
    public bool TryHandlePreviewKeyDown(KeyEventArgs e)
    {
      if (e == null || e.Handled)
        return e != null && e.Handled;

      if (!IsControlShortcut())
        return false;

      Key key = e.Key == Key.System ? e.SystemKey : e.Key;
      if (key == Key.S)
      {
        if (!TrySaveFromShortcut())
          return false;
        e.Handled = true;
        return true;
      }

      if (IsTextInputFocused())
        return false;

      if (key == Key.C)
      {
        if (SelectedBcf() == null)
          return false;
        CopySelectedBcfWithDefaultFormat();
        e.Handled = true;
        return true;
      }

      return false;
    }

    private static bool IsControlShortcut()
    {
      ModifierKeys modifiers = Keyboard.Modifiers;
      return (modifiers & ModifierKeys.Control) == ModifierKeys.Control
          && (modifiers & ModifierKeys.Alt) == 0
          && (modifiers & ModifierKeys.Shift) == 0;
    }

    private void CopySelectedBcfWithDefaultFormat()
    {
      BcfFile bcf = SelectedBcf();
      if (bcf == null)
        return;
      _bcf.TryCopyToClipboard(bcf, BcfExportFormatSettings.SaveWithImageByDefault());
    }

    private void Panel_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      TryHandlePreviewKeyDown(e);
    }

    private static bool IsTextInputFocused()
    {
      DependencyObject focused = Keyboard.FocusedElement as DependencyObject;
      while (focused != null)
      {
        if (focused is TextBox || focused is PasswordBox || focused is ComboBox || focused is RichTextBox)
          return true;
        focused = GetParentObject(focused);
      }
      return false;
    }

    private bool CheckSaveBcf(BcfFile bcf)
    {
      try
      {
        if (bcf == null || bcf.HasBeenSaved || !bcf.Issues.Any())
          return true;

        bool fromServer = bcf.IsFromServer && bcf.ServerBcfFileId != null;

        // Автосинк: при закрытии доотправляем без диалога
        if (fromServer && AutoSyncEnabled)
          return TrySyncBcfToDatabaseOnClose(bcf);

        string title = fromServer
          ? Loc.Get("SendReportToDbTitle")
          : Loc.Get("SaveReportTitle");
        string message = fromServer
          ? Loc.Format("SendReportToDbMessage", bcf.Filename)
          : Loc.Format("SaveReportMessage", bcf.Filename);

        MessageBoxResult answer = BcfHostCapabilities.AskSaveReport(title, message);
        if (answer == MessageBoxResult.Yes)
        {
          if (fromServer)
            return TrySyncBcfToDatabaseOnClose(bcf);
          // Не закрываем, если сохранение отменено или не удалось
          return _bcf.SaveFile(bcf);
        }
        if (answer == MessageBoxResult.Cancel)
          return false;
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
      return true;
    }

    /// <summary>
    /// Синхронно ждёт отправку в БД при закрытии (WPF DispatcherFrame, без deadlock).
    /// </summary>
    private bool TrySyncBcfToDatabaseOnClose(BcfFile bcf)
    {
      Exception error = null;
      var frame = new DispatcherFrame();
      _ = SyncOnCloseAsync();

      async Task SyncOnCloseAsync()
      {
        try
        {
          BcfServerSettings settings = BcfServerSettingsStore.Load();
          if (!settings.HasConnection)
            throw new InvalidOperationException(Loc.Get("BcfServerNotConfigured"));

          ShowLoadingOverlay(Loc.Get("SendToDb"));
          await BcfServerSyncService.SyncAsync(bcf, interactive: true).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
          error = ex;
        }
        finally
        {
          HideLoadingOverlay();
          frame.Continue = false;
        }
      }

      Dispatcher.PushFrame(frame);

      if (error != null)
      {
        ExceptionUi.Show(
          Loc.Format("BcfServerSyncError", error.Message) + "\n\n" + ExceptionUi.Format(error),
          Loc.Error);
        return false;
      }

      UpdateServerSyncUi();
      return true;
    }




    #region commands
    private void OnDeleteIssues(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        if (SelectedBcf() == null)
          return;

        List<Markup> issues;
        if (e.Parameter is Markup single)
          issues = new List<Markup> { single };
        else if (e.Parameter is IList selItems)
          issues = selItems.Cast<Markup>().ToList();
        else
          issues = new List<Markup>();

        if (!issues.Any())
        {
          MessageBox.Show(Loc.Get("NoIssueSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }
        MessageBoxResult answer = MessageBox.Show(
            issues.Count == 1
              ? Loc.Format("DeleteIssuesMessage", issues.Count, "\n - " + string.Join("\n - ", issues.Select(x => x.Topic.Title)))
              : Loc.Format("DeleteIssuesMessagePlural", issues.Count, "\n - " + string.Join("\n - ", issues.Select(x => x.Topic.Title))),
            issues.Count == 1 ? Loc.Get("DeleteIssuesTitle") : Loc.Get("DeleteIssuesTitlePlural"),
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.No)
          return;

        SelectedBcf().RemoveIssues(issues);

      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private void OnAddComment(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {

        if (SelectedBcf() == null)
          return;
        var values = (object[])e.Parameter;
        var view = values[0] as ViewPoint;
        var issue = values[1] as Markup;
        var textBox = values[2] as System.Windows.Controls.TextBox;
        var content = textBox != null ? textBox.Text : values[2]?.ToString();
        if (issue == null)
        {
          MessageBox.Show(Loc.Get("NoIssueSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }

        if (string.IsNullOrWhiteSpace(content))
          return;

        Comment c = new Comment();
        c.Guid = Guid.NewGuid().ToString();
        c.Comment1 = content.Trim();
        c.Date = DateTime.Now;
        c.Author = BcfAuthorContext.ResolveAuthor();

        c.Viewpoint = new CommentViewpoint();
        c.Viewpoint.Guid = (view != null) ? view.Guid : "";

        issue.Comment.Add(c);

        SelectedBcf().HasBeenSaved = false;

        if (textBox != null)
          textBox.Text = string.Empty;

      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private void OnEditComment(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        if (SelectedBcf() == null)
          return;
        var values = e.Parameter as object[];
        if (values == null || values.Length < 2)
          return;

        var comment = values[0] as Comment;
        var textBox = values[1] as System.Windows.Controls.TextBox;
        var content = textBox != null
          ? textBox.Text
          : (values.Length > 1 ? values[1]?.ToString() : null);

        if (comment == null || !comment.CanModify)
          return;
        if (string.IsNullOrWhiteSpace(content))
          return;

        comment.ApplyEdit(content.Trim(), BcfAuthorContext.ResolveAuthor());
        SelectedBcf().HasBeenSaved = false;
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private void OnDeleteComment(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        if (SelectedBcf() == null)
          return;
        var values = (object[])e.Parameter;
        var comment = values[0] as Comment;
        if (comment == null)
        {
          MessageBox.Show(Loc.Get("NoCommentSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }
        if (!comment.CanModify)
          return;

        Markup issue = values.Length > 1 ? values[1] as Markup : null;
        comment.MarkDeleted(BcfAuthorContext.ResolveAuthor());
        if (issue != null)
          SelectedBcf().QueueServerCommentDelete(issue, comment);
        SelectedBcf().HasBeenSaved = false;
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private void OnDeleteView(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {

        if (SelectedBcf() == null)
          return;
        var values = (object[])e.Parameter;
        var view = values[0] as ViewPoint;
        var issue = (Markup)values[1];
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
        var delComm = true;

        MessageBoxResult answer = MessageBox.Show(Loc.Get("DeleteViewpointCommentsMessage"),
           Loc.Get("DeleteViewpointCommentsTitle"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

        if (answer == MessageBoxResult.Cancel)
          return;
        if (answer == MessageBoxResult.No)
          delComm = false;

        SelectedBcf().RemoveView(view, issue, delComm);
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private void CanExecuteCopyOrCutViewpoint(object sender, CanExecuteRoutedEventArgs e)
    {
      ResolveViewpointCommandParameter(e.Parameter, out ViewPoint view, out Markup issue);
      e.CanExecute = SelectedBcf() != null && view != null && issue != null;
    }

    private void OnCopyViewpoint(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        if (SelectedBcf() == null)
          return;
        ResolveViewpointCommandParameter(e.Parameter, out ViewPoint view, out Markup issue);
        if (view == null || issue == null)
          return;

        BcfViewpointClipboard.Copy(issue, view);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void OnCutViewpoint(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        BcfFile bcf = SelectedBcf();
        if (bcf == null)
          return;
        ResolveViewpointCommandParameter(e.Parameter, out ViewPoint view, out Markup issue);
        if (view == null || issue == null)
          return;

        if (!BcfViewpointClipboard.Copy(issue, view))
          return;

        bcf.RemoveView(view, issue, delComm: true);
        if (_isTableMode)
          TablePanel.RefreshRows();
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void CanExecutePasteViewpoint(object sender, CanExecuteRoutedEventArgs e)
    {
      BcfFile bcf = SelectedBcf();
      Markup issue = (e.Parameter as Markup) ?? bcf?.SelectedIssue;
      e.CanExecute = bcf != null && issue != null && BcfViewpointClipboard.HasViewpoint();
    }

    private void OnPasteViewpoint(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        BcfFile bcf = SelectedBcf();
        if (bcf == null)
          return;
        Markup issue = (e.Parameter as Markup) ?? bcf.SelectedIssue;
        if (issue == null)
          return;

        if (!BcfViewpointClipboard.TryPasteInto(bcf, issue, out _))
          return;

        if (_isTableMode)
          TablePanel.RefreshRows();

        ScheduleRefreshComponentLinks();
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void ResolveViewpointCommandParameter(object parameter, out ViewPoint view, out Markup issue)
    {
      view = null;
      issue = null;
      BcfFile bcf = SelectedBcf();

      if (parameter is object[] arr && arr.Length > 0)
      {
        view = arr[0] as ViewPoint;
        if (arr.Length > 1)
          issue = arr[1] as Markup;
      }
      else if (parameter is ViewPoint vp)
      {
        view = vp;
      }
      else if (parameter is ViewComment vc)
      {
        view = vc.Viewpoint;
      }

      if (issue == null && view != null && bcf?.Issues != null)
      {
        ViewPoint targetView = view;
        issue = bcf.Issues.FirstOrDefault(i => i?.Viewpoints != null && i.Viewpoints.Contains(targetView))
          ?? bcf.SelectedIssue;
      }
    }
    private void OnAddIssue(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        // В табличном режиме TabControl скрыт: SelectedBcf() берёт SelectedReportIndex.
        // Без открытого отчёта «+ замечание» создаёт новый BCF (как импорт Excel).
        if (SelectedBcf() == null)
        {
          if (_bcf.BcfFiles == null || _bcf.BcfFiles.Count == 0)
            _bcf.NewFile();
          if (SelectedBcf() == null)
            return;
        }

        BcfFile bcf = SelectedBcf();
        var issue = new Markup(DateTime.UtcNow);
        BcfIssueHelper.InitializeNewIssue(issue, BcfAuthorContext.ResolveAuthor());
        BcfIssueHelper.ApplyUniqueTitle(issue.Topic, bcf.Issues);
        bcf.Issues.Add(issue);
        bcf.SelectedIssue = issue;
        _bcf.UpdateDropdowns();
        if (_isTableMode)
          TablePanel.RefreshRows();
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private void OnAttachImage(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        BcfFile bcf = SelectedBcf();
        var issue = e.Parameter as Markup ?? bcf?.SelectedIssue;
        if (bcf == null || issue?.Topic == null)
        {
          MessageBox.Show(Loc.Get("NoIssueSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }

        var dialog = new AttachImageWindow
        {
          Owner = Window.GetWindow(this)
        };
        if (dialog.ShowDialog() != true || dialog.ResultImage == null)
          return;

        BcfImageAttachment.AttachFromImageSource(bcf, issue, dialog.ResultImage);
        RefreshTableIfVisible();
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    /// <summary>Пересобирает строки таблицы, если открыт табличный режим.</summary>
    public void RefreshTableIfVisible()
    {
      if (_isTableMode)
        TablePanel.RefreshRows();
    }

    private void OnAttachDocument(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        BcfFile bcf = SelectedBcf();
        var issue = e.Parameter as Markup ?? bcf?.SelectedIssue;
        if (bcf == null || issue?.Topic == null)
        {
          MessageBox.Show(Loc.Get("NoIssueSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
          Filter = Loc.OpenDocumentFilter,
          CheckFileExists = true,
          CheckPathExists = true,
          RestoreDirectory = true
        };
        if (dialog.ShowDialog() != true)
          return;

        BcfDocumentsStore.AttachFileToTopic(bcf, issue, dialog.FileName);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void OnAttachDocumentUrl(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        BcfFile bcf = SelectedBcf();
        var issue = e.Parameter as Markup ?? bcf?.SelectedIssue;
        if (bcf == null || issue?.Topic == null)
        {
          MessageBox.Show(Loc.Get("NoIssueSelected"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }

        var dlg = new Windows.DocumentUrlWindow();
        dlg.Owner = Window.GetWindow(this);
        if (dlg.ShowDialog() != true)
          return;

        BcfDocumentsStore.AttachUrlToTopic(bcf, issue, dlg.Url, dlg.Description);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void OnOpenDocument(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        var attachment = e.Parameter as TopicDocumentAttachment;
        if (attachment == null)
          return;

        if (attachment.IsExternal)
        {
          if (!string.IsNullOrWhiteSpace(attachment.Url))
            Process.Start(new ProcessStartInfo(attachment.Url) { UseShellExecute = true });
          return;
        }

        if (!string.IsNullOrWhiteSpace(attachment.LocalPath) && File.Exists(attachment.LocalPath))
          Process.Start(new ProcessStartInfo(attachment.LocalPath) { UseShellExecute = true });
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void OnDeleteDocument(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        BcfFile bcf = SelectedBcf();
        var values = e.Parameter as object[];
        TopicDocumentAttachment attachment = null;
        Markup issue = null;
        if (values != null && values.Length >= 2)
        {
          attachment = values[0] as TopicDocumentAttachment;
          issue = values[1] as Markup;
        }
        else
        {
          attachment = e.Parameter as TopicDocumentAttachment;
          issue = bcf?.SelectedIssue;
        }

        if (bcf == null || issue == null || attachment == null)
          return;

        BcfDocumentsStore.RemoveTopicAttachment(bcf, issue, attachment);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void HasIssueSelected(object sender, CanExecuteRoutedEventArgs e)
    {
      var bcf = SelectedBcf();
      if (bcf == null)
      {
        e.CanExecute = false;
        return;
      }

      // Крестик на карточке передаёт Markup — команда доступна без выбора в списке
      if (e.Parameter is Markup)
      {
        e.CanExecute = true;
        return;
      }

      if (e.Parameter is IList list && list.Count > 0)
      {
        e.CanExecute = true;
        return;
      }

      e.CanExecute = bcf.SelectedIssue != null;
    }
    private void OnOpenSnapshot(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        var view = e.Parameter as ViewPoint;
        if (view == null || !File.Exists(view.SnapshotPath))
        {
          MessageBox.Show(Loc.Get("SnapshotMissing"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }
        if (!UserSettings.GetBool("useDefPhoto", true))
        {
          var dialog = new SnapWin(view.SnapshotPath);
          dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
          dialog.Show();
        }
        else
        {
          Process.Start(new ProcessStartInfo(view.SnapshotPath)
          {
            UseShellExecute = true
          });
        }
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }
    private void OnOpenComponents(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        var view = e.Parameter as ViewPoint;
        if (view == null)
        {
          MessageBox.Show(Loc.Get("ViewpointNull"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }
        Window window = ComponentListHost.CreateWindow != null
          ? ComponentListHost.CreateWindow(view.VisInfo.Components, true)
          : new Windows.ComponentsList(view.VisInfo.Components, true);

        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.ShowDialog();
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private void CanExecuteSelectInModel(object sender, CanExecuteRoutedEventArgs e)
    {
      e.CanExecute = BcfHostCapabilities.SupportsSelectInModel
        && ComponentListHost.SelectInModel != null
        && e.Parameter != null;
    }

    private void OnSelectComponent(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        if (ComponentListHost.SelectInModel == null || e.Parameter == null)
          return;

        ModelSelectTarget target;
        if (e.Parameter is BcfComponent component)
        {
          target = ModelSelectTarget.FromComponent(component);
          if (target == null)
            return;
        }
        else if (e.Parameter is ModelSelectTarget selectTarget)
        {
          target = selectTarget;
        }
        else if (e.Parameter is int intId)
        {
          target = ModelSelectTarget.Host(intId);
        }
        else if (int.TryParse(e.Parameter.ToString(), out int parsedId))
        {
          target = ModelSelectTarget.Host(parsedId);
        }
        else
        {
          return;
        }

        bool append = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        ComponentListHost.SelectInModel(new List<ModelSelectTarget> { target }, append);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    /// <summary>
    /// Выделяет в модели все сопоставленные элементы viewpoint.
    /// </summary>
    private void OnSelectViewpointComponents(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        if (ComponentListHost.SelectInModel == null)
          return;

        var viewpoint = e.Parameter as ViewPoint;
        Components components = viewpoint?.VisInfo?.Components;
        List<ModelSelectTarget> targets = CollectSelectTargets(components?.Selection);
        foreach (ModelSelectTarget target in CollectSelectTargets(components?.VisibilityExceptions))
        {
          if (!targets.Exists(t => t.ElementId == target.ElementId && t.LinkInstanceId == target.LinkInstanceId))
            targets.Add(target);
        }

        if (targets.Count == 0)
          return;

        ComponentListHost.SelectInModel(targets, false);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    /// <summary>
    /// Собирает цели выделения: LinkedElementId/AuthoringToolId + LinkedInstanceId.
    /// </summary>
    private static List<ModelSelectTarget> CollectSelectTargets(IEnumerable<BcfComponent> components)
    {
      var targets = new List<ModelSelectTarget>();
      if (components == null)
        return targets;

      foreach (BcfComponent component in components)
      {
        ModelSelectTarget target = ModelSelectTarget.FromComponent(component);
        if (target == null)
          continue;

        if (!targets.Exists(t => t.ElementId == target.ElementId && t.LinkInstanceId == target.LinkInstanceId))
          targets.Add(target);
      }

      return targets;
    }

    /// <summary>
    /// Планирует обновление ссылок компонентов: UI остаётся кликабельным,
    /// resolve идёт через ExternalEvent без блокирующего оверлея.
    /// </summary>
    public void ScheduleRefreshComponentLinks()
    {
      IList<BcfComponent> components;
      try
      {
        components = CollectAllBcfComponents();
      }
      catch (Exception ex)
      {
        Debug.WriteLine("ScheduleRefreshComponentLinks CollectAllBcfComponents: " + ex);
        return;
      }

      if (components == null || components.Count == 0)
        return;

      if (ComponentListHost.RunWithRevitContext != null)
      {
        ComponentListHost.RunWithRevitContext(() =>
        {
          try
          {
            RefreshComponentLinks();
          }
          catch (Exception ex)
          {
            Debug.WriteLine("ScheduleRefreshComponentLinks refresh: " + ex);
          }
        }, components);
      }
      else
      {
        try
        {
          RefreshComponentLinks();
        }
        catch (Exception ex)
        {
          Debug.WriteLine("ScheduleRefreshComponentLinks refresh: " + ex);
        }
      }
    }

    /// <summary>
    /// Собирает все компоненты из открытых BCF для пакетного сопоставления в Revit.
    /// </summary>
    private List<BcfComponent> CollectAllBcfComponents()
    {
      var components = new List<BcfComponent>();
      var componentKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      if (_bcf?.BcfFiles == null)
        return components;

      foreach (BcfFile bcf in _bcf.BcfFiles)
      {
        foreach (Markup issue in bcf?.Issues ?? Enumerable.Empty<Markup>())
        {
          // AuthoringToolId из текста уже проставляется в BcfReader.Open — здесь не дублируем regex.
          foreach (ViewPoint viewpoint in issue?.Viewpoints ?? Enumerable.Empty<ViewPoint>())
          {
            AddComponents(componentKeys, components, BcfViewpointComponents.EnumerateLinkComponents(viewpoint));
          }
        }
      }

      return components;
    }

    /// <summary>
    /// Добавляет уникальные компоненты в список для пакетного resolve.
    /// </summary>
    private static void AddComponents(
      HashSet<string> componentKeys,
      List<BcfComponent> target,
      IEnumerable<BcfComponent> source)
    {
      if (target == null || source == null)
        return;

      foreach (BcfComponent component in source)
      {
        if (component == null)
          continue;

        string key = BuildComponentResolveKey(component);
        if (componentKeys.Add(key))
          target.Add(component);
      }
    }

    /// <summary>
    /// При подгрузке BCF помечает компоненты, которые реально существуют в активной модели.
    /// </summary>
    public void RefreshComponentLinks()
    {
      if (_bcf?.BcfFiles == null)
        return;

      bool revitHost = ComponentListHost.RunWithRevitContext != null;
      if (!revitHost && ComponentListHost.ResolveElementId == null)
        return;

      try
      {
        // Локальный пакетный кэш на одну загрузку: одинаковые компоненты в разных viewpoints
        // не должны запускать одинаковый resolve повторно.
        var batchCache = new Dictionary<string, (int? elementId, int linkInstanceId)>(StringComparer.OrdinalIgnoreCase);

        foreach (var bcf in _bcf.BcfFiles)
        {
          foreach (var issue in bcf?.Issues ?? Enumerable.Empty<Markup>())
          {
            foreach (var viewpoint in issue?.Viewpoints ?? Enumerable.Empty<ViewPoint>())
            {
              UpdateComponentLinks(BcfViewpointComponents.EnumerateLinkComponents(viewpoint), batchCache, revitHost);
              // Exceptions/Selection с Id из текста: кликабельны без GUID-скана модели.
              PromoteTextLinks(BcfViewpointComponents.EnumerateViewpointComponents(viewpoint));
            }
          }
        }

        RefreshIssueFilters();
      }
      catch (Exception ex)
      {
        Debug.WriteLine("RefreshComponentLinks: " + ex);
      }
    }

    /// <summary>
    /// Выставляет признак ссылки и найденный id для списка компонентов.
    /// </summary>
    private static void UpdateComponentLinks(
      IEnumerable<Bcfier.Bcf.Bcf2.Component> components,
      IDictionary<string, (int? elementId, int linkInstanceId)> batchCache,
      bool revitHost)
    {
      foreach (Bcfier.Bcf.Bcf2.Component component in components ?? Enumerable.Empty<Bcfier.Bcf.Bcf2.Component>())
      {
        if (component == null)
          continue;

        string key = BuildComponentResolveKey(component);
        int? resolved;
        int linkInstanceId;
        if (!batchCache.TryGetValue(key, out var cachedResolve))
        {
          bool knownFromRevit = false;
          resolved = null;
          linkInstanceId = 0;
          if (revitHost)
          {
            // В Revit UI-поток не вызывает API: только уже прогретый кэш после ExternalEvent.
            // found=true означает «ключ был в кэше» (в т.ч. явный miss с elementId=null).
            var cached = ComponentListHost.TryGetCachedElementId?.Invoke(component);
            if (cached != null && cached.Value.found)
            {
              resolved = cached.Value.elementId;
              linkInstanceId = cached.Value.linkInstanceId;
              knownFromRevit = true;
            }
          }
          else
          {
            resolved = ComponentListHost.ResolveElementId?.Invoke(component);
            linkInstanceId = component.LinkedInstanceId;
            knownFromRevit = true;
          }

          if (!knownFromRevit)
          {
            // Кэш ещё не готов — не затираем Id, уже взятый из текста BCF.
            BcfViewpointComponents.TryPromoteAuthoringToolIdToLink(component);
            continue;
          }

          batchCache[key] = (resolved, linkInstanceId);
        }
        else
        {
          resolved = cachedResolve.elementId;
          linkInstanceId = cachedResolve.linkInstanceId;
        }

        if (resolved.HasValue)
        {
          if (component.HasModelLink
              && component.LinkedElementId == resolved.Value
              && component.LinkedInstanceId == linkInstanceId)
            continue;

          component.LinkedElementId = resolved.Value;
          component.LinkedInstanceId = linkInstanceId > 0 ? linkInstanceId : 0;
          component.HasModelLink = true;
          continue;
        }

        // Явный miss в Revit: оставляем клик по числовому AuthoringToolId из комментария.
        if (BcfViewpointComponents.TryParseIntAuthoringToolId(component.AuthoringToolId, out int authoringId))
        {
          if (component.HasModelLink && component.LinkedElementId == authoringId && component.LinkedInstanceId == 0)
            continue;

          component.LinkedElementId = authoringId;
          component.LinkedInstanceId = 0;
          component.HasModelLink = true;
          continue;
        }

        if (!component.HasModelLink && component.LinkedElementId == 0 && component.LinkedInstanceId == 0)
          continue;

        component.LinkedElementId = 0;
        component.LinkedInstanceId = 0;
        component.HasModelLink = false;
      }
    }

    /// <summary>
    /// Проставляет кликабельный LinkedElementId из AuthoringToolId (текст Solibri) без resolve.
    /// </summary>
    private static void PromoteTextLinks(IEnumerable<Bcfier.Bcf.Bcf2.Component> components)
    {
      foreach (Bcfier.Bcf.Bcf2.Component component in components ?? Enumerable.Empty<Bcfier.Bcf.Bcf2.Component>())
        BcfViewpointComponents.TryPromoteAuthoringToolIdToLink(component);
    }

    /// <summary>
    /// Формирует ключ для пакетного кэша сопоставления компонента.
    /// </summary>
    private static string BuildComponentResolveKey(Bcfier.Bcf.Bcf2.Component component)
    {
      return BcfViewpointComponents.BuildComponentKey(component);
    }

    /// <summary>
    /// Обновляет фильтры замечаний после пакетного resolve компонентов в активном документе.
    /// </summary>
    private void RefreshIssueFilters()
    {
      foreach (BcfFile bcf in _bcf?.BcfFiles ?? Enumerable.Empty<BcfFile>())
      {
        bcf?.ApplyIssueFilter();
      }
    }

    /// <summary>
    /// Создаёт таймер коалесцирования статусов загрузки, чтобы не перегружать Dispatcher.
    /// </summary>
    private DispatcherTimer CreateLoadingMessageTimer()
    {
      var timer = new DispatcherTimer(DispatcherPriority.Normal)
      {
        Interval = TimeSpan.FromMilliseconds(100)
      };
      timer.Tick += (_, __) => FlushPendingLoadingMessage();
      return timer;
    }

    /// <summary>
    /// Применяет последнее накопленное сообщение загрузки на UI-потоке.
    /// </summary>
    private void FlushPendingLoadingMessage()
    {
      try
      {
        string message = Interlocked.Exchange(ref _pendingLoadingMessage, null);
        if (string.IsNullOrWhiteSpace(message) || string.Equals(message, _lastAppliedLoadingMessage, StringComparison.Ordinal))
          return;

        _lastAppliedLoadingMessage = message;
        LoadingText.Text = message;
      }
      catch
      {
        // Ошибка текста статуса не должна блокировать основную загрузку BCF
      }
    }

    /// <summary>
    /// Показывает overlay-индикатор на время анализа BCF-компонентов.
    /// </summary>
    private void ShowLoadingOverlay(string message)
    {
      try
      {
        _loadingOverlayCounter++;
        if (!_loadingMessageTimer.IsEnabled)
          _loadingMessageTimer.Start();
        UpdateLoadingOverlayMessage(message);

        LoadingOverlay.Visibility = Visibility.Visible;
      }
      catch
      {
        // Ошибка индикатора не должна блокировать основную загрузку BCF
      }
    }

    /// <summary>
    /// Скрывает overlay-индикатор после завершения анализа компонентов.
    /// </summary>
    private void HideLoadingOverlay()
    {
      try
      {
        _loadingOverlayCounter = Math.Max(0, _loadingOverlayCounter - 1);
        if (_loadingOverlayCounter > 0)
          return;

        FlushPendingLoadingMessage();
        _loadingMessageTimer.Stop();
        LoadingOverlay.Visibility = Visibility.Collapsed;
      }
      catch
      {
        // Ошибка индикатора не должна блокировать основную загрузку BCF
      }
    }

    /// <summary>
    /// Обновляет текст окна загрузки из любого потока.
    /// </summary>
    private void UpdateLoadingOverlayMessage(string message)
    {
      try
      {
        if (string.IsNullOrWhiteSpace(message))
          return;

        Interlocked.Exchange(ref _pendingLoadingMessage, message);
        if (Dispatcher.CheckAccess())
          FlushPendingLoadingMessage();
      }
      catch
      {
        // Ошибка текста статуса не должна блокировать основную загрузку BCF
      }
    }

    private void OnCloseBcf(object sender, ExecutedRoutedEventArgs e)
    {
      try
      {
        var guid = Guid.Parse(e.Parameter.ToString());
        var bcfs = _bcf.BcfFiles.Where(x => x.Id.Equals(guid));
        if (!bcfs.Any())
          return;
        var bcf = bcfs.First();

        if (CheckSaveBcf(bcf))
          _bcf.CloseFile(bcf);
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private void BcfTabControl_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      if (IsTabCloseButtonSource(e.OriginalSource as DependencyObject))
        return;

      var tab = FindVisualAncestor<TabItem>(e.OriginalSource as DependencyObject);
      if (tab == null || !IsBcfTabItem(tab))
        return;

      int index = BcfTabControl.ItemContainerGenerator.IndexFromContainer(tab);
      if (index < 0 || tab.DataContext is not BcfFile file)
        return;

      bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
      bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

      if (shift)
      {
        ApplyTabRangeSelection(index);
        BcfTabControl.SelectedIndex = index;
        RefreshTabSelectionVisuals();
        e.Handled = true;
        return;
      }

      if (ctrl)
      {
        if (!_multiSelectedTabIds.Add(file.Id))
          _multiSelectedTabIds.Remove(file.Id);
        if (_multiSelectedTabIds.Count == 0)
          _multiSelectedTabIds.Add(file.Id);
        _tabSelectionAnchorIndex = index;
        BcfTabControl.SelectedIndex = index;
        RefreshTabSelectionVisuals();
        e.Handled = true;
        return;
      }

      SetSingleTabSelection(file.Id, index);
    }

    private void BcfTabControl_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
      if (IsTabCloseButtonSource(e.OriginalSource as DependencyObject))
        return;

      var tab = FindVisualAncestor<TabItem>(e.OriginalSource as DependencyObject);
      if (tab == null || !IsBcfTabItem(tab) || tab.DataContext is not BcfFile file)
        return;

      int index = BcfTabControl.ItemContainerGenerator.IndexFromContainer(tab);
      if (index < 0)
        return;

      if (!_multiSelectedTabIds.Contains(file.Id))
        SetSingleTabSelection(file.Id, index);

      if (BcfTabControl.SelectedIndex != index)
        BcfTabControl.SelectedIndex = index;
    }

    private void BcfTabContextMenu_Opened(object sender, RoutedEventArgs e)
    {
      if (sender is not ContextMenu menu)
        return;

      var mergeItem = menu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Name == "MergeTabsMenuItem")
                     ?? menu.Items.OfType<MenuItem>().FirstOrDefault();
      if (mergeItem != null)
        mergeItem.IsEnabled = GetMultiSelectedFiles().Count >= 2;
    }

    private void MergeSelectedTabs_OnClick(object sender, RoutedEventArgs e)
    {
      try
      {
        List<BcfFile> selected = GetMultiSelectedFiles();
        if (selected.Count < 2)
          return;

        BcfFile target = SelectedBcf();
        if (target == null || !selected.Contains(target))
          target = selected[0];

        var sources = selected.Where(file => !ReferenceEquals(file, target)).ToList();
        _bcf.MergeOpenFiles(target, sources);
        _bcf.UpdateDropdowns();
        ScheduleRefreshComponentLinks();

        SetSingleTabSelection(target.Id, _bcf.BcfFiles.IndexOf(target));
        if (_isTableMode)
          TablePanel.RefreshRows();
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void SetSingleTabSelection(Guid id, int index)
    {
      _multiSelectedTabIds.Clear();
      _multiSelectedTabIds.Add(id);
      _tabSelectionAnchorIndex = index;
      RefreshTabSelectionVisuals();
    }

    private void ApplyTabRangeSelection(int index)
    {
      if (_bcf.BcfFiles == null || _bcf.BcfFiles.Count == 0)
        return;

      int anchor = _tabSelectionAnchorIndex;
      if (anchor < 0 || anchor >= _bcf.BcfFiles.Count)
        anchor = BcfTabControl.SelectedIndex;
      if (anchor < 0)
        anchor = index;

      int from = Math.Min(anchor, index);
      int to = Math.Max(anchor, index);
      _multiSelectedTabIds.Clear();
      for (int i = from; i <= to; i++)
        _multiSelectedTabIds.Add(_bcf.BcfFiles[i].Id);
    }

    private void SyncMultiSelectionWithActiveTab()
    {
      var active = SelectedBcf();
      if (active == null)
      {
        if (_multiSelectedTabIds.Count > 0)
        {
          _multiSelectedTabIds.Clear();
          RefreshTabSelectionVisuals();
        }
        return;
      }

      // Обычный клик/смена вкладки без модификаторов уже выставил одиночный выбор.
      // Если активная вкладка выпала из набора без Ctrl/Shift — оставляем только её.
      if (!_multiSelectedTabIds.Contains(active.Id))
      {
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == ModifierKeys.None)
          SetSingleTabSelection(active.Id, BcfTabControl.SelectedIndex);
        else
          RefreshTabSelectionVisuals();
        return;
      }

      RefreshTabSelectionVisuals();
    }

    private void PruneMultiSelectedTabs()
    {
      if (_bcf.BcfFiles == null)
      {
        _multiSelectedTabIds.Clear();
        return;
      }

      _multiSelectedTabIds.RemoveWhere(id => _bcf.BcfFiles.All(file => file.Id != id));
      Dispatcher.BeginInvoke(RefreshTabSelectionVisuals, DispatcherPriority.Loaded);
    }

    private List<BcfFile> GetMultiSelectedFiles()
    {
      if (_bcf.BcfFiles == null || _multiSelectedTabIds.Count == 0)
        return new List<BcfFile>();

      return _bcf.BcfFiles.Where(file => _multiSelectedTabIds.Contains(file.Id)).ToList();
    }

    private void RefreshTabSelectionVisuals()
    {
      if (BcfTabControl == null)
        return;

      Brush primary = TryFindResource("SpBrush.Primary") as Brush;
      for (int i = 0; i < BcfTabControl.Items.Count; i++)
      {
        if (BcfTabControl.ItemContainerGenerator.ContainerFromIndex(i) is not TabItem tab)
          continue;

        bool inSelection = tab.DataContext is BcfFile file && _multiSelectedTabIds.Contains(file.Id);
        BcfTabSelection.SetIsInSelection(tab, inSelection);

        if (inSelection && !tab.IsSelected && primary != null)
        {
          tab.SetCurrentValue(Control.ForegroundProperty, primary);
          tab.SetCurrentValue(Control.FontWeightProperty, FontWeights.SemiBold);
        }
        else
        {
          tab.ClearValue(Control.ForegroundProperty);
          tab.ClearValue(Control.FontWeightProperty);
        }
      }
    }

    private bool IsBcfTabItem(TabItem tab) =>
      tab != null && ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(tab), BcfTabControl);

    private static bool IsTabCloseButtonSource(DependencyObject source)
    {
      var current = source;
      while (current != null)
      {
        if (current is FrameworkElement fe
            && (fe.Name == "CloseButton" || fe is ButtonIcon btn && btn.Command == Commands.CloseBcf))
          return true;
        current = GetParentObject(current);
      }
      return false;
    }

    /// <summary>
    /// Первый клик по названию на невыбранной вкладке — только выбор вкладки;
    /// клик по уже активной — фокус и редактирование имени (как в табличном режиме).
    /// </summary>
    private void ReportTabTitle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      if (sender is not TextBox box)
        return;

      // Ctrl/Shift обрабатывает BcfTabControl_PreviewMouseLeftButtonDown
      if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != ModifierKeys.None)
      {
        e.Handled = true;
        return;
      }

      var tab = FindVisualAncestor<TabItem>(box);
      if (tab != null && !tab.IsSelected)
      {
        tab.IsSelected = true;
        e.Handled = true;
        return;
      }

      if (!box.IsKeyboardFocusWithin)
      {
        e.Handled = true;
        box.Focus();
        box.SelectAll();
      }
    }

    private void ReportTabTitle_LostFocus(object sender, RoutedEventArgs e) =>
      CommitReportTabRename(sender as TextBox);

    private void ReportTabTitle_KeyDown(object sender, KeyEventArgs e)
    {
      if (sender is not TextBox box)
        return;

      if (e.Key == Key.Enter)
      {
        CommitReportTabRename(box);
        MoveFocusFromReportTabTitle(box);
        e.Handled = true;
      }
      else if (e.Key == Key.Escape)
      {
        if (box.DataContext is BcfFile file)
          box.Text = file.Filename;
        MoveFocusFromReportTabTitle(box);
        e.Handled = true;
      }
    }

    /// <summary>Переименование отчёта во вкладке карточного режима — только отображаемое имя в памяти.</summary>
    private static void CommitReportTabRename(TextBox box)
    {
      if (box?.DataContext is not BcfFile file)
        return;

      string text = box.Text?.Trim();
      if (string.IsNullOrWhiteSpace(text))
      {
        box.Text = file.Filename;
        return;
      }

      if (!string.Equals(text, file.Filename, StringComparison.Ordinal))
        file.Filename = text;
      else if (!string.Equals(box.Text, file.Filename, StringComparison.Ordinal))
        box.Text = file.Filename;
    }

    private static void MoveFocusFromReportTabTitle(TextBox box)
    {
      var tab = FindVisualAncestor<TabItem>(box);
      if (tab != null)
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(tab), tab);
      else
        Keyboard.ClearFocus();
    }

    private static T FindVisualAncestor<T>(DependencyObject current) where T : DependencyObject
    {
      while (current != null)
      {
        if (current is T match)
          return match;
        current = GetParentObject(current);
      }
      return null;
    }

    private static DependencyObject GetParentObject(DependencyObject current)
    {
      if (current == null)
        return null;
      if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
        return VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
      if (current is ContentElement contentElement)
        return ContentOperations.GetParent(contentElement) ?? LogicalTreeHelper.GetParent(contentElement);
      return LogicalTreeHelper.GetParent(current);
    }

    private void CommandBinding_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
      var target = e.Source as Control;

      if (target != null)
      {
        e.CanExecute = true;
      }
      else
      {
        e.CanExecute = false;
      }
    }
    #endregion
    #region events 

    private void OnOpenWebProject(object sender, RoutedEventArgs routedEventArgs)
    {

    }

    /// <summary>
    /// Открывает диалог выбора BCF и выносит разбор архива с UI-потока.
    /// </summary>
    private async Task OpenBcfFilesFromDialogAsync()
    {
      try
      {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
          Filter = Loc.Get("OpenBcfFilter"),
          DefaultExt = ".bcf",
          Multiselect = true,
          RestoreDirectory = true,
          CheckFileExists = true,
          CheckPathExists = true
        };

        if (dialog.ShowDialog() != true)
          return;

        await OpenBcfFilesAsync(dialog.FileNames);
      }
      catch (Exception ex)
      {
        BcfHostCapabilities.ShowError(Loc.Error, ex.InnerException?.Message ?? ex.Message);
      }
    }

    /// <summary>
    /// Читает BCF-файлы в фоне и добавляет их в UI только после завершения разбора.
    /// Фон — ConfigureAwait(false); UI — явно через Dispatcher (drop/ExternalEvent
    /// иначе могли навсегда оставить оверлей «Чтение BCF…»).
    /// </summary>
    private async Task OpenBcfFilesAsync(IEnumerable<string> paths)
    {
      List<string> validPaths = paths?
        .Where(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

      if (validPaths == null || validPaths.Count == 0)
        return;

      try
      {
        await RunOnUiAsync(() =>
        {
          ShowLoadingOverlay("Загрузка BCF...");
          UpdateLoadingOverlayMessage("Чтение BCF…");
        }).ConfigureAwait(false);

        var uiSw = Stopwatch.StartNew();
        Debug.WriteLine("[BCFier-UI] before Task.Run: " + uiSw.ElapsedMilliseconds + "ms");
        LogOpen("start files=" + validPaths.Count);

        // Отдельный поток: не Task.Run на пуле Revit — иначе редкие зависания Zip/IO.
        var loadResult = await Task.Factory.StartNew(() =>
        {
          var result = new List<BcfFile>();
          var errors = new List<string>();
          foreach (string path in validPaths)
          {
            try
            {
              LogOpen("open " + path);
              BcfFile file = BcfReader.Open(path);
              if (file != null)
                result.Add(file);
              LogOpen("open done " + Path.GetFileName(path));
            }
            catch (Exception ex)
            {
              errors.Add(Path.GetFileName(path) + ": " + (ex.InnerException?.Message ?? ex.Message));
              LogOpen("open fail " + Path.GetFileName(path) + ": " + ex.Message);
            }
          }

          return new { Files = result, Errors = errors };
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
          .ConfigureAwait(false);

        Debug.WriteLine("[BCFier-UI] Task.Run done: " + uiSw.ElapsedMilliseconds + "ms");
        LogOpen("read done ms=" + uiSw.ElapsedMilliseconds + " files=" + loadResult.Files.Count);

        await RunOnUiAsync(() =>
        {
          UpdateLoadingOverlayMessage("Добавление замечаний в интерфейс...");

          foreach (BcfFile loadedFile in loadResult.Files)
          {
            try
            {
              _bcf.AddOpenedFile(loadedFile);
              if (loadedFile.HasCustomFields)
              {
                var preview = new CustomFieldsPreviewWindow(loadedFile)
                {
                  Owner = Window.GetWindow(this)
                };
                preview.ShowDialog();
                loadedFile.CustomFieldsVisible = preview.ShowCustomFields;
              }

              if (loadedFile.ReadWarnings != null && loadedFile.ReadWarnings.Count > 0)
              {
                loadResult.Errors.Add(
                  loadedFile.Filename + ":\n" + string.Join("\n", loadedFile.ReadWarnings));
              }
            }
            catch (Exception ex)
            {
              loadResult.Errors.Add(
                (loadedFile.Filename ?? "BCF") + ": " + (ex.InnerException?.Message ?? ex.Message));
            }
          }

          Debug.WriteLine("[BCFier-UI] AddOpenedFile done: " + uiSw.ElapsedMilliseconds + "ms");
          UpdateLoadingOverlayMessage("Подготовка списков статусов...");
          _bcf.UpdateDropdowns();
          Debug.WriteLine("[BCFier-UI] UpdateDropdowns done: " + uiSw.ElapsedMilliseconds + "ms");

          HideLoadingOverlay();

          if (loadResult.Errors.Count > 0)
          {
            BcfHostCapabilities.ShowError(
              Loc.Error,
              string.Join(Environment.NewLine + Environment.NewLine, loadResult.Errors));
          }

          ScheduleRefreshComponentLinks();
          Debug.WriteLine("[BCFier-UI] ScheduleRefreshComponentLinks queued: " + uiSw.ElapsedMilliseconds + "ms");
          LogOpen("ui done ms=" + uiSw.ElapsedMilliseconds);
        }).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        LogOpen("fail: " + ex);
        await RunOnUiAsync(() =>
        {
          HideLoadingOverlay();
          BcfHostCapabilities.ShowError(Loc.Error, ex.InnerException?.Message ?? ex.Message);
        }).ConfigureAwait(false);
      }
    }

    private Task RunOnUiAsync(Action action)
    {
      if (action == null)
        return Task.CompletedTask;

      if (Dispatcher.CheckAccess())
      {
        action();
        return Task.CompletedTask;
      }

      return Dispatcher.InvokeAsync(action, DispatcherPriority.Normal).Task;
    }

    private static void LogOpen(string message)
    {
      try
      {
        string dir = Path.Combine(
          Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
          "BCFier");
        Directory.CreateDirectory(dir);
        File.AppendAllText(
          Path.Combine(dir, "bcf-open.log"),
          DateTime.Now.ToString("HH:mm:ss.fff") + " [OPEN] " + message + Environment.NewLine);
      }
      catch
      {
      }
    }

    /// <summary>
    /// Открывает BCF-файлы по путям (диалог, drop на панель, drop на окно Revit).
    /// </summary>
    public void OpenBcfFiles(IEnumerable<string> paths)
    {
      if (!Dispatcher.CheckAccess())
      {
        var snapshot = paths?.ToList();
        Dispatcher.BeginInvoke(
          new Action(() => OpenBcfFiles(snapshot)),
          DispatcherPriority.ApplicationIdle);
        return;
      }

      _ = OpenBcfFilesAsync(paths);
    }

    public void BcfFileClicked(string path)
    {
      OpenBcfFiles(new[] { path });
    }

    /// <summary>
    /// Возвращает снимок открытых в панели отчётов BCF для локального IPC API.
    /// </summary>
    public List<BcfAutomationOpenFileInfo> GetOpenFilesSnapshot()
    {
      if (!Dispatcher.CheckAccess())
        return Dispatcher.Invoke(GetOpenFilesSnapshot);

      var list = new List<BcfAutomationOpenFileInfo>();
      if (_bcf?.BcfFiles == null)
        return list;

      foreach (BcfFile file in _bcf.BcfFiles)
      {
        if (file == null)
          continue;

        list.Add(new BcfAutomationOpenFileInfo
        {
          Path = file.Fullname,
          Filename = file.Filename,
          Dirty = !file.HasBeenSaved,
          IssueCount = file.Issues?.Count ?? 0
        });
      }

      return list;
    }

    /// <summary>
    /// Перечитывает уже открытый в панели BCF-файл с диска (для синхронизации после внешней записи).
    /// </summary>
    public bool TryReloadBcfFile(
      string path,
      bool force,
      out bool wasOpen,
      out string errorCode,
      out string errorMessage)
    {
      if (!Dispatcher.CheckAccess())
      {
        bool localWasOpen = false;
        string localCode = null;
        string localError = null;
        bool ok = Dispatcher.Invoke(() =>
          TryReloadBcfFile(path, force, out localWasOpen, out localCode, out localError));
        wasOpen = localWasOpen;
        errorCode = localCode;
        errorMessage = localError;
        return ok;
      }

      wasOpen = false;
      errorCode = null;
      errorMessage = null;

      if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
      {
        errorCode = "FILE_NOT_FOUND";
        errorMessage = "BCF file not found: " + (path ?? string.Empty);
        return false;
      }

      string normalizedTarget = Path.GetFullPath(path);
      int existingIndex = -1;
      BcfFile existingFile = null;
      for (int i = 0; i < _bcf.BcfFiles.Count; i++)
      {
        BcfFile candidate = _bcf.BcfFiles[i];
        if (string.IsNullOrWhiteSpace(candidate?.Fullname))
          continue;
        try
        {
          if (string.Equals(Path.GetFullPath(candidate.Fullname), normalizedTarget, StringComparison.OrdinalIgnoreCase))
          {
            existingIndex = i;
            existingFile = candidate;
            break;
          }
        }
        catch
        {
        }
      }

      if (existingFile == null)
        return true;

      wasOpen = true;
      if (!existingFile.HasBeenSaved && !force)
      {
        errorCode = "DIRTY_UNSAVED";
        errorMessage = "Report has unsaved changes in Smart BCFier UI. Pass force=true to discard and reload.";
        return false;
      }

      try
      {
        bool preserveCustomFieldsVisible = existingFile.CustomFieldsVisible;
        int prevSelectedIndex = _bcf.SelectedReportIndex;
        string oldTempPath = existingFile.TempPath;

        BcfFile reloaded = BcfReader.Open(normalizedTarget);
        if (reloaded == null)
        {
          errorCode = "READ_FAILED";
          errorMessage = "Failed to read BCF file: " + normalizedTarget;
          return false;
        }

        reloaded.CustomFieldsVisible = preserveCustomFieldsVisible && reloaded.HasCustomFields;
        _bcf.BcfFiles[existingIndex] = reloaded;
        _bcf.SelectedReportIndex = prevSelectedIndex >= 0 && prevSelectedIndex < _bcf.BcfFiles.Count
          ? prevSelectedIndex
          : existingIndex;
        _bcf.UpdateDropdowns();
        TablePanel?.RefreshRows();

        if (!string.IsNullOrWhiteSpace(oldTempPath)
            && !string.Equals(oldTempPath, reloaded.TempPath, StringComparison.OrdinalIgnoreCase))
        {
          Utils.DeleteDirectory(oldTempPath);
        }

        return true;
      }
      catch (Exception ex)
      {
        errorCode = "READ_FAILED";
        errorMessage = ex.InnerException?.Message ?? ex.Message;
        return false;
      }
    }

    /// <summary>
    /// Ищет загруженный VisualizationInfo по пути к открытому отчёту, topicGuid и viewpointGuid.
    /// </summary>
    public VisualizationInfo TryFindOpenViewpoint(string bcfPath, string topicGuid, string viewpointGuid)
    {
      if (!Dispatcher.CheckAccess())
        return Dispatcher.Invoke(() => TryFindOpenViewpoint(bcfPath, topicGuid, viewpointGuid));

      if (_bcf?.BcfFiles == null || _bcf.BcfFiles.Count == 0)
        return null;

      IEnumerable<BcfFile> candidates = _bcf.BcfFiles;
      if (!string.IsNullOrWhiteSpace(bcfPath))
      {
        string normalized = Path.GetFullPath(bcfPath);
        candidates = _bcf.BcfFiles.Where(f =>
          !string.IsNullOrWhiteSpace(f?.Fullname)
          && string.Equals(Path.GetFullPath(f.Fullname), normalized, StringComparison.OrdinalIgnoreCase));
      }

      foreach (BcfFile file in candidates)
      {
        if (file?.Issues == null)
          continue;

        foreach (Markup issue in file.Issues)
        {
          if (!string.IsNullOrWhiteSpace(topicGuid)
              && !string.Equals(issue?.Topic?.Guid, topicGuid, StringComparison.OrdinalIgnoreCase))
            continue;

          if (issue?.Viewpoints == null)
            continue;

          foreach (ViewPoint vp in issue.Viewpoints)
          {
            if (vp?.VisInfo == null)
              continue;

            if (string.IsNullOrWhiteSpace(viewpointGuid)
                || string.Equals(vp.Guid, viewpointGuid, StringComparison.OrdinalIgnoreCase))
              return vp.VisInfo;
          }
        }
      }

      return null;
    }
    //prompt to save bcf
    //delete temp folders
    public bool onClosing(CancelEventArgs e)
    {
      foreach (var bcf in _bcf.BcfFiles)
      {
        //does not need to be saved, or user has saved it
        if (CheckSaveBcf(bcf))
        {
          //delete temp folder
          Utils.DeleteDirectory(bcf.TempPath);
        }
        else
          return true;
      }


      return false;
    }
    private void HelpBtnOnClick(object sender, RoutedEventArgs routedEventArgs)
    {
      const string url = "https://github.com/KanukhinA/SmartBcfier";
      try
      {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
      }
      catch (Win32Exception)
      {
        Process.Start("IExplore.exe", url);
      }
    }

    #endregion
    #region web
    // Автообновления отключены в форке Smart BCFier
    private void CheckUpdates() { }

    #endregion
    #region drag&drop
    private void Window_DragEnter(object sender, DragEventArgs e)
    {
      whitespace.Visibility = Visibility.Visible;
    }
    private void Window_DragLeave(object sender, DragEventArgs e)
    {
      whitespace.Visibility = Visibility.Hidden;
    }
    private void Window_Drop(object sender, DragEventArgs e)
    {
      try
      {
        whitespace.Visibility = Visibility.Hidden;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
          return;

        var files = (e.Data.GetData(DataFormats.FileDrop) as string[])?
          .Where(IsBcfDropPath)
          .Distinct(StringComparer.OrdinalIgnoreCase)
          .ToList();
        if (files == null || files.Count == 0)
          return;

        // После выхода из OLE Drop: иначе async-загрузка иногда зависает на «Чтение BCF…».
        Dispatcher.BeginInvoke(
          new Action(() => OpenBcfFiles(files)),
          DispatcherPriority.ApplicationIdle);
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }

    private static bool IsBcfDropPath(string path)
    {
      if (string.IsNullOrWhiteSpace(path))
        return false;
      string ext = Path.GetExtension(path);
      return ext.Equals(".bcf", StringComparison.OrdinalIgnoreCase)
          || ext.Equals(".bcfzip", StringComparison.OrdinalIgnoreCase);
    }
    private void Window_DragOver(object sender, DragEventArgs e)
    {
      try
      {
        var dropEnabled = true;

        if (e.Data.GetDataPresent(DataFormats.FileDrop, true))
        {
          var filenames = e.Data.GetData(DataFormats.FileDrop, true) as string[];
          if (filenames == null || filenames.Length == 0 || filenames.Any(x => !IsBcfDropPath(x)))
            dropEnabled = false;
        }
        else
          dropEnabled = false;

        if (!dropEnabled)
        {
          e.Effects = DragDropEffects.None;
          e.Handled = true;
        }
      }
      catch (System.Exception ex1)
      {
        ExceptionUi.Show(ex1);
      }
    }
    #endregion
    #region shortcuts
    public BcfFile SelectedBcf()
    {
      // Источник истины — SelectedReportIndex (таблица и NewFile пишут сюда).
      // BcfTabControl в табличном режиме Collapsed и часто держит SelectedIndex=-1,
      // из‑за чего «Новый BCF» / «+ замечание» молча ничего не делали.
      if (_bcf.BcfFiles == null || _bcf.BcfFiles.Count == 0)
        return null;

      int index = _bcf.SelectedReportIndex;
      if (index < 0 || index >= _bcf.BcfFiles.Count)
      {
        index = BcfTabControl.SelectedIndex;
        if (index < 0 || index >= _bcf.BcfFiles.Count)
          return null;
      }

      return _bcf.BcfFiles[index];
    }

    /// <summary>Окно загружено и есть выбранный BCF — можно «добавить в текущий список».</summary>
    public bool IsReadyForCurrentAppend()
    {
      try
      {
        return IsLoaded && SelectedBcf() != null;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>Добавляет замечание со снимком в текущий открытый BCF.</summary>
    public Markup AddIssueWithViewpoint(
      System.Windows.Media.Imaging.BitmapSource snapshot,
      VisualizationInfo visInfo,
      string titleHint = null)
    {
      BcfFile bcf = SelectedBcf();
      if (bcf == null || snapshot == null)
        return null;

      Markup issue = Annotate.QuickBcfIssueBuilder.CreateIssueWithSnapshot(bcf, snapshot, visInfo, titleHint);
      bcf.Issues.Add(issue);
      bcf.SelectedIssue = issue;
      bcf.HasBeenSaved = false;
      _bcf.UpdateDropdowns();
      ScheduleRefreshComponentLinks();
      return issue;
    }

    /// <summary>Создаёт новый список и добавляет одно замечание со снимком.</summary>
    public Markup CreateNewBcfWithIssue(
      System.Windows.Media.Imaging.BitmapSource snapshot,
      VisualizationInfo visInfo,
      string titleHint = null)
    {
      _bcf.NewFile();
      return AddIssueWithViewpoint(snapshot, visInfo, titleHint);
    }
    #endregion

    #region BCF server / BCF-API sync

    private async Task OpenBcfFromDatabaseAsync()
    {
      try
      {
        BcfServerSettings settings = BcfServerSettingsStore.Load();
        if (!settings.HasConnection)
        {
          MessageBox.Show(Loc.Get("BcfServerNotConfigured"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Warning);
          return;
        }

        Guid? projectId = await PickAndRememberProjectAsync(settings).ConfigureAwait(true);
        if (projectId == null)
          return;

        ShowLoadingOverlay(Loc.Get("OpenFromDb"));
        using var client = new BcfServerClient(settings.BaseUrl);
        await client.LoginAsync(settings.Login, settings.Password).ConfigureAwait(true);
        IReadOnlyList<BcfServerClient.ProjectBcfFileItem> files =
          await client.ListProjectBcfFilesAsync(projectId.Value).ConfigureAwait(true);

        if (files == null || files.Count == 0)
        {
          HideLoadingOverlay();
          MessageBox.Show(Loc.Get("BcfServerNoBcfFiles"), Loc.Warning, MessageBoxButton.OK, MessageBoxImage.Information);
          return;
        }

        string currentModel = ResolveActiveModelName(null);
        var items = files
          .Select(f =>
          {
            bool match = !string.IsNullOrWhiteSpace(currentModel)
              && string.Equals(f.ModelName, currentModel, StringComparison.OrdinalIgnoreCase);
            return new BcfServerClient.BcfFileItem
            {
              Id = f.Id,
              Name = f.Name,
              ModelName = f.ModelName,
              MatchesCurrentModel = match,
              BcfVersion = f.BcfVersion,
              UpdatedAt = f.UpdatedAt
            };
          })
          .OrderByDescending(i => i.MatchesCurrentModel)
          .ThenBy(i => i.ModelName, StringComparer.OrdinalIgnoreCase)
          .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
          .ToList();

        HideLoadingOverlay();
        var pick = new BcfServerPickWindow(items) { Owner = Window.GetWindow(this) };
        if (pick.ShowDialog() != true || pick.SelectedFile == null)
          return;

        ShowLoadingOverlay(Loc.Get("OpenFromDb"));
        BcfFile opened = await BcfServerLoader
          .OpenFromServerAsync(client, pick.SelectedFile.Id.ToString("D"), pick.SelectedFile.Name)
          .ConfigureAwait(true);
        _bcf.AddOpenedFile(opened);
        AutoSyncEnabled = true;
        UpdateServerSyncUi();
        EnsureAutoSyncTimer();
        ScheduleRefreshComponentLinks();
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(
          Loc.Format("BcfServerOpenError", ex.Message) + "\n\n" + ExceptionUi.Format(ex),
          Loc.Error);
      }
      finally
      {
        HideLoadingOverlay();
      }
    }

    private async Task SendSelectedToDatabaseAsync(bool interactive)
    {
      try
      {
        BcfFile bcf = SelectedBcf();
        if (bcf == null)
          return;

        BcfServerSettings settings = BcfServerSettingsStore.Load();
        if (!settings.HasConnection)
        {
          if (interactive)
            MessageBox.Show(Loc.Get("BcfServerNotConfigured"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Warning);
          return;
        }

        if (bcf.IsFromServer && bcf.ServerBcfFileId != null)
        {
          ShowLoadingOverlay(Loc.Get("SendToDb"));
          await BcfServerSyncService.SyncAsync(bcf, interactive).ConfigureAwait(true);
        }
        else
        {
          Guid? projectId = await PickAndRememberProjectAsync(
            settings,
            requireReportName: IsUnsetReportName(bcf.Filename),
            initialReportName: bcf.Filename,
            onReportName: name => bcf.Filename = name).ConfigureAwait(true);
          if (projectId == null)
            return;

          ShowLoadingOverlay(Loc.Get("SendToDb"));
          await PublishNewBcfToDatabaseAsync(bcf, settings, projectId.Value).ConfigureAwait(true);
        }

        if (interactive)
          MessageBox.Show(Loc.Get("BcfServerSyncOk"), Loc.ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
        UpdateServerSyncUi();
      }
      catch (Exception ex)
      {
        if (interactive)
        {
          ExceptionUi.Show(
            Loc.Format("BcfServerSyncError", ex.Message) + "\n\n" + ExceptionUi.Format(ex),
            Loc.Error);
        }
      }
      finally
      {
        HideLoadingOverlay();
      }
    }

    /// <summary>Показывает выбор проекта и запоминает его как последний использованный.</summary>
    private async Task<Guid?> PickAndRememberProjectAsync(
      BcfServerSettings settings,
      bool requireReportName = false,
      string initialReportName = null,
      Action<string> onReportName = null)
    {
      ShowLoadingOverlay(Loc.Get("BcfServerPickProjectTitle"));
      IReadOnlyList<BcfServerClient.ProjectItem> projects;
      try
      {
        using var client = new BcfServerClient(settings.BaseUrl);
        await client.LoginAsync(settings.Login, settings.Password).ConfigureAwait(true);
        projects = await client.GetProjectsAsync().ConfigureAwait(true);
      }
      finally
      {
        HideLoadingOverlay();
      }

      if (projects == null || projects.Count == 0)
      {
        MessageBox.Show(Loc.Get("BcfServerNoProjects"), Loc.Warning, MessageBoxButton.OK, MessageBoxImage.Information);
        return null;
      }

      Guid? preselect = Guid.TryParse(settings.ProjectId, out Guid saved) ? saved : (Guid?)null;
      string seedName = requireReportName && !IsUnsetReportName(initialReportName)
        ? initialReportName
        : string.Empty;
      var pick = new BcfServerProjectPickWindow(projects, preselect, requireReportName, seedName)
      {
        Owner = Window.GetWindow(this)
      };
      if (pick.ShowDialog() != true || pick.SelectedProject == null)
        return null;

      if (requireReportName && !string.IsNullOrWhiteSpace(pick.SelectedReportName))
        onReportName?.Invoke(pick.SelectedReportName.Trim());

      settings.ProjectId = pick.SelectedProject.Id.ToString("D");
      BcfServerSettingsStore.Save(settings);
      return pick.SelectedProject.Id;
    }

    /// <summary>Имя не задано: пустое или стандартное «Новый BCF-отчёт».</summary>
    private static bool IsUnsetReportName(string name) => BcfFileNaming.IsDefaultReportName(name);

    private async Task PublishNewBcfToDatabaseAsync(BcfFile bcf, BcfServerSettings settings, Guid projectId)
    {
      string modelName = ResolveActiveModelName(bcf);
      if (string.IsNullOrWhiteSpace(modelName))
        modelName = "Model";

      string pathName = string.Empty;
      try
      {
        if (ComponentListHost.GetActiveDocumentInfo != null)
          pathName = ComponentListHost.GetActiveDocumentInfo().PathName ?? string.Empty;
      }
      catch
      {
        pathName = string.Empty;
      }

      string pathHash = null;
      if (!string.IsNullOrWhiteSpace(pathName))
      {
        using var sha = System.Security.Cryptography.SHA256.Create();
        byte[] hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(pathName));
        pathHash = BitConverter.ToString(hash).Replace("-", string.Empty);
      }

      string bcfName = string.IsNullOrWhiteSpace(bcf.Filename)
        ? "BCF"
        : Path.GetFileNameWithoutExtension(bcf.Filename);

      string tempPath = null;
      try
      {
        if (bcf.Issues != null && bcf.Issues.Count > 0)
        {
          tempPath = Path.Combine(
            Path.GetTempPath(),
            "BCFier",
            "publish-" + Guid.NewGuid().ToString("N") + ".bcf");
          Directory.CreateDirectory(Path.GetDirectoryName(tempPath) ?? Path.GetTempPath());
          if (!BcfWriter.Save(bcf, tempPath))
            throw new InvalidOperationException(Loc.Get("BcfServerPublishSaveFailed"));
        }

        using var client = new BcfServerClient(settings.BaseUrl);
        await client.LoginAsync(settings.Login, settings.Password).ConfigureAwait(true);
        BcfServerClient.ProjectBcfFileItem created = await client.PublishBcfAsync(
          projectId,
          modelName,
          bcfName,
          modelName,
          pathHash,
          null,
          tempPath).ConfigureAwait(true);

        bcf.IsFromServer = true;
        bcf.ServerBcfFileId = created.Id;
        bcf.ServerRevision = created.Revision;
        bcf.ServerBcfVersion = created.BcfVersion ?? "3.0";
        bcf.HasBeenSaved = true;
        bcf.Filename = created.Name ?? bcf.Filename;
        AutoSyncEnabled = true;
        EnsureAutoSyncTimer();
      }
      finally
      {
        if (!string.IsNullOrWhiteSpace(tempPath))
        {
          try { File.Delete(tempPath); } catch { /* ignore */ }
        }
      }
    }

    private static string ResolveActiveModelName(BcfFile bcf)
    {
      try
      {
        if (ComponentListHost.GetActiveDocumentInfo != null)
        {
          (string title, _) = ComponentListHost.GetActiveDocumentInfo();
          if (!string.IsNullOrWhiteSpace(title))
            return title.Trim();
        }
      }
      catch
      {
        // ignore
      }

      if (bcf != null && !string.IsNullOrWhiteSpace(bcf.Filename))
        return Path.GetFileNameWithoutExtension(bcf.Filename);

      return string.Empty;
    }

    private void UpdateServerSyncUi()
    {
      try
      {
        BcfFile bcf = SelectedBcf();
        BcfServerSettings settings = BcfServerSettingsStore.Load();
        bool fromServer = bcf != null && bcf.IsFromServer;
        bool localFile = bcf != null && !bcf.IsFromServer;
        bool canSend = bcf != null && settings.HasConnection;
        AutoSyncVisibility = fromServer ? Visibility.Visible : Visibility.Collapsed;
        AutoSaveVisibility = localFile ? Visibility.Visible : Visibility.Collapsed;
        UpdateManualSaveVisibility();
        if (SendToDbBtn != null)
        {
          // Для серверного файла — только без автосинка; для локального — при настроенном подключении.
          bool showSend = canSend && (!fromServer || !AutoSyncEnabled);
          SendToDbBtn.Visibility = showSend ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateAutoSaveTimerState();
      }
      catch
      {
        // ignore
      }
    }

    private void ApplyAutoSyncIntervalFromSettings()
    {
      BcfServerSettings settings = BcfServerSettingsStore.Load();
      EnsureAutoSyncTimer();
      if (_autoSyncTimer != null)
        _autoSyncTimer.Interval = TimeSpan.FromSeconds(settings.SyncIntervalSeconds);
    }

    private void ApplyAutoSaveDefaultFromSettings()
    {
      AutoSaveEnabled = UserSettings.GetBool(AutoSaveByDefaultSettingKey, false);
      if (AutoSaveEnabled)
        EnsureAutoSaveTimer();
      else
        UpdateAutoSaveTimerState();
      UpdateManualSaveVisibility();
    }

    private void EnsureAutoSyncTimer()
    {
      if (_autoSyncTimer != null)
      {
        UpdateAutoSyncTimerState();
        return;
      }

      BcfServerSettings settings = BcfServerSettingsStore.Load();
      _autoSyncTimer = new DispatcherTimer
      {
        Interval = TimeSpan.FromSeconds(settings.SyncIntervalSeconds)
      };
      _autoSyncTimer.Tick += async (s, e) =>
      {
        if (_isAutoSyncing)
          return;
        BcfFile bcf = SelectedBcf();
        if (bcf == null || !bcf.IsFromServer || !AutoSyncEnabled)
          return;
        _isAutoSyncing = true;
        try
        {
          await BcfServerSyncService.SyncAsync(bcf, interactive: false).ConfigureAwait(true);
        }
        catch
        {
          // silent in auto mode
        }
        finally
        {
          _isAutoSyncing = false;
        }
      };
      UpdateAutoSyncTimerState();
    }

    private void UpdateAutoSyncTimerState()
    {
      if (_autoSyncTimer == null)
        return;
      BcfFile bcf = SelectedBcf();
      bool run = bcf != null && bcf.IsFromServer && AutoSyncEnabled;
      if (run && !_autoSyncTimer.IsEnabled)
        _autoSyncTimer.Start();
      else if (!run && _autoSyncTimer.IsEnabled)
        _autoSyncTimer.Stop();
    }

    private void EnsureAutoSaveTimer()
    {
      if (_autoSaveTimer != null)
      {
        UpdateAutoSaveTimerState();
        return;
      }

      _autoSaveTimer = new DispatcherTimer
      {
        Interval = TimeSpan.FromSeconds(AutoSaveIntervalSeconds)
      };
      _autoSaveTimer.Tick += (s, e) =>
      {
        if (_isAutoSaving)
          return;
        BcfFile bcf = SelectedBcf();
        if (bcf == null || bcf.IsFromServer || !AutoSaveEnabled || bcf.HasBeenSaved)
          return;
        _isAutoSaving = true;
        try
        {
          _bcf.TryAutoSaveToDisk(bcf);
          UpdateExternalChangeBanner();
        }
        catch
        {
          // silent in auto mode
        }
        finally
        {
          _isAutoSaving = false;
        }
      };
      UpdateAutoSaveTimerState();
    }

    private void EnsureExternalFileCheckTimer()
    {
      if (_externalFileCheckTimer != null)
        return;

      _externalFileCheckTimer = new DispatcherTimer
      {
        Interval = TimeSpan.FromSeconds(15)
      };
      _externalFileCheckTimer.Tick += async (s, e) =>
      {
        if (_isCheckingExternalFile || _isAutoSaving)
          return;

        BcfFile bcf = SelectedBcf();
        if (bcf == null || bcf.IsFromServer || string.IsNullOrWhiteSpace(bcf.Fullname) || bcf.DiskStamp == null)
          return;

        string path = bcf.Fullname;
        BcfFileDiskStamp stamp = bcf.DiskStamp;
        _isCheckingExternalFile = true;
        try
        {
          var check = await Task.Run(() =>
          {
            bool changed = BcfFileDiskStamp.HasChangedOnDisk(path, stamp, out DateTime? writeUtc);
            return (changed, writeUtc);
          }).ConfigureAwait(true);

          if (check.changed && ReferenceEquals(SelectedBcf(), bcf))
          {
            bool wasChanged = bcf.HasExternalDiskChanges;
            bcf.ExternalDiskChangeUtc = check.writeUtc;
            bcf.HasExternalDiskChanges = true;
            if (!wasChanged)
              _externalBannerDismissed = false;
            UpdateExternalChangeBanner();
          }
        }
        catch
        {
          // фоновая проверка не критична
        }
        finally
        {
          _isCheckingExternalFile = false;
        }
      };
      _externalFileCheckTimer.Start();
    }

    private void UpdateExternalChangeBanner()
    {
      if (ExternalChangeBanner == null)
        return;

      BcfFile bcf = SelectedBcf();
      bool show = bcf != null
        && !bcf.IsFromServer
        && bcf.HasExternalDiskChanges
        && !_externalBannerDismissed;

      if (!show)
      {
        ExternalChangeBanner.Visibility = Visibility.Collapsed;
        return;
      }

      string timePart = bcf.ExternalDiskChangeUtc.HasValue
        ? " (" + bcf.ExternalDiskChangeUtc.Value.ToLocalTime().ToString("HH:mm") + ")"
        : string.Empty;
      if (ExternalChangeBannerText != null)
      {
        ExternalChangeBannerText.Text =
          "Файл «" + (bcf.Filename ?? "BCF") + "» изменён на диске" + timePart
          + ". Нажмите «Подтянуть изменения», чтобы безопасно объединить правки.";
      }

      ExternalChangeBanner.Visibility = Visibility.Visible;
    }

    private void PullExternalChanges_Click(object sender, RoutedEventArgs e)
    {
      BcfFile bcf = SelectedBcf();
      if (bcf == null)
        return;

      if (_bcf.TryPullExternalChanges(bcf, Window.GetWindow(this), out BcfMergeResult merged))
      {
        _externalBannerDismissed = false;
        UpdateExternalChangeBanner();
        if (_isTableMode)
          TablePanel.RefreshRows();
        ScheduleRefreshComponentLinks();
      }
    }

    private void DismissExternalChangeBanner_Click(object sender, RoutedEventArgs e)
    {
      _externalBannerDismissed = true;
      UpdateExternalChangeBanner();
    }

    private void UpdateAutoSaveTimerState()
    {
      if (_autoSaveTimer == null)
        return;
      BcfFile bcf = SelectedBcf();
      bool run = bcf != null && !bcf.IsFromServer && AutoSaveEnabled;
      if (run && !_autoSaveTimer.IsEnabled)
        _autoSaveTimer.Start();
      else if (!run && _autoSaveTimer.IsEnabled)
        _autoSaveTimer.Stop();
    }

    private void UpdateManualSaveVisibility()
    {
      BcfFile bcf = SelectedBcf();
      bool localFile = bcf != null && !bcf.IsFromServer;
      ManualSaveVisibility = localFile && !AutoSaveEnabled
        ? Visibility.Visible
        : Visibility.Collapsed;
    }

    #endregion
  }
}
