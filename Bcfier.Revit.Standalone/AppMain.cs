using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Bcfier.Localization;
using Bcfier.Revit.Host;

namespace Bcfier.Revit.Standalone
{
    /// <summary>
    /// Регистрация вкладки BCFier на ленте Revit (standalone-сборка)
    /// и перехват drop .bcf/.bcfzip на окно Revit (если другой add-in уже перехватывает drop).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class AppMain : IExternalApplication
    {
        private UIControlledApplication _dropHookApp;
        private int _dropHookIdleTicks;
        private bool _dropHookEnabled;

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                // SP уже встраивает BCFier (кнопки + drop-hook). Если оба add-in активны,
                // standalone грузит Bcfier.dll из Addins раньше SP → Revit держит эту копию
                // (тот же AssemblyVersion), а свежая рядом с SP_Addin игнорируется.
                if (IsSpHostPresent(application))
                    return Result.Succeeded;

                // До открытия панели: ClosedXML/OpenXml должны резолвиться из нашей папки.
                BcfierRevitHost.EnsurePrivateAssemblyResolve();
                Loc.ApplyCultureFromSettings();
                string path = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                RibbonPanel panel = application.CreateRibbonPanel(Loc.RibbonPanel);
                string addinDll = Path.Combine(path, "BCFier.Revit.Addin.dll");
                string revitDll = Path.Combine(path, "Bcfier.Revit.dll");

                // Отдельные PushButton (не Split): у пунктов SplitButton Revit часто
                // не вызывает команду по KeyboardShortcuts. CommandId (2× CustomCtrl_):
                // CustomCtrl_%CustomCtrl_%Add-Ins%{Loc.RibbonPanel}%BCFier
                // CustomCtrl_%CustomCtrl_%Add-Ins%{Loc.RibbonPanel}%BCFierQuickBcf
                var mainData = new PushButtonData(
                    "BCFier",
                    Loc.RibbonButton,
                    addinDll,
                    "Bcfier.Revit.Standalone.CmdMain");
                mainData.ToolTip = Loc.RibbonTooltip;
                mainData.Image = LoadPng("Bcfier.Revit.Standalone.Assets.SmartBcfier16.png");
                mainData.LargeImage = LoadPng("Bcfier.Revit.Standalone.Assets.SmartBcfier32.png");

                var quickData = new PushButtonData(
                    "BCFierQuickBcf",
                    Loc.QuickBcfRibbonButton,
                    revitDll,
                    "Bcfier.Revit.Entry.CmdQuickBcf");
                quickData.ToolTip = Loc.QuickBcfRibbonTooltip;
                quickData.Image = LoadPng("Bcfier.Revit.Standalone.Assets.QuickBcf16.png");
                quickData.LargeImage = LoadPng("Bcfier.Revit.Standalone.Assets.QuickBcf32.png");

                panel.AddItem(mainData);
                panel.AddItem(quickData);

                // Если другой add-in уже поставил WH_MOUSE_LL для .bcf, второй хук откроет файл дважды.
                _dropHookEnabled = !IsForeignBcfDropHandlerPresent(application);
                if (_dropHookEnabled)
                {
                    BcfRevitDropHook.Initialize();
                    ScheduleBcfDropHook(application);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), Loc.RibbonPanel);
                return Result.Failed;
            }

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            if (!_dropHookEnabled)
                return Result.Succeeded;

            UnscheduleBcfDropHook();
            BcfRevitDropHook.Uninstall();
            return Result.Succeeded;
        }

        /// <summary>
        /// Имена сборок/манифестов других продуктов, которые уже перехватывают drop .bcf.
        /// SP.addin — хост SP со своим BcfRevitDropHook.
        /// </summary>
        private static readonly string[] ForeignDropHandlerAssemblies = { "SP_Addin" };
        private static readonly string[] ForeignDropHandlerManifests = { "SP.addin" };

        /// <summary>
        /// Рядом лежит SP.addin — BCFier уже встроен в SP, standalone не поднимаем.
        /// </summary>
        private static bool IsSpHostPresent(UIControlledApplication application)
        {
            return ManifestExistsInAddins(application, "SP.addin");
        }

        /// <summary>
        /// Другой add-in уже обслуживает drop .bcf — не ставим второй хук.
        /// Проверяем загруженные сборки и манифесты в Addins (несколько VersionNumber / годов).
        /// </summary>
        private static bool IsForeignBcfDropHandlerPresent(UIControlledApplication application)
        {
            if (ForeignDropHandlerAssemblies.Length == 0 && ForeignDropHandlerManifests.Length == 0)
                return false;

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    string name = assembly.GetName().Name;
                    foreach (string foreign in ForeignDropHandlerAssemblies)
                    {
                        if (!string.IsNullOrWhiteSpace(foreign)
                            && string.Equals(name, foreign, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                catch
                {
                }
            }

            foreach (string manifest in ForeignDropHandlerManifests)
            {
                if (!string.IsNullOrWhiteSpace(manifest)
                    && ManifestExistsInAddins(application, manifest))
                    return true;
            }

            return false;
        }

        private static bool ManifestExistsInAddins(UIControlledApplication application, string manifestFileName)
        {
            try
            {
                string root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Autodesk",
                    "Revit",
                    "Addins");

                var candidates = new List<string>();
                try
                {
                    string version = application.ControlledApplication.VersionNumber;
                    if (!string.IsNullOrWhiteSpace(version))
                        candidates.Add(version);
                }
                catch
                {
                }

                candidates.AddRange(new[] { "2022", "2023", "2024", "2025", "2026" });
                foreach (string folder in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (File.Exists(Path.Combine(root, folder, manifestFileName)))
                        return true;
                }
            }
            catch
            {
            }

            return false;
        }

        /// <summary>
        /// MainWindowHandle появляется не сразу. Хук не трогает OLE холста.
        /// </summary>
        private void ScheduleBcfDropHook(UIControlledApplication application)
        {
            UnscheduleBcfDropHook();
            _dropHookApp = application;
            _dropHookIdleTicks = 0;
            application.Idling += OnIdlingInstallBcfDropHook;
        }

        private void UnscheduleBcfDropHook()
        {
            if (_dropHookApp == null)
                return;

            _dropHookApp.Idling -= OnIdlingInstallBcfDropHook;
            _dropHookApp = null;
            _dropHookIdleTicks = 0;
        }

        private void OnIdlingInstallBcfDropHook(object sender, EventArgs e)
        {
            IntPtr hwnd = IntPtr.Zero;
            if (sender is UIApplication uiApp)
                hwnd = uiApp.MainWindowHandle;

            if (hwnd == IntPtr.Zero)
                hwnd = Process.GetCurrentProcess().MainWindowHandle;

            if (hwnd != IntPtr.Zero)
                BcfRevitDropHook.TryInstall(hwnd);
            else
                BcfRevitDropHook.Refresh();

            if (++_dropHookIdleTicks >= 8)
                UnscheduleBcfDropHook();
        }

        private static ImageSource LoadPng(string resourceName)
        {
            try
            {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                        return null;

                    var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.Default);
                    return decoder.Frames[0];
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
