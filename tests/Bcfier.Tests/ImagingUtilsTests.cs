using System.Collections.Generic;
using System.IO;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data.Utils;
using Xunit;

namespace Bcfier.Tests
{
  public class ImagingUtilsTests
  {
    [Theory]
    [InlineData(null, ImagingUtils.DetailThumbnailPixelWidth)]
    [InlineData("Detail", ImagingUtils.DetailThumbnailPixelWidth)]
    [InlineData("List", ImagingUtils.ListThumbnailPixelWidth)]
    [InlineData("list", ImagingUtils.ListThumbnailPixelWidth)]
    public void ThumbnailWidthFromParameter_ResolvesSize(object parameter, int expected)
    {
      Assert.Equal(expected, ImagingUtils.ThumbnailWidthFromParameter(parameter));
    }

    [Fact]
    public void SnapshotPath_NotifiesHasSnapshot()
    {
      var view = new ViewPoint();
      var names = new List<string>();
      view.PropertyChanged += (_, e) => names.Add(e.PropertyName);

      view.SnapshotPath = Path.Combine(Path.GetTempPath(), "missing-snapshot.png");

      Assert.Contains("SnapshotPath", names);
      Assert.Contains("HasSnapshot", names);
      Assert.False(view.HasSnapshot);
    }
  }
}
