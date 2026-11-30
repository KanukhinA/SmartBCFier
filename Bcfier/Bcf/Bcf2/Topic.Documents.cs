using System;
using System.Collections.ObjectModel;
using System.Xml.Serialization;
using Bcfier.Bcf;

namespace Bcfier.Bcf.Bcf2
{
  public partial class Topic
  {
    private ObservableCollection<TopicDocumentAttachment> _attachments;

    /// <summary>Вложения topic (файлы и URL). Не сериализуется XmlSerializer'ом — пишет BcfDocumentsStore.</summary>
    [XmlIgnore]
    public ObservableCollection<TopicDocumentAttachment> Attachments
    {
      get
      {
        if (_attachments == null)
          _attachments = new ObservableCollection<TopicDocumentAttachment>();
        return _attachments;
      }
      set => _attachments = value;
    }

    /// <summary>
    /// Дата активности для списка замечаний: ModifiedDate, если он был в BCF,
    /// иначе CreationDate. Нельзя брать ModifiedDate вслепую — конструктор Topic()
    /// ставит UtcNow, а XmlSerializer при отсутствии &lt;ModifiedDate&gt; оставляет это значение
    /// с ModifiedDateSpecified=false (получается «минут назад» от открытия отчёта).
    /// </summary>
    [XmlIgnore]
    public DateTime ActivityDate =>
      ModifiedDateSpecified ? ModifiedDate : CreationDate;
  }
}
