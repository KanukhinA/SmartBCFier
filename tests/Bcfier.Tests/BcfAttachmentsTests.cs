using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.CustomFields;
using Bcfier.Data.Utils;
using Xunit;

namespace Bcfier.Tests
{
  public class BcfAttachmentsTests
  {
    [Fact]
    public void AttachImage_CreatesPngSnapshotUnder1500()
    {
      var bcf = CreateEmptyBcf();
      Markup issue = bcf.Issues[0];
      string source = CreateLargePng(2000, 1200);

      try
      {
        ViewPoint view = BcfImageAttachment.AttachFromFile(bcf, issue, source);
        Assert.NotNull(view);
        Assert.True(File.Exists(view.SnapshotPath));
        Assert.EndsWith(".png", view.Snapshot, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(view.Snapshot, Path.GetFileName(view.SnapshotPath));

        using (var img = Image.FromFile(view.SnapshotPath))
        {
          Assert.True(img.Width <= ImagingUtils.BcfMaxPixelSize);
          Assert.True(img.Height <= ImagingUtils.BcfMaxPixelSize);
        }

        Assert.Single(issue.Viewpoints);
        Assert.Equal("snapshot.png", view.Snapshot);
        Assert.Equal("viewpoint.bcfv", view.Viewpoint);
      }
      finally
      {
        TryDelete(source);
        TryDeleteDir(bcf.TempPath);
      }
    }

    [Fact]
    public void Write_Read_Bcf30_PreservesFileAndUrlAttachments_AndCustomFieldsInDocumentsXml()
    {
      UserSettings.Set(BcfVersionReader.WriteVersionSettingKey, "3.0");
      var bcf = CreateEmptyBcf();
      Markup issue = bcf.Issues[0];
      string docFile = CreateTextFile("notes.txt", "hello attachment");
      string path = Path.Combine(Path.GetTempPath(), "bcfier-att-" + Guid.NewGuid().ToString("N") + ".bcfzip");

      try
      {
        BcfDocumentsStore.AttachFileToTopic(bcf, issue, docFile, "note");
        BcfDocumentsStore.AttachUrlToTopic(bcf, issue, "https://example.com/spec.pdf", "spec");

        bcf.ReportLevelCustomFields.Add(new CustomFieldValue
        {
          Id = "f1",
          Name = "Project",
          Value = "Demo"
        });
        CustomFieldsXmlStore.SaveCanonical(bcf, bcf.ReportLevelCustomFields, bcf.DocumentSettings);

        Assert.True(BcfWriter.Save(bcf, path));

        using (var archive = ZipFile.OpenRead(path))
        {
          Assert.NotNull(archive.GetEntry("documents.xml"));
          var docsXml = archive.GetEntry("documents.xml");
          using (var reader = new StreamReader(docsXml.Open()))
          {
            string xml = reader.ReadToEnd();
            Assert.Contains("custom-fields.xml", xml);
            Assert.Contains("notes.txt", xml);
          }

          // Guid-named document files under Documents/
          Assert.Contains(archive.Entries, e =>
            e.FullName.StartsWith("Documents/", StringComparison.OrdinalIgnoreCase)
            && !e.FullName.EndsWith("/")
            && !e.FullName.EndsWith("custom-fields.xml", StringComparison.OrdinalIgnoreCase)
            && e.FullName != "Documents/custom-fields.xml");
        }

        var loaded = BcfReader.Open(path);
        Assert.Single(loaded.Issues);
        var atts = loaded.Issues[0].Topic.Attachments;
        Assert.Equal(2, atts.Count);
        Assert.Contains(atts, a => !a.IsExternal && a.DisplayName == "notes.txt");
        Assert.Contains(atts, a => a.IsExternal && a.Url == "https://example.com/spec.pdf");

        Assert.Contains(loaded.ProjectDocuments, d => d.IsCustomFields);
        Assert.Contains(loaded.ReportLevelCustomFields, f => f.Name == "Project" && f.Value == "Demo");
      }
      finally
      {
        UserSettings.Set(BcfVersionReader.WriteVersionSettingKey, "3.0");
        TryDelete(docFile);
        TryDelete(path);
        TryDeleteDir(bcf.TempPath);
      }
    }

    [Fact]
    public void Write_Read_Bcf21_UsesRelativeDocumentPaths()
    {
      UserSettings.Set(BcfVersionReader.WriteVersionSettingKey, "2.1");
      var bcf = CreateEmptyBcf();
      Markup issue = bcf.Issues[0];
      string docFile = CreateTextFile("report.docx", "docx-bytes");
      string path = Path.Combine(Path.GetTempPath(), "bcfier-att21-" + Guid.NewGuid().ToString("N") + ".bcfzip");

      try
      {
        BcfDocumentsStore.AttachFileToTopic(bcf, issue, docFile);
        BcfDocumentsStore.AttachUrlToTopic(bcf, issue, "https://example.com/a");

        Assert.True(BcfWriter.Save(bcf, path));

        using (var archive = ZipFile.OpenRead(path))
        {
          Assert.Null(archive.GetEntry("documents.xml"));
          Assert.NotNull(archive.GetEntry("Documents/report.docx"));

          string markupEntryName = archive.Entries
            .First(e => e.FullName.EndsWith("markup.bcf", StringComparison.OrdinalIgnoreCase))
            .FullName;
          using (var reader = new StreamReader(archive.GetEntry(markupEntryName).Open()))
          {
            string markup = reader.ReadToEnd();
            Assert.Contains("../Documents/report.docx", markup.Replace('\\', '/'));
            Assert.Contains("isExternal=\"true\"", markup);
            Assert.Contains("https://example.com/a", markup);
          }
        }

        var loaded = BcfReader.Open(path);
        Assert.Equal(2, loaded.Issues[0].Topic.Attachments.Count);
        Assert.Contains(loaded.Issues[0].Topic.Attachments, a => a.DisplayName == "report.docx");
        Assert.Contains(loaded.Issues[0].Topic.Attachments, a => a.IsExternal);
      }
      finally
      {
        UserSettings.Set(BcfVersionReader.WriteVersionSettingKey, "3.0");
        TryDelete(docFile);
        TryDelete(path);
        TryDeleteDir(bcf.TempPath);
      }
    }

    [Fact]
    public void Read_LegacyCustomFieldsXml_WithoutDocumentsXml()
    {
      string tempDir = Path.Combine(Path.GetTempPath(), "bcfier-legacy-cf-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(tempDir);
      string path = Path.Combine(Path.GetTempPath(), "bcfier-legacy-" + Guid.NewGuid().ToString("N") + ".bcfzip");

      try
      {
        File.WriteAllText(Path.Combine(tempDir, "bcf.version"),
          "<Version VersionId=\"3.0\" DetailedVersion=\"3.0\" />", Encoding.UTF8);
        string topicGuid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string topicDir = Path.Combine(tempDir, topicGuid);
        Directory.CreateDirectory(topicDir);
        File.WriteAllText(Path.Combine(topicDir, "markup.bcf"),
          $@"<Markup><Topic Guid=""{topicGuid}"" TopicType=""Clash"" TopicStatus=""Open"" Title=""T"" CreationDate=""2020-01-01T00:00:00Z"" CreationAuthor=""a"" /></Markup>",
          Encoding.UTF8);

        string docs = Path.Combine(tempDir, "Documents");
        Directory.CreateDirectory(docs);
        File.WriteAllText(Path.Combine(docs, "custom-fields.xml"),
          @"<?xml version=""1.0"" encoding=""utf-8""?>
<CustomFields>
  <Report>
    <Field Id=""1"" Name=""Site"">North</Field>
  </Report>
</CustomFields>", Encoding.UTF8);

        ZipFile.CreateFromDirectory(tempDir, path);
        var loaded = BcfReader.Open(path);
        Assert.True(loaded.HasCustomFields);
        Assert.Contains(loaded.ReportLevelCustomFields, f => f.Name == "Site" && f.Value == "North");
      }
      finally
      {
        TryDelete(path);
        TryDeleteDir(tempDir);
      }
    }

    private static BcfFile CreateEmptyBcf()
    {
      var issue = new Markup
      {
        Topic = new Topic
        {
          Guid = Guid.NewGuid().ToString().ToLowerInvariant(),
          Title = "Issue",
          TopicType = "Clash",
          TopicStatus = "Open",
          CreationAuthor = "author",
          CreationDate = DateTime.UtcNow
        },
        Viewpoints = new System.Collections.ObjectModel.ObservableCollection<ViewPoint>()
      };
      var bcf = new BcfFile { Filename = "att-test" };
      Directory.CreateDirectory(bcf.TempPath);
      Directory.CreateDirectory(Path.Combine(bcf.TempPath, issue.Topic.Guid));
      bcf.Issues.Add(issue);
      return bcf;
    }

    private static string CreateTextFile(string name, string content)
    {
      string dir = Path.Combine(Path.GetTempPath(), "bcfier-docs-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      string path = Path.Combine(dir, name);
      File.WriteAllText(path, content, Encoding.UTF8);
      return path;
    }

    private static string CreateLargePng(int width, int height)
    {
      string path = Path.Combine(Path.GetTempPath(), "bcfier-img-" + Guid.NewGuid().ToString("N") + ".png");
      using (var bmp = new Bitmap(width, height))
      using (var g = Graphics.FromImage(bmp))
      {
        g.Clear(Color.SteelBlue);
        bmp.Save(path, ImageFormat.Png);
      }
      return path;
    }

    private static void TryDelete(string path)
    {
      try
      {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
          File.Delete(path);
      }
      catch { /* ignore */ }
    }

    private static void TryDeleteDir(string path)
    {
      try
      {
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
          Directory.Delete(path, true);
      }
      catch { /* ignore */ }
    }
  }
}
