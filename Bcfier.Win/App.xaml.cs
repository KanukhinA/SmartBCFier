using System;
using System.Windows;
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
    }
}
