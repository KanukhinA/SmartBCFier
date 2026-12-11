using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Bcfier.Open
{
  /// <summary>
  /// Explorer → SmartBcfier.Open.exe path.bcfzip → named pipe SmartBcfier.Revit.{pid}.
  /// </summary>
  internal static class Program
  {
    private const string PipeNamePrefix = "SmartBcfier.Revit.";
    private const string OpenCommand = "OPEN";

    [STAThread]
    private static int Main(string[] args)
    {
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);

      List<string> paths = CollectBcfPaths(args);
      if (paths.Count == 0)
      {
        ShowMessage(
          Ru()
            ? "Укажите файл .bcf или .bcfzip."
            : "Specify a .bcf or .bcfzip file.",
          MessageBoxIcon.Information);
        return 1;
      }

      List<RevitTarget> targets = DiscoverListeningRevits();
      if (targets.Count == 1)
        return SendOpen(targets[0].PipeName, paths) ? 0 : 2;

      if (targets.Count > 1)
      {
        using (var picker = new RevitPickerForm(targets))
        {
          if (picker.ShowDialog() != DialogResult.OK || picker.Selected == null)
            return 3;
          return SendOpen(picker.Selected.PipeName, paths) ? 0 : 2;
        }
      }

      if (TryLaunchViewer(paths))
        return 0;

      ShowMessage(
        Ru()
          ? "Запустите Revit с установленным Smart BCFier и повторите.\nЛибо установите Windows Viewer."
          : "Start Revit with Smart BCFier installed and try again.\nOr install the Windows Viewer.",
        MessageBoxIcon.Warning);
      return 4;
    }

    private static List<string> CollectBcfPaths(string[] args)
    {
      var result = new List<string>();
      if (args == null)
        return result;

      foreach (string arg in args)
      {
        if (string.IsNullOrWhiteSpace(arg))
          continue;
        string path = arg.Trim().Trim('"');
        if (!File.Exists(path))
          continue;
        string ext = Path.GetExtension(path);
        if (ext.Equals(".bcf", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".bcfzip", StringComparison.OrdinalIgnoreCase))
          result.Add(Path.GetFullPath(path));
      }

      return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<RevitTarget> DiscoverListeningRevits()
    {
      var result = new List<RevitTarget>();
      Process[] processes;
      try
      {
        processes = Process.GetProcessesByName("Revit");
      }
      catch
      {
        return result;
      }

      foreach (Process process in processes)
      {
        try
        {
          string pipeName = PipeNamePrefix + process.Id;
          if (!PipeExists(pipeName))
            continue;

          string title = null;
          try
          {
            title = process.MainWindowTitle;
          }
          catch
          {
          }

          if (string.IsNullOrWhiteSpace(title))
            title = "Revit (PID " + process.Id + ")";

          result.Add(new RevitTarget(process.Id, title, pipeName));
        }
        catch
        {
        }
        finally
        {
          try { process.Dispose(); }
          catch { }
        }
      }

      return result;
    }

    /// <summary>Проверка без Connect — иначе accept-loop на add-in просыпается впустую.</summary>
    private static bool PipeExists(string pipeName)
    {
      try
      {
        string[] pipes = Directory.GetFiles(@"\\.\pipe\");
        foreach (string pipe in pipes)
        {
          if (string.Equals(Path.GetFileName(pipe), pipeName, StringComparison.OrdinalIgnoreCase))
            return true;
        }
      }
      catch
      {
      }

      return false;
    }

    private static bool SendOpen(string pipeName, IList<string> paths)
    {
      try
      {
        using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out))
        {
          client.Connect(2000);
          using (var writer = new StreamWriter(client, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
          {
            AutoFlush = true
          })
          {
            writer.WriteLine(OpenCommand);
            foreach (string path in paths)
              writer.WriteLine(path);
          }
        }

        return true;
      }
      catch (Exception ex)
      {
        ShowMessage(
          (Ru() ? "Не удалось отправить файл в Revit:\n" : "Could not send the file to Revit:\n") + ex.Message,
          MessageBoxIcon.Error);
        return false;
      }
    }

    private static bool TryLaunchViewer(IList<string> paths)
    {
      string viewer = FindViewerExe();
      if (string.IsNullOrEmpty(viewer) || !File.Exists(viewer))
        return false;

      try
      {
        string args = string.Join(" ", paths.Select(p => "\"" + p + "\""));
        Process.Start(new ProcessStartInfo
        {
          FileName = viewer,
          Arguments = args,
          UseShellExecute = true
        });
        return true;
      }
      catch (Exception ex)
      {
        ShowMessage(
          (Ru() ? "Не удалось запустить Viewer:\n" : "Could not start Viewer:\n") + ex.Message,
          MessageBoxIcon.Error);
        return false;
      }
    }

    private static string FindViewerExe()
    {
      string local = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SmartBCFier",
        "BCFier.Win.exe");
      if (File.Exists(local))
        return local;

      string beside = Path.Combine(
        AppDomain.CurrentDomain.BaseDirectory ?? string.Empty,
        "BCFier.Win.exe");
      if (File.Exists(beside))
        return beside;

      return null;
    }

    private static bool Ru()
    {
      try
      {
        string name = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return string.Equals(name, "ru", StringComparison.OrdinalIgnoreCase);
      }
      catch
      {
        return false;
      }
    }

    private static void ShowMessage(string text, MessageBoxIcon icon)
    {
      MessageBox.Show(text, "Smart BCFier", MessageBoxButtons.OK, icon);
    }
  }

  internal sealed class RevitTarget
  {
    public RevitTarget(int pid, string title, string pipeName)
    {
      Pid = pid;
      Title = title;
      PipeName = pipeName;
    }

    public int Pid { get; }
    public string Title { get; }
    public string PipeName { get; }

    public override string ToString()
    {
      return Title + "  [PID " + Pid + "]";
    }
  }

  internal sealed class RevitPickerForm : Form
  {
    private readonly ListBox _list;

    public RevitPickerForm(IList<RevitTarget> targets)
    {
      Text = RuUi() ? "Выберите Revit" : "Choose Revit";
      StartPosition = FormStartPosition.CenterScreen;
      FormBorderStyle = FormBorderStyle.FixedDialog;
      MaximizeBox = false;
      MinimizeBox = false;
      ShowInTaskbar = true;
      Width = 520;
      Height = 320;

      _list = new ListBox
      {
        Dock = DockStyle.Fill,
        IntegralHeight = false
      };
      foreach (RevitTarget t in targets)
        _list.Items.Add(t);
      if (_list.Items.Count > 0)
        _list.SelectedIndex = 0;
      _list.DoubleClick += (_, __) =>
      {
        if (_list.SelectedItem != null)
        {
          DialogResult = DialogResult.OK;
          Close();
        }
      };

      var ok = new Button
      {
        Text = "OK",
        DialogResult = DialogResult.OK,
        Anchor = AnchorStyles.Right | AnchorStyles.Bottom,
        Width = 88,
        Height = 28
      };
      var cancel = new Button
      {
        Text = RuUi() ? "Отмена" : "Cancel",
        DialogResult = DialogResult.Cancel,
        Anchor = AnchorStyles.Right | AnchorStyles.Bottom,
        Width = 88,
        Height = 28
      };

      var buttons = new Panel { Dock = DockStyle.Bottom, Height = 44 };
      buttons.Controls.Add(ok);
      buttons.Controls.Add(cancel);
      buttons.Resize += (_, __) =>
      {
        cancel.Left = buttons.ClientSize.Width - cancel.Width - 12;
        cancel.Top = 8;
        ok.Left = cancel.Left - ok.Width - 8;
        ok.Top = 8;
      };

      var padding = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 12, 12, 0) };
      padding.Controls.Add(_list);

      Controls.Add(padding);
      Controls.Add(buttons);
      AcceptButton = ok;
      CancelButton = cancel;
    }

    public RevitTarget Selected => _list.SelectedItem as RevitTarget;

    private static bool RuUi()
    {
      try
      {
        return string.Equals(
          CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
          "ru",
          StringComparison.OrdinalIgnoreCase);
      }
      catch
      {
        return false;
      }
    }
  }
}
