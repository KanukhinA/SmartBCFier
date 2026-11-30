using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Bcfier.Bcf;

namespace Bcfier.CustomFields
{
  /// <summary>Строка галочки каталога пользовательских полей отчёта.</summary>
  public sealed class CustomFieldPickItem : INotifyPropertyChanged
  {
    private bool _isSelected = true;

    public event PropertyChangedEventHandler PropertyChanged;

    public string Id { get; set; }

    public string Name { get; set; }

    public bool IsSelected
    {
      get => _isSelected;
      set
      {
        if (_isSelected == value)
          return;
        _isSelected = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
      }
    }
  }

  /// <summary>
  /// Общая логика выбора полей отчёта из каталога (диалог таблицы и инлайн в карточках).
  /// </summary>
  public static class CustomFieldsPicker
  {
    public static ObservableCollection<CustomFieldPickItem> BuildItems(BcfFile reportFile)
    {
      var items = new ObservableCollection<CustomFieldPickItem>();
      if (reportFile == null)
        return items;

      List<CustomFieldValue> existing = (reportFile.ReportLevelCustomFields
        ?? Enumerable.Empty<CustomFieldValue>()).ToList();
      HashSet<string> existingIds = new HashSet<string>(
        existing.Select(f => f.Id).Where(id => !string.IsNullOrWhiteSpace(id)),
        StringComparer.OrdinalIgnoreCase);

      foreach (CustomFieldDefinition def in CustomFieldDefinitionsStore.Load())
      {
        if (string.IsNullOrWhiteSpace(def?.Id))
          continue;

        items.Add(new CustomFieldPickItem
        {
          Id = def.Id,
          Name = string.IsNullOrWhiteSpace(def.Name) ? def.Id : def.Name,
          IsSelected = existingIds.Contains(def.Id)
        });
        existingIds.Remove(def.Id);
      }

      foreach (CustomFieldValue field in existing)
      {
        string id = field?.Id;
        if (string.IsNullOrWhiteSpace(id) || !existingIds.Contains(id))
          continue;

        items.Add(new CustomFieldPickItem
        {
          Id = id,
          Name = string.IsNullOrWhiteSpace(field.DisplayName) ? id : field.DisplayName,
          IsSelected = true
        });
      }

      return items;
    }

    /// <summary>Синхронизирует ReportLevelCustomFields с набором отмеченных Id.</summary>
    public static void ApplySelection(BcfFile reportFile, IEnumerable<CustomFieldPickItem> items)
    {
      if (reportFile?.ReportLevelCustomFields == null || items == null)
        return;

      ObservableCollection<CustomFieldValue> target = reportFile.ReportLevelCustomFields;
      List<CustomFieldPickItem> list = items.ToList();
      HashSet<string> selectedIds = new HashSet<string>(
        list.Where(i => i.IsSelected && !string.IsNullOrWhiteSpace(i.Id)).Select(i => i.Id),
        StringComparer.OrdinalIgnoreCase);

      for (int i = target.Count - 1; i >= 0; i--)
      {
        CustomFieldValue field = target[i];
        string id = field?.Id;
        if (string.IsNullOrWhiteSpace(id) || !selectedIds.Contains(id))
          target.RemoveAt(i);
      }

      HashSet<string> presentIds = new HashSet<string>(
        target.Select(f => f.Id).Where(id => !string.IsNullOrWhiteSpace(id)),
        StringComparer.OrdinalIgnoreCase);

      foreach (CustomFieldPickItem item in list.Where(i => i.IsSelected))
      {
        if (string.IsNullOrWhiteSpace(item.Id) || presentIds.Contains(item.Id))
          continue;

        target.Add(new CustomFieldValue
        {
          Id = item.Id,
          Name = item.Name,
          Value = string.Empty
        });
        presentIds.Add(item.Id);
      }

      reportFile.HasCustomFields = target.Count > 0;
    }
  }
}
