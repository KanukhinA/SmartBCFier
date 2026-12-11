using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Bcfier.Data.Utils;
using Newtonsoft.Json;

namespace Bcfier.ReportTable
{
  /// <summary>Persist конфигурации колонок табличного режима.</summary>
  public static class ReportTableSettings
  {
    public const string ColumnsKey = "ReportTableColumns";
    public const string DisplayModeKey = "UiDisplayMode";
    public const string SnapshotMaxHeightKey = "ReportTableSnapshotMaxHeight";
    public const string ModeClassic = "Classic";
    public const string ModeTable = "Table";

    public const double SnapshotMaxHeightDefault = 320;
    public const double SnapshotMaxHeightMin = 48;
    public const double SnapshotMaxHeightMax = 400;

    private static readonly ReportTableColumnKind[] DefaultOrder =
    {
      ReportTableColumnKind.Title,
      ReportTableColumnKind.DescriptionAndSnapshot,
      ReportTableColumnKind.TitleAndSnapshot,
      ReportTableColumnKind.TopicStatus,
      ReportTableColumnKind.TopicType,
      ReportTableColumnKind.Priority,
      ReportTableColumnKind.AssignedTo,
      ReportTableColumnKind.DueDate,
      ReportTableColumnKind.CreationAuthor,
      ReportTableColumnKind.CreationDate,
      ReportTableColumnKind.Labels,
      ReportTableColumnKind.Stage,
      ReportTableColumnKind.ModifiedAuthor,
      ReportTableColumnKind.ModifiedDate,
      ReportTableColumnKind.Index,
      ReportTableColumnKind.Guid,
      ReportTableColumnKind.Snapshot,
      ReportTableColumnKind.Description,
      ReportTableColumnKind.Links,
      ReportTableColumnKind.Comments,
      ReportTableColumnKind.CommentsAndSnapshot
    };

    private static readonly HashSet<ReportTableColumnKind> DefaultVisible =
      new HashSet<ReportTableColumnKind>
      {
        ReportTableColumnKind.Title,
        ReportTableColumnKind.DescriptionAndSnapshot,
        ReportTableColumnKind.TopicStatus,
        ReportTableColumnKind.TopicType,
        ReportTableColumnKind.Priority,
        ReportTableColumnKind.AssignedTo,
        ReportTableColumnKind.DueDate,
        ReportTableColumnKind.CreationAuthor
      };

    /// <summary>True, если сохранён табличный режим.</summary>
    public static bool IsTableMode()
    {
      return string.Equals(UserSettings.Get(DisplayModeKey), ModeTable, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetDisplayMode(bool tableMode)
    {
      UserSettings.Set(DisplayModeKey, tableMode ? ModeTable : ModeClassic);
    }

    /// <summary>Макс. высота миниатюры снимка в таблице (DIP).</summary>
    public static double GetSnapshotMaxHeight()
    {
      try
      {
        string raw = UserSettings.Get(SnapshotMaxHeightKey);
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
          return ClampSnapshotMaxHeight(value);
      }
      catch
      {
        // ignore
      }

      return SnapshotMaxHeightDefault;
    }

    public static void SetSnapshotMaxHeight(double value)
    {
      UserSettings.Set(
        SnapshotMaxHeightKey,
        ClampSnapshotMaxHeight(value).ToString("0", CultureInfo.InvariantCulture));
    }

    public static double ClampSnapshotMaxHeight(double value)
    {
      if (double.IsNaN(value) || double.IsInfinity(value))
        return SnapshotMaxHeightDefault;
      if (value < SnapshotMaxHeightMin)
        return SnapshotMaxHeightMin;
      if (value > SnapshotMaxHeightMax)
        return SnapshotMaxHeightMax;
      return Math.Round(value);
    }

    /// <summary>Загружает конфиг колонок или создаёт значения по умолчанию.</summary>
    public static List<ReportTableColumnConfig> LoadColumns()
    {
      try
      {
        string json = UserSettings.Get(ColumnsKey);
        if (!string.IsNullOrWhiteSpace(json))
        {
          var stored = JsonConvert.DeserializeObject<List<ColumnDto>>(json);
          if (stored != null && stored.Count > 0)
            return MergeWithDefaults(stored);
        }
      }
      catch
      {
        // битый JSON — дефолт
      }

      return CreateDefaults();
    }

    /// <summary>Сливает сохранённые колонки (из XML/архива) с дефолтным набором kinds.</summary>
    public static List<ReportTableColumnConfig> MergeStoredColumns(IEnumerable<ReportTableColumnConfig> stored)
    {
      if (stored == null)
        return CreateDefaults();

      var dto = stored
        .Where(c => c != null)
        .Select(ToDto)
        .ToList();

      return dto.Count > 0 ? MergeWithDefaults(dto) : CreateDefaults();
    }

    public static void SaveColumns(IEnumerable<ReportTableColumnConfig> columns)
    {
      if (columns == null)
        return;

      var dto = columns
        .OrderBy(c => c.Order)
        .Select(ToDto)
        .ToList();

      UserSettings.Set(ColumnsKey, JsonConvert.SerializeObject(dto));
    }

    private static ColumnDto ToDto(ReportTableColumnConfig c)
    {
      c.EnsureId();
      return new ColumnDto
      {
        Id = c.Id,
        Kind = c.Kind.ToString(),
        Visible = c.Visible,
        DisplayName = c.DisplayName ?? string.Empty,
        Order = c.Order,
        TextAlign = c.TextAlign.ToString(),
        CommentScope = c.CommentScope.ToString(),
        CommentUser = c.CommentUser ?? string.Empty,
        CommentGroupId = c.CommentGroupId ?? string.Empty,
        ShowCommentAuthor = c.ShowCommentAuthor,
        ShowCommentDate = c.ShowCommentDate,
        ShowCommentTime = c.ShowCommentTime
      };
    }

    private static List<ReportTableColumnConfig> CreateDefaults()
    {
      var list = new List<ReportTableColumnConfig>();
      for (int i = 0; i < DefaultOrder.Length; i++)
      {
        var kind = DefaultOrder[i];
        var config = new ReportTableColumnConfig
        {
          Kind = kind,
          Order = i,
          Visible = DefaultVisible.Contains(kind),
          DisplayName = string.Empty,
          TextAlign = ReportTableTextAlign.Left,
          CommentScope = ReportTableCommentScope.All,
          ShowCommentAuthor = true,
          ShowCommentDate = true,
          ShowCommentTime = false
        };
        config.EnsureId();
        list.Add(config);
      }

      return list;
    }

    private static List<ReportTableColumnConfig> MergeWithDefaults(List<ColumnDto> stored)
    {
      // Сохраняем пользовательский Order: идём по сохранённому списку, а не по DefaultOrder.
      var orderedStored = stored
        .Select((dto, index) => new { dto, index })
        .Where(x => x.dto != null && Enum.TryParse(x.dto.Kind, true, out ReportTableColumnKind _))
        .OrderBy(x => x.dto.Order)
        .ThenBy(x => x.index)
        .ToList();

      var result = new List<ReportTableColumnConfig>();
      var presentNonComment = new HashSet<ReportTableColumnKind>();
      bool hasComments = false;

      foreach (var item in orderedStored)
      {
        Enum.TryParse(item.dto.Kind, true, out ReportTableColumnKind kind);

        if (kind == ReportTableColumnKind.Comments)
        {
          hasComments = true;
          result.Add(FromDto(kind, item.dto, result.Count));
          continue;
        }

        if (!presentNonComment.Add(kind))
          continue;

        result.Add(FromDto(kind, item.dto, result.Count));
      }

      // Новые kinds из DefaultOrder, которых ещё нет в сохранённом — в конец, в дефолтном порядке.
      foreach (ReportTableColumnKind kind in DefaultOrder)
      {
        if (kind == ReportTableColumnKind.Comments)
        {
          if (hasComments)
            continue;

          var allComments = new ReportTableColumnConfig
          {
            Kind = ReportTableColumnKind.Comments,
            Visible = false,
            DisplayName = string.Empty,
            Order = result.Count,
            TextAlign = ReportTableTextAlign.Left,
            CommentScope = ReportTableCommentScope.All,
            ShowCommentAuthor = true,
            ShowCommentDate = true,
            ShowCommentTime = false
          };
          allComments.EnsureId();
          result.Add(allComments);
          hasComments = true;
          continue;
        }

        if (presentNonComment.Contains(kind))
          continue;

        var config = new ReportTableColumnConfig
        {
          Kind = kind,
          Visible = DefaultVisible.Contains(kind),
          DisplayName = string.Empty,
          Order = result.Count,
          TextAlign = ReportTableTextAlign.Left,
          CommentScope = ReportTableCommentScope.All,
          ShowCommentAuthor = true,
          ShowCommentDate = true,
          ShowCommentTime = false
        };
        config.EnsureId();
        result.Add(config);
        presentNonComment.Add(kind);
      }

      for (int i = 0; i < result.Count; i++)
        result[i].Order = i;

      return result;
    }

    private static ReportTableColumnConfig FromDto(ReportTableColumnKind kind, ColumnDto dto, int order)
    {
      ReportTableTextAlign align = ReportTableTextAlign.Left;
      if (!string.IsNullOrWhiteSpace(dto.TextAlign))
        Enum.TryParse(dto.TextAlign, true, out align);

      ReportTableCommentScope scope = ReportTableCommentScope.All;
      if (!string.IsNullOrWhiteSpace(dto.CommentScope))
        Enum.TryParse(dto.CommentScope, true, out scope);

      bool isCommentKind = kind == ReportTableColumnKind.Comments
        || kind == ReportTableColumnKind.CommentsAndSnapshot;

      var config = new ReportTableColumnConfig
      {
        Id = string.IsNullOrWhiteSpace(dto.Id) ? null : dto.Id,
        Kind = kind,
        Visible = dto.Visible,
        DisplayName = dto.DisplayName ?? string.Empty,
        Order = order,
        TextAlign = align,
        CommentScope = isCommentKind ? scope : ReportTableCommentScope.All,
        CommentUser = dto.CommentUser ?? string.Empty,
        CommentGroupId = dto.CommentGroupId ?? string.Empty,
        ShowCommentAuthor = dto.ShowCommentAuthor ?? true,
        ShowCommentDate = dto.ShowCommentDate ?? true,
        ShowCommentTime = dto.ShowCommentTime ?? false
      };
      config.EnsureId();
      return config;
    }

    private sealed class ColumnDto
    {
      public string Id { get; set; }
      public string Kind { get; set; }
      public bool Visible { get; set; }
      public string DisplayName { get; set; }
      public int Order { get; set; }
      public string TextAlign { get; set; }
      public string CommentScope { get; set; }
      public string CommentUser { get; set; }
      public string CommentGroupId { get; set; }
      public bool? ShowCommentAuthor { get; set; }
      public bool? ShowCommentDate { get; set; }
      public bool? ShowCommentTime { get; set; }
    }
  }
}
