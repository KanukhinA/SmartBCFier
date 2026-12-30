using System;
using System.Collections.Generic;
using System.Windows;

namespace Bcfier.Themes
{
  /// <summary>
  /// Кэширует загруженный ResourceDictionary по Uri, чтобы ячейки DataGrid/ItemsControl
  /// не парсили AppTheme.xaml/ButtonStyles.xaml заново при создании каждого экземпляра.
  /// </summary>
  public class SharedResourceDictionary : ResourceDictionary
  {
    private static readonly Dictionary<Uri, ResourceDictionary> SharedDictionaries =
      new Dictionary<Uri, ResourceDictionary>();

    private Uri _sourceUri;

    public new Uri Source
    {
      get => _sourceUri;
      set
      {
        _sourceUri = value;
        if (value == null)
          return;

        if (!SharedDictionaries.TryGetValue(value, out ResourceDictionary cached))
        {
          base.Source = value;
          SharedDictionaries[value] = this;
        }
        else
        {
          MergedDictionaries.Add(cached);
        }
      }
    }
  }
}
