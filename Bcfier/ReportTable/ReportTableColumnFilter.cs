using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Bcfier.Localization;

namespace Bcfier.ReportTable
{
  /// <summary>Опция в попапе фильтра колонки.</summary>
  public sealed class ReportTableFilterOption : INotifyPropertyChanged
  {
    private bool _isSelected = true;

    public event PropertyChangedEventHandler PropertyChanged;

    public string Value { get; set; } = string.Empty;

    public bool IsSelected
    {
      get => _isSelected;
      set
      {
        if (_isSelected == value)
          return;
        _isSelected = value;
        OnPropertyChanged();
      }
    }

    private void OnPropertyChanged([CallerMemberName] string name = null)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
  }

  /// <summary>Глифы и цвета кнопок фильтра/сортировки в заголовках.</summary>
  public static class ReportTableHeaderGlyphs
  {
    public const string FontFamily = "Segoe Fluent Icons, Segoe MDL2 Assets";
    public const string Filter = "\uE71C";
    public const string SortAscending = "\uE70E";
    public const string SortDescending = "\uE70D";
    public const string SortNeutral = "\uE70D";

    public static readonly Brush NeutralBrush = CreateBrush(0x60, 0x72, 0x7F);
    public static readonly Brush ActiveBrush = CreateBrush(0xE6, 0x7E, 0x22);

    public static string GetSortGlyph(ListSortDirection? direction)
    {
      if (direction == ListSortDirection.Descending)
        return SortDescending;
      if (direction == ListSortDirection.Ascending)
        return SortAscending;
      return SortNeutral;
    }

    private static Brush CreateBrush(byte r, byte g, byte b)
    {
      var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
      brush.Freeze();
      return brush;
    }
  }

  /// <summary>Значения ячеек для фильтра/сортировки и подписи «(пусто)».</summary>
  public static class ReportTableColumnFilterHelper
  {
    public static string EmptyValueLabel => Loc.TableColumnFilterEmpty;

    public static string GetRawValue(
      ReportTableRow row,
      ReportTableColumnKind kind,
      IList<ReportTableUserGroup> groups = null)
    {
      if (row == null)
        return string.Empty;

      switch (kind)
      {
        case ReportTableColumnKind.Snapshot:
          return row.HasSnapshot ? "1" : string.Empty;
        case ReportTableColumnKind.Index:
          return row.RowNumber.ToString();
        default:
          string text = ReportTableCellText.Format(
            row,
            new ReportTableColumnConfig { Kind = kind, Visible = true },
            groups);
          return (text ?? string.Empty).Trim();
      }
    }

    public static string FormatFilterValue(string rawValue, ReportTableColumnKind kind)
    {
      if (kind == ReportTableColumnKind.Snapshot)
      {
        return string.IsNullOrEmpty(rawValue)
          ? EmptyValueLabel
          : Loc.TableColumnFilterHasSnapshot;
      }

      return string.IsNullOrWhiteSpace(rawValue) ? EmptyValueLabel : rawValue.Trim();
    }

    public static string NormalizeStoredValue(string displayValue, ReportTableColumnKind kind)
    {
      if (kind == ReportTableColumnKind.Snapshot)
      {
        if (string.Equals(displayValue, Loc.TableColumnFilterHasSnapshot, StringComparison.Ordinal))
          return "1";
        return string.Empty;
      }

      return string.Equals(displayValue, EmptyValueLabel, StringComparison.Ordinal)
        ? string.Empty
        : (displayValue ?? string.Empty).Trim();
    }
  }

  /// <summary>
  /// Фильтр и сортировка строк таблицы через <see cref="ListCollectionView"/> —
  /// тот же паттерн, что в IdsCheck / других плагинах SP.
  /// </summary>
  public sealed class ReportTableColumnFilterController : INotifyPropertyChanged, IComparer
  {
    private readonly ObservableCollection<ReportTableRow> _rows;
    private readonly ListCollectionView _view;
    private readonly Dictionary<ReportTableColumnKind, HashSet<string>> _activeFilters =
      new Dictionary<ReportTableColumnKind, HashSet<string>>();

    private ReportTableColumnKind? _activeFilterColumn;
    private ReportTableColumnKind? _activeSortColumn;
    private ListSortDirection _activeSortDirection = ListSortDirection.Ascending;
    private string _filterSearchText = string.Empty;
    private IList<ReportTableUserGroup> _groups;
    private bool _suppressSearchNotify;
    private bool _pendingRefresh;

    public event PropertyChangedEventHandler PropertyChanged;
    public event Action ColumnFiltersChanged;
    public event Action ColumnSortChanged;

    public ReportTableColumnFilterController(ObservableCollection<ReportTableRow> rows)
    {
      _rows = rows ?? throw new ArgumentNullException(nameof(rows));
      _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_rows);
      CurrentFilterOptions = new ObservableCollection<ReportTableFilterOption>();
      CurrentFilterOptionsView = CollectionViewSource.GetDefaultView(CurrentFilterOptions);
      CurrentFilterOptionsView.Filter = MatchesColumnFilterSearch;
    }

    public ICollectionView RowsView => _view;

    /// <summary>True, если Refresh отложили из-за активной транзакции EditItem/AddNew в DataGrid.</summary>
    public bool HasPendingRefresh => _pendingRefresh;

    public ObservableCollection<ReportTableFilterOption> CurrentFilterOptions { get; }

    public ICollectionView CurrentFilterOptionsView { get; }

    public string FilterSearchText
    {
      get => _filterSearchText;
      set
      {
        string next = value ?? string.Empty;
        if (string.Equals(_filterSearchText, next, StringComparison.Ordinal))
          return;
        _filterSearchText = next;
        if (!_suppressSearchNotify)
        {
          OnPropertyChanged();
          try { CurrentFilterOptionsView?.Refresh(); }
          catch { /* поиск не должен ронять попап */ }
        }
        else
        {
          OnPropertyChanged();
        }
      }
    }

    public void SetGroups(IList<ReportTableUserGroup> groups)
    {
      _groups = groups;
    }

    /// <summary>Строки с учётом текущего фильтра и сортировки.</summary>
    public List<ReportTableRow> GetVisibleRows()
    {
      return _view.Cast<ReportTableRow>().ToList();
    }

    public void PrepareColumnFilter(ReportTableColumnKind kind)
    {
      _activeFilterColumn = kind;
      ClearFilterSearchTextQuiet();
      CurrentFilterOptions.Clear();

      _activeFilters.TryGetValue(kind, out HashSet<string> activeValues);

      IEnumerable<string> distinct = _rows
        .Select(row => ReportTableColumnFilterHelper.FormatFilterValue(
          ReportTableColumnFilterHelper.GetRawValue(row, kind, _groups), kind))
        .Distinct(StringComparer.CurrentCultureIgnoreCase)
        .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase);

      foreach (string display in distinct)
      {
        string raw = ReportTableColumnFilterHelper.NormalizeStoredValue(display, kind);
        bool selected = activeValues == null || activeValues.Contains(raw);
        CurrentFilterOptions.Add(new ReportTableFilterOption
        {
          Value = display,
          IsSelected = selected
        });
      }

      CurrentFilterOptionsView?.Refresh();
    }

    public bool IsColumnFilterActive(ReportTableColumnKind kind)
    {
      return _activeFilters.ContainsKey(kind);
    }

    public bool ApplyPreparedColumnFilter()
    {
      if (!_activeFilterColumn.HasValue)
        return false;

      ReportTableColumnKind column = _activeFilterColumn.Value;
      var selected = new HashSet<string>(
        CurrentFilterOptions
          .Where(o => o.IsSelected)
          .Select(o => ReportTableColumnFilterHelper.NormalizeStoredValue(o.Value, column)),
        StringComparer.OrdinalIgnoreCase);

      var all = new HashSet<string>(
        CurrentFilterOptions
          .Select(o => ReportTableColumnFilterHelper.NormalizeStoredValue(o.Value, column)),
        StringComparer.OrdinalIgnoreCase);

      if (selected.Count == 0)
        return false;

      if (selected.SetEquals(all))
        _activeFilters.Remove(column);
      else
        _activeFilters[column] = selected;

      ApplyFilterToView();
      ColumnFiltersChanged?.Invoke();
      return true;
    }

    public void ClearPreparedColumnFilter()
    {
      if (!_activeFilterColumn.HasValue)
        return;

      ReportTableColumnKind column = _activeFilterColumn.Value;
      ClearFilterSearchTextQuiet();
      CurrentFilterOptionsView?.Refresh();
      _activeFilters.Remove(column);
      ApplyFilterToView();
      ColumnFiltersChanged?.Invoke();
    }

    public void ResetPopupCheckboxes()
    {
      if (!_activeFilterColumn.HasValue)
        return;

      ClearFilterSearchTextQuiet();
      foreach (ReportTableFilterOption option in CurrentFilterOptions)
        option.IsSelected = false;
      CurrentFilterOptionsView?.Refresh();
    }

    public void SelectAllVisibleOptions()
    {
      bool searchActive = !string.IsNullOrWhiteSpace(FilterSearchText);
      var visible = new HashSet<ReportTableFilterOption>(
        CurrentFilterOptionsView != null
          ? CurrentFilterOptionsView.Cast<ReportTableFilterOption>()
          : CurrentFilterOptions);

      if (!searchActive)
      {
        foreach (ReportTableFilterOption option in CurrentFilterOptions)
          option.IsSelected = true;
        return;
      }

      foreach (ReportTableFilterOption option in CurrentFilterOptions)
        option.IsSelected = visible.Contains(option);
    }

    public void ToggleColumnSort(ReportTableColumnKind kind)
    {
      if (_activeSortColumn == kind)
      {
        _activeSortDirection = _activeSortDirection == ListSortDirection.Ascending
          ? ListSortDirection.Descending
          : ListSortDirection.Ascending;
      }
      else
      {
        _activeSortColumn = kind;
        _activeSortDirection = ListSortDirection.Ascending;
      }

      ApplySortToView();
      ColumnSortChanged?.Invoke();
    }

    public bool IsColumnSortActive(ReportTableColumnKind kind, out ListSortDirection direction)
    {
      if (_activeSortColumn == kind)
      {
        direction = _activeSortDirection;
        return true;
      }

      direction = ListSortDirection.Ascending;
      return false;
    }

    /// <summary>Сбрасывает фильтры и сортировку (смена отчёта / полная пересборка).</summary>
    public void ResetAll()
    {
      _activeFilters.Clear();
      _activeFilterColumn = null;
      ClearFilterSearchTextQuiet();
      CurrentFilterOptions.Clear();
      _activeSortColumn = null;
      _activeSortDirection = ListSortDirection.Ascending;
      ApplyViewState();
      ColumnFiltersChanged?.Invoke();
      ColumnSortChanged?.Invoke();
    }

    /// <summary>Пересчитывает Filter/Sort после изменения содержимого _rows.</summary>
    public void RefreshView()
    {
      ApplyViewState();
    }

    /// <summary>Применяет отложенный Refresh после завершения EditItem/AddNew в DataGrid.</summary>
    public void FlushPendingRefresh()
    {
      if (!_pendingRefresh || IsViewTransactionActive())
        return;

      ApplyViewState();
    }

    public int Compare(object x, object y)
    {
      if (!_activeSortColumn.HasValue)
        return 0;

      var left = x as ReportTableRow;
      var right = y as ReportTableRow;
      if (left == null && right == null)
        return 0;
      if (left == null)
        return -1;
      if (right == null)
        return 1;

      ReportTableColumnKind kind = _activeSortColumn.Value;
      string a = ReportTableColumnFilterHelper.GetRawValue(left, kind, _groups) ?? string.Empty;
      string b = ReportTableColumnFilterHelper.GetRawValue(right, kind, _groups) ?? string.Empty;

      int result;
      if (kind == ReportTableColumnKind.Index
          && int.TryParse(a, out int ai)
          && int.TryParse(b, out int bi))
      {
        result = ai.CompareTo(bi);
      }
      else if (kind == ReportTableColumnKind.DueDate
               || kind == ReportTableColumnKind.CreationDate
               || kind == ReportTableColumnKind.ModifiedDate)
      {
        result = CompareDateLike(left, right, kind);
      }
      else
      {
        result = string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
      }

      return _activeSortDirection == ListSortDirection.Descending ? -result : result;
    }

    private static int CompareDateLike(ReportTableRow left, ReportTableRow right, ReportTableColumnKind kind)
    {
      DateTime? a = GetTopicDate(left, kind);
      DateTime? b = GetTopicDate(right, kind);
      if (!a.HasValue && !b.HasValue)
        return 0;
      if (!a.HasValue)
        return -1;
      if (!b.HasValue)
        return 1;
      return DateTime.Compare(a.Value, b.Value);
    }

    private static DateTime? GetTopicDate(ReportTableRow row, ReportTableColumnKind kind)
    {
      var topic = row?.Issue?.Topic;
      if (topic == null)
        return null;

      switch (kind)
      {
        case ReportTableColumnKind.DueDate:
          return topic.DueDateSpecified ? topic.DueDate : (DateTime?)null;
        case ReportTableColumnKind.CreationDate:
          return topic.CreationDate;
        case ReportTableColumnKind.ModifiedDate:
          return topic.ModifiedDateSpecified ? topic.ModifiedDate : (DateTime?)null;
        default:
          return null;
      }
    }

    private void ApplyFilterToView() => ApplyViewState();

    private void ApplySortToView() => ApplyViewState();

    private void ApplyViewState()
    {
      bool hasFilters = _activeFilters.Count > 0;
      bool hasSort = _activeSortColumn.HasValue;
      bool needsFilterClear = !hasFilters && _view.Filter != null;
      bool needsSortClear = !hasSort && _view.CustomSort != null;

      // Нет активного фильтра и сортировки — _view уже синхронизирован с ObservableCollection.
      if (!hasFilters && !hasSort && !needsFilterClear && !needsSortClear)
      {
        _pendingRefresh = false;
        return;
      }

      if (IsViewTransactionActive())
      {
        // Не перезапускаем BeginInvoke в цикле (Loaded выше Input — это вешало UI-поток Revit).
        // Вместо этого запоминаем флаг и сбрасываем его по RowEditEnding / смене строки.
        _pendingRefresh = true;
        return;
      }

      try
      {
        using (_view.DeferRefresh())
        {
          _view.Filter = hasFilters
            ? (Predicate<object>)(obj => obj is ReportTableRow row && PassesAllFilters(row))
            : null;
          _view.CustomSort = hasSort ? this : null;
        }

        _pendingRefresh = false;
      }
      catch (InvalidOperationException)
      {
        // DataGrid ещё держит EditItem/AddNew — обновим по завершении редактирования строки.
        _pendingRefresh = true;
      }
    }

    /// <summary>
    /// ListCollectionView запрещает менять Filter/Sort во время AddNew/EditItem
    /// (например, пока фокус остаётся внутри редактируемой строки DataGrid).
    /// </summary>
    private bool IsViewTransactionActive() =>
      _view.IsAddingNew || _view.IsEditingItem;

    private bool PassesAllFilters(ReportTableRow row)
    {
      foreach (KeyValuePair<ReportTableColumnKind, HashSet<string>> filter in _activeFilters)
      {
        string raw = ReportTableColumnFilterHelper.GetRawValue(row, filter.Key, _groups) ?? string.Empty;
        if (!filter.Value.Contains(raw))
          return false;
      }

      return true;
    }

    private bool MatchesColumnFilterSearch(object obj)
    {
      if (!(obj is ReportTableFilterOption option))
        return false;
      if (string.IsNullOrWhiteSpace(FilterSearchText))
        return true;
      return (option.Value ?? string.Empty)
        .IndexOf(FilterSearchText.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;
    }

    private void ClearFilterSearchTextQuiet()
    {
      _suppressSearchNotify = true;
      try
      {
        FilterSearchText = string.Empty;
      }
      finally
      {
        _suppressSearchNotify = false;
      }
    }

    private void OnPropertyChanged([CallerMemberName] string name = null)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
  }

  /// <summary>Открытие попапа фильтра и выравнивание watermark поиска.</summary>
  public static class ReportTableColumnFilterPopupHelper
  {
    public static void ScheduleOpen(
      System.Windows.Controls.Primitives.Popup popup,
      Action openAction)
    {
      if (popup == null || openAction == null)
        return;

      try
      {
        popup.IsOpen = false;
        popup.Dispatcher.BeginInvoke(
          openAction,
          System.Windows.Threading.DispatcherPriority.ApplicationIdle);
      }
      catch
      {
      }
    }

    public static void AlignSearchWatermark(System.Windows.Controls.TextBox textBox)
    {
      try
      {
        if (textBox == null)
          return;

        textBox.ApplyTemplate();
        if (!(textBox.Template?.FindName("Watermark", textBox) is System.Windows.Controls.TextBlock watermark))
          return;

        System.Windows.Rect caretRect = textBox.GetRectFromCharacterIndex(0);
        if (caretRect.IsEmpty || double.IsNaN(caretRect.X) || double.IsInfinity(caretRect.X))
          return;

        double left = caretRect.X - textBox.BorderThickness.Left - textBox.Padding.Left;
        if (double.IsNaN(left) || double.IsInfinity(left) || left < 0)
          left = 0;

        if (Math.Abs(watermark.Margin.Left - left) > 0.25)
          watermark.Margin = new System.Windows.Thickness(left, 0, 0, 0);
      }
      catch
      {
      }
    }
  }
}
