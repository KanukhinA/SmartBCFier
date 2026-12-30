using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Bcfier.Bcf;
using Bcfier.CustomFields;

namespace Bcfier.UserControls
{
  /// <summary>Отображение пользовательских полей отчёта отдельной группой.</summary>
  public partial class CustomFieldsDisplay : UserControl
  {
    public static readonly DependencyProperty BcfFileProperty =
      DependencyProperty.Register(
        nameof(BcfFile),
        typeof(BcfFile),
        typeof(CustomFieldsDisplay),
        new PropertyMetadata(null, OnBcfFileChanged));

    public static readonly DependencyProperty ShowRemoveOnHoverProperty =
      DependencyProperty.Register(
        nameof(ShowRemoveOnHover),
        typeof(bool),
        typeof(CustomFieldsDisplay),
        new PropertyMetadata(false, OnDepsChanged));

    public static readonly DependencyProperty CompactHorizontalProperty =
      DependencyProperty.Register(
        nameof(CompactHorizontal),
        typeof(bool),
        typeof(CustomFieldsDisplay),
        new PropertyMetadata(false, OnDepsChanged));

    private BcfFile _watchedFile;
    private ObservableCollection<CustomFieldValue> _watchedFields;

    public event EventHandler FieldsChanged;

    public CustomFieldsDisplay()
    {
      InitializeComponent();
      Loaded += (_, __) =>
      {
        AttachWatchers(BcfFile);
        Refresh();
      };
      Unloaded += (_, __) => DetachWatchers();
    }

    public BcfFile BcfFile
    {
      get => (BcfFile)GetValue(BcfFileProperty);
      set => SetValue(BcfFileProperty, value);
    }

    /// <summary>В таблице и шапке карточки: крестик удаления поля по наведению на поле.</summary>
    public bool ShowRemoveOnHover
    {
      get => (bool)GetValue(ShowRemoveOnHoverProperty);
      set => SetValue(ShowRemoveOnHoverProperty, value);
    }

    /// <summary>Компактная горизонтальная полоса уровня документа (для шапки карточного режима).</summary>
    public bool CompactHorizontal
    {
      get => (bool)GetValue(CompactHorizontalProperty);
      set => SetValue(CompactHorizontalProperty, value);
    }

    private static void OnBcfFileChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
      if (d is not CustomFieldsDisplay display)
        return;

      display.AttachWatchers(e.NewValue as BcfFile);
      display.Refresh();
    }

    private static void OnDepsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
      (d as CustomFieldsDisplay)?.Refresh();
    }

    private void AttachWatchers(BcfFile file)
    {
      if (ReferenceEquals(_watchedFile, file))
        return;

      DetachWatchers();
      _watchedFile = file;
      if (_watchedFile == null)
        return;

      _watchedFile.PropertyChanged += WatchedFile_PropertyChanged;
      _watchedFields = _watchedFile.ReportLevelCustomFields;
      if (_watchedFields != null)
        _watchedFields.CollectionChanged += WatchedFields_CollectionChanged;
    }

    private void DetachWatchers()
    {
      if (_watchedFile != null)
      {
        _watchedFile.PropertyChanged -= WatchedFile_PropertyChanged;
        _watchedFile = null;
      }

      if (_watchedFields != null)
      {
        _watchedFields.CollectionChanged -= WatchedFields_CollectionChanged;
        _watchedFields = null;
      }
    }

    private void WatchedFile_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
      if (string.IsNullOrEmpty(e.PropertyName)
          || string.Equals(e.PropertyName, nameof(BcfFile.CustomFieldsVisible), StringComparison.Ordinal)
          || string.Equals(e.PropertyName, nameof(BcfFile.HasCustomFields), StringComparison.Ordinal))
        Refresh();
    }

    private void WatchedFields_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
      Refresh();
    }

    public void Refresh()
    {
      if (ReportFieldsList == null || FieldsFrame == null || CompactReportFieldsList == null || CompactFieldsFrame == null)
        return;

      BcfFile file = BcfFile;
      bool showUi = file != null && file.CustomFieldsVisible;
      ObservableCollection<CustomFieldValue> report = file?.ReportLevelCustomFields;
      bool hasFields = report != null && report.Count > 0;
      bool visible = showUi && hasFields;

      Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
      if (!visible)
      {
        FieldsFrame.Visibility = Visibility.Collapsed;
        CompactFieldsFrame.Visibility = Visibility.Collapsed;
        return;
      }

      if (CompactHorizontal)
      {
        FieldsFrame.Visibility = Visibility.Collapsed;
        CompactFieldsFrame.Visibility = Visibility.Visible;
        ReportFieldsList.ItemsSource = null;
        CompactReportFieldsList.ItemsSource = null;
        CompactReportFieldsList.ItemsSource = report;
      }
      else
      {
        CompactFieldsFrame.Visibility = Visibility.Collapsed;
        FieldsFrame.Visibility = Visibility.Visible;
        CompactReportFieldsList.ItemsSource = null;
        ReportFieldsList.ItemsSource = null;
        ReportFieldsList.ItemsSource = report;
      }
    }

    private void ReportValue_LostFocus(object sender, RoutedEventArgs e)
    {
      if (BcfFile != null)
        BcfFile.HasBeenSaved = false;
      FieldsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RemoveField_Click(object sender, RoutedEventArgs e)
    {
      if (sender is not FrameworkElement { Tag: CustomFieldValue field } || BcfFile?.ReportLevelCustomFields == null)
        return;

      BcfFile.ReportLevelCustomFields.Remove(field);
      BcfFile.HasCustomFields = BcfFile.ReportLevelCustomFields.Count > 0;
      BcfFile.HasBeenSaved = false;
      Refresh();
      FieldsChanged?.Invoke(this, EventArgs.Empty);
    }
  }
}
