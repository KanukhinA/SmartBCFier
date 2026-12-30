using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Bcfier.Data
{
  /// <summary>
  /// Контракт локального JSON-протокола автоматизации Smart BCFier поверх Named Pipe
  /// (<c>SmartBcfier.Revit.{pid}</c>). Совместим с устаревшей текстовой командой <c>OPEN</c>.
  /// Одна строка UTF-8 JSON на запрос → одна строка UTF-8 JSON в ответ (NDJSON).
  /// </summary>
  public static class BcfAutomationProtocol
  {
    public const int CurrentProtocolVersion = 1;

    public const string CmdPing = "ping";
    public const string CmdOpenBcf = "open_bcf";
    public const string CmdReloadBcf = "reload_bcf";
    public const string CmdCaptureViewpoint = "capture_viewpoint";
    public const string CmdOpenViewpoint = "open_viewpoint";

    private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
    {
      ContractResolver = new CamelCasePropertyNamesContractResolver(),
      NullValueHandling = NullValueHandling.Ignore,
      Formatting = Formatting.None
    };

    /// <summary>Возвращает true, если первая строка запроса похожа на JSON-объект.</summary>
    public static bool IsJsonCommand(string firstLine)
    {
      if (string.IsNullOrWhiteSpace(firstLine))
        return false;
      return firstLine.TrimStart().StartsWith("{", StringComparison.Ordinal);
    }

    /// <summary>Разбирает однострочный JSON-запрос.</summary>
    public static bool TryParseRequest(string line, out BcfAutomationRequest request, out string error)
    {
      request = null;
      error = null;

      if (string.IsNullOrWhiteSpace(line))
      {
        error = "Empty request.";
        return false;
      }

      try
      {
        request = JsonConvert.DeserializeObject<BcfAutomationRequest>(line, JsonSettings);
        if (request == null || string.IsNullOrWhiteSpace(request.Cmd))
        {
          error = "Missing required 'cmd' property.";
          request = null;
          return false;
        }

        request.Cmd = request.Cmd.Trim().ToLowerInvariant();
        return true;
      }
      catch (Exception ex)
      {
        error = "Invalid JSON: " + ex.Message;
        return false;
      }
    }

    /// <summary>Сериализует ответ в одну строку JSON.</summary>
    public static string SerializeResponse(BcfAutomationResponse response)
    {
      if (response == null)
        response = BcfAutomationResponse.Fail(null, "INTERNAL_ERROR", "Null response.");

      response.ProtocolVersion = CurrentProtocolVersion;
      return JsonConvert.SerializeObject(response, JsonSettings);
    }
  }

  /// <summary>Входящий JSON-запрос к Smart BCFier IPC.</summary>
  public sealed class BcfAutomationRequest
  {
    public string Cmd { get; set; }
    public string Id { get; set; }

    /// <summary>Путь к .bcf / .bcfzip файлу (open_bcf, reload_bcf, open_viewpoint).</summary>
    public string Path { get; set; }

    /// <summary>Список путей к .bcf / .bcfzip файлам (open_bcf).</summary>
    public List<string> Paths { get; set; }

    /// <summary>Принудительная перезагрузка даже при наличии несохранённых правок (reload_bcf).</summary>
    public bool Force { get; set; }

    /// <summary>GUID топика (open_viewpoint).</summary>
    public string TopicGuid { get; set; }

    /// <summary>GUID точки обзора (open_viewpoint).</summary>
    public string ViewpointGuid { get; set; }

    /// <summary>Путь к файлу viewpoint.bcfv (open_viewpoint).</summary>
    public string BcfvPath { get; set; }

    /// <summary>Содержимое viewpoint.bcfv в виде XML-строки (open_viewpoint).</summary>
    public string BcfvXml { get; set; }

    /// <summary>Папка для сохранения snapshot.png и viewpoint.bcfv (capture_viewpoint).</summary>
    public string OutputDir { get; set; }

    /// <summary>Максимальный размер снимка в пикселях (capture_viewpoint, по умолчанию 1500).</summary>
    public int? PixelSize { get; set; }

    /// <summary>Снимать ли PNG-скриншот через Document.ExportImage (capture_viewpoint, по умолчанию true).</summary>
    public bool? CaptureSnapshot { get; set; }

    /// <summary>Применить изоляцию элементов при открытии точки обзора (open_viewpoint).</summary>
    public bool Isolate { get; set; }

    /// <summary>Режим открытия: "associated" (по умолчанию) или "3d" (open_viewpoint).</summary>
    public string OpenMode { get; set; }

    /// <summary>Список элементов хоста/связей для привязки к viewpoint (capture_viewpoint).</summary>
    public List<BcfAutomationElementRef> Elements { get; set; }
  }

  /// <summary>Ссылка на элемент Revit (хоста или связанного файла).</summary>
  public sealed class BcfAutomationElementRef
  {
    public int ElementId { get; set; }
    public int LinkInstanceId { get; set; }
  }

  /// <summary>Информация об открытом в UI отчёте BCF.</summary>
  public sealed class BcfAutomationOpenFileInfo
  {
    public string Path { get; set; }
    public string Filename { get; set; }
    public bool Dirty { get; set; }
    public int IssueCount { get; set; }
  }

  /// <summary>Исходящий JSON-ответ Smart BCFier IPC.</summary>
  public sealed class BcfAutomationResponse
  {
    public bool Ok { get; set; }
    public string Id { get; set; }
    public int ProtocolVersion { get; set; } = BcfAutomationProtocol.CurrentProtocolVersion;
    public string ErrorCode { get; set; }
    public string Error { get; set; }
    public object Data { get; set; }

    public static BcfAutomationResponse Success(string id, object data = null)
    {
      return new BcfAutomationResponse
      {
        Ok = true,
        Id = id,
        Data = data
      };
    }

    public static BcfAutomationResponse Fail(string id, string errorCode, string error)
    {
      return new BcfAutomationResponse
      {
        Ok = false,
        Id = id,
        ErrorCode = errorCode,
        Error = error
      };
    }
  }
}
