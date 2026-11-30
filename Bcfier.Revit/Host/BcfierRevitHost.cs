using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.Revit.Entry;
using Bcfier.UserControls;

namespace Bcfier.Revit.Host
{
    /// <summary>
    /// Единая точка запуска BCF-панели (standalone add-in и внешние хосты).
    /// </summary>
    public static class BcfierRevitHost
    {
        private static RevitWindow _openWindow;
        private static IBcfierAuthorProvider _authorProvider;
        private static bool _wpfBootstrapped;
        private static bool _assemblyResolveHooked;

        /// <summary>
        /// ClosedXML 0.104 требует DocumentFormat.OpenXml 3.x. Revit и сторонние плагины
        /// (SpreadsheetEdit и др.) часто уже грузят OpenXml 2.x. Если вернуть чужую сборку
        /// по имени, SaveAs падает с VerificationException на AddNewPart&lt;WorksheetPart&gt;.
        /// Всегда отдаём DLL из нашей папки аддина; чужие копии под тем же именем игнорируем.
        /// </summary>
        private static readonly string[] PrivateAssemblyNames =
        {
            // Pack URI /Bcfier;component/... → Assembly.Load("Bcfier"); без резолва BAML не находится.
            "Bcfier",
            "ClosedXML",
            "ClosedXML.Parser",
            "DocumentFormat.OpenXml",
            "DocumentFormat.OpenXml.Framework",
            "ExcelNumberFormat",
            "SixLabors.Fonts",
            "RBush",
            "Microsoft.Bcl.HashCode",
        };

        /// <summary>
        /// Подключает AssemblyResolve как можно раньше (лучше в OnStartup), до Excel-экспорта.
        /// </summary>
        public static void EnsurePrivateAssemblyResolve()
        {
            EnsureAssemblyResolve();
        }

        private static void EnsureAssemblyResolve()
        {
            if (_assemblyResolveHooked)
                return;
            _assemblyResolveHooked = true;
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            PreloadIfPresent("DocumentFormat.OpenXml.Framework");
            PreloadIfPresent("DocumentFormat.OpenXml");
            PreloadIfPresent("ClosedXML.Parser");
            PreloadIfPresent("ClosedXML");
        }

        private static void PreloadIfPresent(string assemblyName)
        {
            try
            {
                if (FindLoaded(assemblyName) != null)
                    return;

                string dir = Path.GetDirectoryName(typeof(BcfierRevitHost).Assembly.Location);
                string path = Path.Combine(dir ?? string.Empty, assemblyName + ".dll");
                if (File.Exists(path))
                    Assembly.LoadFrom(path);
            }
            catch
            {
                // Excel-зависимости опциональны до первого экспорта
            }
        }

        private static Assembly FindLoaded(string assemblyName, string preferredFullPath = null)
        {
            Assembly any = null;
            foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(loaded.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(preferredFullPath) && !string.IsNullOrEmpty(loaded.Location))
                {
                    try
                    {
                        if (string.Equals(
                                Path.GetFullPath(loaded.Location),
                                preferredFullPath,
                                StringComparison.OrdinalIgnoreCase))
                            return loaded;
                    }
                    catch
                    {
                    }
                }

                if (any == null)
                    any = loaded;
            }

            return any;
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                var requested = new AssemblyName(args.Name);
                if (Array.IndexOf(PrivateAssemblyNames, requested.Name) < 0)
                    return null;

                string dir = Path.GetDirectoryName(typeof(BcfierRevitHost).Assembly.Location);
                string path = Path.Combine(dir ?? string.Empty, requested.Name + ".dll");
                if (!File.Exists(path))
                    return null;

                string fullPath = Path.GetFullPath(path);

                // Имя уже занято в AppDomain — возвращаем существующую, иначе LoadFrom валит ленту.
                Assembly existing = FindLoaded(requested.Name, fullPath);
                if (existing != null)
                    return existing;

                return Assembly.LoadFrom(fullPath);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Текущий провайдер имени автора (Revit username).
        /// </summary>
        public static IBcfierAuthorProvider AuthorProvider => _authorProvider;

        /// <summary>Открытое окно BCFier или null, если панель ещё не запускали.</summary>
        public static RevitWindow TryGetOpenWindow() => _openWindow;

        /// <summary>
        /// Готовит WPF/автора для Quick BCF до открытия панели (capture/annotate overlays).
        /// </summary>
        public static void EnsureQuickBcfUi(UIApplication uiApp)
        {
            if (uiApp == null)
                throw new ArgumentNullException(nameof(uiApp));

            EnsureAssemblyResolve();
            EnsureWpfForRevit();
            Bcfier.Annotate.WpfResourceBootstrap.Ensure();
            _authorProvider = new RevitAuthorProvider(uiApp);
            Bcfier.Data.BcfAuthorContext.GetCurrentAuthor = () => _authorProvider.GetCurrentAuthor();
            Bcfier.Data.BcfHostCapabilities.ConfigureRevit();
            BindTaskDialogErrorHandler();
            BindTaskDialogConfirmSaveHandler();
            RevitComponentListHost.Register(uiApp);
            Bcfier.Data.Globals.LoadFromUserSettings();
        }

        /// <summary>
        /// Открывает modeless-окно BCFier. Повторный вызов активирует существующее окно.
        /// </summary>
        public static Window OpenPanel(UIApplication uiApp, IntPtr ownerHandle)
        {
            if (uiApp == null)
                throw new ArgumentNullException(nameof(uiApp));

            try
            {
                EnsureQuickBcfUi(uiApp);

                if (_openWindow != null)
                {
                    // Повторный вызов команды — только активируем существующее окно
                    if (_openWindow.WindowState == WindowState.Minimized)
                        _openWindow.WindowState = WindowState.Normal;

                    _openWindow.Activate();
                    return _openWindow;
                }

                var handler = new ExtEvntOpenView();
                var extEvent = ExternalEvent.Create(handler);
                _openWindow = new RevitWindow(uiApp, extEvent, handler);

                if (ownerHandle != IntPtr.Zero)
                {
                    new WindowInteropHelper(_openWindow) { Owner = ownerHandle };
                }

                _openWindow.Closed += (_, __) => _openWindow = null;
                _openWindow.Show();
                return _openWindow;
            }
            catch (Exception ex)
            {
                _openWindow = null;
                ShowRevitError(Loc.ProductName, FormatException(ex));
                return null;
            }
        }

        /// <summary>
        /// Открывает панель BCFier и загружает переданные .bcf / .bcfzip.
        /// </summary>
        public static void OpenPanelAndLoadFiles(UIApplication uiApp, IntPtr ownerHandle, IEnumerable<string> paths)
        {
            if (paths == null)
                return;

            Window window = OpenPanel(uiApp, ownerHandle);
            if (window is RevitWindow revitWindow)
                revitWindow.OpenDroppedBcfFiles(paths);
        }

        /// <summary>
        /// Подключает TaskDialog к Bcfier. Прямой сеттер ErrorDialog нельзя вызывать:
        /// если Revit уже загрузил старый Bcfier.dll, будет MissingMethodException.
        /// </summary>
        private static void BindTaskDialogErrorHandler()
        {
            try
            {
                PropertyInfo property = typeof(Bcfier.Data.BcfHostCapabilities).GetProperty("ErrorDialog");
                if (property == null || !property.CanWrite)
                    return;

                Action<string, string> handler = ShowRevitError;
                property.SetValue(null, handler);
            }
            catch
            {
                // Старый Bcfier.dll без ErrorDialog: ошибки пойдут в MessageBox
            }
        }

        /// <summary>
        /// Подключает TaskDialog для вопроса «сохранить отчёт?» при закрытии.
        /// </summary>
        private static void BindTaskDialogConfirmSaveHandler()
        {
            try
            {
                PropertyInfo property = typeof(Bcfier.Data.BcfHostCapabilities).GetProperty("ConfirmSaveDialog");
                if (property == null || !property.CanWrite)
                    return;

                Func<string, string, MessageBoxResult> handler = ShowRevitConfirmSave;
                property.SetValue(null, handler);
            }
            catch
            {
                // Старый Bcfier.dll без ConfirmSaveDialog: останется MessageBox
            }
        }

        /// <summary>
        /// Показывает ошибку через Revit TaskDialog, без обращения к новым членам Bcfier.dll.
        /// </summary>
        public static void ShowRevitError(string title, string message)
        {
            try
            {
                RevitExceptionUi.Show(message ?? string.Empty, title);
            }
            catch
            {
                try
                {
                    ExceptionUi.Show(message, title);
                }
                catch
                {
                    // Диалог не должен ронять команду Revit
                }
            }
        }

        /// <summary>
        /// Вопрос о сохранении отчёта через Revit TaskDialog (Да / Нет / Отмена).
        /// </summary>
        public static MessageBoxResult ShowRevitConfirmSave(string title, string message)
        {
            try
            {
                using (var dialog = new TaskDialog(string.IsNullOrWhiteSpace(title) ? Loc.Get("SaveReportTitle") : title))
                {
                    dialog.TitleAutoPrefix = false;
                    dialog.MainInstruction = string.IsNullOrWhiteSpace(title)
                        ? Loc.Get("SaveReportTitle")
                        : title;
                    dialog.MainContent = message ?? string.Empty;
                    dialog.CommonButtons =
                        TaskDialogCommonButtons.Yes
                        | TaskDialogCommonButtons.No
                        | TaskDialogCommonButtons.Cancel;
                    dialog.DefaultButton = TaskDialogResult.Cancel;

                    TaskDialogResult result = dialog.Show();
                    switch (result)
                    {
                        case TaskDialogResult.Yes:
                            return MessageBoxResult.Yes;
                        case TaskDialogResult.No:
                            return MessageBoxResult.No;
                        default:
                            return MessageBoxResult.Cancel;
                    }
                }
            }
            catch
            {
                try
                {
                    return MessageBox.Show(
                        message ?? string.Empty,
                        title ?? Loc.Get("SaveReportTitle"),
                        MessageBoxButton.YesNoCancel,
                        MessageBoxImage.Question,
                        MessageBoxResult.Cancel);
                }
                catch
                {
                    return MessageBoxResult.Cancel;
                }
            }
        }

        private static string FormatException(Exception ex)
        {
            if (ex == null)
                return string.Empty;

            var parts = new System.Collections.Generic.List<string>();
            for (Exception current = ex; current != null; current = current.InnerException)
            {
                parts.Add(current.GetType().FullName + ": " + current.Message);
            }

            return string.Join(Environment.NewLine + " ---> ", parts)
                   + Environment.NewLine + Environment.NewLine
                   + ex;
        }

        /// <summary>
        /// Создаёт Application.Current и задаёт ResourceAssembly = Bcfier (темы/иконки).
        /// </summary>
        private static void EnsureWpfForRevit()
        {
            if (_wpfBootstrapped)
                return;

            if (Application.Current == null)
            {
                // Modeless WPF в хосте Revit без своего App.xaml
                new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };
            }

            Assembly bcfierAsm = typeof(BcfierPanel).Assembly;
            try
            {
                // Всегда стараемся закрепить Bcfier: иначе AnnotateSessionWindow.xaml не грузится.
                Application.ResourceAssembly = bcfierAsm;
            }
            catch
            {
                // ResourceAssembly уже зафиксирован хостом
            }

            Loc.ApplyCultureFromSettings();
            EnsureApplicationBrushResources();
            Bcfier.Annotate.WpfResourceBootstrap.Ensure();
            _wpfBootstrapped = true;
        }

        /// <summary>
        /// В Application только Colors (кисти). AppTheme с неявным Button туда нельзя —
        /// ломает крестики системных вкладок Revit. Стили — в Resources окон/панелей.
        /// Colors нужны: StaticResource в UserControl при инициализации ещё не видит Window.
        /// </summary>
        private static void EnsureApplicationBrushResources()
        {
            try
            {
                if (Application.Current == null)
                    return;

                const string colorsUri = "pack://application:,,,/Bcfier;component/Themes/Colors.xaml";
                bool hasColors = Application.Current.Resources.MergedDictionaries
                    .Any(d => string.Equals(d.Source?.OriginalString, colorsUri, StringComparison.OrdinalIgnoreCase));
                if (hasColors)
                    return;

                Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri(colorsUri, UriKind.Absolute)
                });
            }
            catch
            {
                // кисти не критичны до первого окна; окно подхватит через свои MergedDictionaries
            }
        }
    }
}
