using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Bcfier.CustomFields;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.BcfServer;
using Bcfier.Themes;

namespace Bcfier.Windows
{
    /// <summary>
    /// Окно настроек: приложение, справочники замечаний, Revit, подключение к BCF server.
    /// </summary>
    public partial class Settings : Window
    {
        private readonly List<Control> _controlsToSave = new List<Control>();
        private readonly Dictionary<string, TextPlaceholder> _topicListControls =
            new Dictionary<string, TextPlaceholder>();

        /// <summary>Черновики списков по языку до нажатия Save.</summary>
        private readonly Dictionary<string, Dictionary<string, string>> _topicDrafts =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private readonly ObservableCollection<TopicStatusEntry> _statusRows =
            new ObservableCollection<TopicStatusEntry>();
        private readonly ObservableCollection<TopicStatusEntry> _typeRows =
            new ObservableCollection<TopicStatusEntry>();
        private readonly ObservableCollection<TopicStatusEntry> _priorityRows =
            new ObservableCollection<TopicStatusEntry>();
        private readonly ObservableCollection<TopicStatusEntry> _labelRows =
            new ObservableCollection<TopicStatusEntry>();

        private readonly ObservableCollection<CustomFieldDefinition> _customFieldDefs =
            new ObservableCollection<CustomFieldDefinition>();

        private readonly bool _useLoadedDocumentLists;
        private readonly string _initialLanguage;
        private readonly BcfIssueSortMode _initialIssueSortMode;
        private string _editingLanguage;
        private bool _suppressLanguageChange;
        private bool _savedDuringSession;

        private bool _canAccessGoogleSheets;
        private bool _canEditGoogleSheetsSettings;

        /// <summary>True, если пользователь изменил режим сортировки замечаний и сохранил настройки.</summary>
        public bool IssueSortModeChanged { get; private set; }

        /// <summary>Выбранный пользователем режим сортировки замечаний.</summary>
        public BcfIssueSortMode SelectedIssueSortMode { get; private set; }

        public Settings(bool useLoadedDocumentLists = false)
        {
            _useLoadedDocumentLists = useLoadedDocumentLists;
            Loc.ApplyCultureFromSettings();
            InitializeComponent();
            Title = Loc.SettingsTitle;
            if (HeaderTitle != null)
                HeaderTitle.Text = Loc.SettingsTitle;
            if (CustomFieldsCatalogHintText != null)
                CustomFieldsCatalogHintText.Text = Loc.CustomFieldsCatalogHint;

            _controlsToSave = new List<Control>
            {
                BCFusername, editSnap, useDefPhoto, alwaysNewView, autoSaveByDefault
            };

            // Цветные списки — в DataGrid; ответственные по-прежнему CSV в TextPlaceholder
            _topicListControls["Assignees"] = Assignees;

            StatusesGrid.ItemsSource = _statusRows;
            TypesGrid.ItemsSource = _typeRows;
            PrioritiesGrid.ItemsSource = _priorityRows;
            LabelsGrid.ItemsSource = _labelRows;

            foreach (CustomFieldDefinition def in CustomFieldDefinitionsStore.Load())
                _customFieldDefs.Add(def);
            CustomFieldsDefsGrid.ItemsSource = _customFieldDefs;
            if (CustomFieldsDefsGrid.Columns.Count > 1
                && CustomFieldsDefsGrid.Columns[1] is DataGridComboBoxColumn typeCol)
            {
              typeCol.ItemsSource = new[]
              {
                new { Value = CustomFieldType.Text, Display = Loc.CustomFieldTypeText },
                new { Value = CustomFieldType.Date, Display = Loc.CustomFieldTypeDate }
              };
              typeCol.DisplayMemberPath = "Display";
              typeCol.SelectedValuePath = "Value";
              typeCol.SelectedValueBinding = new System.Windows.Data.Binding(nameof(CustomFieldDefinition.FieldType))
              {
                UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged
              };
            }

            foreach (var control in _controlsToSave)
                UserSettings.LoadControlSettings(control);

            _editingLanguage = UserSettings.CurrentLanguage;
            _initialLanguage = UserSettings.NormalizeLanguage(_editingLanguage);
            _suppressLanguageChange = true;
            LanguageCombo.SelectedIndex = _editingLanguage == "en" ? 1 : 0;
            _suppressLanguageChange = false;

            SelectBcfWriteVersion(UserSettings.Get(Bcfier.Bcf.BcfVersionReader.WriteVersionSettingKey));
            SelectDefaultBcfExportFormat();
            _initialIssueSortMode = IssueOrderXmlStore.GetDefaultSortMode();
            SelectedIssueSortMode = _initialIssueSortMode;
            SelectIssueSortMode(_initialIssueSortMode);
            LoadTopicListsForLanguage(_editingLanguage);
            LoadServerSettings();
            UpdateGoogleSheetsTabVisibility();
        }

        private void LoadServerSettings()
        {
            BcfServerSettings stored = BcfServerSettingsStore.Load();
            BcfServerBaseUrlBox.Text = stored.BaseUrl ?? string.Empty;
            BcfServerLoginBox.Text = stored.Login ?? string.Empty;
            BcfServerPasswordBox.Password = stored.Password ?? string.Empty;
            BcfServerSyncIntervalBox.Text = stored.SyncIntervalSeconds.ToString(CultureInfo.InvariantCulture);
        }

        private void Settings_OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                AppWindowChrome.Apply(this);
                AppWindowChrome.EnsureHittableBackground(this);
                ApplyChromeClip();
            }
            catch
            {
                // chrome не критичен
            }
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            ApplyChromeClip();
        }

        private void ApplyChromeClip()
        {
            try
            {
                double radius = AppWindowChrome.GetWindowClipRadius(this);
                AppWindowChrome.ClipToRoundedRect(ChromeRoot, radius);
            }
            catch
            {
                // ignore
            }
        }

        private void ChromeRoot_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyChromeClip();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ClickCount == 2)
                {
                    WindowState = WindowState == WindowState.Maximized
                        ? WindowState.Normal
                        : WindowState.Maximized;
                    return;
                }

                if (e.LeftButton == MouseButtonState.Pressed)
                    AppWindowChrome.DragMove(this);
            }
            catch
            {
                // DragMove может бросить, если кнопка уже отпущена
            }
        }

        private void HeaderClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressLanguageChange || LanguageCombo == null)
                return;

            string newLang = LanguageCombo.SelectedIndex == 1 ? "en" : "ru";
            if (string.Equals(newLang, _editingLanguage, StringComparison.OrdinalIgnoreCase))
                return;

            CaptureTopicListsToDraft(_editingLanguage);
            _editingLanguage = newLang;
            LoadTopicListsForLanguage(_editingLanguage);
        }

        private void CaptureTopicListsToDraft(string language)
        {
            var draft = GetOrCreateDraft(language);
            foreach (var pair in _topicListControls)
                draft[pair.Key] = pair.Value.Text ?? string.Empty;

            draft["Stauses"] = TopicStatusListCodec.Serialize(_statusRows);
            draft["Types"] = TopicStatusListCodec.Serialize(_typeRows);
            draft["Priorities"] = TopicStatusListCodec.Serialize(_priorityRows);
            draft["Labels"] = TopicStatusListCodec.Serialize(_labelRows);
        }

        private bool ShouldUseLoadedDocumentLists(string language)
        {
            return _useLoadedDocumentLists
                && string.Equals(
                    UserSettings.NormalizeLanguage(language),
                    _initialLanguage,
                    StringComparison.OrdinalIgnoreCase);
        }

        private void LoadTopicListsForLanguage(string language)
        {
            bool useDocLists = ShouldUseLoadedDocumentLists(language);
            var draft = GetOrCreateDraft(language);
            foreach (var pair in _topicListControls)
            {
                if (!draft.TryGetValue(pair.Key, out string text))
                {
                    if (useDocLists && string.Equals(pair.Key, "Assignees", StringComparison.Ordinal))
                    {
                        string fromDoc = Globals.GetEffectiveAssigneesCsv();
                        text = !string.IsNullOrWhiteSpace(fromDoc)
                            ? fromDoc
                            : UserSettings.GetLanguageBound(pair.Key, language);
                    }
                    else
                    {
                        text = UserSettings.GetLanguageBound(pair.Key, language);
                    }

                    draft[pair.Key] = text;
                }

                pair.Value.Text = text ?? string.Empty;
            }

            LoadNamedColorRows("Stauses", language, _statusRows, useDocLists);
            LoadNamedColorRows("Types", language, _typeRows, useDocLists);
            LoadNamedColorRows("Priorities", language, _priorityRows, useDocLists);
            LoadNamedColorRows("Labels", language, _labelRows, useDocLists);
        }

        /// <summary>Загружает цветной список из черновика, открытого документа (Globals) или настроек; пустой — дефолты языка.</summary>
        private void LoadNamedColorRows(
            string settingsKey,
            string language,
            ObservableCollection<TopicStatusEntry> target,
            bool useLoadedDocumentLists)
        {
            var draft = GetOrCreateDraft(language);
            if (!draft.TryGetValue(settingsKey, out string raw))
            {
                if (useLoadedDocumentLists)
                {
                    List<TopicStatusEntry> docEntries = GetLoadedDocumentEntries(settingsKey);
                    raw = docEntries != null && docEntries.Count > 0
                        ? TopicStatusListCodec.Serialize(docEntries)
                        : UserSettings.GetLanguageBound(settingsKey, language);
                }
                else
                {
                    raw = UserSettings.GetLanguageBound(settingsKey, language);
                }

                draft[settingsKey] = raw;
            }

            target.Clear();
            foreach (var entry in TopicStatusListCodec.Parse(raw))
                target.Add(entry);

            if (target.Count == 0)
            {
                foreach (var entry in TopicStatusListCodec.Parse(
                             UserSettings.GetDefaultTopicList(settingsKey, language)))
                    target.Add(entry);
            }
        }

        private static List<TopicStatusEntry> GetLoadedDocumentEntries(string settingsKey)
        {
            if (string.Equals(settingsKey, "Stauses", StringComparison.Ordinal))
                return Globals.GetEffectiveStatusEntries();
            if (string.Equals(settingsKey, "Types", StringComparison.Ordinal))
                return Globals.GetEffectiveTypeEntries();
            if (string.Equals(settingsKey, "Priorities", StringComparison.Ordinal))
                return Globals.GetEffectivePriorityEntries();
            if (string.Equals(settingsKey, "Labels", StringComparison.Ordinal))
                return Globals.GetEffectiveLabelEntries();
            return null;
        }

        private Dictionary<string, string> GetOrCreateDraft(string language)
        {
            language = UserSettings.NormalizeLanguage(language);
            if (!_topicDrafts.TryGetValue(language, out var draft))
            {
                draft = new Dictionary<string, string>(StringComparer.Ordinal);
                _topicDrafts[language] = draft;
            }

            return draft;
        }

        private void AddStatus_Click(object sender, RoutedEventArgs e) =>
            AddNamedColorRow(_statusRows, StatusesGrid, Loc.NewStatusName);

        private void RemoveStatus_Click(object sender, RoutedEventArgs e) =>
            RemoveNamedColorRow(_statusRows, StatusesGrid);

        private void AddType_Click(object sender, RoutedEventArgs e) =>
            AddNamedColorRow(_typeRows, TypesGrid, Loc.NewTypeName);

        private void RemoveType_Click(object sender, RoutedEventArgs e) =>
            RemoveNamedColorRow(_typeRows, TypesGrid);

        private void AddPriority_Click(object sender, RoutedEventArgs e) =>
            AddNamedColorRow(_priorityRows, PrioritiesGrid, Loc.NewPriorityName);

        private void RemovePriority_Click(object sender, RoutedEventArgs e) =>
            RemoveNamedColorRow(_priorityRows, PrioritiesGrid);

        private void AddLabel_Click(object sender, RoutedEventArgs e) =>
            AddNamedColorRow(_labelRows, LabelsGrid, Loc.NewLabelName);

        private void RemoveLabel_Click(object sender, RoutedEventArgs e) =>
            RemoveNamedColorRow(_labelRows, LabelsGrid);

        private static void AddNamedColorRow(
            ObservableCollection<TopicStatusEntry> rows,
            DataGrid grid,
            string defaultName)
        {
            var entry = new TopicStatusEntry(
                defaultName,
                TopicStatusListCodec.ColorForIndex(rows.Count));
            rows.Add(entry);
            grid.SelectedItem = entry;
            grid.ScrollIntoView(entry);
        }

        private static void RemoveNamedColorRow(
            ObservableCollection<TopicStatusEntry> rows,
            DataGrid grid)
        {
            if (grid.SelectedItem is TopicStatusEntry selected)
                rows.Remove(selected);
            else if (rows.Count > 0)
                rows.RemoveAt(rows.Count - 1);
        }

        /// <summary>Выбор цвета через системную палитру Windows (статусы/типы/приоритеты/метки).</summary>
        private void NamedColor_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is FrameworkElement element) || !(element.DataContext is TopicStatusEntry entry))
                return;

            try
            {
                using (var dialog = new System.Windows.Forms.ColorDialog())
                {
                    dialog.FullOpen = true;
                    dialog.AnyColor = true;
                    dialog.SolidColorOnly = false;
                    dialog.AllowFullOpen = true;

                    System.Windows.Media.Color current;
                    try
                    {
                        current = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(
                            TopicStatusListCodec.NormalizeColor(entry.Color));
                    }
                    catch
                    {
                        current = System.Windows.Media.Colors.Gray;
                    }

                    dialog.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);
                    dialog.CustomColors = TopicStatusListCodec.Palette
                        .Select(HexToOleColor)
                        .Take(16)
                        .ToArray();

                    if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                        return;

                    entry.Color = string.Format(
                        "#{0:X2}{1:X2}{2:X2}",
                        dialog.Color.R,
                        dialog.Color.G,
                        dialog.Color.B);
                }
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
            }
        }

        /// <summary>Преобразует #RRGGBB в OLE COLOR для CustomColors в ColorDialog.</summary>
        private static int HexToOleColor(string hex)
        {
            try
            {
                var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(
                    TopicStatusListCodec.NormalizeColor(hex));
                // OLE: 0x00BBGGRR
                return c.R | (c.G << 8) | (c.B << 16);
            }
            catch
            {
                return 0;
            }
        }

        private void SelectDefaultBcfExportFormat()
        {
            if (DefaultBcfExportFormatCombo == null)
                return;

            string tag = BcfExportFormatSettings.SaveWithImageByDefault()
                ? BcfExportFormatSettings.FormatBcfWithImage
                : BcfExportFormatSettings.FormatBcf;

            foreach (ComboBoxItem item in DefaultBcfExportFormatCombo.Items)
            {
                if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
                {
                    DefaultBcfExportFormatCombo.SelectedItem = item;
                    return;
                }
            }

            if (DefaultBcfExportFormatCombo.Items.Count > 0)
                DefaultBcfExportFormatCombo.SelectedIndex = DefaultBcfExportFormatCombo.Items.Count - 1;
        }

        private void SaveDefaultBcfExportFormat()
        {
            var item = DefaultBcfExportFormatCombo?.SelectedItem as ComboBoxItem;
            string tag = item?.Tag as string;
            BcfExportFormatSettings.SetSaveWithImageByDefault(
                !string.Equals(tag, BcfExportFormatSettings.FormatBcf, StringComparison.OrdinalIgnoreCase));
        }

        private void SelectIssueSortMode(BcfIssueSortMode mode)
        {
            if (IssueSortModeCombo == null)
                return;

            string tag = mode.ToString();
            foreach (ComboBoxItem item in IssueSortModeCombo.Items)
            {
                if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
                {
                    IssueSortModeCombo.SelectedItem = item;
                    return;
                }
            }

            if (IssueSortModeCombo.Items.Count > 0)
                IssueSortModeCombo.SelectedIndex = 0;
        }

        private void SaveIssueSortMode()
        {
            var item = IssueSortModeCombo?.SelectedItem as ComboBoxItem;
            BcfIssueSortMode mode = IssueOrderXmlStore.ParseSortMode(item?.Tag as string, BcfIssueSortMode.CreationDateAsc);
            IssueOrderXmlStore.SetDefaultSortMode(mode);
            SelectedIssueSortMode = mode;
            IssueSortModeChanged = mode != _initialIssueSortMode;
        }

        private void SelectBcfWriteVersion(string version)
        {
            string normalized = Bcfier.Bcf.BcfVersionReader.NormalizeWriteVersion(version);
            foreach (var item in BcfWriteVersionCombo.Items)
            {
                if (item is ComboBoxItem comboItem
                    && string.Equals(comboItem.Tag as string, normalized, StringComparison.Ordinal))
                {
                    BcfWriteVersionCombo.SelectedItem = comboItem;
                    return;
                }
            }

            BcfWriteVersionCombo.SelectedIndex = 0;
        }

        private string GetSelectedBcfWriteVersion()
        {
            if (BcfWriteVersionCombo.SelectedItem is ComboBoxItem item
                && item.Tag is string version
                && !string.IsNullOrWhiteSpace(version))
            {
                return Bcfier.Bcf.BcfVersionReader.NormalizeWriteVersion(version);
            }

            return Bcfier.Bcf.BcfVersionReader.DefaultWriteVersion;
        }

        private async void BcfServerTestConnection_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                BcfServerStatusText.Text = Loc.Get("BcfServerTesting");
                string baseUrl = BcfServerSettings.NormalizeBaseUrl(BcfServerBaseUrlBox.Text);
                BcfServerBaseUrlBox.Text = baseUrl;

                using var client = new BcfServerClient(baseUrl);
                string displayName = await client.LoginAsync(BcfServerLoginBox.Text, BcfServerPasswordBox.Password)
                    .ConfigureAwait(true);

                IReadOnlyList<BcfServerClient.ProjectItem> projects =
                    await client.GetProjectsAsync().ConfigureAwait(true);

                BcfServerStatusText.Text = Loc.Format("BcfServerTestOk", displayName, projects.Count);
                await RefreshGoogleSheetsAccessAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                BcfServerStatusText.Text = Loc.Format("BcfServerTestError", ex.Message);
            }
        }

        private Guid? GetSelectedProjectId()
        {
            if (Guid.TryParse(UserSettings.Get(BcfServerSettings.ProjectIdKey), out Guid saved))
                return saved;
            return null;
        }

        private void UpdateGoogleSheetsTabVisibility()
        {
            if (GoogleSheetsGroup != null)
                GoogleSheetsGroup.Visibility = _canAccessGoogleSheets ? Visibility.Visible : Visibility.Collapsed;
            bool edit = _canEditGoogleSheetsSettings;
            if (GoogleSheetsEnabledBox != null)
                GoogleSheetsEnabledBox.IsEnabled = edit;
            if (GoogleSheetsJsonBox != null)
                GoogleSheetsJsonBox.IsEnabled = edit;
            if (GoogleSheetsDriveFolderBox != null)
                GoogleSheetsDriveFolderBox.IsEnabled = edit;
            if (GoogleSheetsSaveBtn != null)
                GoogleSheetsSaveBtn.IsEnabled = edit;
        }

        private async Task RefreshGoogleSheetsAccessAsync()
        {
            _canAccessGoogleSheets = false;
            _canEditGoogleSheetsSettings = false;
            UpdateGoogleSheetsTabVisibility();
            Guid? projectId = GetSelectedProjectId();
            if (projectId == null)
                return;

            try
            {
                string baseUrl = BcfServerSettings.NormalizeBaseUrl(BcfServerBaseUrlBox.Text);
                using var client = new BcfServerClient(baseUrl);
                await client.LoginAsync(BcfServerLoginBox.Text, BcfServerPasswordBox.Password).ConfigureAwait(true);
                BcfServerClient.ProjectMyRole role = await client.GetMyRoleAsync(projectId.Value).ConfigureAwait(true);
                _canAccessGoogleSheets = role != null && (role.CanEditBcf || role.CanModerate || role.IsSystemAdmin);
                UpdateGoogleSheetsTabVisibility();
                if (_canAccessGoogleSheets)
                    await LoadGoogleSheetsSettingsAsync(client, projectId.Value).ConfigureAwait(true);
            }
            catch
            {
                _canAccessGoogleSheets = false;
                _canEditGoogleSheetsSettings = false;
                UpdateGoogleSheetsTabVisibility();
            }
        }

        private async Task LoadGoogleSheetsSettingsAsync(BcfServerClient client, Guid projectId)
        {
            BcfServerClient.GoogleSheetsSettings settings =
                await client.GetGoogleSheetsSettingsAsync(projectId).ConfigureAwait(true);
            _canEditGoogleSheetsSettings = settings.CanEditSettings;
            UpdateGoogleSheetsTabVisibility();
            GoogleSheetsEnabledBox.IsChecked = settings.Enabled;
            if (GoogleSheetsDriveFolderBox != null)
                GoogleSheetsDriveFolderBox.Text = settings.DriveFolderId ?? string.Empty;
            if (settings.Configured && !string.IsNullOrWhiteSpace(settings.ClientEmail))
                GoogleSheetsEmailText.Text = Loc.Format("GoogleSheetsConfiguredAs", settings.ClientEmail);
            else
                GoogleSheetsEmailText.Text = Loc.GoogleSheetsNotConfigured;

            GoogleSheetsStatusText.Text = string.Empty;
            GoogleSheetsGroup.ToolTip = settings.CanEditSettings
                ? Loc.GoogleSheetsHint
                : Loc.GoogleSheetsSettingsReadOnly;
        }

        /// <summary>
        /// Открывает Google Cloud Console со списком сервисных аккаунтов.
        /// </summary>
        private void GoogleSheetsOpenConsole_Click(object sender, RoutedEventArgs e)
        {
            const string url = "https://console.cloud.google.com/iam-admin/serviceaccounts";
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                GoogleSheetsStatusText.Text = Loc.Format("BcfServerTestError", ex.Message);
            }
        }

        private async void GoogleSheetsLoad_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Guid? projectId = GetSelectedProjectId();
                if (projectId == null)
                {
                    GoogleSheetsStatusText.Text = Loc.GoogleSheetsNeedProject;
                    return;
                }

                string baseUrl = BcfServerSettings.NormalizeBaseUrl(BcfServerBaseUrlBox.Text);
                using var client = new BcfServerClient(baseUrl);
                await client.LoginAsync(BcfServerLoginBox.Text, BcfServerPasswordBox.Password).ConfigureAwait(true);
                BcfServerClient.ProjectMyRole role = await client.GetMyRoleAsync(projectId.Value).ConfigureAwait(true);
                _canAccessGoogleSheets = role != null && (role.CanEditBcf || role.CanModerate || role.IsSystemAdmin);
                UpdateGoogleSheetsTabVisibility();
                if (!_canAccessGoogleSheets)
                {
                    GoogleSheetsStatusText.Text = Loc.GoogleSheetsExportNeedManage;
                    return;
                }

                await LoadGoogleSheetsSettingsAsync(client, projectId.Value).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                GoogleSheetsStatusText.Text = Loc.Format("BcfServerTestError", ex.Message);
            }
        }

        private async void GoogleSheetsTest_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Guid? projectId = GetSelectedProjectId();
                if (projectId == null)
                {
                    GoogleSheetsStatusText.Text = Loc.GoogleSheetsNeedProject;
                    return;
                }

                string baseUrl = BcfServerSettings.NormalizeBaseUrl(BcfServerBaseUrlBox.Text);
                using var client = new BcfServerClient(baseUrl);
                await client.LoginAsync(BcfServerLoginBox.Text, BcfServerPasswordBox.Password).ConfigureAwait(true);
                BcfServerClient.GoogleSheetsTestResult result =
                    await client.TestGoogleSheetsAsync(projectId.Value).ConfigureAwait(true);
                GoogleSheetsStatusText.Text = result.Ok
                    ? Loc.Format("GoogleSheetsConfiguredAs", result.ClientEmail ?? "")
                    : Loc.Format("BcfServerTestError", result.Error ?? "failed");
            }
            catch (Exception ex)
            {
                GoogleSheetsStatusText.Text = Loc.Format("BcfServerTestError", ex.Message);
            }
        }

        private async void GoogleSheetsTestDrive_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Guid? projectId = GetSelectedProjectId();
                if (projectId == null)
                {
                    GoogleSheetsStatusText.Text = Loc.GoogleSheetsNeedProject;
                    return;
                }

                string baseUrl = BcfServerSettings.NormalizeBaseUrl(BcfServerBaseUrlBox.Text);
                using var client = new BcfServerClient(baseUrl);
                await client.LoginAsync(BcfServerLoginBox.Text, BcfServerPasswordBox.Password).ConfigureAwait(true);
                BcfServerClient.GoogleSheetsDriveTestResult result =
                    await client.TestGoogleDriveAsync(projectId.Value).ConfigureAwait(true);
                GoogleSheetsStatusText.Text = result.Ok
                    ? Loc.Format("GoogleSheetsDriveOk", result.FolderId ?? "", result.ClientEmail ?? "")
                    : Loc.Format("BcfServerTestError", result.Error ?? "failed");
            }
            catch (Exception ex)
            {
                GoogleSheetsStatusText.Text = Loc.Format("BcfServerTestError", ex.Message);
            }
        }

        private async void GoogleSheetsSave_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Guid? projectId = GetSelectedProjectId();
                if (projectId == null)
                {
                    GoogleSheetsStatusText.Text = Loc.GoogleSheetsNeedProject;
                    return;
                }

                string baseUrl = BcfServerSettings.NormalizeBaseUrl(BcfServerBaseUrlBox.Text);
                using var client = new BcfServerClient(baseUrl);
                await client.LoginAsync(BcfServerLoginBox.Text, BcfServerPasswordBox.Password).ConfigureAwait(true);

                string json = string.IsNullOrWhiteSpace(GoogleSheetsJsonBox.Text)
                    ? null
                    : GoogleSheetsJsonBox.Text.Trim();
                BcfServerClient.GoogleSheetsSettings saved = await client.PutGoogleSheetsSettingsAsync(
                    projectId.Value,
                    json,
                    GoogleSheetsEnabledBox.IsChecked == true,
                    GoogleDriveFolderRef.Normalize(GoogleSheetsDriveFolderBox?.Text)).ConfigureAwait(true);

                GoogleSheetsJsonBox.Clear();
                _canEditGoogleSheetsSettings = saved.CanEditSettings;
                UpdateGoogleSheetsTabVisibility();
                if (GoogleSheetsDriveFolderBox != null)
                    GoogleSheetsDriveFolderBox.Text = saved.DriveFolderId ?? string.Empty;
                if (saved.Configured && !string.IsNullOrWhiteSpace(saved.ClientEmail))
                    GoogleSheetsEmailText.Text = Loc.Format("GoogleSheetsConfiguredAs", saved.ClientEmail);
                else
                    GoogleSheetsEmailText.Text = Loc.GoogleSheetsNotConfigured;
                GoogleSheetsEnabledBox.IsChecked = saved.Enabled;
                GoogleSheetsGroup.ToolTip = saved.CanEditSettings
                    ? Loc.GoogleSheetsHint
                    : Loc.GoogleSheetsSettingsReadOnly;
                GoogleSheetsStatusText.Text = Loc.Get("BcfServerSyncOk");
            }
            catch (Exception ex)
            {
                GoogleSheetsStatusText.Text = Loc.Format("BcfServerTestError", ex.Message);
            }
        }

        private void CommitNamedColorGrids()
        {
            foreach (DataGrid grid in new[] { StatusesGrid, TypesGrid, PrioritiesGrid, LabelsGrid })
            {
                if (grid == null)
                    continue;
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                grid.CommitEdit(DataGridEditingUnit.Row, true);
            }
        }

        private void SaveBtnClick(object sender, RoutedEventArgs e)
        {
            // Завершить редактирование ячеек DataGrid перед сохранением
            CommitNamedColorGrids();

            foreach (var control in _controlsToSave)
                UserSettings.SaveControlSettings(control);

            CaptureTopicListsToDraft(_editingLanguage);

            foreach (var langDraft in _topicDrafts)
            {
                foreach (var pair in langDraft.Value)
                    UserSettings.SetLanguageBound(pair.Key, pair.Value, langDraft.Key);
            }

            UserSettings.Set("Language", _editingLanguage);
            UserSettings.Set(Bcfier.Bcf.BcfVersionReader.WriteVersionSettingKey, GetSelectedBcfWriteVersion());
            SaveDefaultBcfExportFormat();
            SaveIssueSortMode();
            Loc.ApplyCultureFromSettings();
            SaveServerSettings();

            CustomFieldsDefsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            CustomFieldsDefsGrid.CommitEdit(DataGridEditingUnit.Row, true);

            string duplicateName = _customFieldDefs
                .Select(d => d.Name?.Trim() ?? string.Empty)
                .Where(n => n.Length > 0)
                .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .FirstOrDefault();
            if (duplicateName != null)
            {
                MessageBox.Show(
                    Loc.Format("CustomFieldDuplicateName", duplicateName),
                    Loc.Warning,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            CustomFieldDefinitionsStore.Save(_customFieldDefs);

            DialogResult = true;
        }

        private void AddCustomFieldDef_Click(object sender, RoutedEventArgs e)
        {
            var def = new CustomFieldDefinition
            {
                Name = Loc.CustomFieldName + " " + (_customFieldDefs.Count + 1),
                FieldType = CustomFieldType.Text
            };
            _customFieldDefs.Add(def);
            CustomFieldsDefsGrid.SelectedItem = def;
            CustomFieldsDefsGrid.ScrollIntoView(def);
        }

        private void RemoveCustomFieldDef_Click(object sender, RoutedEventArgs e)
        {
            if (CustomFieldsDefsGrid.SelectedItem is CustomFieldDefinition def)
                _customFieldDefs.Remove(def);
        }

        private void SaveServerSettings()
        {
            BcfServerSettings settings = BcfServerSettingsStore.Load();
            settings.BaseUrl = BcfServerBaseUrlBox.Text;
            settings.Login = BcfServerLoginBox.Text;
            settings.Password = BcfServerPasswordBox.Password;
            settings.SyncIntervalSeconds = BcfServerSettings.ParseSyncInterval(BcfServerSyncIntervalBox.Text);
            BcfServerSettingsStore.Save(settings);
        }

        private void CancelBtnClick(object sender, RoutedEventArgs e) => DialogResult = false;

        private void editphoto_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = Loc.Get("OpenExeFilter"),
                DefaultExt = ".exe"
            };

            if (dialog.ShowDialog() == true)
                editSnap.Text = dialog.FileName;
        }
    }
}
