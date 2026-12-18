using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;

namespace Bcfier.Win
{
    /// <summary>
    /// Точка входа Windows Viewer.
    /// </summary>
    public partial class App : Application
    {
        /// <summary>
        /// Применяет культуру и имя автора до показа главного окна.
        /// </summary>
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            try
            {
                Loc.ApplyCultureFromSettings();
                // Хост без Revit: Windows login. BCFusername читает BcfAuthorContext первым.
                BcfAuthorContext.GetCurrentAuthor = () => Utils.GetWindowsUsername();
                BcfHostCapabilities.ConfigureStandaloneWin();
                BcfFileAssociation.EnsureRegistered();
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
            }

            base.OnStartup(e);
        }

        /// <summary>
        /// Не даёт необработанной ошибке WPF закрыть Viewer (клик по Id / ссылке на вид без Revit).
        /// </summary>
        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                e.Handled = true;
                ExceptionUi.Show(e.Exception);
            }
            catch
            {
                e.Handled = true;
            }
        }

        private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                ExceptionUi.Show(e.ExceptionObject as Exception);
            }
            catch
            {
            }
        }

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            try
            {
                e.SetObserved();
                ExceptionUi.Show(e.Exception);
            }
            catch
            {
            }
        }
    }
}
