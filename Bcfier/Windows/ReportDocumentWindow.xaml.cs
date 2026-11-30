using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Bcfier.CustomFields;
using Bcfier.Localization;
using Bcfier.ReportTable;
using Bcfier.Themes;

namespace Bcfier.Windows
{
  /// <summary>Оформление протокола: шапка документа и блоки пользовательских полей.</summary>
  public partial class ReportDocumentWindow : Window
  {
    private readonly ObservableCollection<CustomFieldValue> _fields;

    /// <summary>Настройки после нажатия "Сохранить".</summary>
    public ReportDocumentSettings ResultDocument { get; private set; }

    /// <summary>Поля шапки в заданном порядке, со значениями и блоками.</summary>
    public List<CustomFieldValue> ResultFields { get; private set; }

    public ObservableCollection<string> SectionSuggestions { get; } =
      new ObservableCollection<string>();

    public ReportDocumentWindow(
      ReportDocumentSettings document,
      IEnumerable<CustomFieldValue> reportFields)
    {
      Loc.ApplyCultureFromSettings();
      InitializeComponent();
      DataContext = this;

      ReportDocumentSettings source = document ?? new ReportDocumentSettings();
      TitleBox.Text = source.Title ?? string.Empty;
      SubtitleBox.Text = source.Subtitle ?? string.Empty;
      ShowBlocksCheck.IsChecked = source.ShowFieldBlocks;
      ShowNumbersCheck.IsChecked = source.ShowRowNumbers;
      IncludeTimeInDatesCheck.IsChecked = source.IncludeTimeInDates;
      PopulateRowColorByCombo(source.RowColorBy);

      _fields = new ObservableCollection<CustomFieldValue>(
        (reportFields ?? Enumerable.Empty<CustomFieldValue>()).Select(Clone));

      foreach (string section in _fields
                 .Select(f => (f.Section ?? string.Empty).Trim())
                 .Where(s => !string.IsNullOrEmpty(s))
                 .Distinct(StringComparer.OrdinalIgnoreCase))
      {
        SectionSuggestions.Add(section);
      }

      FieldsList.ItemsSource = _fields;
      NoFieldsText.Visibility = _fields.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
      if (_fields.Count > 0)
        FieldsList.SelectedIndex = 0;
    }

    private static CustomFieldValue Clone(CustomFieldValue source)
    {
      return new CustomFieldValue
      {
        Id = source?.Id ?? string.Empty,
        Name = source?.Name ?? string.Empty,
        Section = source?.Section ?? string.Empty,
        Value = source?.Value ?? string.Empty
      };
    }

    private void PopulateRowColorByCombo(ReportRowColorBy selected)
    {
      RowColorByCombo.Items.Clear();
      AddRowColorByItem(Loc.DocumentRowColorByNone, ReportRowColorBy.None);
      AddRowColorByItem(Loc.DocumentRowColorByStatus, ReportRowColorBy.TopicStatus);
      AddRowColorByItem(Loc.DocumentRowColorByType, ReportRowColorBy.TopicType);
      AddRowColorByItem(Loc.DocumentRowColorByPriority, ReportRowColorBy.Priority);
      AddRowColorByItem(Loc.DocumentRowColorByLabels, ReportRowColorBy.Labels);

      for (int i = 0; i < RowColorByCombo.Items.Count; i++)
      {
        if (RowColorByCombo.Items[i] is System.Windows.Controls.ComboBoxItem item
            && item.Tag is ReportRowColorBy value
            && value == selected)
        {
          RowColorByCombo.SelectedIndex = i;
          return;
        }
      }

      RowColorByCombo.SelectedIndex = 0;
    }

    private void AddRowColorByItem(string text, ReportRowColorBy value)
    {
      RowColorByCombo.Items.Add(new System.Windows.Controls.ComboBoxItem
      {
        Content = text,
        Tag = value
      });
    }

    private ReportRowColorBy ReadSelectedRowColorBy()
    {
      if (RowColorByCombo.SelectedItem is System.Windows.Controls.ComboBoxItem item
          && item.Tag is ReportRowColorBy value)
        return value;
      return ReportRowColorBy.None;
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
      int index = FieldsList.SelectedIndex;
      if (index <= 0)
        return;
      _fields.Move(index, index - 1);
      FieldsList.SelectedIndex = index - 1;
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
      int index = FieldsList.SelectedIndex;
      if (index < 0 || index >= _fields.Count - 1)
        return;
      _fields.Move(index, index + 1);
      FieldsList.SelectedIndex = index + 1;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
      ResultDocument = new ReportDocumentSettings
      {
        Title = (TitleBox.Text ?? string.Empty).Trim(),
        Subtitle = (SubtitleBox.Text ?? string.Empty).Trim(),
        ShowFieldBlocks = ShowBlocksCheck.IsChecked == true,
        ShowRowNumbers = ShowNumbersCheck.IsChecked == true,
        IncludeTimeInDates = IncludeTimeInDatesCheck.IsChecked == true,
        RowColorBy = ReadSelectedRowColorBy()
      };

      foreach (CustomFieldValue field in _fields)
        field.Section = (field.Section ?? string.Empty).Trim();

      ResultFields = _fields.ToList();
      DialogResult = true;
      Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = false;
      Close();
    }

    private void HeaderClose_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = false;
      Close();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
      try
      {
        AppWindowChrome.Apply(this);
        AppWindowChrome.EnsureHittableBackground(this);
        ApplyChromeClip();
      }
      catch
      {
        // chrome не критичен
      }
    }

    private void Window_StateChanged(object sender, EventArgs e) => ApplyChromeClip();

    private void ChromeRoot_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyChromeClip();

    private void ApplyChromeClip()
    {
      try
      {
        double radius = AppWindowChrome.GetWindowClipRadius(this);
        AppWindowChrome.ClipToRoundedRect(ChromeRoot, radius);
      }
      catch
      {
        // ignore
      }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      if (e.ChangedButton == MouseButton.Left)
        DragMove();
    }
  }
}
