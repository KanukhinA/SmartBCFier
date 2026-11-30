using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Bcfier.Bcf
{
  /// <summary>Документ уровня проекта (Documents/ + documents.xml).</summary>
  public sealed class BcfDocumentEntry : INotifyPropertyChanged
  {
    private string _guid;
    private string _filename;
    private string _description;
    private string _localPath;
    private bool _isCustomFields;

    /// <summary>Guid документа (имя файла на диске в BCF 3.0).</summary>
    public string Guid
    {
      get => _guid;
      set { if (_guid == value) return; _guid = value; OnPropertyChanged(); }
    }

    /// <summary>Отображаемое имя с расширением (Filename в documents.xml).</summary>
    public string Filename
    {
      get => _filename;
      set { if (_filename == value) return; _filename = value; OnPropertyChanged(); }
    }

    public string Description
    {
      get => _description;
      set { if (_description == value) return; _description = value; OnPropertyChanged(); }
    }

    /// <summary>Абсолютный путь к файлу в temp BCF.</summary>
    public string LocalPath
    {
      get => _localPath;
      set { if (_localPath == value) return; _localPath = value; OnPropertyChanged(); }
    }

    public bool IsCustomFields
    {
      get => _isCustomFields;
      set { if (_isCustomFields == value) return; _isCustomFields = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string name = null)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
  }

  /// <summary>Ссылка на документ у topic (DocumentReference).</summary>
  public sealed class TopicDocumentAttachment : INotifyPropertyChanged
  {
    private string _guid;
    private string _documentGuid;
    private string _url;
    private string _description;
    private string _displayName;
    private string _localPath;
    private bool _isExternal;

    /// <summary>Guid самой ссылки DocumentReference.</summary>
    public string Guid
    {
      get => _guid;
      set { if (_guid == value) return; _guid = value; OnPropertyChanged(); }
    }

    /// <summary>Guid вшитого документа (BCF 3.0 DocumentGuid).</summary>
    public string DocumentGuid
    {
      get => _documentGuid;
      set
      {
        if (_documentGuid == value) return;
        _documentGuid = value;
        OnPropertyChanged();
        OnPropertyChanged(nameof(IsExternal));
        OnPropertyChanged(nameof(KindLabel));
      }
    }

    public string Url
    {
      get => _url;
      set
      {
        if (_url == value) return;
        _url = value;
        OnPropertyChanged();
        OnPropertyChanged(nameof(IsExternal));
        OnPropertyChanged(nameof(KindLabel));
        OnPropertyChanged(nameof(DisplayName));
      }
    }

    public string Description
    {
      get => _description;
      set { if (_description == value) return; _description = value; OnPropertyChanged(); }
    }

    public string DisplayName
    {
      get
      {
        if (!string.IsNullOrWhiteSpace(_displayName))
          return _displayName;
        if (IsExternal)
          return string.IsNullOrWhiteSpace(_url) ? _guid : _url;
        return _documentGuid ?? _guid;
      }
      set { if (_displayName == value) return; _displayName = value; OnPropertyChanged(); }
    }

    public string LocalPath
    {
      get => _localPath;
      set { if (_localPath == value) return; _localPath = value; OnPropertyChanged(); }
    }

    public bool IsExternal
    {
      get => _isExternal || !string.IsNullOrWhiteSpace(_url);
      set
      {
        if (_isExternal == value) return;
        _isExternal = value;
        OnPropertyChanged();
        OnPropertyChanged(nameof(KindLabel));
      }
    }

    public string KindLabel => IsExternal
      ? Localization.Loc.DocumentKindUrl
      : Localization.Loc.DocumentKindFile;

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string name = null)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
  }
}
