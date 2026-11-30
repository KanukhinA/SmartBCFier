using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Serialization;
using Bcfier.Data;
using Bcfier.Localization;

namespace Bcfier.Bcf.Bcf2
{
  /// <summary>
  /// UI helpers for BCF comments: change notification, soft-delete, edit.
  /// </summary>
  public partial class Comment : INotifyPropertyChanged
  {
    public const string DeletedStatus = "Deleted";

    private static readonly string[] ViewpointEditAuditKeys =
    {
      "ViewEditSnapshotComment",
      "ViewEditElementsComment",
      "ViewEditSnapshotAndElementsComment"
    };

    private bool isEditingField;

    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>True when Status marks the comment as soft-deleted.</summary>
    [XmlIgnore]
    public bool IsDeleted =>
      string.Equals(statusField, DeletedStatus, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Автокомментарий о правке вида/элементов: не пузырь чата, а системная строка.
    /// </summary>
    [XmlIgnore]
    public bool IsSystemEvent => !IsDeleted && LooksLikeViewpointEditAudit(comment1Field);

    /// <summary>True when the comment text was edited after creation (messenger-style).</summary>
    [XmlIgnore]
    public bool IsEdited =>
      !IsDeleted
      && !IsSystemEvent
      && ModifiedDateSpecified
      && Math.Abs((ModifiedDate - Date).TotalSeconds) > 1;

    /// <summary>True when Author matches the current user name.</summary>
    [XmlIgnore]
    public bool IsMine => !IsSystemEvent && IsOwnedByCurrentUser();

    /// <summary>True when the current user may edit or soft-delete this comment.</summary>
    [XmlIgnore]
    public bool CanModify => !IsDeleted && !IsSystemEvent && IsOwnedByCurrentUser();

    /// <summary>Inline edit mode in the chat UI (not persisted).</summary>
    [XmlIgnore]
    public bool IsEditing
    {
      get => isEditingField;
      set
      {
        if (isEditingField == value)
          return;
        isEditingField = value;
        OnPropertyChanged();
      }
    }

    [XmlIgnore]
    public string EditBackup { get; private set; }

    public bool IsOwnedByCurrentUser()
    {
      string current = BcfAuthorContext.ResolveAuthor();
      if (string.IsNullOrWhiteSpace(authorField) || string.IsNullOrWhiteSpace(current))
        return false;
      return string.Equals(authorField.Trim(), current.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public void BeginEdit()
    {
      if (IsSystemEvent)
        return;
      EditBackup = comment1Field;
      IsEditing = true;
    }

    public void CancelEdit()
    {
      Comment1 = EditBackup;
      IsEditing = false;
    }

    public void MarkDeleted(string by)
    {
      Status = DeletedStatus;
      Comment1 = string.Empty;
      ModifiedAuthor = by ?? BcfAuthorContext.ResolveAuthor();
      ModifiedDate = DateTime.UtcNow;
      ModifiedDateSpecified = true;
      IsEditing = false;
      NotifyOwnershipFlags();
    }

    public void ApplyEdit(string text, string by)
    {
      if (IsSystemEvent)
        return;
      Comment1 = text ?? string.Empty;
      ModifiedAuthor = by ?? BcfAuthorContext.ResolveAuthor();
      ModifiedDate = DateTime.UtcNow;
      ModifiedDateSpecified = true;
      IsEditing = false;
      OnPropertyChanged(nameof(IsEdited));
    }

    /// <summary>
    /// Текст совпадает с шаблоном автокомментария правки вида (ru/en), автор в {0}.
    /// </summary>
    public static bool LooksLikeViewpointEditAudit(string text)
    {
      if (string.IsNullOrWhiteSpace(text))
        return false;

      string trimmed = text.Trim();
      foreach (string cultureName in new[] { "ru-RU", "en" })
      {
        CultureInfo culture;
        try { culture = CultureInfo.GetCultureInfo(cultureName); }
        catch { continue; }

        foreach (string key in ViewpointEditAuditKeys)
        {
          if (MatchesAuthorTemplate(trimmed, Loc.Get(key, culture)))
            return true;
        }
      }

      return false;
    }

    private static bool MatchesAuthorTemplate(string text, string template)
    {
      if (string.IsNullOrEmpty(template))
        return false;

      const string placeholder = "{0}";
      int index = template.IndexOf(placeholder, StringComparison.Ordinal);
      if (index < 0)
        return false;

      string prefix = template.Substring(0, index);
      string suffix = template.Substring(index + placeholder.Length);
      if (!string.IsNullOrEmpty(prefix)
          && !text.StartsWith(prefix, StringComparison.Ordinal))
        return false;
      if (!string.IsNullOrEmpty(suffix)
          && !text.EndsWith(suffix, StringComparison.Ordinal))
        return false;

      int authorLength = text.Length - prefix.Length - suffix.Length;
      return authorLength > 0;
    }

    protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private void NotifyOwnershipFlags()
    {
      OnPropertyChanged(nameof(IsDeleted));
      OnPropertyChanged(nameof(IsSystemEvent));
      OnPropertyChanged(nameof(IsEdited));
      OnPropertyChanged(nameof(IsMine));
      OnPropertyChanged(nameof(CanModify));
    }
  }
}
