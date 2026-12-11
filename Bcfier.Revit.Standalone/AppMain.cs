using System;
using System.Collections.Generic;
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
    /// и IPC для открытия .bcf/.bcfzip из Explorer (SmartBcfier.Open.exe).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class AppMain : IExternalApplication
    {
        private bool _ipcStarted;

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                // SP уже встраивает BCFier (кнопки + IPC). Если оба add-in активны,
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

                // Named pipe вместо WH_MOUSE_LL: курсор не привязан к зависаниям Revit.
                BcfOpenIpc.Start();
                _ipcStarted = true;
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
            if (_ipcStarted)
                BcfOpenIpc.Stop();
            return Result.Succeeded;
        }

        /// <summary>
        /// Рядом лежит SP.addin — BCFier уже встроен в SP, standalone не поднимаем.
        /// </summary>
        private static bool IsSpHostPresent(UIControlledApplication application)
        {
            return ManifestExistsInAddins(application, "SP.addin");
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
