using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using Bcfier.Data.Utils;

namespace Bcfier.Data.ValueConverters
{
  /// <summary>
  /// Путь к файлу → миниатюра. ConverterParameter: List (превью списка) или Detail (карточка/таблица).
  /// </summary>
  [ValueConversion(typeof(String), typeof(BitmapImage))]
  public class PathToImageConv : IValueConverter
  {
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
      if (value == null)
        return null;

      string path = value.ToString();
      if (string.IsNullOrEmpty(path))
        return null;

      return ImagingUtils.BitmapFromPath(path, ImagingUtils.ThumbnailWidthFromParameter(parameter));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
      throw new NotImplementedException();
    }
  }
}
