using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Bcfier.Bcf.Bcf2;

namespace Bcfier.ReportTable
{
  /// <summary>Строка табличного режима: одно замечание BCF.</summary>
  public sealed class ReportTableRow : INotifyPropertyChanged
  {
    private int _rowNumber;
    private Brush _rowFillBrush;

    public event PropertyChangedEventHandler PropertyChanged;

    public int RowNumber
    {
      get => _rowNumber;
      set
      {
        if (_rowNumber == value)
          return;
        _rowNumber = value;
        OnPropertyChanged();
      }
    }

    /// <summary>Исходное замечание (для команд добавления вида/снимка).</summary>
    public Markup Issue { get; set; }

    /// <summary>Все существующие снимки viewpoint этого замечания (порядок как в BCF).</summary>
    public IReadOnlyList<string> SnapshotPaths { get; set; } = Array.Empty<string>();

    /// <summary>Первый снимок — для компактного UI таблицы.</summary>
    public string SnapshotPath =>
      GetExistingSnapshotPaths().FirstOrDefault();

    public string Description { get; set; }

    /// <summary>True, если есть хотя бы один существующий файл снимка.</summary>
    public bool HasSnapshot => GetExistingSnapshotPaths().Count > 0;

    /// <summary>
    /// Заливка строки по условному форматированию протокола; null — обычный фон таблицы.
    /// </summary>
    public Brush RowFillBrush
    {
      get => _rowFillBrush;
      set
      {
        if (ReferenceEquals(_rowFillBrush, value))
          return;
        _rowFillBrush = value;
        OnPropertyChanged();
      }
    }

    /// <summary>Текстовые значения по имени Kind (строковый ключ для WPF Binding).</summary>
    public Dictionary<string, string> Values { get; } =
      new Dictionary<string, string>(StringComparer.Ordinal);

    public string GetText(ReportTableColumnKind kind)
    {
      return Values.TryGetValue(kind.ToString(), out string value) ? value ?? string.Empty : string.Empty;
    }

    public void SetText(ReportTableColumnKind kind, string value)
    {
      Values[kind.ToString()] = value ?? string.Empty;
    }

    /// <summary>
    /// Существующие файлы снимков для экспорта.
    /// Берёт живой список viewpoint замечания: кэш SnapshotPaths может отставать,
    /// если снимок добавили после последней пересборки строк.
    /// </summary>
    public IReadOnlyList<string> GetExistingSnapshotPaths()
    {
      if (Issue != null)
        return ReportTableBuilder.CollectSnapshotPaths(Issue);

      if (SnapshotPaths == null || SnapshotPaths.Count == 0)
        return Array.Empty<string>();

      return SnapshotPaths
        .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();
    }

    private void OnPropertyChanged([CallerMemberName] string name = null)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
  }
}
