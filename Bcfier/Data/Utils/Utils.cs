using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace Bcfier.Data.Utils
{
  public static class Utils
  {
    public static bool IsFileLocked(string path)
    {
      if (!File.Exists(path))
        return false;
      var file = new FileInfo(path);
      FileStream stream = null;
      try
      {
        stream = file.Open(FileMode.Open, FileAccess.ReadWrite, FileShare.None);
      }
      catch (IOException)
      {
        //the file is unavailable because it is:
        //still being written to
        //or being processed by another thread
        //or does not exist (has already been processed)
        return true;
      }
      finally
      {
        if (stream != null)
          stream.Close();
      }

      //file is not locked
      return false;
    }
    /// <summary>
    /// Имя автора: настройки BCFier (BCFusername), иначе Windows login.
    /// </summary>
    public static string GetUsername()
    {
      string username = UserSettings.Get("BCFusername");
      if (!string.IsNullOrWhiteSpace(username))
        return username.Trim();

      return GetWindowsUsername();
    }

    /// <summary>Короткое имя текущего Windows-пользователя (без DOMAIN\).</summary>
    public static string GetWindowsUsername()
    {
      try
      {
        string s = WindowsIdentity.GetCurrent().Name;
        int stop = s.IndexOf('\\');
        return stop > -1 ? s.Substring(stop + 1) : (string.IsNullOrEmpty(s) ? "Unknown User" : s);
      }
      catch
      {
        return "Unknown User";
      }
    }

    /// <summary>
    /// Recursively deletes safely a directory and its content
    /// </summary>
    /// <param name="target_dir"></param>
      public static void DeleteDirectory(string target_dir)
      {
        try
        {
          if (Directory.Exists(target_dir))
          {
            string[] files = Directory.GetFiles(target_dir);
            string[] dirs = Directory.GetDirectories(target_dir);
            foreach (string file in files)
            {
              File.SetAttributes(file, FileAttributes.Normal);
              File.Delete(file);
            }

            foreach (string dir in dirs)
            {
              DeleteDirectory(dir);
            }
            Directory.Delete(target_dir, false);
          }
        }
        catch (System.Exception ex1)
        {
          ExceptionUi.Show(ex1);
        }
      }
    
  }
}
