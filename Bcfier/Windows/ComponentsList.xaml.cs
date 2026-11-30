using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Localization;
using Bcfier.UserControls;
using Bcfier.Data.Utils;

namespace Bcfier.Windows
{
    /// <summary>
    /// Окно списка элементов viewpoint: просмотр, правка selection и выделение в модели.
    /// </summary>
    public partial class ComponentsList : Window
    {
        private readonly bool _editMode;
        private readonly Action<Component[]> _onSave;
        private readonly Action<List<ModelSelectTarget>> _onSelectInModel;
        private readonly ElementSelectorViewModel _viewModel = new ElementSelectorViewModel();

        public ComponentsList(
            Components components,
            bool editMode,
            Action<Component[]> onSave = null,
            Action<List<ModelSelectTarget>> onSelectInModel = null)
        {
            Loc.ApplyCultureFromSettings();
            InitializeComponent();
            _editMode = editMode;
            _onSave = onSave;
            _onSelectInModel = onSelectInModel;

            Title = Loc.ElementsList;
            var selection = components?.Selection ?? Array.Empty<Component>();
            // Кандидаты = Selection ∪ Visibility.Exceptions (уникальные по AuthoringToolId)
            var candidates = selection
                .Concat(components?.Visibility?.Exceptions ?? Array.Empty<Component>())
                .GroupBy(c => c.AuthoringToolId)
                .Select(g => g.First())
                .ToArray();

            _viewModel.LoadFromSelection(selection, candidates);
            Selector.Bind(_viewModel);

            SaveBtn.Visibility = _editMode ? Visibility.Visible : Visibility.Collapsed;
            bool canSelectInModel = BcfHostCapabilities.SupportsSelectInModel
                && (_onSelectInModel != null || ComponentListHost.SelectInModel != null);
            SelectInModelBtn.Visibility = canSelectInModel ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.HasTooManySelected())
            {
                MessageBox.Show(_viewModel.TooManySelectedMessage, Loc.ElementsList, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _onSave?.Invoke(_viewModel.GetSelectedComponents());
            DialogResult = true;
            Close();
        }

        /// <summary>
        /// Собирает цели выделения: LinkedElementId/AuthoringToolId + LinkedInstanceId.
        /// </summary>
        private static List<ModelSelectTarget> CollectSelectTargets(IEnumerable<Component> components)
        {
            var targets = new List<ModelSelectTarget>();
            if (components == null)
                return targets;

            foreach (Component component in components)
            {
                ModelSelectTarget target = ModelSelectTarget.FromComponent(component);
                if (target == null)
                    continue;

                if (!targets.Exists(t => t.ElementId == target.ElementId && t.LinkInstanceId == target.LinkInstanceId))
                    targets.Add(target);
            }

            return targets;
        }

        private void SelectInModel_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var targets = CollectSelectTargets(_viewModel.GetSelectedComponents());
                if (targets.Count == 0)
                    return;

                if (_onSelectInModel != null)
                    _onSelectInModel(targets);
                else
                    ComponentListHost.SelectInModel?.Invoke(targets, false);
            }
            catch (Exception ex)
            {
                ExceptionUi.Show(ex);
            }
        }
    }
}
