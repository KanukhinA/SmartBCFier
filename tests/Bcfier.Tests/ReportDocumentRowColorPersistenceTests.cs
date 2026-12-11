using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.CustomFields;
using Bcfier.Data.Utils;
using Bcfier.ReportTable;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportDocumentRowColorPersistenceTests
  {
    [Fact]
    public void SaveCanonical_DocumentOnly_WritesRowColorBy()
    {
      string temp = NewTempDir();
      try
      {
        var document = new ReportDocumentSettings
        {
          RowColorBy = ReportRowColorBy.Priority
        };

        CustomFieldsXmlStore.SaveCanonical(temp, Array.Empty<CustomFieldValue>(), document);

        string path = CustomFieldsXmlStore.GetCanonicalPath(temp);
        Assert.True(File.Exists(path));

        XDocument xml = XDocument.Load(path);
        XElement documentEl = xml.Root?.Elements().FirstOrDefault(e =>
          string.Equals(e.Name.LocalName, "Document", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(documentEl);
        Assert.Equal("Priority", (string)documentEl.Attribute("RowColorBy"));
      }
      finally
      {
        TryDeleteDir(temp);
      }
    }

    [Fact]
    public void LoadFromDocuments_DocumentOnly_RestoresRowColorBy()
    {
      string temp = NewTempDir();
      try
      {
        CustomFieldsXmlStore.SaveCanonical(
          temp,
          Array.Empty<CustomFieldValue>(),
          new ReportDocumentSettings { RowColorBy = ReportRowColorBy.TopicStatus });

        CustomFieldsLoadResult loaded = CustomFieldsXmlStore.LoadFromDocuments(temp);
        Assert.Equal(ReportRowColorBy.TopicStatus, loaded.Document.RowColorBy);
        Assert.True(loaded.HasAny);
      }
      finally
      {
        TryDeleteDir(temp);
      }
    }

    [Fact]
    public void LoadFromBcf_GuidDocumentOnly_RestoresRowColorBy()
    {
      var bcf = CreateEmptyBcf();
      try
      {
        bcf.DocumentSettings.RowColorBy = ReportRowColorBy.TopicType;
        CustomFieldsXmlStore.SaveCanonical(bcf, Array.Empty<CustomFieldValue>(), bcf.DocumentSettings);

        // Имитация чтения: реестр Documents уже знает guid-файл custom-fields.
        Assert.Contains(bcf.ProjectDocuments, d => d.IsCustomFields);

        CustomFieldsLoadResult loaded = CustomFieldsXmlStore.LoadFromBcf(bcf);
        Assert.Equal(ReportRowColorBy.TopicType, loaded.Document.RowColorBy);
        Assert.True(loaded.HasAny);
        Assert.False(loaded.HasFields);
      }
      finally
      {
        TryDeleteDir(bcf.TempPath);
      }
    }

    [Fact]
    public void Write_Read_Bcf_PreservesRowColorBy_WithoutCustomFields()
    {
      UserSettings.Set(BcfVersionReader.WriteVersionSettingKey, "3.0");
      var bcf = CreateEmptyBcf();
      string path = Path.Combine(Path.GetTempPath(), "bcfier-rowcolor-" + Guid.NewGuid().ToString("N") + ".bcfzip");

      try
      {
        bcf.DocumentSettings.RowColorBy = ReportRowColorBy.Labels;
        Assert.True(BcfWriter.Save(bcf, path));

        using (ZipArchive archive = ZipFile.OpenRead(path))
        {
          bool found = archive.Entries.Any(e =>
          {
            if (!e.FullName.StartsWith("Documents/", StringComparison.OrdinalIgnoreCase)
                || e.FullName.EndsWith("/", StringComparison.Ordinal))
              return false;
            using (var reader = new StreamReader(e.Open()))
            {
              string xml = reader.ReadToEnd();
              return xml.IndexOf("RowColorBy=\"Labels\"", StringComparison.Ordinal) >= 0;
            }
          });
          Assert.True(found);
        }

        BcfFile loaded = BcfReader.Open(path);
        Assert.Equal(ReportRowColorBy.Labels, loaded.DocumentSettings.RowColorBy);
        Assert.False(loaded.HasCustomFields);
      }
      finally
      {
        UserSettings.Set(BcfVersionReader.WriteVersionSettingKey, "3.0");
        TryDelete(path);
        TryDeleteDir(bcf.TempPath);
      }
    }

    private static BcfFile CreateEmptyBcf()
    {
      var issue = new Markup
      {
        Topic = new Topic
        {
          Guid = Guid.NewGuid().ToString().ToLowerInvariant(),
          Title = "Row color",
          TopicType = "Clash",
          TopicStatus = "Open",
          CreationAuthor = "test",
          CreationDate = DateTime.UtcNow
        },
        Viewpoints = new System.Collections.ObjectModel.ObservableCollection<ViewPoint>()
      };

      var bcf = new BcfFile { Filename = "rowcolor.bcfzip" };
      Directory.CreateDirectory(bcf.TempPath);
      Directory.CreateDirectory(Path.Combine(bcf.TempPath, issue.Topic.Guid));
      bcf.Issues.Add(issue);
      return bcf;
    }

    private static string NewTempDir()
    {
      string dir = Path.Combine(Path.GetTempPath(), "bcfier-rowcolor-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      return dir;
    }

    private static void TryDelete(string path)
    {
      try
      {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
          File.Delete(path);
      }
      catch
      {
      }
    }

    private static void TryDeleteDir(string path)
    {
      try
      {
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
          Directory.Delete(path, recursive: true);
      }
      catch
      {
      }
    }
  }
}
