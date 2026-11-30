using System;
using System.Globalization;
using System.Windows.Data;
using Bcfier.Data.Utils;

namespace Bcfier.Data.ValueConverters
{
  /// <summary>
  /// values[0] = дата, values[1] = тик RelativeDateClock → относительная строка.
  /// </summary>
  public sealed class RelativeDateMultiConverter : IMultiValueConverter
  {
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
      if (values == null || values.Length == 0 || values[0] == null)
        return string.Empty;

      DateTime date;
      if (values[0] is DateTime dateValue)
        date = dateValue;
      else if (!DateTime.TryParse(
                 values[0].ToString(),
                 culture ?? CultureInfo.CurrentCulture,
                 DateTimeStyles.None,
                 out date))
        return string.Empty;

      return RelativeDate.ToRelative(date);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
      throw new NotImplementedException();
    }
  }
}
