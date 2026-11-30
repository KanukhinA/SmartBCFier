using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Bcfier.Data.Utils;

namespace Bcfier.BcfServer
{
  /// <summary>Настройки подключения BCFier к совместимому BCF-серверу.</summary>
  public sealed class BcfServerSettings
  {
    public const int DefaultSyncIntervalSeconds = 5;
    public const int MinSyncIntervalSeconds = 2;
    public const int MaxSyncIntervalSeconds = 3600;

    public const string BaseUrlKey = "BcfServerBaseUrl";
    public const string LoginKey = "BcfServerLogin";
    public const string PasswordKey = "BcfServerPassword";
    public const string ProjectIdKey = "BcfServerProjectId";
    public const string ModelIdKey = "BcfServerModelId";
    public const string SyncIntervalKey = "BcfServerSyncIntervalSeconds";

    public string BaseUrl { get; set; } = string.Empty;
    public string Login { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public int SyncIntervalSeconds { get; set; } = DefaultSyncIntervalSeconds;

    public bool HasConnection =>
      !string.IsNullOrWhiteSpace(BaseUrl)
      && !string.IsNullOrWhiteSpace(Login)
      && !string.IsNullOrWhiteSpace(Password);

    public bool HasProject =>
      HasConnection
      && Guid.TryParse(ProjectId, out _);

    /// <summary>Устарело: модель назначается при экспорте по имени модели ФХ, не из настроек UI.</summary>
    public bool HasModel => HasProject && Guid.TryParse(ModelId, out _);

    /// <summary>Добавляет http://, если схема не указана.</summary>
    public static string NormalizeBaseUrl(string baseUrl)
    {
      string trimmed = (baseUrl ?? string.Empty).Trim();
      if (string.IsNullOrEmpty(trimmed))
        return string.Empty;

      if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
          || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        return trimmed;

      return "http://" + trimmed;
    }

    /// <summary>Нормализует интервал синхронизации в допустимый диапазон.</summary>
    public static int NormalizeSyncInterval(int seconds)
    {
      if (seconds < MinSyncIntervalSeconds)
        return DefaultSyncIntervalSeconds;
      if (seconds > MaxSyncIntervalSeconds)
        return MaxSyncIntervalSeconds;
      return seconds;
    }

    public static int ParseSyncInterval(string value)
    {
      if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
        return DefaultSyncIntervalSeconds;
      return NormalizeSyncInterval(seconds);
    }
  }

  /// <summary>Чтение и запись настроек BCF-сервера. Пароль хранится через DPAPI.</summary>
  public static class BcfServerSettingsStore
  {
    public static BcfServerSettings Load()
    {
      var settings = new BcfServerSettings();
      try
      {
        bool migrated = false;
        settings.BaseUrl = BcfServerSettings.NormalizeBaseUrl(
          ReadWithLegacy(BcfServerSettings.BaseUrlKey, "SpServiceBaseUrl", ref migrated));
        settings.Login = ReadWithLegacy(BcfServerSettings.LoginKey, "SpServiceLogin", ref migrated) ?? string.Empty;
        settings.ProjectId = ReadWithLegacy(BcfServerSettings.ProjectIdKey, "SpServiceProjectId", ref migrated) ?? string.Empty;
        settings.ModelId = ReadWithLegacy(BcfServerSettings.ModelIdKey, "SpServiceModelId", ref migrated) ?? string.Empty;
        settings.Password = Unprotect(
          ReadWithLegacy(BcfServerSettings.PasswordKey, "SpServicePassword", ref migrated));
        settings.SyncIntervalSeconds = BcfServerSettings.ParseSyncInterval(
          ReadWithLegacy(BcfServerSettings.SyncIntervalKey, "SpServiceSyncIntervalSeconds", ref migrated));

        if (migrated)
          Save(settings);
      }
      catch
      {
        settings.Password = string.Empty;
      }

      return settings;
    }

    public static void Save(BcfServerSettings settings)
    {
      if (settings == null)
        return;

      UserSettings.Set(BcfServerSettings.BaseUrlKey, BcfServerSettings.NormalizeBaseUrl(settings.BaseUrl));
      UserSettings.Set(BcfServerSettings.LoginKey, (settings.Login ?? string.Empty).Trim());
      UserSettings.Set(BcfServerSettings.PasswordKey, Protect(settings.Password ?? string.Empty));
      UserSettings.Set(BcfServerSettings.ProjectIdKey, (settings.ProjectId ?? string.Empty).Trim());
      UserSettings.Set(BcfServerSettings.ModelIdKey, (settings.ModelId ?? string.Empty).Trim());
      UserSettings.Set(
        BcfServerSettings.SyncIntervalKey,
        BcfServerSettings.NormalizeSyncInterval(settings.SyncIntervalSeconds)
          .ToString(CultureInfo.InvariantCulture));
    }

    private static string ReadWithLegacy(string key, string legacyKey, ref bool migrated)
    {
      string value = UserSettings.Get(key);
      if (!string.IsNullOrEmpty(value))
        return value;

      string legacy = UserSettings.Get(legacyKey);
      if (string.IsNullOrEmpty(legacy))
        return value ?? string.Empty;

      migrated = true;
      return legacy;
    }

    private static string Protect(string plain)
    {
      if (string.IsNullOrEmpty(plain))
        return string.Empty;

      byte[] bytes = Encoding.UTF8.GetBytes(plain);
      byte[] protectedBytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
      return Convert.ToBase64String(protectedBytes);
    }

    private static string Unprotect(string cipher)
    {
      if (string.IsNullOrWhiteSpace(cipher))
        return string.Empty;

      try
      {
        byte[] protectedBytes = Convert.FromBase64String(cipher);
        byte[] bytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
      }
      catch
      {
        return string.Empty;
      }
    }
  }
}
