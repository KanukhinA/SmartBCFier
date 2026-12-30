using Bcfier.Data;
using Xunit;

namespace Bcfier.Tests
{
  public class BcfAutomationProtocolTests
  {
    [Fact]
    public void IsJsonCommand_DistinguishesJsonFromLegacyOpen()
    {
      Assert.True(BcfAutomationProtocol.IsJsonCommand("{\"cmd\":\"ping\"}"));
      Assert.True(BcfAutomationProtocol.IsJsonCommand("  {\"cmd\":\"reload_bcf\"}"));
      Assert.False(BcfAutomationProtocol.IsJsonCommand("OPEN"));
      Assert.False(BcfAutomationProtocol.IsJsonCommand(""));
      Assert.False(BcfAutomationProtocol.IsJsonCommand(null));
    }

    [Fact]
    public void TryParseRequest_ParsesCaptureViewpointWithElements()
    {
      string json = "{\"cmd\":\"CAPTURE_VIEWPOINT\",\"id\":\"42\",\"pixelSize\":1200,\"captureSnapshot\":true,\"elements\":[{\"elementId\":101,\"linkInstanceId\":0},{\"elementId\":202,\"linkInstanceId\":55}]}";

      bool ok = BcfAutomationProtocol.TryParseRequest(json, out BcfAutomationRequest req, out string error);

      Assert.True(ok, error);
      Assert.NotNull(req);
      Assert.Equal(BcfAutomationProtocol.CmdCaptureViewpoint, req.Cmd);
      Assert.Equal("42", req.Id);
      Assert.Equal(1200, req.PixelSize);
      Assert.True(req.CaptureSnapshot);
      Assert.Equal(2, req.Elements.Count);
      Assert.Equal(101, req.Elements[0].ElementId);
      Assert.Equal(55, req.Elements[1].LinkInstanceId);
    }

    [Fact]
    public void TryParseRequest_FailsWhenCmdMissingOrInvalidJson()
    {
      Assert.False(BcfAutomationProtocol.TryParseRequest("{\"id\":\"1\"}", out _, out _));
      Assert.False(BcfAutomationProtocol.TryParseRequest("{bad json", out _, out _));
    }

    [Fact]
    public void SerializeResponse_ProducesSingleLineCamelCaseJson()
    {
      var resp = BcfAutomationResponse.Fail("req-7", "DIRTY_UNSAVED", "Unsaved edits");
      string line = BcfAutomationProtocol.SerializeResponse(resp);

      Assert.DoesNotContain("\n", line);
      Assert.Contains("\"ok\":false", line);
      Assert.Contains("\"id\":\"req-7\"", line);
      Assert.Contains("\"protocolVersion\":1", line);
      Assert.Contains("\"errorCode\":\"DIRTY_UNSAVED\"", line);
    }
  }
}
