using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace Bcfier.Bcf
{
  /// <summary>
  /// Снимок состояния файла .bcf на диске в момент открытия или последнего сохранения.
  /// Используется для обнаружения внешних изменений при совместной работе с файлом.
  /// </summary>
  public sealed class BcfFileDiskStamp
  {
    public DateTime LastWriteUtc { get; set; }
    public long Length { get; set; }
    public string Sha256 { get; set; }

    public static BcfFileDiskStamp Capture(string filePath)
    {
      if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        return null;

      try
      {
        var info = new FileInfo(filePath);
        string hash = ComputeSha256(filePath);
        return new BcfFileDiskStamp
        {
          LastWriteUtc = info.LastWriteTimeUtc,
          Length = info.Length,
          Sha256 = hash
        };
      }
      catch
      {
        return null;
      }
    }

    /// <summary>
    /// Быстрая проверка: изменился ли файл на диске относительно базового снимка.
    /// Сначала сравнивает длину и время модификации; при отличии — сверяет SHA-256.
    /// </summary>
    public static bool HasChangedOnDisk(string filePath, BcfFileDiskStamp baseline, out DateTime? currentWriteUtc)
    {
      currentWriteUtc = null;
      if (baseline == null || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        return false;

      try
      {
        var info = new FileInfo(filePath);
        currentWriteUtc = info.LastWriteTimeUtc;

        if (info.Length == baseline.Length
            && Math.Abs((info.LastWriteTimeUtc - baseline.LastWriteUtc).TotalSeconds) < 1.0)
        {
          return false;
        }

        if (!string.IsNullOrEmpty(baseline.Sha256))
        {
          string currentHash = ComputeSha256(filePath);
          if (!string.IsNullOrEmpty(currentHash)
              && string.Equals(currentHash, baseline.Sha256, StringComparison.OrdinalIgnoreCase))
          {
            return false;
          }
        }

        return true;
      }
      catch
      {
        return false;
      }
    }

    private static string ComputeSha256(string filePath)
    {
      try
      {
        using (var fs = new FileStream(
                 filePath,
                 FileMode.Open,
                 FileAccess.Read,
                 FileShare.ReadWrite | FileShare.Delete))
        using (var sha = SHA256.Create())
        {
          byte[] bytes = sha.ComputeHash(fs);
          return BitConverter.ToString(bytes).Replace("-", string.Empty);
        }
      }
      catch
      {
        return null;
      }
    }
  }

  /// <summary>
  /// Кратковременная файловая блокировка (.lock) на время слияния и атомарной записи .bcf,
  /// чтобы два клиента в общей сетевой папке не перезаписывали файл одновременно.
  /// </summary>
  public sealed class BcfFileWriteLock : IDisposable
  {
    private readonly string _lockPath;
    private FileStream _stream;

    private BcfFileWriteLock(string lockPath, FileStream stream)
    {
      _lockPath = lockPath;
      _stream = stream;
    }

    public static BcfFileWriteLock TryAcquire(string bcfPath, int timeoutMs = 8000)
    {
      if (string.IsNullOrWhiteSpace(bcfPath))
        return null;

      string lockPath = bcfPath + ".lock";
      DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(500, timeoutMs));

      while (DateTime.UtcNow <= deadline)
      {
        try
        {
          // Удаляем явно зависший lock-файл старше 2 минут.
          if (File.Exists(lockPath))
          {
            DateTime writeUtc = File.GetLastWriteTimeUtc(lockPath);
            if ((DateTime.UtcNow - writeUtc).TotalMinutes > 2.0)
            {
              try { File.Delete(lockPath); } catch { /* занят живым процессом */ }
            }
          }

          var fs = new FileStream(
            lockPath,
            FileMode.CreateNew,
            FileAccess.ReadWrite,
            FileShare.None,
            4096,
            FileOptions.DeleteOnClose);

          return new BcfFileWriteLock(lockPath, fs);
        }
        catch (IOException)
        {
          Thread.Sleep(150);
        }
        catch (UnauthorizedAccessException)
        {
          // Нет прав на создание .lock рядом — продолжаем без lock-файла.
          return null;
        }
        catch
        {
          return null;
        }
      }

      return null;
    }

    public void Dispose()
    {
      FileStream s = Interlocked.Exchange(ref _stream, null);
      if (s != null)
      {
        try { s.Dispose(); } catch { /* ignore */ }
      }

      if (!string.IsNullOrEmpty(_lockPath))
      {
        try
        {
          if (File.Exists(_lockPath))
            File.Delete(_lockPath);
        }
        catch
        {
          // DeleteOnClose или уже удалён
        }
      }
    }
  }
}
