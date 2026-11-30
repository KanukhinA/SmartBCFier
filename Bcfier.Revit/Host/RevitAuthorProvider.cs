using Autodesk.Revit.UI;

namespace Bcfier.Revit.Host
{
    /// <summary>
    /// Имя пользователя Revit (Application.Username).
    /// Приоритет «настройки BCFier → хост» задаётся в <see cref="Bcfier.Data.BcfAuthorContext"/>.
    /// </summary>
    public sealed class RevitAuthorProvider : IBcfierAuthorProvider
    {
        private readonly UIApplication _uiApp;

        public RevitAuthorProvider(UIApplication uiApp)
        {
            _uiApp = uiApp;
        }

        public string GetCurrentAuthor()
        {
            string revitUser = _uiApp?.Application?.Username;
            return string.IsNullOrWhiteSpace(revitUser) ? null : revitUser.Trim();
        }
    }
}
