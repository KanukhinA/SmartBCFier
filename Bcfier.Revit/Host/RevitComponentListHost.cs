using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Revit.Data;
using Bcfier.Revit.Entry;
using Bcfier.Windows;

namespace Bcfier.Revit.Host
{
    /// <summary>
    /// Revit-реализация окна выбора элементов viewpoint.
    /// </summary>
    public static class RevitComponentListHost
    {
        private static ExternalEvent _selectEvent;
        private static ExtEvntSelectElements _selectHandler;
        private static ExternalEvent _refreshLinksEvent;
        private static ExtEvntRefreshComponentLinks _refreshLinksHandler;
        private static ExternalEvent _pickEvent;
        private static ExtEvntPickModelElements _pickHandler;
        private static ExternalEvent _completeAddViewEvent;
        private static ExtEvntCompleteAddView _completeAddViewHandler;
        private static UIApplication _uiApp;

        public static void Register(UIApplication uiApp)
        {
            _uiApp = uiApp;
            // ExternalEvent нельзя создавать из modeless WPF — только здесь, в контексте команды Revit.
            // Не пересоздаём при повторном OpenPanel: иначе диалог «Добавить вид» держит старый handler.
            if (_selectHandler == null)
            {
                _selectHandler = new ExtEvntSelectElements();
                _selectEvent = ExternalEvent.Create(_selectHandler);
            }

            if (_refreshLinksHandler == null)
            {
                _refreshLinksHandler = new ExtEvntRefreshComponentLinks();
                _refreshLinksEvent = ExternalEvent.Create(_refreshLinksHandler);
            }

            if (_pickHandler == null)
            {
                _pickHandler = new ExtEvntPickModelElements();
                _pickEvent = ExternalEvent.Create(_pickHandler);
            }

            if (_completeAddViewHandler == null)
            {
                _completeAddViewHandler = new ExtEvntCompleteAddView();
                _completeAddViewEvent = ExternalEvent.Create(_completeAddViewHandler);
            }

            ComponentListHost.SelectInModel = SelectInModel;
            ComponentListHost.ResolveElementId = ResolveElementId;
            ComponentListHost.RunWithRevitContext = ScheduleRefreshComponentLinks;
            ComponentListHost.TryGetCachedElementId = TryGetCachedElementId;
            ComponentListHost.GetActiveDocumentInfo = GetActiveDocumentInfo;

            ComponentListHost.CreateWindow = (components, editMode) =>
            {
                return new ComponentsList(
                    components,
                    editMode,
                    editMode ? selected => ApplySelection(components, selected) : null,
                    targets => SelectInModel(targets, false));
            };
        }

        private static (string Title, string PathName) GetActiveDocumentInfo()
        {
            try
            {
                Document doc = _uiApp?.ActiveUIDocument?.Document;
                if (doc == null)
                    return (string.Empty, string.Empty);
                return (doc.Title ?? string.Empty, doc.PathName ?? string.Empty);
            }
            catch
            {
                return (string.Empty, string.Empty);
            }
        }

        /// <summary>
        /// Возвращает заранее созданный ExternalEvent для PickObjects (диалог «Добавить вид»).
        /// </summary>
        public static bool TryGetPickModelElementsEvent(
            out ExtEvntPickModelElements handler,
            out ExternalEvent extEvent)
        {
            handler = _pickHandler;
            extEvent = _pickEvent;
            return handler != null && extEvent != null;
        }

        /// <summary>
        /// Ставит действие в очередь ExternalEvent для безопасного вызова Revit API из modeless-окна.
        /// </summary>
        public static bool TryRunInRevitContext(Action<UIApplication> action)
        {
            if (action == null || _completeAddViewHandler == null || _completeAddViewEvent == null)
                return false;

            _completeAddViewHandler.Enqueue(action);
            ExternalEventRequest request = _completeAddViewEvent.Raise();
            return request == ExternalEventRequest.Accepted
                || request == ExternalEventRequest.Pending;
        }

        /// <summary>
        /// Находит ElementId компонента по AuthoringToolId или IfcGuid в активной модели.
        /// </summary>
        private static int? ResolveElementId(Component component)
        {
            Document doc = _uiApp?.ActiveUIDocument?.Document;
            return BcfElementResolver.ResolveElementId(doc, component);
        }

        /// <summary>
        /// Возвращает закэшированный ElementId без обращения к Revit API.
        /// </summary>
        private static (bool found, int? elementId, int linkInstanceId) TryGetCachedElementId(Component component)
        {
            if (BcfElementResolver.TryGetCachedResolve(component, out int? elementId, out int linkInstanceId))
                return (true, elementId, linkInstanceId);

            return (false, null, 0);
        }

        /// <summary>
        /// Планирует обновление ссылок компонентов через ExternalEvent Revit.
        /// </summary>
        public static void ScheduleRefreshComponentLinks(Action uiRefreshAction, IList<Component> components)
        {
            if (uiRefreshAction == null || _refreshLinksEvent == null)
                return;

            Document doc = _uiApp?.ActiveUIDocument?.Document;
            if (doc == null)
            {
                try
                {
                    BcfElementResolver.MarkUnresolved(components);
                }
                catch
                {
                    // Ошибка кэша не должна блокировать открытие BCF
                }

                uiRefreshAction();
                return;
            }

            // Всегда запускаем resolve: даже в «почти пустом» файле Id находятся через GetElement,
            // а полный GUID-скан внутри ResolveBatch ограничен и безопасен.
            _refreshLinksHandler.Components = components?.ToList();
            _refreshLinksHandler.UiRefreshAction = uiRefreshAction;
            _refreshLinksEvent.Raise();
        }


        /// <summary>
        /// Прогревает кэш id/guid только для компонентов BCF, переданных из UI.
        /// </summary>
        public static void WarmCaches(UIApplication app, IList<Component> components)
        {
            Document doc = app?.ActiveUIDocument?.Document;
            if (doc == null)
            {
                BcfElementResolver.MarkUnresolved(components);
                return;
            }

            if (components != null && components.Count > 0)
                BcfElementResolver.ResolveBatch(doc, components, allowFullModelScan: false);
            else
                BcfElementResolver.ResetForDocument(doc);
        }

        /// <summary>
        /// Элемент модели, пригодный для полного GUID/name-скана.
        /// Id по AuthoringToolId ищутся отдельно через GetElement и не зависят от этой проверки.
        /// </summary>
        internal static bool IsSearchableModelElement(Element element)
        {
            return RevitView.IsModelElementEligible(element);
        }

        /// <summary>
        /// Выделяет элементы в активном документе Revit (хост и связи).
        /// </summary>
        private static void SelectInModel(List<ModelSelectTarget> targets, bool append)
        {
            if (_selectHandler == null || _selectEvent == null)
                return;

            _selectHandler.Targets = targets ?? new List<ModelSelectTarget>();
            _selectHandler.Append = append;
            _selectEvent.Raise();
        }

        private static void ApplySelection(Components components, Component[] selected)
        {
            if (components == null)
                return;

            components.Selection = selected ?? Array.Empty<Component>();
        }
    }
}
