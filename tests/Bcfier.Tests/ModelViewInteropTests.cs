using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Xunit;

namespace Bcfier.Tests
{
  public class ModelViewClipMathTests
  {
    [Fact]
    public void CreateSectionOrientedBoxFrom3DBox_PicksDepthByLook_EvenIfAxesPermuted()
    {
      // Как после ClippingPlanes: оси переставлены (глубина оказалась в BasisZ, не Y).
      var box3d = new ModelViewClipMath.OrientedBox
      {
        Origin = new ModelViewClipMath.Vec3(100, 200, 50),
        BasisX = ModelViewClipMath.Vec3.UnitX,   // ширина
        BasisY = ModelViewClipMath.Vec3.UnitZ,   // высота (переставлена)
        BasisZ = ModelViewClipMath.Vec3.UnitY,   // глубина (переставлена)
        Min = new ModelViewClipMath.Vec3(-8, -4, -1),
        Max = new ModelViewClipMath.Vec3(8, 4, 11) // глубина по Z локально = 12
      };

      var look = new ModelViewClipMath.Vec3(0, 1, 0); // смотрим вдоль +Y
      ModelViewClipMath.OrientedBox section = ModelViewClipMath.CreateSectionOrientedBoxFrom3DBox(
        box3d, look, ModelViewClipMath.Vec3.UnitZ);

      Assert.NotNull(section);
      Assert.True(ModelViewClipMath.Dot(section.BasisZ, look) > 0.95);
      Assert.True(ModelViewClipMath.Dot(section.BasisY, ModelViewClipMath.Vec3.UnitZ) > 0.95);
      Assert.Equal(0, section.Min.Z, 6);
      Assert.Equal(12, section.Max.Z, 6); // секущий диапазон
      Assert.Equal(16, section.Max.X - section.Min.X, 6);
      Assert.Equal(8, section.Max.Y - section.Min.Y, 6);
    }

    [Fact]
    public void CreateSectionOrientedBoxFrom3DBox_FlipsDepthToMatchLook()
    {
      var box3d = new ModelViewClipMath.OrientedBox
      {
        Origin = ModelViewClipMath.Vec3.Zero,
        BasisX = ModelViewClipMath.Vec3.UnitX,
        BasisY = ModelViewClipMath.Vec3.UnitY,
        BasisZ = ModelViewClipMath.Vec3.UnitZ,
        Min = new ModelViewClipMath.Vec3(-5, -2, -3),
        Max = new ModelViewClipMath.Vec3(5, 10, 3) // depth along Y = 12
      };

      // Look против BasisY → ось должна развернуться
      var look = new ModelViewClipMath.Vec3(0, -1, 0);
      ModelViewClipMath.OrientedBox section = ModelViewClipMath.CreateSectionOrientedBoxFrom3DBox(
        box3d, look);

      Assert.NotNull(section);
      Assert.True(ModelViewClipMath.Dot(section.BasisZ, look) > 0.95);
      Assert.Equal(0, section.Min.Z, 6);
      Assert.Equal(12, section.Max.Z, 6);
    }

    [Fact]
    public void CreateSectionBoxFromCrop_ProducesPositiveExtentsAndSixFaces()
    {
      var cropOrigin = new ModelViewClipMath.Vec3(10, 20, 5);
      var cropBasisX = ModelViewClipMath.Vec3.UnitX;
      var cropBasisY = ModelViewClipMath.Vec3.UnitZ;
      var cropBasisZ = ModelViewClipMath.Vec3.UnitY;
      var cropMin = new ModelViewClipMath.Vec3(-4, -3, -1);
      var cropMax = new ModelViewClipMath.Vec3(4, 3, 1);

      ModelViewClipMath.OrientedBox box = ModelViewClipMath.CreateSectionBoxFromCrop(
        cropOrigin, cropBasisX, cropBasisY, cropBasisZ, cropMin, cropMax, farClip: 12);

      Assert.NotNull(box);
      Assert.True(box.Max.X - box.Min.X > 1e-6);
      Assert.True(box.Max.Y - box.Min.Y > 1e-6);
      Assert.True(box.Max.Z - box.Min.Z > 1e-6);

      var faces = ModelViewClipMath.GetOutwardFaces(box);
      Assert.Equal(6, faces.Count);

      // Три пары почти противоположных нормалей
      int oppositePairs = 0;
      for (int i = 0; i < faces.Count; i++)
      {
        for (int j = i + 1; j < faces.Count; j++)
        {
          double dot = ModelViewClipMath.Dot(faces[i].outward, faces[j].outward);
          if (dot < -0.95)
            oppositePairs++;
        }
      }

      Assert.Equal(3, oppositePairs);
    }

    [Fact]
    public void AlignCameraLikeSection_EyeLooksAlongNegatedViewDirection()
    {
      var box = new ModelViewClipMath.OrientedBox
      {
        Origin = ModelViewClipMath.Vec3.Zero,
        BasisX = ModelViewClipMath.Vec3.UnitX,
        BasisY = ModelViewClipMath.Vec3.UnitY,
        BasisZ = ModelViewClipMath.Vec3.UnitZ,
        Min = new ModelViewClipMath.Vec3(-2, -2, -2),
        Max = new ModelViewClipMath.Vec3(2, 2, 2)
      };

      var viewDirection = new ModelViewClipMath.Vec3(0, 1, 0);
      ModelViewClipMath.CameraPose pose = ModelViewClipMath.AlignCameraLikeSection(
        viewDirection,
        ModelViewClipMath.Vec3.UnitZ,
        ModelViewClipMath.Vec3.Zero,
        box,
        viewHeight: 8);

      Assert.NotNull(pose);
      Assert.True(pose.ViewHeight > 0);

      // Forward = −ViewDirection; eye смещён вдоль ViewDirection от центра
      Assert.True(ModelViewClipMath.Dot(pose.Forward, viewDirection) < -0.95);
      Assert.True(pose.Eye.Y > 0);

      double collinear = Math.Abs(ModelViewClipMath.Dot(
        ModelViewClipMath.NormalizeOrFallback(pose.Forward, ModelViewClipMath.Vec3.UnitY),
        ModelViewClipMath.NormalizeOrFallback(pose.Up, ModelViewClipMath.Vec3.UnitZ)));
      Assert.True(collinear < 0.2);
    }

    [Fact]
    public void CreatePlanBoxFromCrop_UsesDepthRange()
    {
      ModelViewClipMath.OrientedBox box = ModelViewClipMath.CreatePlanBoxFromCrop(
        ModelViewClipMath.Vec3.Zero,
        ModelViewClipMath.Vec3.UnitX,
        ModelViewClipMath.Vec3.UnitY,
        ModelViewClipMath.Vec3.UnitZ,
        new ModelViewClipMath.Vec3(-5, -4, 0),
        new ModelViewClipMath.Vec3(5, 4, 0),
        depthMin: -3,
        depthMax: 7);

      Assert.NotNull(box);
      Assert.Equal(-5, box.Min.X, 6);
      Assert.Equal(5, box.Max.X, 6);
      Assert.Equal(-3, box.Min.Z, 6);
      Assert.Equal(7, box.Max.Z, 6);
      Assert.Equal(8, ModelViewClipMath.GetOrientedBoxVertices(box).Length);
    }
  }

  public class ViewpointOpenStrategyTests
  {
    [Fact]
    public void Resolve_Associated_SheetFound_OpensSheetEvenIfOrthoPresent()
    {
      Assert.Equal(
        ViewpointOpenAction.OpenSheetView,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Associated,
          hasSheetCamera: true,
          sheetViewFound: true,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false));
    }

    [Fact]
    public void Resolve_Orthogonal3D_SheetFound_StillOpens3D()
    {
      Assert.Equal(
        ViewpointOpenAction.OpenOrthogonal3D,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Orthogonal3D,
          hasSheetCamera: true,
          sheetViewFound: true,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false));
    }

    [Fact]
    public void Resolve_Associated_SheetMissing_PlanWithElevation_PicksPlan()
    {
      Assert.Equal(
        ViewpointOpenAction.PickPlanByElevation,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Associated,
          hasSheetCamera: true,
          sheetViewFound: false,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false,
          viewKind: "FloorPlan",
          hasElevation: true,
          hasClippingPlanes: true));
    }

    [Fact]
    public void Resolve_Associated_SheetMissing_SectionWithClipping_CreatesSection()
    {
      Assert.Equal(
        ViewpointOpenAction.CreateTemporarySection,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Associated,
          hasSheetCamera: true,
          sheetViewFound: false,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false,
          viewKind: "Section",
          hasElevation: false,
          hasClippingPlanes: true));
    }

    [Fact]
    public void Resolve_Associated_SheetMissing_ElevationWithClipping_CreatesSection()
    {
      Assert.Equal(
        ViewpointOpenAction.CreateTemporarySection,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Associated,
          hasSheetCamera: true,
          sheetViewFound: false,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false,
          viewKind: "Elevation",
          hasElevation: false,
          hasClippingPlanes: true));
    }

    [Fact]
    public void Resolve_Associated_SheetMissing_PlanWithoutElevation_ButOrtho_PicksPlan()
    {
      Assert.Equal(
        ViewpointOpenAction.PickPlanByElevation,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Associated,
          hasSheetCamera: true,
          sheetViewFound: false,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false,
          viewKind: "FloorPlan",
          hasElevation: false,
          hasClippingPlanes: true));
    }

    [Fact]
    public void Resolve_Associated_SheetMissing_NoViewKind_Opens3D()
    {
      Assert.Equal(
        ViewpointOpenAction.OpenOrthogonal3D,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Associated,
          hasSheetCamera: true,
          sheetViewFound: false,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false));
    }

    /// <summary>
    /// Снимок с 3D: нет SheetCamera/ViewKind, есть Ortho + ClippingPlanes от рамки 3D —
    /// должен открываться 3D, а не временный разрез.
    /// </summary>
    [Fact]
    public void Resolve_Associated_Pure3D_WithClipping_NoViewKind_Opens3D()
    {
      Assert.Equal(
        ViewpointOpenAction.OpenOrthogonal3D,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Associated,
          hasSheetCamera: false,
          sheetViewFound: false,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false,
          viewKind: null,
          hasElevation: false,
          hasClippingPlanes: true));
    }

    [Fact]
    public void Resolve_Associated_SheetMissing_WithoutCamera_Notifies()
    {
      Assert.Equal(
        ViewpointOpenAction.NotifySheetViewMissing,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Associated,
          hasSheetCamera: true,
          sheetViewFound: false,
          hasOrthogonalCamera: false,
          hasPerspectiveCamera: false));
    }

    [Fact]
    public void Resolve_Orthogonal3D_OnlySheet_Notifies()
    {
      Assert.Equal(
        ViewpointOpenAction.NotifySheetViewMissing,
        ViewpointOpenStrategy.Resolve(
          ViewpointOpenMode.Orthogonal3D,
          hasSheetCamera: true,
          sheetViewFound: false,
          hasOrthogonalCamera: false,
          hasPerspectiveCamera: false));
    }

    [Fact]
    public void Resolve_OnlyOrtho_Opens3D()
    {
      Assert.Equal(
        ViewpointOpenAction.OpenOrthogonal3D,
        ViewpointOpenStrategy.Resolve(
          hasSheetCamera: false,
          sheetViewFound: false,
          hasOrthogonalCamera: true,
          hasPerspectiveCamera: false));
    }

    [Fact]
    public void Resolve_Nothing_ReturnsNone()
    {
      Assert.Equal(
        ViewpointOpenAction.None,
        ViewpointOpenStrategy.Resolve(
          hasSheetCamera: false,
          sheetViewFound: false,
          hasOrthogonalCamera: false,
          hasPerspectiveCamera: false));
    }

    [Fact]
    public void IsPlanViewKind_RecognizesPlans()
    {
      Assert.True(ViewpointOpenStrategy.IsPlanViewKind("FloorPlan"));
      Assert.True(ViewpointOpenStrategy.IsPlanViewKind("CeilingPlan"));
      Assert.True(ViewpointOpenStrategy.IsPlanViewKind("EngineeringPlan"));
      Assert.False(ViewpointOpenStrategy.IsPlanViewKind("Section"));
      Assert.False(ViewpointOpenStrategy.IsPlanViewKind(null));
    }

    [Fact]
    public void IsSectionViewKind_RecognizesSectionAndElevation()
    {
      Assert.True(ViewpointOpenStrategy.IsSectionViewKind("Section"));
      Assert.True(ViewpointOpenStrategy.IsSectionViewKind("Elevation"));
      Assert.False(ViewpointOpenStrategy.IsSectionViewKind("FloorPlan"));
    }
  }

  public class PlanElevationPickerLogicTests
  {
    [Fact]
    public void FilterAndSort_OrdersByDeltaThenName()
    {
      var plans = new[]
      {
        new PlanElevationCandidate { Key = "1", Name = "B", ElevationMeters = 5.0 },
        new PlanElevationCandidate { Key = "2", Name = "A", ElevationMeters = 3.2 },
        new PlanElevationCandidate { Key = "3", Name = "C", ElevationMeters = 3.1 },
        new PlanElevationCandidate { Key = "4", Name = "Far", ElevationMeters = 20.0 }
      };

      IReadOnlyList<PlanElevationListItem> result = PlanElevationPickerLogic.FilterAndSort(
        plans, targetMeters: 3.0, rangeMeters: PlanElevationPickerLogic.DefaultRangeMeters);

      Assert.Equal(3, result.Count);
      Assert.Equal("C", result[0].Name);
      Assert.Equal("A", result[1].Name);
      Assert.Equal("B", result[2].Name);
      Assert.True(result[0].DeltaMeters <= result[1].DeltaMeters);
    }

    [Fact]
    public void FilterAndSort_DefaultRangeIsThreeMeters()
    {
      var plans = new[]
      {
        new PlanElevationCandidate { Key = "1", Name = "Near", ElevationMeters = 5.9 },
        new PlanElevationCandidate { Key = "2", Name = "Out", ElevationMeters = 6.1 }
      };

      IReadOnlyList<PlanElevationListItem> result = PlanElevationPickerLogic.FilterAndSort(
        plans, targetMeters: 3.0, rangeMeters: PlanElevationPickerLogic.DefaultRangeMeters);

      Assert.Single(result);
      Assert.Equal("Near", result[0].Name);
    }

    [Fact]
    public void FindExactMatches_UsesFiftyMillimeters()
    {
      var plans = new[]
      {
        new PlanElevationCandidate { Key = "1", Name = "Exact", ElevationMeters = 10.04 },
        new PlanElevationCandidate { Key = "2", Name = "No", ElevationMeters = 10.06 }
      };

      IReadOnlyList<PlanElevationListItem> exact = PlanElevationPickerLogic.FindExactMatches(
        plans, targetMeters: 10.0);

      Assert.Single(exact);
      Assert.Equal("Exact", exact[0].Name);
    }

    [Fact]
    public void ClampRange_RespectsMinMax()
    {
      Assert.Equal(PlanElevationPickerLogic.MinRangeMeters, PlanElevationPickerLogic.ClampRangeMeters(0.01));
      Assert.Equal(PlanElevationPickerLogic.MaxRangeMeters, PlanElevationPickerLogic.ClampRangeMeters(100));
      Assert.Equal(PlanElevationPickerLogic.DefaultRangeMeters, PlanElevationPickerLogic.ClampRangeMeters(double.NaN));
    }
  }

  public class SheetCameraViewMatchTests
  {
    [Fact]
    public void IsSameView_RejectsIdCollisionWhenNamesDiffer()
    {
      Assert.False(SheetCameraViewMatch.IsSameView(
        candidateId: 42,
        candidateName: "3D View",
        sheetId: 42,
        sheetName: "Level 1"));
    }

    [Fact]
    public void IsSameView_AcceptsMatchingNameInOtherModel()
    {
      Assert.True(SheetCameraViewMatch.IsSameView(
        candidateId: 999,
        candidateName: "Level 1",
        sheetId: 42,
        sheetName: "Level 1"));
    }

    [Fact]
    public void IsSameView_AcceptsIdAndName()
    {
      Assert.True(SheetCameraViewMatch.IsSameView(
        candidateId: 42,
        candidateName: "Level 1",
        sheetId: 42,
        sheetName: "Level 1"));
    }

    [Fact]
    public void MatchesViewKind_PlanDoesNotMatchSection()
    {
      Assert.False(SheetCameraViewMatch.MatchesViewKind("FloorPlan", "Section"));
      Assert.True(SheetCameraViewMatch.MatchesViewKind("FloorPlan", "FloorPlan"));
      Assert.True(SheetCameraViewMatch.MatchesViewKind("FloorPlan", "EngineeringPlan"));
    }

    [Fact]
    public void MatchesViewKind_ElevationDoesNotMatchSection()
    {
      Assert.False(SheetCameraViewMatch.MatchesViewKind("Elevation", "Section"));
      Assert.False(SheetCameraViewMatch.MatchesViewKind("Section", "Elevation"));
      Assert.True(SheetCameraViewMatch.MatchesViewKind("Elevation", "Elevation"));
      Assert.True(SheetCameraViewMatch.MatchesViewKind("Section", "Section"));
    }
  }

  public class BcfTemporarySectionNamingTests
  {
    [Fact]
    public void BuildName_UsesPrefixAndSanitizedUser()
    {
      Assert.Equal(
        "Вр_Р_Разрез_Из BCF_Ivanov",
        BcfTemporarySectionNaming.BuildName("DOMAIN\\Ivanov"));
    }

    [Fact]
    public void BuildName_EmptyUser_UsesFallback()
    {
      Assert.Equal(
        "Вр_Р_Разрез_Из BCF_Пользователь",
        BcfTemporarySectionNaming.BuildName(""));
    }
  }

  public class ModelViewInteropVisinfoTests
  {
    [Fact]
    public void Serialize_Deserialize_PreservesOrthoClippingAndSheetCamera()
    {
      var original = new VisualizationInfo
      {
        OrthogonalCamera = new OrthogonalCamera
        {
          CameraViewPoint = { X = 1.5, Y = 2.5, Z = 3.5 },
          CameraDirection = { X = 0, Y = -1, Z = 0 },
          CameraUpVector = { X = 0, Y = 0, Z = 1 },
          ViewToWorldScale = 4.2,
          AspectRatio = 16.0 / 9.0,
          AspectRatioSpecified = true
        },
        ClippingPlanes = new[]
        {
          new ClippingPlane
          {
            Location = new Bcfier.Bcf.Bcf2.Point { X = 0, Y = 0, Z = 0 },
            Direction = new Direction { X = 1, Y = 0, Z = 0 }
          },
          new ClippingPlane
          {
            Location = new Bcfier.Bcf.Bcf2.Point { X = 10, Y = 0, Z = 0 },
            Direction = new Direction { X = -1, Y = 0, Z = 0 }
          }
        },
        SheetCamera = new SheetCamera
        {
          SheetID = 42,
          SheetName = "Plan A",
          ViewKind = "FloorPlan",
          Elevation = 12.5,
          ElevationSpecified = true,
          TopLeft = new Bcfier.Bcf.Bcf2.Point { X = 1, Y = 2, Z = 3 },
          BottomRight = new Bcfier.Bcf.Bcf2.Point { X = 4, Y = 5, Z = 6 }
        }
      };

      // Как BcfWriter: SheetCamera не в .bcfv (Zoom), а в sidecar.
      string dir = Path.Combine(Path.GetTempPath(), "bcfier-sheetcam-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      try
      {
        string bcfv = Path.Combine(dir, "viewpoint.bcfv");
        var serializer = new XmlSerializer(typeof(VisualizationInfo));
        SheetCamera sheet = original.SheetCamera;
        original.SheetCamera = null;
        using (var stream = File.Create(bcfv))
          serializer.Serialize(stream, original);
        original.SheetCamera = sheet;
        SheetCameraStore.WriteSidecar(bcfv, sheet);

        string xml = File.ReadAllText(bcfv);
        Assert.Contains("<OrthogonalCamera>", xml);
        Assert.Contains("<ClippingPlanes>", xml);
        Assert.DoesNotContain("<SheetCamera>", xml);
        Assert.Contains("ViewToWorldScale", xml);
        Assert.Contains("<AspectRatio>1.777", xml);

        Assert.True(File.Exists(SheetCameraStore.SidecarPathForViewpoint(bcfv)));

        VisualizationInfo loaded;
        using (var stream = File.OpenRead(bcfv))
          loaded = (VisualizationInfo)serializer.Deserialize(stream);
        SheetCameraStore.TryAttachFromSidecar(bcfv, loaded);

        Assert.NotNull(loaded.OrthogonalCamera);
        Assert.Equal(1.5, loaded.OrthogonalCamera.CameraViewPoint.X, 6);
        Assert.Equal(4.2, loaded.OrthogonalCamera.ViewToWorldScale, 6);
        Assert.True(loaded.OrthogonalCamera.AspectRatioSpecified);
        Assert.Equal(16.0 / 9.0, loaded.OrthogonalCamera.AspectRatio, 6);
        Assert.NotNull(loaded.ClippingPlanes);
        Assert.Equal(2, loaded.ClippingPlanes.Length);
        Assert.NotNull(loaded.SheetCamera);
        Assert.Equal(42, loaded.SheetCamera.SheetID);
        Assert.Equal("Plan A", loaded.SheetCamera.SheetName);
        Assert.Equal("FloorPlan", loaded.SheetCamera.ViewKind);
        Assert.True(loaded.SheetCamera.ElevationSpecified);
        Assert.Equal(12.5, loaded.SheetCamera.Elevation, 6);
      }
      finally
      {
        try { Directory.Delete(dir, true); } catch { /* temp */ }
      }
    }

    [Fact]
    public void LegacyVisualizationInfo_WithEmbeddedSheetCamera_StillLoads()
    {
      const string xml = @"<?xml version=""1.0""?>
<VisualizationInfo>
  <OrthogonalCamera>
    <CameraViewPoint><X>5</X><Y>0</Y><Z>0</Z></CameraViewPoint>
    <CameraDirection><X>-1</X><Y>0</Y><Z>0</Z></CameraDirection>
    <CameraUpVector><X>0</X><Y>0</Y><Z>1</Z></CameraUpVector>
    <ViewToWorldScale>5</ViewToWorldScale>
  </OrthogonalCamera>
  <SheetCamera>
    <SheetID>7</SheetID>
    <SheetName>Old</SheetName>
    <ViewKind>FloorPlan</ViewKind>
  </SheetCamera>
</VisualizationInfo>";

      var serializer = new XmlSerializer(typeof(VisualizationInfo));
      VisualizationInfo loaded;
      using (var reader = new StringReader(xml))
        loaded = (VisualizationInfo)serializer.Deserialize(reader);

      Assert.NotNull(loaded.OrthogonalCamera);
      Assert.Equal(5, loaded.OrthogonalCamera.ViewToWorldScale, 6);
      Assert.NotNull(loaded.SheetCamera);
      Assert.Equal(7, loaded.SheetCamera.SheetID);
    }

    [Fact]
    public void XmlWithoutSheetCamera_StillLoadsStandardCamera()
    {
      const string xml = @"<?xml version=""1.0"" encoding=""utf-16""?>
<VisualizationInfo xmlns:xsi=""http://www.w3.org/2001/XMLSchema-instance"" xmlns:xsd=""http://www.w3.org/2001/XMLSchema"">
  <OrthogonalCamera>
    <CameraViewPoint><X>0</X><Y>0</Y><Z>10</Z></CameraViewPoint>
    <CameraDirection><X>0</X><Y>0</Y><Z>-1</Z></CameraDirection>
    <CameraUpVector><X>0</X><Y>1</Y><Z>0</Z></CameraUpVector>
    <ViewToWorldScale>5</ViewToWorldScale>
  </OrthogonalCamera>
  <ClippingPlanes>
    <ClippingPlane>
      <Location><X>0</X><Y>0</Y><Z>0</Z></Location>
      <Direction><X>0</X><Y>0</Y><Z>1</Z></Direction>
    </ClippingPlane>
  </ClippingPlanes>
</VisualizationInfo>";

      var serializer = new XmlSerializer(typeof(VisualizationInfo));
      VisualizationInfo loaded;
      using (var reader = new StringReader(xml))
        loaded = (VisualizationInfo)serializer.Deserialize(reader);

      Assert.NotNull(loaded.OrthogonalCamera);
      Assert.Equal(5, loaded.OrthogonalCamera.ViewToWorldScale, 6);
      Assert.Null(loaded.SheetCamera);
      Assert.Single(loaded.ClippingPlanes);
    }
  }
}
