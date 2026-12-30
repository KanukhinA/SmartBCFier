using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;

namespace Bcfier.Bcf
{
    /// <summary>
    /// Model View: вкладки BCF-файлов и операции open/save.
    /// </summary>
    public class BcfContainer : INotifyPropertyChanged
    {
        private ObservableCollection<BcfFile> _bcfFiles;
        private int selectedReport;

        public BcfContainer()
        {
            BcfFiles = new ObservableCollection<BcfFile>();
            Globals.LoadFromUserSettings();
        }

        public ObservableCollection<BcfFile> BcfFiles
        {
            get => _bcfFiles;
            set
            {
                _bcfFiles = value;
                NotifyPropertyChanged(nameof(BcfFiles));
            }
        }

        public int SelectedReportIndex
        {
            get => selectedReport;
            set
            {
                selectedReport = value;
                NotifyPropertyChanged(nameof(SelectedReportIndex));
            }
        }

        public void NewFile()
        {
            BcfFiles.Add(new BcfFile());
            SelectedReportIndex = BcfFiles.Count - 1;
        }

        /// <summary>Сохраняет BCF через диалог. false — отмена или ошибка.</summary>
        public bool SaveFile(BcfFile bcf, bool saveImageAlongside = false) =>
            SaveBcfFile(bcf, saveImageAlongside);

        /// <summary>
        /// Сохраняет локальный отчёт: в уже известный путь без диалога, иначе через диалог.
        /// </summary>
        public bool SaveLocalFile(BcfFile bcf, bool saveImageAlongside = false)
        {
            if (bcf == null)
                return false;

            if (bcf.IsFromServer
                || string.IsNullOrWhiteSpace(bcf.Fullname)
                || !CanWriteExistingPath(bcf.Fullname))
                return SaveBcfFile(bcf, saveImageAlongside);

            return OverwriteLocalFile(bcf, bcf.Fullname, saveImageAlongside);
        }

        /// <summary>
        /// Copies the report to the clipboard as file drop(s) for Ctrl+V in Explorer.
        /// </summary>
        public bool TryCopyToClipboard(BcfFile bcffile, bool saveImageAlongside = false)
        {
            try
            {
                if (bcffile?.Issues == null || bcffile.Issues.Count == 0)
                    return false;

                foreach (var issue in bcffile.Issues)
                    BcfIssueHelper.SyncLabelsToTopic(issue.Topic);

                string clipboardRoot = Path.Combine(Path.GetTempPath(), "BCFier", "Clipboard");
                string dir = Path.Combine(clipboardRoot, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);

                string baseName = SanitizeAutoSaveFileName(BcfFileNaming.WithDateIfDefault(bcffile.Filename))
                    ?? "BCF";

                string bcfPath = Path.Combine(dir, baseName + ".bcf");
                if (!BcfWriter.Save(bcffile, bcfPath) || !File.Exists(bcfPath))
                    return false;

                var files = new StringCollection { bcfPath };
                if (saveImageAlongside)
                {
                    TrySaveSnapshotsAlongside(bcffile, bcfPath);
                    foreach (string png in Directory.EnumerateFiles(dir, "*.png"))
                        files.Add(png);
                }

                var data = new DataObject();
                data.SetFileDropList(files);

                for (int attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        Clipboard.SetDataObject(data, true);
                        return true;
                    }
                    catch
                    {
                        System.Threading.Thread.Sleep(40);
                    }
                }

                try
                {
                    var formsData = new System.Windows.Forms.DataObject();
                    formsData.SetFileDropList(files);
                    System.Windows.Forms.Clipboard.SetDataObject(formsData, true);
                    return true;
                }
                catch
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
                return false;
            }
        }

        /// <summary>
        /// Тихое автосохранение на диск без диалога и без открытия Explorer.
        /// Если файл на диске изменён другим пользователем — НЕ перезаписывает его молча,
        /// а помечает HasExternalDiskChanges для безопасного 3-Way Merge.
        /// </summary>
        public bool TryAutoSaveToDisk(BcfFile bcffile)
        {
            try
            {
                if (bcffile == null || bcffile.Issues == null || bcffile.Issues.Count == 0)
                    return false;

                string path = ResolveAutoSavePath(bcffile);
                if (string.IsNullOrWhiteSpace(path))
                    return false;

                if (BcfFileDiskStamp.HasChangedOnDisk(path, bcffile.DiskStamp, out DateTime? writeUtc))
                {
                    bcffile.ExternalDiskChangeUtc = writeUtc;
                    bcffile.HasExternalDiskChanges = true;
                    return false;
                }

                foreach (var issue in bcffile.Issues)
                    BcfIssueHelper.SyncLabelsToTopic(issue.Topic);

                using (BcfFileWriteLock.TryAcquire(path, timeoutMs: 2500))
                {
                    // Повторная проверка под lock: вдруг кто-то успел дописать за доли секунды.
                    if (BcfFileDiskStamp.HasChangedOnDisk(path, bcffile.DiskStamp, out DateTime? writeUtc2))
                    {
                        bcffile.ExternalDiskChangeUtc = writeUtc2;
                        bcffile.HasExternalDiskChanges = true;
                        return false;
                    }

                    return BcfWriter.Save(bcffile, path);
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Подтягивает внешние изменения из файла на диске через 3-Way Merge без потери локальных правок.
        /// </summary>
        public bool TryPullExternalChanges(BcfFile bcffile, Window owner, out BcfMergeResult mergeResult)
        {
            mergeResult = null;
            if (bcffile == null || string.IsNullOrWhiteSpace(bcffile.Fullname) || !File.Exists(bcffile.Fullname))
                return false;

            BcfFile remote = null;
            try
            {
                remote = BcfReader.Open(bcffile.Fullname);
                if (remote == null)
                    return false;

                BcfReader.ApplyGlobalsFromTemp(remote);
                mergeResult = BcfThreeWayMerger.Merge(bcffile, remote);

                if (mergeResult.HasConflicts)
                {
                    var dialog = new Windows.BcfMergeConflictWindow(mergeResult.Conflicts);
                    if (owner != null)
                        dialog.Owner = owner;

                    if (dialog.ShowDialog() != true)
                        return false;

                    foreach (BcfMergeConflict conflict in mergeResult.Conflicts)
                        conflict.Apply();
                }

                foreach (Markup issue in bcffile.Issues)
                {
                    if (issue?.Topic == null)
                        continue;
                    AddOpenValue(Globals.OpenStatuses, issue.Topic.TopicStatus);
                    AddOpenValue(Globals.OpenTypes, issue.Topic.TopicType);
                    AddOpenValue(Globals.OpenPriorities, issue.Topic.Priority);
                    AddOpenValue(Globals.OpenAssignees, issue.Topic.AssignedTo);
                    if (issue.Topic.Labels != null)
                    {
                        foreach (string label in issue.Topic.Labels)
                            AddOpenValue(Globals.OpenLabels, label);
                    }
                }

                UpdateDropdowns();
                return true;
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
                return false;
            }
            finally
            {
                if (remote != null && !string.IsNullOrWhiteSpace(remote.TempPath))
                    Utils.DeleteDirectory(remote.TempPath);
            }
        }

        private static string ResolveAutoSavePath(BcfFile bcffile)
        {
            if (!string.IsNullOrWhiteSpace(bcffile.Fullname))
                return bcffile.Fullname;

            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(documents))
                return null;

            string baseName = SanitizeAutoSaveFileName(BcfFileNaming.WithDateIfDefault(bcffile.Filename));
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = "BCF";

            string candidate = Path.Combine(documents, baseName + ".bcf");
            if (!File.Exists(candidate))
                return candidate;

            string suffix = Guid.NewGuid().ToString("N").Substring(0, 8);
            return Path.Combine(documents, baseName + "_" + suffix + ".bcf");
        }

        private static string SanitizeAutoSaveFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;
            string file = name.Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
                file = file.Replace(c, '_');
            return string.IsNullOrWhiteSpace(file) ? null : file;
        }

        /// <summary>
        /// Объединяет открытые вкладки в <paramref name="target"/> и закрывает источники.
        /// </summary>
        public void MergeOpenFiles(BcfFile target, IEnumerable<BcfFile> sources)
        {
            if (target == null || sources == null)
                return;

            var toMerge = sources
                .Where(source => source != null && !ReferenceEquals(source, target))
                .Distinct()
                .ToList();
            if (toMerge.Count == 0)
                return;

            target.MergeBcfFile(toMerge);
            foreach (BcfFile source in toMerge)
            {
                _bcfFiles.Remove(source);
                Utils.DeleteDirectory(source.TempPath);
            }

            int targetIndex = _bcfFiles.IndexOf(target);
            if (targetIndex >= 0)
                SelectedReportIndex = targetIndex;
        }

        public void OpenFile(string path) => BcfOpened(BcfReader.Open(path));

        /// <summary>
        /// Добавляет уже прочитанный BCF-файл в контейнер на UI-потоке.
        /// </summary>
        public void AddOpenedFile(BcfFile bcf) => BcfOpened(bcf);

        public void OpenFile()
        {
            var bcffiles = OpenBcfDialog();
            if (bcffiles == null)
                return;

            foreach (var bcffile in bcffiles)
            {
                if (bcffile != null)
                    BcfOpened(bcffile);
            }
        }

        private void BcfOpened(BcfFile newbcf)
        {
            if (newbcf == null)
                return;

            // extensions/tag-colors трогают Globals — только с UI после фонового Open.
            BcfReader.ApplyGlobalsFromTemp(newbcf);

            // Сначала готовим события, метки, Globals.Open* и коллекции дропдаунов нового файла
            // ДО привязки к UI, чтобы избежать шторма WPF-уведомлений.
            foreach (var issue in newbcf.Issues)
            {
                issue.RegisterEvents();

                // Labels[] → SelectedLabels для UI; Open* пополняем из файла
                BcfIssueHelper.SyncLabelsFromTopic(issue.Topic);

                AddOpenValue(Globals.OpenStatuses, issue.Topic.TopicStatus);
                AddOpenValue(Globals.OpenTypes, issue.Topic.TopicType);
                AddOpenValue(Globals.OpenPriorities, issue.Topic.Priority);
                AddOpenValue(Globals.OpenAssignees, issue.Topic.AssignedTo);
                if (issue.Topic.Labels != null)
                {
                    foreach (string label in issue.Topic.Labels)
                        AddOpenValue(Globals.OpenLabels, label);
                }
            }

            PopulateDropdownsForFile(newbcf, forceNotifyColors: false);

            if (newbcf.Issues.Any())
                newbcf.SelectedIssue = newbcf.Issues.First();

            BcfFiles.Add(newbcf);
            SelectedReportIndex = BcfFiles.Count - 1;
        }

        public void CloseFile(BcfFile bcf)
        {
            try
            {
                _bcfFiles.Remove(bcf);
                Utils.DeleteDirectory(bcf.TempPath);
                if (_bcfFiles.Count == 0)
                {
                    Globals.ClearOpenValues();
                    Globals.LoadFromUserSettings();
                }
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
            }
        }

        /// <summary>
        /// Обновляет списки статусов/типов/приоритетов/меток в открытых issue.
        /// Коллекции мутируем на месте: ComboBox уже привязан, замена объекта его не обновляет.
        /// </summary>
        /// <param name="reloadFromSettings">
        /// True — перечитать списки из settings.config (после окна настроек).
        /// False — оставить текущий Globals (в т.ч. цвета из tag-colors.xml открытого BCF).
        /// </param>
        public void UpdateDropdowns(bool reloadFromSettings = false)
        {
            try
            {
                if (reloadFromSettings)
                {
                    Globals.ClearOpenValues();
                    Globals.LoadFromUserSettings();
                }

                foreach (var bcf in BcfFiles)
                    PopulateDropdownsForFile(bcf, forceNotifyColors: reloadFromSettings);
            }
            catch
            {
                // подавляем ошибки настроек
            }
        }

        private static void PopulateDropdownsForFile(BcfFile bcf, bool forceNotifyColors)
        {
            if (bcf?.Issues == null || bcf.Issues.Count == 0)
                return;

            List<string> availStatuses = Globals.AvailStatuses.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            List<string> availTypes = Globals.AvailTypes.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            List<string> availPriorities = Globals.AvailPriorities.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            List<string> availLabels = Globals.AvailLabels.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            List<string> availAssignees = Globals.AvailAssignees.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();

            foreach (var issue in bcf.Issues)
            {
                if (issue?.Topic == null)
                    continue;

                string selectedLabel = issue.Topic.SelectedLabels?.FirstOrDefault()
                    ?? issue.Topic.Labels?.FirstOrDefault();

                bool changed = false;
                changed |= RefreshCollection(issue.Topic.TopicStatusesCollection, availStatuses, issue.Topic.TopicStatus);
                changed |= RefreshCollection(issue.Topic.TopicTypesCollection, availTypes, issue.Topic.TopicType);
                changed |= RefreshCollection(issue.Topic.PrioritiesCollection, availPriorities, issue.Topic.Priority);
                changed |= RefreshCollection(issue.Topic.LabelsCollection, availLabels, selectedLabel);
                changed |= RefreshCollection(issue.Topic.AssigneesCollection, availAssignees, issue.Topic.AssignedTo);

                if (changed || forceNotifyColors)
                    issue.Topic.NotifyDropdownCollectionsChanged();
                if (forceNotifyColors)
                    issue.Topic.NotifyTagColorsChanged();
            }
        }

        /// <summary>
        /// Добавляет значение из открытого BCF в глобальный список, если его ещё нет.
        /// </summary>
        private static void AddOpenValue(List<string> target, string value)
        {
            if (target == null || string.IsNullOrWhiteSpace(value) || target.Contains(value))
                return;

            target.Add(value);
        }

        private static bool RefreshCollection(ObservableCollection<string> target, IList<string> source, string selected)
        {
            if (target == null)
                return false;

            // Быстрая проверка: если состав коллекции уже совпадает с целевым — не мутируем и не шлём CollectionChanged.
            bool hasSelectedInSource = !string.IsNullOrWhiteSpace(selected) && source != null && source.Contains(selected);
            int expectedCount = (source?.Count ?? 0) + (!string.IsNullOrWhiteSpace(selected) && !hasSelectedInSource ? 1 : 0);
            if (target.Count == expectedCount)
            {
                bool same = true;
                int idx = 0;
                if (!string.IsNullOrWhiteSpace(selected) && !hasSelectedInSource)
                {
                    if (target[idx++] != selected)
                        same = false;
                }

                if (same && source != null)
                {
                    for (int i = 0; i < source.Count; i++)
                    {
                        if (target[idx + i] != source[i])
                        {
                            same = false;
                            break;
                        }
                    }
                }

                if (same)
                    return false;
            }

            for (int i = target.Count - 1; i >= 0; i--)
            {
                if (target[i] != selected)
                    target.RemoveAt(i);
            }

            if (source != null)
            {
                foreach (var item in source)
                {
                    if (string.IsNullOrWhiteSpace(item))
                        continue;

                    if (item != selected || !target.Contains(item))
                        target.Add(item);
                }
            }

            return true;
        }

        private static IEnumerable<BcfFile> OpenBcfDialog()
        {
            try
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Filter = Loc.Get("OpenBcfFilter"),
                    DefaultExt = ".bcf",
                    Multiselect = true,
                    RestoreDirectory = true,
                    CheckFileExists = true,
                    CheckPathExists = true
                };

                if (dialog.ShowDialog() == true)
                    return dialog.FileNames.Select(BcfReader.Open).ToList();
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
            }

            return null;
        }

        private static bool CanWriteExistingPath(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir);
            }
            catch
            {
                return false;
            }
        }

        private static bool OverwriteLocalFile(BcfFile bcffile, string filename, bool saveImageAlongside)
        {
            try
            {
                if (bcffile.Issues == null || bcffile.Issues.Count == 0)
                {
                    MessageBox.Show(Loc.Get("EmptyBcf"), Loc.Get("NoIssue"), MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                foreach (var issue in bcffile.Issues)
                    BcfIssueHelper.SyncLabelsToTopic(issue.Topic);

                using (BcfFileWriteLock.TryAcquire(filename, timeoutMs: 8000))
                {
                    if (BcfFileDiskStamp.HasChangedOnDisk(filename, bcffile.DiskStamp, out _))
                    {
                        BcfFile remote = null;
                        try
                        {
                            remote = BcfReader.Open(filename);
                            if (remote != null)
                            {
                                BcfReader.ApplyGlobalsFromTemp(remote);
                                BcfMergeResult merged = BcfThreeWayMerger.Merge(bcffile, remote);
                                if (merged.HasConflicts)
                                {
                                    var dialog = new Windows.BcfMergeConflictWindow(merged.Conflicts);
                                    if (Application.Current?.MainWindow != null && Application.Current.MainWindow.IsVisible)
                                        dialog.Owner = Application.Current.MainWindow;

                                    if (dialog.ShowDialog() != true)
                                        return false;

                                    foreach (BcfMergeConflict conflict in merged.Conflicts)
                                        conflict.Apply();
                                }
                            }
                        }
                        finally
                        {
                            if (remote != null && !string.IsNullOrWhiteSpace(remote.TempPath))
                                Utils.DeleteDirectory(remote.TempPath);
                        }
                    }

                    if (!BcfWriter.Save(bcffile, filename))
                        return false;
                }

                if (saveImageAlongside)
                    TrySaveSnapshotsAlongside(bcffile, filename);

                return true;
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
                return false;
            }
        }

        private static bool SaveBcfFile(BcfFile bcffile, bool saveImageAlongside = false)
        {
            try
            {
                if (bcffile.Issues.Count == 0)
                {
                    MessageBox.Show(Loc.Get("EmptyBcf"), Loc.Get("NoIssue"), MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // Перед записью UI-метки → Labels[]
                foreach (var issue in bcffile.Issues)
                    BcfIssueHelper.SyncLabelsToTopic(issue.Topic);

                string name = BcfFileNaming.WithDateIfDefault(bcffile.Filename);
                string initialDir = TryGetExistingDirectory(bcffile.Fullname);
                string filename = SaveBcfDialog(name, initialDir);
                if (string.IsNullOrWhiteSpace(filename))
                    return false;

                if (!BcfWriter.Save(bcffile, filename))
                    return false;

                if (saveImageAlongside)
                    TrySaveSnapshotsAlongside(bcffile, filename);

                if (File.Exists(filename))
                    System.Diagnostics.Process.Start("explorer.exe", @"/select, " + filename);

                return true;
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
            }

            return false;
        }

        /// <summary>
        /// Копирует снимки замечаний рядом с .bcf (как Quick BCF: одно замечание → basename.png).
        /// </summary>
        private static void TrySaveSnapshotsAlongside(BcfFile bcffile, string bcfPath)
        {
            try
            {
                if (bcffile?.Issues == null || string.IsNullOrWhiteSpace(bcfPath))
                    return;

                string dir = Path.GetDirectoryName(bcfPath);
                string baseName = Path.GetFileNameWithoutExtension(bcfPath);
                if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(baseName))
                    return;

                var snapshots = new List<(Markup Issue, string SourcePath)>();
                foreach (Markup issue in bcffile.Issues)
                {
                    ViewPoint view = issue?.Viewpoints?.FirstOrDefault(v =>
                        v != null
                        && !string.IsNullOrWhiteSpace(v.SnapshotPath)
                        && File.Exists(v.SnapshotPath));
                    if (view == null)
                        continue;
                    snapshots.Add((issue, view.SnapshotPath));
                }

                if (snapshots.Count == 0)
                    return;

                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool single = snapshots.Count == 1;
                for (int i = 0; i < snapshots.Count; i++)
                {
                    string destName;
                    if (single)
                    {
                        destName = baseName + ".png";
                    }
                    else
                    {
                        string title = SanitizeAutoSaveFileName(snapshots[i].Issue?.Topic?.Title);
                        if (string.IsNullOrWhiteSpace(title))
                            title = (i + 1).ToString();
                        destName = baseName + " - " + title + ".png";
                        if (!usedNames.Add(destName))
                        {
                            destName = baseName + " - " + title + "_" + (i + 1) + ".png";
                            usedNames.Add(destName);
                        }
                    }

                    string destPath = Path.Combine(dir, destName);
                    File.Copy(snapshots[i].SourcePath, destPath, overwrite: true);
                }
            }
            catch
            {
                // BCF уже сохранён — PNG best-effort
            }
        }

        private static string SaveBcfDialog(string filename, string initialDirectory = null)
        {
            var saveFileDialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = Loc.Get("SaveBcf"),
                FileName = filename,
                DefaultExt = ".bcf",
                Filter = Loc.Get("OpenBcfFilter")
            };

            if (!string.IsNullOrWhiteSpace(initialDirectory))
                saveFileDialog.InitialDirectory = initialDirectory;

            return saveFileDialog.ShowDialog() == true ? saveFileDialog.FileName : string.Empty;
        }

        /// <summary>Каталог файла, если путь задан и папка существует.</summary>
        private static string TryGetExistingDirectory(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return null;

            string folder = Path.GetDirectoryName(filePath);
            return !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) ? folder : null;
        }

        [field: NonSerialized]
        public event PropertyChangedEventHandler PropertyChanged;

        private void NotifyPropertyChanged(string info)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(info));
        }
    }
}
