using System;
using System.Collections.Generic;
using System.Linq;

namespace Bcfier.Data
{
  /// <summary>
  /// Кандидат плана для выбора по отметке (без Revit API).
  /// </summary>
  public sealed class PlanElevationCandidate
  {
    public string Key { get; set; }
    public string Name { get; set; }
    public double ElevationMeters { get; set; }
  }

  /// <summary>
  /// Строка списка пикера: план + Δ к целевой отметке.
  /// </summary>
  public sealed class PlanElevationListItem
  {
    public string Key { get; set; }
    public string Name { get; set; }
    public double ElevationMeters { get; set; }
    public double DeltaMeters { get; set; }

    public string DisplayText =>
      string.Format(
        "{0}  ({1:0.###} м, Δ {2:0.###} м)",
        Name ?? string.Empty,
        ElevationMeters,
        DeltaMeters);
  }

  /// <summary>
  /// Фильтрация и сортировка планов по отметке и диапазону (метры).
  /// </summary>
  public static class PlanElevationPickerLogic
  {
    public const double DefaultRangeMeters = 3.0;
    public const double MinRangeMeters = 0.05;
    public const double MaxRangeMeters = 30.0;

    /// <summary>Точное совпадение отметки (±50 мм).</summary>
    public const double ExactMatchMeters = 0.05;

    public static double ClampRangeMeters(double rangeMeters)
    {
      if (double.IsNaN(rangeMeters) || double.IsInfinity(rangeMeters))
        return DefaultRangeMeters;
      if (rangeMeters < MinRangeMeters)
        return MinRangeMeters;
      if (rangeMeters > MaxRangeMeters)
        return MaxRangeMeters;
      return rangeMeters;
    }

    /// <summary>
    /// Планы с |elev − target| ≤ range, по возрастанию |delta|, затем по имени.
    /// </summary>
    public static IReadOnlyList<PlanElevationListItem> FilterAndSort(
      IEnumerable<PlanElevationCandidate> plans,
      double targetMeters,
      double rangeMeters)
    {
      double range = ClampRangeMeters(rangeMeters);
      if (plans == null)
        return Array.Empty<PlanElevationListItem>();

      return plans
        .Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name))
        .Select(p => new PlanElevationListItem
        {
          Key = p.Key,
          Name = p.Name,
          ElevationMeters = p.ElevationMeters,
          DeltaMeters = Math.Abs(p.ElevationMeters - targetMeters)
        })
        .Where(p => p.DeltaMeters <= range + 1e-9)
        .OrderBy(p => p.DeltaMeters)
        .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();
    }

    /// <summary>Планы в пределах точного совпадения (±ExactMatchMeters).</summary>
    public static IReadOnlyList<PlanElevationListItem> FindExactMatches(
      IEnumerable<PlanElevationCandidate> plans,
      double targetMeters)
    {
      return FilterAndSort(plans, targetMeters, ExactMatchMeters);
    }
  }

  /// <summary>Результат диалога выбора плана / 3D.</summary>
  public enum PlanElevationPickerResultKind
  {
    Cancel = 0,
    OpenPlan = 1,
    Open3D = 2
  }
}
