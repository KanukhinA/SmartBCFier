using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using Bcfier.Bcf;

namespace Bcfier.Windows
{
  /// <summary>
  /// Диалог разрешения конфликтов при 3-Way Merge локального и внешнего .bcf.
  /// </summary>
  public partial class BcfMergeConflictWindow : Window
  {
    private readonly List<ConflictItemVm> _items;

    public BcfMergeConflictWindow(IList<BcfMergeConflict> conflicts)
    {
      InitializeComponent();

      _items = (conflicts ?? Array.Empty<BcfMergeConflict>())
        .Select((c, idx) => new ConflictItemVm(c, "conflict_" + idx))
        .ToList();

      ConflictsList.ItemsSource = _items;
    }

    private void KeepAllLocal_Click(object sender, RoutedEventArgs e)
    {
      foreach (ConflictItemVm item in _items)
        item.KeepLocal = true;
    }

    private void TakeAllRemote_Click(object sender, RoutedEventArgs e)
    {
      foreach (ConflictItemVm item in _items)
        item.TakeRemote = true;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
      foreach (ConflictItemVm item in _items)
        item.CommitToModel();

      DialogResult = true;
      Close();
    }

    private sealed class ConflictItemVm : INotifyPropertyChanged
    {
      private readonly BcfMergeConflict _conflict;
      private bool _takeRemote;

      public ConflictItemVm(BcfMergeConflict conflict, string groupKey)
      {
        _conflict = conflict;
        GroupKey = groupKey;
        _takeRemote = conflict.Resolution == BcfMergeResolution.TakeRemote;
      }

      public string GroupKey { get; }
      public string TopicTitle => string.IsNullOrWhiteSpace(_conflict.TopicTitle) ? _conflict.TopicGuid : _conflict.TopicTitle;
      public string FieldDisplayName => _conflict.FieldDisplayName ?? _conflict.FieldName;
      public string LocalDisplay => string.IsNullOrWhiteSpace(_conflict.LocalValue) ? "(пусто)" : _conflict.LocalValue;
      public string RemoteDisplay => string.IsNullOrWhiteSpace(_conflict.RemoteValue) ? "(пусто)" : _conflict.RemoteValue;

      public bool KeepLocal
      {
        get => !_takeRemote;
        set
        {
          if (value && _takeRemote)
          {
            _takeRemote = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TakeRemote));
          }
        }
      }

      public bool TakeRemote
      {
        get => _takeRemote;
        set
        {
          if (value == _takeRemote)
            return;
          _takeRemote = value;
          OnPropertyChanged();
          OnPropertyChanged(nameof(KeepLocal));
        }
      }

      public void CommitToModel()
      {
        _conflict.Resolution = _takeRemote ? BcfMergeResolution.TakeRemote : BcfMergeResolution.KeepLocal;
      }

      public event PropertyChangedEventHandler PropertyChanged;

      private void OnPropertyChanged([CallerMemberName] string name = null)
      {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
      }
    }
  }
}
