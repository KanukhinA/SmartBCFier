using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Bcfier.Annotate;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.CustomFields;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.ReportTable;
using Bcfier.BcfServer;
using Bcfier.Windows;
using Microsoft.Win32;

namespace Bcfier.UserControls
{
  /// <summary>Табличный режим: отчёт, настройка колонок, DataGrid, экспорт.</summary>
  public partial class BcfTablePanel : UserControl
  {
    private static readonly HashSet<ReportTableColumnKind> ReadOnlyKinds =
      new HashSet<ReportTableColumnKind>
      {
        ReportTableColumnKind.Guid,
        ReportTableColumnKind.CreationAuthor,
        ReportTableColumnKind.CreationDate,
        ReportTableColumnKind.ModifiedAuthor,
        ReportTableColumnKind.ModifiedDate,
        ReportTableColumnKind.Index,
        ReportTableColumnKind.Snapshot,
        ReportTableColumnKind.Links
      };

    private readonly ObservableCollection<ReportTableRow> _rows = new ObservableCollection<ReportTableRow>();
    private readonly ReportTableColumnFilterController _columnFilter;
    private readonly Dictionary<ReportTableColumnKind, ColumnHeaderChrome> _headerChrome =
      new Dictionary<ReportTableColumnKind, ColumnHeaderChrome>();
    private List<ReportTableColumnConfig> _columns;
    private List<ReportTableUserGroup> _groups = ReportTableUserGroups.Load();
    private BcfContainer _container;
    private BcfFile _subscribedFile;
    private BcfFile _layoutSourceFile;
    private bool _tableLayoutScheduled;
    private bool _updatingTableLayout;
    private bool _snapshotSizeInit;
    private bool _freezeWidthsScheduled;
    private int _freezeWidthsRetries;
    /// <summary>Ресайз колонки мышью: не трогаем высоту грида — иначе layout-петля и зависание.</summary>
    private bool _columnResizeInProgress;
    private ReportTableRow _pendingFocusRow;
    private bool _focusNewRowScheduled;

    /// <summary>Кнопки фильтра/сортировки в заголовке колонки.</summary>
    private sealed class ColumnHeaderChrome
    {
      public ReportTableColumnKind Kind { get; set; }
      public Button FilterButton { get; set; }
      public Button SortButton { get; set; }
    }

    public static readonly DependencyProperty SnapshotMaxHeightProperty =
      DependencyProperty.Register(
        nameof(SnapshotMaxHeight),
        typeof(double),
        typeof(BcfTablePanel),
        new PropertyMetadata(ReportTableSettings.SnapshotMaxHeightDefault, OnSnapshotMaxHeightChanged));

    /// <summary>Макс. высота миниатюры снимка в ячейках таблицы.</summary>
    public double SnapshotMaxHeight
    {
      get => (double)GetValue(SnapshotMaxHeightProperty);
      set => SetValue(SnapshotMaxHeightProperty, value);
    }

    public BcfTablePanel()
    {
      InitializeComponent();
      _columnFilter = new ReportTableColumnFilterController(_rows);
      _columnFilter.SetGroups(_groups);
      _columnFilter.ColumnFiltersChanged += UpdateColumnHeaderStates;
      _columnFilter.ColumnSortChanged += UpdateColumnHeaderStates;
      IssuesGrid.ItemsSource = _columnFilter.RowsView;
      // Star→px до drag; во время drag не пересчитываем высоту грида (раньше это вешало UI).
      IssuesGrid.PreviewMouseLeftButtonDown += IssuesGrid_PreviewMouseLeftButtonDownColumnResize;
      IssuesGrid.PreviewMouseLeftButtonUp += IssuesGrid_PreviewMouseLeftButtonUpColumnResize;
      IssuesGrid.LostMouseCapture += IssuesGrid_LostMouseCaptureColumnResize;
      _columns = ReportTableSettings.LoadColumns();
      AddHandler(TableCommentCell.CommentsChangedEvent, new RoutedEventHandler(OnTableCommentsChanged));
      AddHandler(TableCommentsSnapshotCell.CommentsChangedEvent, new RoutedEventHandler(OnTableCommentsChanged));
      RebuildColumns();
      Loaded += BcfTablePanel_Loaded;
    }

    private void BcfTablePanel_Loaded(object sender, RoutedEventArgs e)
    {
      Loaded -= BcfTablePanel_Loaded;
      InitSnapshotSizeSlider();
      ApplyTableHostRoundedClip();
      ScheduleTableAddIssueLayout();
    }

    private void InitSnapshotSizeSlider()
    {
      ApplySnapshotHeightUi(ReportTableSettings.GetSnapshotMaxHeight());
    }

    private void ApplySnapshotHeightUi(double height)
    {
      height = ReportTableSettings.ClampSnapshotMaxHeight(height);
      _snapshotSizeInit = true;
      try
      {
        SnapshotMaxHeight = height;
        if (SnapshotSizeSlider != null)
          SnapshotSizeSlider.Value = height;
        UpdateSnapshotSizeLabel(height);
      }
      finally
      {
        _snapshotSizeInit = false;
      }
    }

    private void SnapshotSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
      if (_snapshotSizeInit || SnapshotSizeSlider == null)
        return;

      double height = ReportTableSettings.ClampSnapshotMaxHeight(e.NewValue);
      SnapshotMaxHeight = height;
      UpdateSnapshotSizeLabel(height);
      PersistCurrentLayout();
    }

    /// <summary>Подставляет раскладку выбранного BCF (или глобальный дефолт) при смене вкладки.</summary>
    private void ApplyLayoutIfFileChanged()
    {
      BcfFile file = GetSelectedFile();
      if (ReferenceEquals(file, _layoutSourceFile))
        return;

      _layoutSourceFile = file;
      ApplyLayoutForFile(file);
    }

    private void ApplyLayoutForFile(BcfFile file)
    {
      if (file?.HasTableLayout == true)
      {
        _columns = file.TableLayout.Columns
          .Select(ReportTableLayout.CloneColumn)
          .Where(c => c != null)
          .ToList();
        ApplySnapshotHeightUi(file.TableLayout.SnapshotMaxHeight);
      }
      else
      {
        _columns = ReportTableSettings.LoadColumns();
        ApplySnapshotHeightUi(ReportTableSettings.GetSnapshotMaxHeight());
      }

      RebuildColumns();
    }

    /// <summary>Пишет текущие колонки/снимок в BcfFile + settings.config + Documents/report-table.xml.</summary>
    private void PersistCurrentLayout()
    {
      var layout = new ReportTableLayout
      {
        SnapshotMaxHeight = ReportTableSettings.ClampSnapshotMaxHeight(SnapshotMaxHeight),
        Columns = (_columns ?? new List<ReportTableColumnConfig>())
          .Select(ReportTableLayout.CloneColumn)
          .Where(c => c != null)
          .ToList()
      };

      ReportTableSettings.SaveColumns(layout.Columns);
      ReportTableSettings.SetSnapshotMaxHeight(layout.SnapshotMaxHeight);

      BcfFile file = GetSelectedFile();
      if (file == null)
        return;

      file.TableLayout = layout;
      file.HasBeenSaved = false;
      _layoutSourceFile = file;

      try
      {
        ReportTableXmlStore.Save(file);
      }
      catch
      {
      }
    }

    private void UpdateSnapshotSizeLabel(double height)
    {
      if (SnapshotSizeValueText != null)
        SnapshotSizeValueText.Text = ((int)Math.Round(height)).ToString();
    }

    private static void OnSnapshotMaxHeightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
      (d as BcfTablePanel)?.InvalidateSnapshotRowHeights();
    }

    /// <summary>Сбрасывает высоту строк DataGrid после смены MaxHeight снимков.</summary>
    private void InvalidateSnapshotRowHeights()
    {
      if (IssuesGrid == null)
        return;

      try
      {
        ItemContainerGenerator gen = IssuesGrid.ItemContainerGenerator;
        int count = IssuesGrid.Items.Count;
        for (int i = 0; i < count; i++)
        {
          if (gen.ContainerFromIndex(i) is not DataGridRow row)
            continue;

          if (!double.IsNaN(row.Height))
            row.Height = double.NaN;
          row.InvalidateMeasure();
          row.InvalidateArrange();
        }

        IssuesGrid.InvalidateMeasure();
        IssuesGrid.InvalidateArrange();
        ScheduleTableAddIssueLayout();
      }
      catch
      {
        // пересчёт строк не критичен
      }
    }

    /// <summary>Привязывает контейнер открытых BCF и подписывается на смену отчёта.</summary>
    public void AttachContainer(BcfContainer container)
    {
      if (_container != null)
      {
        _container.PropertyChanged -= Container_PropertyChanged;
        UnsubscribeSelectedFile();
      }

      _container = container;
      DataContext = container;
      _layoutSourceFile = null;

      if (_container != null)
        _container.PropertyChanged += Container_PropertyChanged;

      SubscribeSelectedFile();
      RefreshRows();
    }

    private void SubscribeSelectedFile()
    {
      UnsubscribeSelectedFile();
      _subscribedFile = GetSelectedFile();
      if (_subscribedFile?.Issues == null)
        return;

      _subscribedFile.Issues.CollectionChanged += SelectedIssues_CollectionChanged;
      _subscribedFile.PropertyChanged += SelectedFile_PropertyChanged;
    }

    private void UnsubscribeSelectedFile()
    {
      if (_subscribedFile == null)
        return;
      if (_subscribedFile.Issues != null)
        _subscribedFile.Issues.CollectionChanged -= SelectedIssues_CollectionChanged;
      _subscribedFile.PropertyChanged -= SelectedFile_PropertyChanged;
      _subscribedFile = null;
    }

    private void SelectedIssues_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
      if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove
          && e.OldItems != null
          && e.OldItems.Count > 0
          && ReferenceEquals(GetSelectedFile(), _layoutSourceFile))
      {
        RemoveRowsInPlace(e.OldItems.OfType<Markup>());
        return;
      }

      if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add
          && e.NewItems != null
          && e.NewItems.Count > 0
          && ReferenceEquals(GetSelectedFile(), _layoutSourceFile))
      {
        AddRowsInPlace(e.NewItems.OfType<Markup>());
        return;
      }

      RefreshRows();
    }

    /// <summary>
    /// Добавляет новые строки в _rows точечно (без пересоздания таблицы)
    /// и прокручивает/фокусирует таблицу на новом замечании для сразу доступного ввода.
    /// </summary>
    private void AddRowsInPlace(IEnumerable<Markup> addedIssues)
    {
      BcfFile file = GetSelectedFile();
      if (file == null)
      {
        RefreshRows();
        return;
      }

      List<Markup> list = addedIssues.Where(x => x?.Topic != null).ToList();
      if (list.Count == 0)
        return;

      EmptyHint.Visibility = Visibility.Collapsed;
      IssuesGrid.Visibility = Visibility.Visible;

      ReportTableRow lastAdded = null;
      foreach (Markup issue in list)
      {
        if (_rows.Any(r => ReferenceEquals(r.Issue, issue)))
          continue;

        ReportTableRow row = ReportTableBuilder.BuildRow(issue, _rows.Count + 1);
        ApplyRowFill(row);
        _rows.Add(row);
        lastAdded = row;
      }

      if (lastAdded == null)
        return;

      _columnFilter.RefreshView();
      UpdateAddIssueButtonLabel(file);
      SyncCustomFieldsPanel();
      ScheduleTableAddIssueLayout();
      ScheduleFocusNewRow(lastAdded);
    }

    private void ScheduleFocusNewRow(ReportTableRow row)
    {
      if (row == null)
        return;

      _pendingFocusRow = row;
      if (_focusNewRowScheduled)
        return;

      _focusNewRowScheduled = true;
      Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
      {
        _focusNewRowScheduled = false;
        ReportTableRow target = _pendingFocusRow;
        _pendingFocusRow = null;
        FocusRowForEditing(target);
      }));
    }

    private void FocusRowForEditing(ReportTableRow target)
    {
      if (target == null || IssuesGrid == null || !IsVisible)
        return;
      if (!IssuesGrid.Items.Contains(target))
        return;

      try
      {
        DataGridColumn editCol = FindPreferredEditColumn();
        IssuesGrid.SelectedItem = target;
        if (editCol != null)
          IssuesGrid.ScrollIntoView(target, editCol);
        else
          IssuesGrid.ScrollIntoView(target);

        IssuesGrid.UpdateLayout();

        // Прокрутить вниз до конца, если строка оказалась последней и частично скрыта.
        if (IssuesGrid.Items.IndexOf(target) == IssuesGrid.Items.Count - 1)
          FindIssuesGridScrollViewer()?.ScrollToBottom();

        Window hostWindow = Window.GetWindow(this);
        if (hostWindow != null && !hostWindow.IsActive)
          return;

        if (editCol == null)
          return;

        IssuesGrid.CurrentCell = new DataGridCellInfo(target, editCol);
        if (IssuesGrid.ItemContainerGenerator.ContainerFromItem(target) is not DataGridRow rowContainer)
          return;

        rowContainer.BringIntoView();
        int colIndex = IssuesGrid.Columns.IndexOf(editCol);
        if (colIndex < 0)
          return;

        var presenter = FindVisualDescendant<DataGridCellsPresenter>(rowContainer);
        if (presenter == null)
          return;

        if (presenter.ItemContainerGenerator.ContainerFromIndex(colIndex) is not DataGridCell cell)
          return;

        cell.Focus();

        if (editCol is DataGridTextColumn)
        {
          IssuesGrid.BeginEdit();
          if (FindVisualDescendant<TextBox>(cell) is TextBox editBox)
          {
            editBox.Focus();
            editBox.SelectAll();
          }
        }
        else if (FindVisualDescendant<TextBox>(cell) is TextBox templateBox)
        {
          templateBox.Focus();
          templateBox.SelectAll();
        }
      }
      catch
      {
        // автофокус не критичен
      }
    }

    private DataGridColumn FindPreferredEditColumn()
    {
      if (IssuesGrid?.Columns == null || IssuesGrid.Columns.Count == 0)
        return null;

      List<ReportTableColumnConfig> visible = GetVisibleColumns();
      ReportTableColumnKind[] preferredOrder =
      {
        ReportTableColumnKind.Title,
        ReportTableColumnKind.TitleAndSnapshot,
        ReportTableColumnKind.Description,
        ReportTableColumnKind.DescriptionAndSnapshot
      };

      foreach (ReportTableColumnKind preferred in preferredOrder)
      {
        int idx = visible.FindIndex(c => c.Kind == preferred);
        if (idx >= 0 && idx + 1 < IssuesGrid.Columns.Count)
          return IssuesGrid.Columns[idx + 1];
      }

      foreach (DataGridColumn col in IssuesGrid.Columns)
      {
        if (!col.IsReadOnly)
          return col;
      }

      return IssuesGrid.Columns[0];
    }

    /// <summary>
    /// Удаляет строки из _rows точечно (без Clear/пересоздания всех строк),
    /// сохраняя текущую позицию прокрутки таблицы.
    /// </summary>
    private void RemoveRowsInPlace(IEnumerable<Markup> removedIssues)
    {
      var removedSet = new HashSet<Markup>(removedIssues.Where(x => x != null));
      if (removedSet.Count == 0)
        return;

      ScrollViewer sv = FindIssuesGridScrollViewer();
      double savedV = sv?.VerticalOffset ?? 0;
      double savedH = sv?.HorizontalOffset ?? 0;
      bool hadScroll = sv != null;

      bool anyRemoved = false;
      for (int i = _rows.Count - 1; i >= 0; i--)
      {
        if (_rows[i]?.Issue != null && removedSet.Contains(_rows[i].Issue))
        {
          _rows.RemoveAt(i);
          anyRemoved = true;
        }
      }

      if (!anyRemoved)
        return;

      for (int i = 0; i < _rows.Count; i++)
        _rows[i].RowNumber = i + 1;

      BcfFile file = GetSelectedFile();
      UpdateAddIssueButtonLabel(file);
      SyncCustomFieldsPanel();
      ScheduleTableAddIssueLayout();

      if (hadScroll)
        RestoreGridScroll(savedV, savedH);
    }

    private void SelectedFile_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
      if (e.PropertyName == nameof(BcfFile.View)
          || e.PropertyName == nameof(BcfFile.Issues)
          || e.PropertyName == nameof(BcfFile.TextSearch)
          || e.PropertyName == nameof(BcfFile.Filename))
        RefreshRows();
    }

    public void RefreshRows()
    {
      if (Visibility != Visibility.Visible)
        return;

      BcfFile selectedBeforeLayout = GetSelectedFile();
      bool fileChanged = !ReferenceEquals(selectedBeforeLayout, _layoutSourceFile);

      double savedV = 0;
      double savedH = 0;
      bool restoreScroll = false;
      if (!fileChanged)
      {
        ScrollViewer sv = FindIssuesGridScrollViewer();
        if (sv != null && (sv.VerticalOffset > 0 || sv.HorizontalOffset > 0))
        {
          savedV = sv.VerticalOffset;
          savedH = sv.HorizontalOffset;
          restoreScroll = true;
        }
      }

      ApplyLayoutIfFileChanged();
      SubscribeSelectedFile();
      _rows.Clear();
      if (fileChanged)
        _columnFilter.ResetAll();

      BcfFile file = GetSelectedFile();
      if (file == null)
      {
        EmptyHint.Visibility = Visibility.Visible;
        IssuesGrid.Visibility = Visibility.Collapsed;
        UpdateAddIssueButtonLabel(null);
        SyncCustomFieldsPanel();
        ScheduleTableAddIssueLayout();
        return;
      }

      EmptyHint.Visibility = Visibility.Collapsed;
      IssuesGrid.Visibility = Visibility.Visible;

      foreach (ReportTableRow row in ReportTableBuilder.BuildRows(file))
        _rows.Add(row);

      ApplyAllRowFills();
      _columnFilter.RefreshView();
      UpdateAddIssueButtonLabel(file);
      SyncCustomFieldsPanel();
      InvalidateSnapshotRowHeights();
      ScheduleTableAddIssueLayout();

      // Фоново прогреваем миниатюры снимков, чтобы скролл не декодировал PNG на UI-потоке.
      var snapshotPaths = _rows
        .Where(r => r?.Issue?.Viewpoints != null)
        .SelectMany(r => r.Issue.Viewpoints)
        .Select(vp => vp?.SnapshotPath)
        .Where(p => !string.IsNullOrWhiteSpace(p))
        .ToList();
      if (snapshotPaths.Count > 0)
        ImagingUtils.PreloadThumbnailsAsync(snapshotPaths, ImagingUtils.DetailThumbnailPixelWidth);

      if (restoreScroll)
        RestoreGridScroll(savedV, savedH);
    }

    private ScrollViewer FindIssuesGridScrollViewer()
    {
      if (IssuesGrid == null)
        return null;
      return FindVisualDescendant<ScrollViewer>(IssuesGrid);
    }

    private static T FindVisualDescendant<T>(DependencyObject root) where T : DependencyObject
    {
      if (root == null)
        return null;

      int count = VisualTreeHelper.GetChildrenCount(root);
      for (int i = 0; i < count; i++)
      {
        DependencyObject child = VisualTreeHelper.GetChild(root, i);
        if (child is T match)
          return match;
        T nested = FindVisualDescendant<T>(child);
        if (nested != null)
          return nested;
      }

      return null;
    }

    private void RestoreGridScroll(double verticalOffset, double horizontalOffset)
    {
      Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
      {
        ScrollViewer sv = FindIssuesGridScrollViewer();
        if (sv == null)
          return;
        double targetV = Math.Max(0, Math.Min(verticalOffset, sv.ScrollableHeight));
        double targetH = Math.Max(0, Math.Min(horizontalOffset, sv.ScrollableWidth));
        sv.ScrollToVerticalOffset(targetV);
        sv.ScrollToHorizontalOffset(targetH);
      }));
    }

    /// <summary>
    /// Нет отчёта или 0 замечаний — «+ отчёт»; иначе «+ замечание».
    /// </summary>
    private void UpdateAddIssueButtonLabel(BcfFile file)
    {
      if (AddIssueBtn == null)
        return;

      bool noIssues = file?.Issues == null || file.Issues.Count == 0;
      if (noIssues)
      {
        AddIssueBtn.Content = Loc.TableAddReportLink;
        AddIssueBtn.ToolTip = Loc.NewBcf;
      }
      else
      {
        AddIssueBtn.Content = Loc.TableAddIssueLink;
        AddIssueBtn.ToolTip = Loc.AddIssue;
      }
    }

    private void TableHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
      ApplyTableHostRoundedClip();
      // Во время ресайза колонки высота/ширина ячеек плывут — откладываем до MouseUp.
      if (_columnResizeInProgress || _updatingTableLayout)
        return;

      if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1.0)
        RestoreStarColumnsIfUnderfilled(e.NewSize.Width);

      ScheduleTableAddIssueLayout();
    }

    /// <summary>
    /// Не вешаем непрямоугольный Geometry-клип на TableHostContent:
    /// на развёрнутом окне антиалиасинговый Geometry-клип поверх DataGrid тормозит скролл.
    /// Скругление верхних углов задано у шапки таблицы и внешней рамки.
    /// </summary>
    private void ApplyTableHostRoundedClip()
    {
      if (TableHostContent != null && TableHostContent.Clip != null)
        TableHostContent.Clip = null;
    }

    private void ScheduleTableAddIssueLayout()
    {
      if (_columnResizeInProgress || _updatingTableLayout || _tableLayoutScheduled)
        return;
      _tableLayoutScheduled = true;
      // ContextIdle: не вклиниваться в каждый layout-pass ресайза/виртуализации.
      Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
      {
        _tableLayoutScheduled = false;
        if (_columnResizeInProgress)
          return;
        UpdateTableAddIssueLayout();
      }));
    }

    /// <summary>
    /// Короткая таблица: «+ замечание» сразу под последней строкой.
    /// Длинная: кнопка снизу области, сетка со скроллом.
    /// </summary>
    private void UpdateTableAddIssueLayout()
    {
      if (_columnResizeInProgress || _updatingTableLayout
          || TableHost == null || IssuesContentRow == null || TableFillerRow == null)
        return;
      if (TableHost.ActualHeight <= 0)
        return;

      _updatingTableLayout = true;
      try
      {
        AddIssueBtn.Measure(new Size(TableHost.ActualWidth, double.PositiveInfinity));
        double buttonH = Math.Max(AddIssueBtn.DesiredSize.Height, AddIssueBtn.ActualHeight);
        if (buttonH <= 0)
          buttonH = 32;

        double available = TableHost.ActualHeight;
        double maxGridH = Math.Max(0, available - buttonH);

        double headerH = IssuesGrid.ColumnHeaderHeight;
        if (double.IsNaN(headerH) || headerH <= 0)
          headerH = 36;
        double minRowH = IssuesGrid.MinRowHeight;
        if (double.IsNaN(minRowH) || minRowH <= 0)
          minRowH = 36;

        // Быстрый путь для больших таблиц: если даже по MinRowHeight таблица выше окна,
        // кнопка «+ замечание» заведомо закреплена снизу — пропускаем UpdateLayout и обмер строк.
        if (EmptyHint.Visibility != Visibility.Visible
            && IssuesGrid.Visibility == Visibility.Visible
            && _rows.Count > 0
            && headerH + _rows.Count * minRowH > maxGridH + 0.5)
        {
          IssuesContentRow.Height = new GridLength(1, GridUnitType.Star);
          TableFillerRow.Height = new GridLength(0);
          if (IssuesGrid.VerticalScrollBarVisibility != ScrollBarVisibility.Auto)
            IssuesGrid.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
          return;
        }

        // Сначала даём сетке всю высоту: иначе ActualHeight строки остаётся старой
        // после добавления снимка, и вместо роста строки появляется скролл.
        IssuesContentRow.Height = new GridLength(1, GridUnitType.Star);
        TableFillerRow.Height = new GridLength(0);
        TableHost.UpdateLayout();

        double contentH = MeasureIssuesGridContentHeight();

        if (contentH <= maxGridH + 0.5)
        {
          IssuesContentRow.Height = new GridLength(Math.Max(contentH, 1));
          TableFillerRow.Height = new GridLength(1, GridUnitType.Star);
          if (IssuesGrid.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled)
            IssuesGrid.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        }
        else
        {
          IssuesContentRow.Height = new GridLength(1, GridUnitType.Star);
          TableFillerRow.Height = new GridLength(0);
          if (IssuesGrid.VerticalScrollBarVisibility != ScrollBarVisibility.Auto)
            IssuesGrid.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
      }
      finally
      {
        _updatingTableLayout = false;
      }
    }

    private double MeasureIssuesGridContentHeight()
    {
      if (EmptyHint.Visibility == Visibility.Visible || IssuesGrid.Visibility != Visibility.Visible)
        return Math.Min(140, Math.Max(80, TableHost.ActualHeight * 0.25));

      double header = IssuesGrid.ColumnHeaderHeight;
      if (double.IsNaN(header) || header <= 0)
        header = 36;

      double minRow = IssuesGrid.MinRowHeight;
      if (double.IsNaN(minRow) || minRow <= 0)
        minRow = 36;

      if (_rows.Count == 0)
        return header + minRow;

      // Выборка по индексу: ContainerFromIndex для нереализованных = null (виртуализация).
      double measuredSum = 0;
      int measuredCount = 0;
      int limit = _rows.Count;
      const int maxSample = 48;
      int step = limit > maxSample ? Math.Max(1, limit / maxSample) : 1;
      for (int i = 0; i < limit; i += step)
      {
        if (IssuesGrid.ItemContainerGenerator.ContainerFromIndex(i) is not DataGridRow row)
          continue;

        double rowH = MeasureRowContentHeight(row, minRow);
        if (rowH <= 0)
          continue;

        measuredSum += rowH;
        measuredCount++;
      }

      double avg = measuredCount > 0 ? measuredSum / measuredCount : minRow;
      if (avg < minRow)
        avg = minRow;

      double hScrollBarH = 0;
      ScrollViewer sv = FindIssuesGridScrollViewer();
      if (sv != null && sv.ComputedHorizontalScrollBarVisibility == Visibility.Visible)
        hScrollBarH = Math.Max(SystemParameters.HorizontalScrollBarHeight, 16);

      return Math.Ceiling(header + avg * _rows.Count + hScrollBarH + 4);
    }

    /// <summary>
    /// Желаемая высота строки по содержимому (снимок, текст), а не сжатый ActualHeight.
    /// </summary>
    private double MeasureRowContentHeight(DataGridRow row, double minRow)
    {
      if (row == null)
        return minRow;

      if (!double.IsNaN(row.Height))
        row.Height = double.NaN;

      double width = row.ActualWidth;
      if (width <= 0)
        width = IssuesGrid.ActualWidth;
      if (width <= 0)
        width = TableHost != null ? TableHost.ActualWidth : 0;

      if (width > 0)
      {
        row.Measure(new Size(width, double.PositiveInfinity));
        double desired = row.DesiredSize.Height;
        if (desired >= minRow)
          return desired;
      }

      if (row.ActualHeight > 0)
        return Math.Max(minRow, row.ActualHeight);

      return minRow;
    }

    private BcfFile GetSelectedFile()
    {
      if (_container?.BcfFiles == null || _container.BcfFiles.Count == 0)
        return null;
      int index = _container.SelectedReportIndex;
      if (index < 0 || index >= _container.BcfFiles.Count)
        return null;
      return _container.BcfFiles[index];
    }

    private void Container_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
      if (e.PropertyName == nameof(BcfContainer.SelectedReportIndex)
          || e.PropertyName == nameof(BcfContainer.BcfFiles))
        RefreshRows();
    }

    private void ReportCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      RefreshRows();
      SyncCustomFieldsPanel();
    }

    /// <summary>Переименование отчёта прямо в ReportCombo — меняет только отображаемое имя в памяти.</summary>
    private void CommitReportRename()
    {
      if (GetSelectedFile() is not BcfFile file)
        return;

      string text = ReportCombo.Text?.Trim();
      if (string.IsNullOrWhiteSpace(text) || string.Equals(text, file.Filename, StringComparison.Ordinal))
        return;

      file.Filename = text;
    }

    private void ReportCombo_LostFocus(object sender, RoutedEventArgs e) => CommitReportRename();

    private void ReportCombo_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
      if (e.Key == System.Windows.Input.Key.Enter)
      {
        CommitReportRename();
        e.Handled = true;
      }
    }

    private void IssuesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      SyncCustomFieldsPanel();
      ScheduleFlushPendingFilterRefresh();
    }

    private void IssuesGrid_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
    {
      ScheduleFlushPendingFilterRefresh();
    }

    private void ScheduleFlushPendingFilterRefresh()
    {
      if (!_columnFilter.HasPendingRefresh)
        return;

      // Background ниже Input: не блокирует клики/ввод и срабатывает после CommitEdit строки.
      Dispatcher.BeginInvoke(
        DispatcherPriority.Background,
        new Action(() => _columnFilter.FlushPendingRefresh()));
    }

    private void CommitPendingGridEdits()
    {
      try
      {
        IssuesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        IssuesGrid.CommitEdit(DataGridEditingUnit.Row, true);
      }
      catch
      {
      }
    }

    private void DocumentBtn_Click(object sender, RoutedEventArgs e)
    {
      BcfFile file = GetSelectedFile();
      if (file == null)
        return;

      var window = new ReportDocumentWindow(file.DocumentSettings, file.ReportLevelCustomFields)
      {
        Owner = Window.GetWindow(this)
      };

      if (window.ShowDialog() != true)
        return;

      file.DocumentSettings.CopyFrom(window.ResultDocument);

      file.ReportLevelCustomFields.Clear();
      foreach (CustomFieldValue field in window.ResultFields ?? new List<CustomFieldValue>())
        file.ReportLevelCustomFields.Add(field);

      file.HasBeenSaved = false;
      file.HasCustomFields = file.ReportLevelCustomFields.Count > 0;

      try
      {
        CustomFieldsXmlStore.SaveCanonical(
          file,
          file.ReportLevelCustomFields,
          file.DocumentSettings);
      }
      catch
      {
      }

      ApplyAllRowFills();
      SyncCustomFieldsPanel();
    }

    private void AddCustomFieldsBtn_Click(object sender, RoutedEventArgs e)
    {
      BcfFile selectedFile = GetSelectedFile();
      if (selectedFile == null)
        return;

      var window = new AddCustomFieldsWindow(selectedFile) { Owner = Window.GetWindow(this) };
      if (window.ShowDialog() != true)
        return;

      BcfFile file = GetSelectedFile();
      if (file != null)
      {
        file.HasBeenSaved = false;
        file.HasCustomFields = file.ReportLevelCustomFields?.Count > 0;
        file.CustomFieldsVisible = true;
        try
        {
          CustomFieldsXmlStore.SaveCanonical(
            file,
            file.ReportLevelCustomFields,
            file.DocumentSettings);
        }
        catch
        {
        }
      }

      SyncCustomFieldsPanel();
    }

    private void CustomFieldsBlock_FieldsChanged(object sender, EventArgs e)
    {
      BcfFile file = GetSelectedFile();
      if (file == null)
        return;
      file.HasBeenSaved = false;
      try
      {
        CustomFieldsXmlStore.SaveCanonical(
          file,
          file.ReportLevelCustomFields,
          file.DocumentSettings);
      }
      catch
      {
      }

      UpdateAddCustomFieldsButtonVisibility(file);
    }

    private void SyncCustomFieldsPanel()
    {
      BcfFile file = GetSelectedFile();

      if (CustomFieldsBlock != null)
      {
        CustomFieldsBlock.BcfFile = file;
        CustomFieldsBlock.Refresh();
      }

      UpdateAddCustomFieldsButtonVisibility(file);
    }

    private void UpdateAddCustomFieldsButtonVisibility(BcfFile file)
    {
      if (AddCustomFieldsBtn == null)
        return;

      if (file == null)
      {
        AddCustomFieldsBtn.Visibility = Visibility.Collapsed;
        return;
      }

      bool canAddMore = CustomFieldsPicker.BuildItems(file).Any(i => !i.IsSelected);
      AddCustomFieldsBtn.Visibility = canAddMore ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ColumnsBtn_Click(object sender, RoutedEventArgs e)
    {
      var window = new ReportTableColumnsWindow(_columns, CollectAuthorCandidates())
      {
        Owner = Window.GetWindow(this)
      };
      if (window.ShowDialog() != true)
        return;

      _columns = window.ResultColumns ?? ReportTableSettings.LoadColumns();
      _groups = window.ResultGroups ?? ReportTableUserGroups.Load();
      PersistCurrentLayout();
      RebuildColumns();
    }

    private IEnumerable<string> CollectAuthorCandidates()
    {
      var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      BcfFile file = GetSelectedFile();
      if (file?.Issues == null)
        return set;

      foreach (Markup issue in file.Issues)
      {
        if (!string.IsNullOrWhiteSpace(issue?.Topic?.CreationAuthor))
          set.Add(issue.Topic.CreationAuthor.Trim());
        if (issue?.Comment == null)
          continue;
        foreach (Comment comment in issue.Comment)
        {
          if (!string.IsNullOrWhiteSpace(comment?.Author))
            set.Add(comment.Author.Trim());
        }
      }

      return set;
    }

    private void OnTableCommentsChanged(object sender, RoutedEventArgs e)
    {
      BcfFile file = GetSelectedFile();
      if (file != null)
        file.HasBeenSaved = false;

      ReportTableRow row = null;
      if (e.OriginalSource is TableCommentCell commentCell)
        row = commentCell.DataContext as ReportTableRow;
      else if (e.OriginalSource is TableCommentsSnapshotCell snapshotCell)
        row = snapshotCell.DataContext as ReportTableRow;

      if (row != null)
      {
        ReportTableBuilder.SyncRowTexts(row);
        ReportTableBuilder.SyncRowSnapshots(row);
        _columnFilter.RefreshView();
      }

      InvalidateSnapshotRowHeights();
    }

    private void ImportExcelBtn_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        if (_container == null)
          return;

        if (_container.BcfFiles == null || _container.BcfFiles.Count == 0)
          _container.NewFile();

        BcfFile file = GetSelectedFile();
        if (file == null)
        {
          MessageBox.Show(Loc.ExcelImportNoReport, Loc.Warning, MessageBoxButton.OK, MessageBoxImage.Warning);
          return;
        }

        var dialog = new OpenFileDialog
        {
          Filter = Loc.ExcelImportFilter,
          CheckFileExists = true,
          Multiselect = false
        };
        if (dialog.ShowDialog() != true)
          return;

        var window = new ExcelImportWindow(dialog.FileName, file, _columns)
        {
          Owner = Window.GetWindow(this)
        };
        if (window.ShowDialog() == true)
        {
          _container.UpdateDropdowns();
          RefreshRows();
        }
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private enum ExportFormat
    {
      Excel,
      Html,
      Pdf
    }

    private void ExportExcelBtn_Click(object sender, RoutedEventArgs e)
    {
      Export(ExportFormat.Excel);
    }

    private async void ExportGoogleSheetsBtn_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        BcfFile file = GetSelectedFile();
        if (file == null || _rows.Count == 0)
        {
          MessageBox.Show(
            Loc.TableExportEmpty,
            Loc.Warning,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
          return;
        }

        if (!file.IsFromServer || file.ServerBcfFileId == null)
        {
          MessageBox.Show(
            Loc.GoogleSheetsExportNeedServer,
            Loc.Warning,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
          return;
        }

        BcfServerSettings settings = BcfServerSettingsStore.Load();
        using var client = new BcfServerClient(settings.BaseUrl);
        await client.LoginAsync(settings.Login, settings.Password).ConfigureAwait(true);

        BcfServerClient.GoogleSheetsLink link =
          await client.GetGoogleSheetsLinkAsync(file.ServerBcfFileId.Value).ConfigureAwait(true);
        if (link == null || !link.CanManage)
        {
          MessageBox.Show(
            Loc.GoogleSheetsExportNeedManage,
            Loc.Warning,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
          return;
        }

        string serviceAccountEmail = null;
        if (Guid.TryParse(settings.ProjectId, out Guid projectId))
        {
          try
          {
            BcfServerClient.GoogleSheetsSettings gsSettings =
              await client.GetGoogleSheetsSettingsAsync(projectId).ConfigureAwait(true);
            serviceAccountEmail = gsSettings?.ClientEmail;
          }
          catch
          {
            // Подсказка без email всё равно покажется
          }
        }

        var dialog = new GoogleSheetsExportWindow { Owner = Window.GetWindow(this) };
        dialog.Configure(
          link.IsLinked ? link.SpreadsheetId : null,
          link.IsLinked ? link.SheetName : null,
          serviceAccountEmail);
        if (dialog.ShowDialog() != true)
          return;

        SyncAllRowTexts();
        // GUID в Sheets всегда пишем скрытой колонкой в конце; из видимых колонок убираем.
        List<ReportTableColumnConfig> visible = GetVisibleColumns()
          .Where(c => c.Kind != ReportTableColumnKind.Guid)
          .ToList();
        var context = new ReportExportContext(
          file.Filename,
          file.DocumentSettings,
          file.ReportLevelCustomFields,
          _groups);

        var headers = new List<string>();
        var kinds = new List<string>();
        if (context.ShowRowNumbers)
        {
          headers.Add(ReportTableCellText.RowNumberHeader);
          kinds.Add(ReportTableCellText.RowNumberSyncKind);
        }

        foreach (ReportTableColumnConfig config in visible)
        {
          headers.Add(config.EffectiveHeader);
          // Исходный Kind (Snapshot / TitleAndSnapshot) — сервер сам нормализует для sync.
          kinds.Add(config.Kind.ToString());
        }

        headers.Add(new ReportTableColumnConfig
        {
          Kind = ReportTableColumnKind.Guid,
          Visible = true
        }.EffectiveHeader);
        kinds.Add(ReportTableColumnKind.Guid.ToString());

        var rows = new List<List<string>>();
        foreach (ReportTableRow row in _columnFilter.GetVisibleRows())
        {
          var cells = new List<string>();
          if (context.ShowRowNumbers)
            cells.Add(row.RowNumber.ToString(CultureInfo.InvariantCulture));

          foreach (ReportTableColumnConfig config in visible)
          {
            cells.Add(ReportTableCellText.Format(
              row, config, _groups, context.IncludeTimeInDates));
          }

          cells.Add(row.GetText(ReportTableColumnKind.Guid) ?? string.Empty);
          rows.Add(cells);
        }

        var blocks = new List<BcfServerClient.GoogleSheetsExportProtocolBlock>();
        foreach (ReportDocumentBlock block in context.Blocks)
        {
          blocks.Add(new BcfServerClient.GoogleSheetsExportProtocolBlock
          {
            Heading = block.Heading,
            Fields = block.Fields
              .Select(f => new BcfServerClient.GoogleSheetsExportProtocolField
              {
                Label = f.Label,
                Value = f.Value
              })
              .ToList()
          });
        }

        var request = new BcfServerClient.GoogleSheetsExportRequest
        {
          SpreadsheetId = dialog.SpreadsheetId,
          SheetName = dialog.SheetName,
          Headers = headers,
          ColumnKinds = kinds,
          Rows = rows,
          Title = context.Title,
          Subtitle = context.Subtitle,
          Blocks = blocks
        };

        BcfServerClient.GoogleSheetsExportResult result =
          await client.ExportGoogleSheetsAsync(file.ServerBcfFileId.Value, request).ConfigureAwait(true);

        string message = Loc.Format("GoogleSheetsExportOk", result.SpreadsheetUrl ?? result.SpreadsheetId);
        if (!string.IsNullOrWhiteSpace(result.Warning))
          message += "\n\n" + result.Warning;

        MessageBox.Show(
          message,
          Loc.GoogleSheetsExportTitle,
          MessageBoxButton.OK,
          string.IsNullOrWhiteSpace(result.Warning) ? MessageBoxImage.Information : MessageBoxImage.Warning);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void ExportHtmlBtn_Click(object sender, RoutedEventArgs e)
    {
      Export(ExportFormat.Html);
    }

    private void ExportPdfBtn_Click(object sender, RoutedEventArgs e)
    {
      Export(ExportFormat.Pdf);
    }

    private void Export(ExportFormat format)
    {
      try
      {
        BcfFile file = GetSelectedFile();
        if (file == null || _rows.Count == 0)
        {
          MessageBox.Show(
            Loc.TableExportEmpty,
            Loc.Warning,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
          return;
        }

        SyncAllRowTexts();

        string filter;
        string ext;
        switch (format)
        {
          case ExportFormat.Excel:
            filter = Loc.TableExportExcelFilter;
            ext = ".xlsx";
            break;
          case ExportFormat.Pdf:
            filter = Loc.TableExportPdfFilter;
            ext = ".pdf";
            break;
          default:
            filter = Loc.TableExportHtmlFilter;
            ext = ".html";
            break;
        }

        var dialog = new SaveFileDialog
        {
          Filter = filter,
          FileName = SanitizeFileName(file.Filename) + ext,
          AddExtension = true,
          DefaultExt = ext
        };

        if (!string.IsNullOrWhiteSpace(file.Fullname))
        {
          string folder = Path.GetDirectoryName(file.Fullname);
          if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            dialog.InitialDirectory = folder;
        }

        if (dialog.ShowDialog() != true)
          return;

        List<ReportTableColumnConfig> visible = GetVisibleColumns();
        var context = new ReportExportContext(
          file.Filename,
          file.DocumentSettings,
          file.ReportLevelCustomFields,
          _groups)
        {
          SnapshotMaxHeight = SnapshotMaxHeight
        };

        List<ReportTableRow> exportRows = _columnFilter.GetVisibleRows();
        switch (format)
        {
          case ExportFormat.Excel:
            ReportTableExporter.ExportExcel(
              dialog.FileName, exportRows, visible, file.Filename, _groups, context);
            break;
          case ExportFormat.Pdf:
            ReportTableExporter.ExportPdf(
              dialog.FileName, exportRows, visible, file.Filename, _groups, context);
            break;
          default:
            ReportTableExporter.ExportHtml(
              dialog.FileName, exportRows, visible, file.Filename, _groups, context);
            break;
        }
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private List<ReportTableColumnConfig> GetVisibleColumns()
    {
      return (_columns ?? ReportTableSettings.LoadColumns())
        .Where(c => c.Visible)
        .OrderBy(c => c.Order)
        .ToList();
    }

    private void RebuildColumns()
    {
      IssuesGrid.Columns.Clear();
      _headerChrome.Clear();

      var rowNumberCol = new DataGridTextColumn
      {
        Header = CreateColumnHeader("#", ReportTableColumnKind.Index, HorizontalAlignment.Center),
        Binding = new Binding(nameof(ReportTableRow.RowNumber)),
        Width = new DataGridLength(72),
        IsReadOnly = true,
        CanUserSort = false,
        CanUserReorder = false,
        ElementStyle = CreateCellTextStyle(TextAlignment.Center, HorizontalAlignment.Center),
        HeaderStyle = CreateHeaderStyle(TextAlignment.Center, HorizontalAlignment.Center)
      };
      IssuesGrid.Columns.Add(rowNumberCol);

      foreach (ReportTableColumnConfig config in GetVisibleColumns())
      {
        switch (config.Kind)
        {
          case ReportTableColumnKind.Snapshot:
            IssuesGrid.Columns.Add(CreateSnapshotColumn(config));
            break;
          case ReportTableColumnKind.DescriptionAndSnapshot:
            IssuesGrid.Columns.Add(CreateDescriptionSnapshotColumn(config));
            break;
          case ReportTableColumnKind.TopicStatus:
            IssuesGrid.Columns.Add(CreateTemplateColumn(config, "TopicStatusCellTemplate", 120));
            break;
          case ReportTableColumnKind.TopicType:
            IssuesGrid.Columns.Add(CreateTemplateColumn(config, "TopicTypeCellTemplate", 110));
            break;
          case ReportTableColumnKind.Priority:
            IssuesGrid.Columns.Add(CreateTemplateColumn(config, "PriorityCellTemplate", 100));
            break;
          case ReportTableColumnKind.AssignedTo:
            IssuesGrid.Columns.Add(CreateTemplateColumn(config, "AssignedToCellTemplate", 120));
            break;
          case ReportTableColumnKind.Labels:
            IssuesGrid.Columns.Add(CreateTemplateColumn(config, "LabelsCellTemplate", 110));
            break;
          case ReportTableColumnKind.DueDate:
            IssuesGrid.Columns.Add(CreateTemplateColumn(config, "DueDateCellTemplate", 150));
            break;
          case ReportTableColumnKind.Title:
            IssuesGrid.Columns.Add(CreateEditableTextColumn(config, "Issue.Topic.Title", star: 1.4));
            break;
          case ReportTableColumnKind.Description:
            IssuesGrid.Columns.Add(CreateEditableTextColumn(config, "Issue.Topic.Description", star: 1.6));
            break;
          case ReportTableColumnKind.TitleAndSnapshot:
            IssuesGrid.Columns.Add(CreateTitleSnapshotColumn(config));
            break;
          case ReportTableColumnKind.Stage:
            IssuesGrid.Columns.Add(CreateEditableTextColumn(config, "Issue.Topic.Stage", star: 1));
            break;
          case ReportTableColumnKind.Comments:
            IssuesGrid.Columns.Add(CreateCommentsColumn(config));
            break;
          case ReportTableColumnKind.CommentsAndSnapshot:
            IssuesGrid.Columns.Add(CreateCommentsSnapshotColumn(config));
            break;
          case ReportTableColumnKind.Links:
            IssuesGrid.Columns.Add(CreateTemplateColumn(config, "LinksCellTemplate", 140));
            break;
          default:
            IssuesGrid.Columns.Add(CreateReadOnlyValuesColumn(config));
            break;
        }
      }

      UpdateColumnHeaderStates();
      TrackFlexibleColumns();
    }

    private readonly HashSet<DataGridColumn> _flexibleColumns = new HashSet<DataGridColumn>();

    private void TrackFlexibleColumns()
    {
      _flexibleColumns.Clear();
      if (IssuesGrid?.Columns == null)
        return;
      foreach (DataGridColumn column in IssuesGrid.Columns)
      {
        if (column.Width.IsStar)
          _flexibleColumns.Add(column);
      }
    }

    /// <summary>
    /// Если после ручного ресайза колонки были переведены в пиксели, а окно расширили
    /// (например, развернули на весь экран), возвращаем гибкие колонки в Star
    /// с сохранением пропорций пользователя — чтобы справа не оставалось пустое место.
    /// </summary>
    private void RestoreStarColumnsIfUnderfilled(double availableWidth)
    {
      if (IssuesGrid?.Columns == null || IssuesGrid.Columns.Count == 0 || _flexibleColumns.Count == 0)
        return;
      if (HasStarColumns())
        return;
      if (availableWidth <= 0)
        return;

      double totalWidth = 0;
      foreach (DataGridColumn column in IssuesGrid.Columns)
      {
        if (column.Visibility != Visibility.Visible)
          continue;
        double w = column.ActualWidth > 0 ? column.ActualWidth : column.Width.DisplayValue;
        totalWidth += w;
      }

      // Если столбцы уже шире окна (пользователь включил горизонтальный скролл) — не сжимаем.
      if (totalWidth >= availableWidth - 24)
        return;

      foreach (DataGridColumn column in IssuesGrid.Columns)
      {
        if (!_flexibleColumns.Contains(column))
          continue;
        double weight = column.ActualWidth > 0 ? column.ActualWidth : column.Width.DisplayValue;
        if (weight <= 0)
          weight = column.MinWidth > 0 ? column.MinWidth : 80;
        column.Width = new DataGridLength(weight, DataGridLengthUnitType.Star);
      }
    }

    private void IssuesGrid_PreviewMouseLeftButtonDownColumnResize(object sender, MouseButtonEventArgs e)
    {
      if (!IsColumnHeaderResizeGripper(e.OriginalSource as DependencyObject))
        return;

      // До начала drag у gripper'а переводим Star → Pixel, чтобы соседние колонки не «прыгали».
      if (HasStarColumns())
        FreezeStarColumnWidths();

      _columnResizeInProgress = true;
    }

    private void IssuesGrid_PreviewMouseLeftButtonUpColumnResize(object sender, MouseButtonEventArgs e) =>
      EndColumnResizeGuard();

    private void IssuesGrid_LostMouseCaptureColumnResize(object sender, MouseEventArgs e) =>
      EndColumnResizeGuard();

    private void EndColumnResizeGuard()
    {
      if (!_columnResizeInProgress)
        return;
      _columnResizeInProgress = false;
      // Один пересчёт позиции «+ замечание» после отпускания, не на каждый DragDelta.
      ScheduleTableAddIssueLayout();
    }

    private static bool IsColumnHeaderResizeGripper(DependencyObject source)
    {
      for (DependencyObject current = source; current != null; current = GetParentObject(current))
      {
        if (current is Thumb thumb)
        {
          // Стандартный шаблон DataGridColumnHeader: PART_*HeaderGripper.
          string name = thumb.Name ?? string.Empty;
          if (name.IndexOf("Gripper", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
          return FindVisualAncestor<DataGridColumnHeader>(thumb) != null;
        }

        if (current is DataGrid or DataGridColumnHeader)
          break;
      }

      return false;
    }

    private static T FindVisualAncestor<T>(DependencyObject child) where T : DependencyObject
    {
      for (DependencyObject current = child; current != null; current = GetParentObject(current))
      {
        if (current is T match)
          return match;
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

    private void TryFreezeStarColumnWidths()
    {
      _freezeWidthsScheduled = false;
      if (FreezeStarColumnWidths())
        return;

      // ActualWidth ещё 0 (панель скрыта / нет layout) — несколько попыток, без вечного цикла.
      if (_freezeWidthsRetries >= 8 || _freezeWidthsScheduled)
        return;
      _freezeWidthsRetries++;
      _freezeWidthsScheduled = true;
      Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(TryFreezeStarColumnWidths));
    }

    private bool HasStarColumns()
    {
      if (IssuesGrid?.Columns == null)
        return false;
      foreach (DataGridColumn column in IssuesGrid.Columns)
      {
        if (column.Width.IsStar)
          return true;
      }
      return false;
    }

    /// <returns>false, если колонки ещё не измерены и нужно повторить позже.</returns>
    private bool FreezeStarColumnWidths()
    {
      if (IssuesGrid?.Columns == null || IssuesGrid.Columns.Count == 0)
        return true;
      if (!HasStarColumns())
        return true;

      int count = IssuesGrid.Columns.Count;
      var snapshot = new double[count];
      bool anyMeasured = false;
      for (int i = 0; i < count; i++)
      {
        snapshot[i] = IssuesGrid.Columns[i].ActualWidth;
        if (snapshot[i] > 0)
          anyMeasured = true;
      }

      if (!anyMeasured)
        return false;

      // Сначала снимок всех ActualWidth — иначе по мере перевода Star→Pixel соседние меняются.
      for (int i = 0; i < count; i++)
      {
        DataGridColumn column = IssuesGrid.Columns[i];
        if (!column.Width.IsStar)
          continue;

        double width = snapshot[i];
        if (width <= 0)
          width = column.MinWidth > 0 ? column.MinWidth : 80;
        column.Width = new DataGridLength(Math.Max(column.MinWidth, width));
      }

      return true;
    }

    private DataGridTextColumn CreateEditableTextColumn(
      ReportTableColumnConfig config,
      string bindingPath,
      double star)
    {
      return new DataGridTextColumn
      {
        Header = CreateColumnHeader(config.EffectiveHeader, config.Kind, config.ToHorizontalAlignment()),
        Binding = new Binding(bindingPath)
        {
          Mode = BindingMode.TwoWay,
          UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
          FallbackValue = string.Empty,
          TargetNullValue = string.Empty
        },
        Width = new DataGridLength(star, DataGridLengthUnitType.Star),
        MinWidth = 80,
        IsReadOnly = false,
        CanUserSort = false,
        ElementStyle = CreateCellTextStyle(config.ToTextAlignment(), config.ToHorizontalAlignment()),
        HeaderStyle = CreateHeaderStyle(config.ToTextAlignment(), config.ToHorizontalAlignment())
      };
    }

    private DataGridTextColumn CreateReadOnlyValuesColumn(ReportTableColumnConfig config)
    {
      bool readOnly = ReadOnlyKinds.Contains(config.Kind);
      return new DataGridTextColumn
      {
        Header = CreateColumnHeader(config.EffectiveHeader, config.Kind, config.ToHorizontalAlignment()),
        Binding = new Binding($"Values[{config.Kind}]")
        {
          Mode = BindingMode.OneWay,
          FallbackValue = string.Empty
        },
        Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        MinWidth = 80,
        IsReadOnly = readOnly,
        CanUserSort = false,
        ElementStyle = CreateCellTextStyle(config.ToTextAlignment(), config.ToHorizontalAlignment()),
        HeaderStyle = CreateHeaderStyle(config.ToTextAlignment(), config.ToHorizontalAlignment())
      };
    }

    private DataGridTemplateColumn CreateTemplateColumn(
      ReportTableColumnConfig config,
      string templateKey,
      double minWidth)
    {
      return new DataGridTemplateColumn
      {
        Header = CreateColumnHeader(config.EffectiveHeader, config.Kind, config.ToHorizontalAlignment()),
        Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        MinWidth = minWidth,
        IsReadOnly = false,
        CanUserSort = false,
        HeaderStyle = CreateHeaderStyle(config.ToTextAlignment(), config.ToHorizontalAlignment()),
        CellTemplate = TryFindResource(templateKey) as DataTemplate
      };
    }

    private Style CreateCellTextStyle(TextAlignment textAlign, HorizontalAlignment horizontal)
    {
      var style = new Style(typeof(TextBlock), TryFindResource("SpReportTableCellText") as Style);
      style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, textAlign));
      style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, horizontal));
      return style;
    }

    private Style CreateHeaderStyle(TextAlignment textAlign, HorizontalAlignment horizontal)
    {
      var baseHeader = TryFindResource("SpReportDataGridColumnHeader") as Style;
      var style = new Style(typeof(DataGridColumnHeader), baseHeader);
      style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
      return style;
    }

    private DataGridTemplateColumn CreateCommentsColumn(ReportTableColumnConfig config)
    {
      var factory = new FrameworkElementFactory(typeof(TableCommentCell));
      factory.SetValue(TableCommentCell.ColumnConfigProperty, config);
      factory.SetValue(TableCommentCell.GroupsProperty, _groups);

      return new DataGridTemplateColumn
      {
        Header = CreateColumnHeader(config.EffectiveHeader, config.Kind, config.ToHorizontalAlignment()),
        Width = new DataGridLength(1.4, DataGridLengthUnitType.Star),
        MinWidth = 160,
        IsReadOnly = false,
        CanUserSort = false,
        HeaderStyle = CreateHeaderStyle(config.ToTextAlignment(), config.ToHorizontalAlignment()),
        CellTemplate = new DataTemplate { VisualTree = factory }
      };
    }

    private DataGridTemplateColumn CreateCommentsSnapshotColumn(ReportTableColumnConfig config)
    {
      var factory = new FrameworkElementFactory(typeof(TableCommentsSnapshotCell));
      factory.SetValue(TableCommentsSnapshotCell.ColumnConfigProperty, config);
      factory.SetValue(TableCommentsSnapshotCell.GroupsProperty, _groups);
      factory.SetBinding(
        TableCommentsSnapshotCell.SnapshotMaxHeightProperty,
        new Binding(nameof(SnapshotMaxHeight))
        {
          Source = this,
          Mode = BindingMode.OneWay
        });

      return new DataGridTemplateColumn
      {
        Header = CreateColumnHeader(config.EffectiveHeader, config.Kind, config.ToHorizontalAlignment()),
        Width = new DataGridLength(1.8, DataGridLengthUnitType.Star),
        MinWidth = 180,
        IsReadOnly = false,
        CanUserSort = false,
        HeaderStyle = CreateHeaderStyle(config.ToTextAlignment(), config.ToHorizontalAlignment()),
        CellTemplate = new DataTemplate { VisualTree = factory }
      };
    }

    private DataGridTemplateColumn CreateSnapshotColumn(ReportTableColumnConfig config)
    {
      return new DataGridTemplateColumn
      {
        Header = CreateColumnHeader(config.EffectiveHeader, config.Kind, config.ToHorizontalAlignment()),
        Width = new DataGridLength(170),
        MinWidth = 120,
        IsReadOnly = true,
        CanUserSort = false,
        HeaderStyle = CreateHeaderStyle(config.ToTextAlignment(), config.ToHorizontalAlignment()),
        CellTemplate = TryFindResource("SnapshotOnlyCellTemplate") as DataTemplate
      };
    }

    private DataGridTemplateColumn CreateDescriptionSnapshotColumn(ReportTableColumnConfig config)
    {
      return new DataGridTemplateColumn
      {
        Header = CreateColumnHeader(config.EffectiveHeader, config.Kind, config.ToHorizontalAlignment()),
        Width = new DataGridLength(2, DataGridLengthUnitType.Star),
        MinWidth = 160,
        IsReadOnly = false,
        CanUserSort = false,
        HeaderStyle = CreateHeaderStyle(config.ToTextAlignment(), config.ToHorizontalAlignment()),
        CellTemplate = TryFindResource("DescriptionSnapshotCellTemplate") as DataTemplate
      };
    }

    private DataGridTemplateColumn CreateTitleSnapshotColumn(ReportTableColumnConfig config)
    {
      return new DataGridTemplateColumn
      {
        Header = CreateColumnHeader(config.EffectiveHeader, config.Kind, config.ToHorizontalAlignment()),
        Width = new DataGridLength(1.4, DataGridLengthUnitType.Star),
        MinWidth = 140,
        IsReadOnly = false,
        CanUserSort = false,
        HeaderStyle = CreateHeaderStyle(config.ToTextAlignment(), config.ToHorizontalAlignment()),
        CellTemplate = TryFindResource("TitleSnapshotCellTemplate") as DataTemplate
      };
    }

    private FrameworkElement CreateColumnHeader(
      string title,
      ReportTableColumnKind kind,
      HorizontalAlignment titleAlign)
    {
      var root = new DockPanel { LastChildFill = true, Margin = new Thickness(4, 0, 2, 0) };

      var buttons = new StackPanel
      {
        Orientation = Orientation.Horizontal,
        VerticalAlignment = VerticalAlignment.Center
      };
      DockPanel.SetDock(buttons, Dock.Right);

      var filterBtn = new Button
      {
        Style = TryFindResource("ReportColumnFilterIconButtonStyle") as Style,
        ToolTip = Loc.TableColumnFilterTip,
        Tag = kind
      };
      filterBtn.Click += ColumnFilterButton_Click;

      var sortBtn = new Button
      {
        Style = TryFindResource("ReportColumnSortIconButtonStyle") as Style,
        ToolTip = Loc.TableColumnSortTip,
        Tag = kind,
        Content = ReportTableHeaderGlyphs.SortNeutral,
        FontFamily = new FontFamily(ReportTableHeaderGlyphs.FontFamily)
      };
      sortBtn.Click += ColumnSortButton_Click;

      buttons.Children.Add(filterBtn);
      buttons.Children.Add(sortBtn);

      var titleBlock = new TextBlock
      {
        Text = title ?? string.Empty,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = titleAlign,
        TextAlignment = titleAlign == HorizontalAlignment.Center
          ? TextAlignment.Center
          : titleAlign == HorizontalAlignment.Right
            ? TextAlignment.Right
            : TextAlignment.Left,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        Margin = new Thickness(0, 0, 2, 0),
        Cursor = Cursors.Hand,
        Tag = kind
      };
      titleBlock.MouseLeftButtonUp += ColumnHeaderTitle_MouseLeftButtonUp;

      root.Children.Add(buttons);
      root.Children.Add(titleBlock);

      _headerChrome[kind] = new ColumnHeaderChrome
      {
        Kind = kind,
        FilterButton = filterBtn,
        SortButton = sortBtn
      };

      return root;
    }

    private void UpdateColumnHeaderStates()
    {
      foreach (ColumnHeaderChrome chrome in _headerChrome.Values)
      {
        // Активный — локальный Foreground; иначе ClearValue, чтобы работал hover из Style.
        if (_columnFilter.IsColumnFilterActive(chrome.Kind))
          chrome.FilterButton.Foreground = ReportTableHeaderGlyphs.ActiveBrush;
        else
          chrome.FilterButton.ClearValue(Control.ForegroundProperty);

        if (_columnFilter.IsColumnSortActive(chrome.Kind, out ListSortDirection direction))
        {
          chrome.SortButton.Content = ReportTableHeaderGlyphs.GetSortGlyph(direction);
          chrome.SortButton.Foreground = ReportTableHeaderGlyphs.ActiveBrush;
        }
        else
        {
          chrome.SortButton.Content = ReportTableHeaderGlyphs.SortNeutral;
          chrome.SortButton.ClearValue(Control.ForegroundProperty);
        }
      }
    }

    private void ColumnFilterButton_Click(object sender, RoutedEventArgs e)
    {
      if (sender is not Button button || button.Tag is not ReportTableColumnKind kind)
        return;

      ReportTableColumnFilterPopupHelper.ScheduleOpen(ColumnFilterPopup, () =>
      {
        OpenColumnFilter(kind, button);
      });
    }

    private void ColumnSortButton_Click(object sender, RoutedEventArgs e)
    {
      if (sender is not Button button || button.Tag is not ReportTableColumnKind kind)
        return;
      CommitPendingGridEdits();
      _columnFilter.ToggleColumnSort(kind);
    }

    private void ColumnHeaderTitle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
      if (sender is not FrameworkElement element || element.Tag is not ReportTableColumnKind kind)
        return;
      CommitPendingGridEdits();
      _columnFilter.ToggleColumnSort(kind);
      e.Handled = true;
    }

    private void OpenColumnFilter(ReportTableColumnKind kind, UIElement placementTarget)
    {
      _columnFilter.SetGroups(_groups);
      _columnFilter.PrepareColumnFilter(kind);
      ColumnFilterPopup.DataContext = _columnFilter;
      ColumnFilterOptionsList.ItemsSource = _columnFilter.CurrentFilterOptionsView;
      ColumnFilterPopup.PlacementTarget = placementTarget;
      ColumnFilterPopup.IsOpen = true;

      try
      {
        ColumnFilterSearchBox?.Focus();
        Dispatcher.BeginInvoke(new Action(() =>
          ReportTableColumnFilterPopupHelper.AlignSearchWatermark(ColumnFilterSearchBox)));
      }
      catch
      {
      }
    }

    private void ColumnFilterSearchBox_Loaded(object sender, RoutedEventArgs e) =>
      ReportTableColumnFilterPopupHelper.AlignSearchWatermark(ColumnFilterSearchBox);

    private void ColumnFilterSearchBox_SizeChanged(object sender, SizeChangedEventArgs e) =>
      ReportTableColumnFilterPopupHelper.AlignSearchWatermark(ColumnFilterSearchBox);

    private void SelectAllColumnFilter_Click(object sender, RoutedEventArgs e) =>
      _columnFilter.SelectAllVisibleOptions();

    private void ClearColumnFilterChecks_Click(object sender, RoutedEventArgs e) =>
      _columnFilter.ResetPopupCheckboxes();

    private void ApplyColumnFilter_Click(object sender, RoutedEventArgs e)
    {
      CommitPendingGridEdits();
      if (!_columnFilter.ApplyPreparedColumnFilter())
        return;
      ColumnFilterPopup.IsOpen = false;
    }

    private void IssuesGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
      if (e.EditAction != DataGridEditAction.Commit)
        return;

      if (e.EditingElement is TextBox textBox)
        textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

      // Background ниже Input: синхронизация текста после коммита ячейки без блокировки ввода.
      var row = e.Row?.Item as ReportTableRow;
      Dispatcher.BeginInvoke(
        DispatcherPriority.Background,
        new Action(() => MarkDirtyAndSync(row)));
    }

    private void TableCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (sender is not ComboBox combo)
        return;
      // Игнор инициализации биндинга при виртуализации строк.
      if (!combo.IsKeyboardFocusWithin && !combo.IsDropDownOpen)
        return;

      MarkDirtyAndSync(combo.DataContext as ReportTableRow);
    }

    private void TableAssignedTo_LostFocus(object sender, RoutedEventArgs e)
    {
      if (sender is not ComboBox combo)
        return;

      combo.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
      MarkDirtyAndSync(combo.DataContext as ReportTableRow);
    }

    private void TableDescription_LostFocus(object sender, RoutedEventArgs e)
    {
      if (sender is not TextBox textBox)
        return;

      textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
      MarkDirtyAndSync(textBox.DataContext as ReportTableRow);
    }

    private void TableTitle_LostFocus(object sender, RoutedEventArgs e)
    {
      if (sender is not TextBox textBox)
        return;

      textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
      MarkDirtyAndSync(textBox.DataContext as ReportTableRow);
    }

    private void TableLabelsCombo_Loaded(object sender, RoutedEventArgs e)
    {
      if (sender is not ComboBox combo)
        return;

      var row = combo.DataContext as ReportTableRow;
      Topic topic = row?.Issue?.Topic;
      if (topic == null)
        return;

      BcfIssueHelper.SyncLabelsFromTopic(topic);
      string selected = topic.SelectedLabels?.FirstOrDefault()
                       ?? topic.Labels?.FirstOrDefault();

      SuppressEvent.SetSuppress(combo, true);
      try
      {
        combo.SelectedItem = selected;
      }
      finally
      {
        SuppressEvent.SetSuppress(combo, false);
      }
    }

    private void TableLabelsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (sender is not ComboBox combo || SuppressEvent.GetSuppress(combo))
        return;

      var row = combo.DataContext as ReportTableRow;
      Topic topic = row?.Issue?.Topic;
      if (topic == null)
        return;

      if (topic.SelectedLabels == null)
        topic.SelectedLabels = new ObservableCollection<string>();

      topic.SelectedLabels.Clear();
      if (combo.SelectedItem is string label && !string.IsNullOrWhiteSpace(label))
        topic.SelectedLabels.Add(label);

      BcfIssueHelper.SyncLabelsToTopic(topic);
      MarkDirtyAndSync(row);
    }

    private void TableDueDate_Loaded(object sender, RoutedEventArgs e)
    {
      if (sender is not DatePicker picker)
        return;

      var row = picker.DataContext as ReportTableRow;
      Topic topic = row?.Issue?.Topic;
      if (topic == null)
        return;

      SuppressEvent.SetSuppress(picker, true);
      try
      {
        picker.SelectedDate = topic.DueDateSpecified ? topic.DueDate : (DateTime?)null;
      }
      finally
      {
        SuppressEvent.SetSuppress(picker, false);
      }
    }

    private void TableDueDate_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
    {
      if (sender is not DatePicker picker || SuppressEvent.GetSuppress(picker))
        return;

      var row = picker.DataContext as ReportTableRow;
      Topic topic = row?.Issue?.Topic;
      if (topic == null)
        return;

      BcfIssueHelper.ApplyDueDate(topic, picker.SelectedDate);
      MarkDirtyAndSync(row);
    }

    private void MarkDirtyAndSync(ReportTableRow row)
    {
      BcfFile file = GetSelectedFile();
      if (file != null)
        file.HasBeenSaved = false;

      ReportTableBuilder.SyncRowTexts(row);
      ApplyRowFill(row);
      _columnFilter.RefreshView();
    }

    private void SyncAllRowTexts()
    {
      foreach (ReportTableRow row in _rows)
      {
        ReportTableBuilder.SyncRowTexts(row);
        ReportTableBuilder.SyncRowSnapshots(row);
      }
      ApplyAllRowFills();
      _columnFilter.SetGroups(_groups);
      _columnFilter.RefreshView();
    }

    private void ApplyAllRowFills()
    {
      ReportRowColorBy colorBy = GetSelectedFile()?.DocumentSettings?.RowColorBy
                                ?? ReportRowColorBy.None;
      foreach (ReportTableRow row in _rows)
        ApplyRowFill(row, colorBy);
    }

    private void ApplyRowFill(ReportTableRow row, ReportRowColorBy? colorBy = null)
    {
      if (row == null)
        return;

      ReportRowColorBy by = colorBy
                           ?? GetSelectedFile()?.DocumentSettings?.RowColorBy
                           ?? ReportRowColorBy.None;
      row.RowFillBrush = ReportRowConditionalFormat.TryGetFillBrush(row, by);
    }

    /// <summary>
    /// Двойной клик по приложенной картинке (viewpoint без камеры) — открыть изображение.
    /// Снимки с камерой обрабатывает Command (OpenAssociatedView / OpenSnapshot).
    /// </summary>
    private void SnapshotThumb_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      try
      {
        if (e.ClickCount < 2)
          return;

        if (!(sender is FrameworkElement element))
          return;

        ViewPoint view = element is ICommandSource cmdSource
          ? cmdSource.CommandParameter as ViewPoint
          : null;
        if (view == null)
          view = element.DataContext as ViewPoint;

        if (view == null || view.HasCamera || !view.HasSnapshot)
          return;

        IInputElement target = this;
        if (Commands.OpenSnapshot.CanExecute(view, target))
          Commands.OpenSnapshot.Execute(view, target);

        e.Handled = true;
      }
      catch (Exception ex)
      {
        e.Handled = true;
        ExceptionUi.Show(ex);
      }
    }

    /// <summary>
    /// Добавляет снимок/вид к замечанию: Revit — диалог вида, Win — выбор изображения.
    /// </summary>
    private void AddSnapshot_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        var row = (sender as FrameworkElement)?.DataContext as ReportTableRow;
        if (row?.Issue == null)
          return;

        Window owner = Window.GetWindow(this);
        IInputElement target = owner ?? (IInputElement)this;
        if (Commands.AddView.CanExecute(row.Issue, target))
          Commands.AddView.Execute(row.Issue, target);

        BcfFile file = GetSelectedFile();
        if (file != null)
          file.HasBeenSaved = false;

        RefreshRows();
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    /// <summary>Замечание, которому принадлежит вид — у ViewPoint нет обратной ссылки.</summary>
    private Markup FindIssueForViewpoint(ViewPoint view)
    {
      if (view == null)
        return null;

      foreach (ReportTableRow row in _rows)
      {
        if (row?.Issue?.Viewpoints == null)
          continue;
        if (row.Issue.Viewpoints.Contains(view))
          return row.Issue;
      }

      return null;
    }

    private void ExecuteViewCommand(System.Windows.Input.RoutedCommand command, object sender)
    {
      var view = (sender as FrameworkElement)?.DataContext as ViewPoint;
      Markup issue = FindIssueForViewpoint(view);
      if (view == null || issue == null)
        return;

      // Цель — сама таблица (не Window): CommandBinding DeleteViews/EditView висит на
      // BcfierPanel выше по дереву. С Window команда не находится → CanExecute=false,
      // удаление снимка молча ничего не делает.
      IInputElement target = this;
      var parameter = new object[] { view, issue };
      if (!command.CanExecute(parameter, target))
        return;

      command.Execute(parameter, target);

      BcfFile file = GetSelectedFile();
      if (file != null)
        file.HasBeenSaved = false;

      RefreshRows();
    }

    private void EditViewMenuItem_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        ExecuteViewCommand(Commands.EditView, sender);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void AnnotateViewMenuItem_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        var view = (sender as FrameworkElement)?.DataContext as ViewPoint;
        if (view == null || string.IsNullOrWhiteSpace(view.SnapshotPath) || !File.Exists(view.SnapshotPath))
        {
          MessageBox.Show(Loc.Get("InvalidSnapshot"), Loc.Error, MessageBoxButton.OK, MessageBoxImage.Error);
          return;
        }

        string snapshotPath = view.SnapshotPath;
        string customEditor = UserSettings.Get("editSnap");
        if (!string.IsNullOrEmpty(customEditor) && File.Exists(customEditor))
        {
          var paint = new Process
          {
            StartInfo = new ProcessStartInfo(customEditor, "\"" + snapshotPath + "\"")
            {
              UseShellExecute = true
            }
          };
          paint.Start();
          try { paint.WaitForExit(); }
          catch { /* часть редакторов не даёт WaitForExit */ }
          ImagingUtils.WaitForExternalEditor(snapshotPath);
        }
        else
        {
          var source = ImagingUtils.ImageSourceFromPath(snapshotPath) as BitmapSource;
          if (source == null
              || !SnapshotAnnotator.Instance.TryAnnotate(source, out BitmapSource annotated)
              || annotated == null)
          {
            return;
          }

          ImagingUtils.SaveImageSource(annotated, snapshotPath);
        }

        // Сбросить привязку превью: путь тот же, без notify конвертер не перечитает файл.
        view.SnapshotPath = null;
        view.SnapshotPath = snapshotPath;

        BcfFile file = GetSelectedFile();
        if (file != null)
          file.HasBeenSaved = false;

        RefreshRows();
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private void DeleteViewMenuItem_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        ExecuteViewCommand(Commands.DeleteViews, sender);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    private static string SanitizeFileName(string name)
    {
      if (string.IsNullOrWhiteSpace(name))
        return "BCF";
      foreach (char c in System.IO.Path.GetInvalidFileNameChars())
        name = name.Replace(c, '_');
      return name;
    }

    /// <summary>
    /// Флаг подавления обработчика SelectionChanged/SelectedDateChanged при программной установке
    /// значения. Отдельное attached-свойство, а не Tag — Tag уже занят темой (watermark в DatePicker).
    /// </summary>
    private static class SuppressEvent
    {
      private static readonly DependencyProperty SuppressProperty = DependencyProperty.RegisterAttached(
        "Suppress", typeof(bool), typeof(SuppressEvent), new PropertyMetadata(false));

      public static void SetSuppress(DependencyObject obj, bool value) => obj.SetValue(SuppressProperty, value);

      public static bool GetSuppress(DependencyObject obj) => (bool)obj.GetValue(SuppressProperty);
    }
  }
}
