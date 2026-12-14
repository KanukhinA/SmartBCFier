using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Bcfier.Data.Utils
{
  /// <summary>
  /// Автоматическая регистрация сопоставления .bcf / .bcfzip с Smart BCFier в HKCU
  /// (работает без прав администратора, идемпотентна).
  /// </summary>
  public static class BcfFileAssociation
  {
    public const string ProgId = "SmartBcfier.Bcf";
    public const string AppDisplayName = "Smart BCFier";
    public const string CapabilitiesKeyPath = @"Software\SmartBCFier\Capabilities";

    private static readonly string[] Extensions = { ".bcf", ".bcfzip" };

    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern void SHChangeNotify(
      uint wEventId,
      uint uFlags,
      IntPtr dwItem1,
      IntPtr dwItem2);

    /// <summary>
    /// Гарантирует регистрацию .bcf и .bcfzip в HKCU для SmartBcfier.Open.exe (или BCFier.Win.exe).
    /// Возвращает true, если записи в реестре были обновлены.
    /// </summary>
    public static bool EnsureRegistered(string preferredExePath = null)
    {
      try
      {
        string exePath = ResolveHandlerExe(preferredExePath);
        if (string.IsNullOrEmpty(exePath))
          return false;

        string iconValue = ResolveIconValue(exePath);
        string commandValue = "\"" + exePath + "\" \"%1\"";

        if (IsAlreadyRegistered(exePath, commandValue))
          return false;

        RegisterInCurrentUser(exePath, iconValue, commandValue);
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        return true;
      }
      catch
      {
        return false;
      }
    }

    internal static string ResolveHandlerExe(string preferredExePath)
    {
      if (!string.IsNullOrWhiteSpace(preferredExePath) && File.Exists(preferredExePath))
        return Path.GetFullPath(preferredExePath);

      string localAppDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SmartBCFier");
      string baseDir = AppDomain.CurrentDomain.BaseDirectory;

      string[] candidates =
      {
        Path.Combine(localAppDir, "SmartBcfier.Open.exe"),
        Path.Combine(baseDir, "SmartBcfier.Open.exe"),
        Path.Combine(baseDir, "BCFier.Win.exe"),
        Path.Combine(localAppDir, "BCFier.Win.exe")
      };

      foreach (string candidate in candidates)
      {
        if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
          return Path.GetFullPath(candidate);
      }

      return null;
    }

    private static string ResolveIconValue(string exePath)
    {
      string dir = Path.GetDirectoryName(exePath);
      if (!string.IsNullOrEmpty(dir))
      {
        string ico = Path.Combine(dir, "icon.ico");
        if (File.Exists(ico))
          return ico;
      }

      return exePath + ",0";
    }

    private static bool IsAlreadyRegistered(string exePath, string expectedCommand)
    {
      foreach (string ext in Extensions)
      {
        using (RegistryKey extKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext))
        {
          if (!string.Equals(extKey?.GetValue("") as string, ProgId, StringComparison.OrdinalIgnoreCase))
            return false;
        }

        using (RegistryKey owpKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids"))
        {
          if (owpKey?.GetValue(ProgId) == null)
            return false;
        }
      }

      using (RegistryKey cmdKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ProgId + @"\shell\open\command"))
      {
        if (!string.Equals(cmdKey?.GetValue("") as string, expectedCommand, StringComparison.OrdinalIgnoreCase))
          return false;
      }

      string exeName = Path.GetFileName(exePath);
      using (RegistryKey appCmdKey = Registry.CurrentUser.OpenSubKey(
        @"Software\Classes\Applications\" + exeName + @"\shell\open\command"))
      {
        if (!string.Equals(appCmdKey?.GetValue("") as string, expectedCommand, StringComparison.OrdinalIgnoreCase))
          return false;
      }

      using (RegistryKey regApps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications"))
      {
        if (!string.Equals(regApps?.GetValue("SmartBCFier") as string, CapabilitiesKeyPath, StringComparison.OrdinalIgnoreCase))
          return false;
      }

      return true;
    }

    private static void RegisterInCurrentUser(string exePath, string iconValue, string commandValue)
    {
      foreach (string ext in Extensions)
      {
        using (RegistryKey extKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext))
        {
          extKey?.SetValue("", ProgId, RegistryValueKind.String);
        }

        using (RegistryKey owpKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids"))
        {
          owpKey?.SetValue(ProgId, string.Empty, RegistryValueKind.String);
        }
      }

      using (RegistryKey progKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
      {
        progKey?.SetValue("", "BCF File", RegistryValueKind.String);
      }

      using (RegistryKey iconKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId + @"\DefaultIcon"))
      {
        iconKey?.SetValue("", iconValue, RegistryValueKind.String);
      }

      using (RegistryKey appMetaKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId + @"\Application"))
      {
        appMetaKey?.SetValue("ApplicationName", AppDisplayName, RegistryValueKind.String);
        appMetaKey?.SetValue("ApplicationIcon", iconValue, RegistryValueKind.String);
      }

      using (RegistryKey openCmdKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId + @"\shell\open\command"))
      {
        openCmdKey?.SetValue("", commandValue, RegistryValueKind.String);
      }

      using (RegistryKey revitVerbKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId + @"\shell\OpenInRevit"))
      {
        revitVerbKey?.SetValue("", "Open in Revit / Открыть в Revit", RegistryValueKind.String);
      }

      using (RegistryKey revitCmdKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId + @"\shell\OpenInRevit\command"))
      {
        revitCmdKey?.SetValue("", commandValue, RegistryValueKind.String);
      }

      string exeName = Path.GetFileName(exePath);
      string appBase = @"Software\Classes\Applications\" + exeName;
      using (RegistryKey appKey = Registry.CurrentUser.CreateSubKey(appBase))
      {
        appKey?.SetValue("FriendlyAppName", AppDisplayName, RegistryValueKind.String);
      }

      using (RegistryKey appIconKey = Registry.CurrentUser.CreateSubKey(appBase + @"\DefaultIcon"))
      {
        appIconKey?.SetValue("", iconValue, RegistryValueKind.String);
      }

      using (RegistryKey supportedKey = Registry.CurrentUser.CreateSubKey(appBase + @"\SupportedTypes"))
      {
        foreach (string ext in Extensions)
          supportedKey?.SetValue(ext, string.Empty, RegistryValueKind.String);
      }

      using (RegistryKey appCmdKey = Registry.CurrentUser.CreateSubKey(appBase + @"\shell\open\command"))
      {
        appCmdKey?.SetValue("", commandValue, RegistryValueKind.String);
      }

      using (RegistryKey capKey = Registry.CurrentUser.CreateSubKey(CapabilitiesKeyPath))
      {
        capKey?.SetValue("ApplicationName", AppDisplayName, RegistryValueKind.String);
        capKey?.SetValue("ApplicationDescription", "Smart BCFier — BIM Collaboration Format (BCF)", RegistryValueKind.String);
      }

      using (RegistryKey assocKey = Registry.CurrentUser.CreateSubKey(CapabilitiesKeyPath + @"\FileAssociations"))
      {
        foreach (string ext in Extensions)
          assocKey?.SetValue(ext, ProgId, RegistryValueKind.String);
      }

      using (RegistryKey regAppsKey = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
      {
        regAppsKey?.SetValue("SmartBCFier", CapabilitiesKeyPath, RegistryValueKind.String);
      }
    }
  }
}
