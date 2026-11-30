using System;
using System.Linq;
using System.Windows.Media;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;

namespace Bcfier.ReportTable
{
  /// <summary>
  /// Цвет заливки строки таблицы по значению поля замечания
  /// (палитра из Настроек / tag-colors.xml).
  /// </summary>
  public static class ReportRowConditionalFormat
  {
    /// <summary>Доля исходного цвета в tint-заливке; остальное — белый.</summary>
    private const double TintAmount = 0.22;

    /// <summary>
    /// Hex заливки строки (#RRGGBB) или null, если форматирование выключено /
    /// значение пустое.
    /// </summary>
    public static string TryGetFillHex(Topic topic, ReportRowColorBy colorBy)
    {
      if (colorBy == ReportRowColorBy.None || topic == null)
        return null;

      string value = ResolveValue(topic, colorBy);
      if (string.IsNullOrWhiteSpace(value))
        return null;

      string listKind = ToListKind(colorBy);
      string source = Globals.GetListColor(listKind, value.Trim());
      return TintHex(source, TintAmount);
    }

    public static string TryGetFillHex(ReportTableRow row, ReportRowColorBy colorBy)
    {
      return TryGetFillHex(row?.Issue?.Topic, colorBy);
    }

    public static Brush TryGetFillBrush(Topic topic, ReportRowColorBy colorBy)
    {
      string hex = TryGetFillHex(topic, colorBy);
      return string.IsNullOrEmpty(hex) ? null : TopicStatusListCodec.ToBrush(hex);
    }

    public static Brush TryGetFillBrush(ReportTableRow row, ReportRowColorBy colorBy)
    {
      return TryGetFillBrush(row?.Issue?.Topic, colorBy);
    }

    public static bool TryParse(string raw, out ReportRowColorBy colorBy)
    {
      colorBy = ReportRowColorBy.None;
      if (string.IsNullOrWhiteSpace(raw))
        return false;

      return Enum.TryParse(raw.Trim(), ignoreCase: true, out colorBy)
             && Enum.IsDefined(typeof(ReportRowColorBy), colorBy);
    }

    private static string ResolveValue(Topic topic, ReportRowColorBy colorBy)
    {
      switch (colorBy)
      {
        case ReportRowColorBy.TopicStatus:
          return topic.TopicStatus;
        case ReportRowColorBy.TopicType:
          return topic.TopicType;
        case ReportRowColorBy.Priority:
          return topic.Priority;
        case ReportRowColorBy.Labels:
          if (topic.SelectedLabels != null)
          {
            string selected = topic.SelectedLabels.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            if (!string.IsNullOrWhiteSpace(selected))
              return selected;
          }

          if (topic.Labels != null)
            return topic.Labels.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
          return null;
        default:
          return null;
      }
    }

    private static string ToListKind(ReportRowColorBy colorBy)
    {
      switch (colorBy)
      {
        case ReportRowColorBy.TopicType:
          return "type";
        case ReportRowColorBy.Priority:
          return "priority";
        case ReportRowColorBy.Labels:
          return "label";
        default:
          return "status";
      }
    }

    /// <summary>Смешивает цвет с белым для читаемой заливки строки.</summary>
    internal static string TintHex(string hex, double amount)
    {
      string normalized = TopicStatusListCodec.NormalizeColor(hex);
      if (amount <= 0)
        return "#FFFFFF";
      if (amount >= 1)
        return normalized;

      byte r = Convert.ToByte(normalized.Substring(1, 2), 16);
      byte g = Convert.ToByte(normalized.Substring(3, 2), 16);
      byte b = Convert.ToByte(normalized.Substring(5, 2), 16);

      int tr = (int)Math.Round(255 * (1 - amount) + r * amount);
      int tg = (int)Math.Round(255 * (1 - amount) + g * amount);
      int tb = (int)Math.Round(255 * (1 - amount) + b * amount);

      return string.Format("#{0:X2}{1:X2}{2:X2}",
        ClampByte(tr), ClampByte(tg), ClampByte(tb));
    }

    private static int ClampByte(int value)
    {
      if (value < 0)
        return 0;
      if (value > 255)
        return 255;
      return value;
    }
  }
}
