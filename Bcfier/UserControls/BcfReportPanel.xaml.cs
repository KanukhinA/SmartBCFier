using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.CustomFields;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using GongSolutions.Wpf.DragDrop;


namespace Bcfier.UserControls
{
  /// <summary>
  /// Панель замечаний одного BCF-файла (список issues + детали topic).
  /// </summary>
  public partial class BcfReportPanel : UserControl
  {
    private Topic _currentTopic;
    private INotifyCollectionChanged _attachmentsCollection;
    private INotifyCollectionChanged _commentsCollection;
    private ObservableCollection<CustomFieldPickItem> _customFieldPickItems;
    private bool _suppressLabelChange;
    private bool _suppressDueDateChange;
    private bool _suppressCustomFieldPick;
    private bool _issueListLayoutScheduled;
    private bool _updatingIssueListLayout;

    public BcfReportPanel()
    {
      Loc.ApplyCultureFromSettings();
      InitializeComponent();

      // Dummy: загрузка GongSolutions.Wpf.DragDrop рядом с Bcfier (Costura/Revit)
      try
      {
        _ = GongSolutions.Wpf.DragDrop.DragDrop.DataFormat;
      }
      catch (Exception ex)
      {
        throw new InvalidOperationException(
          "Не удалось загрузить GongSolutions.Wpf.DragDrop.dll рядом с Bcfier.", ex);
      }
      //binding set from code-behind
      //so that in the designer it still binds to the "Issues" collection
      //allowing for Design time preview
      //the binding to View is needed for filtering the collection
      IssueList.SetBinding(ItemsControl.ItemsSourceProperty, "View");
      ((INotifyCollectionChanged)IssueList.Items).CollectionChanged += IssueList_CollectionChanged;
      IssueList.SelectionChanged += IssueList_OnSelectionChanged;
      IssueList.ItemContainerGenerator.StatusChanged += IssueList_GeneratorStatusChanged;
      Loaded += (_, __) =>
      {
        RelativeDateClock.Instance.Start();
        UpdateAddIssueButtonLabel();
        ScheduleIssueListAddLayout();
      };
      Unloaded += (_, __) => RelativeDateClock.Instance.Stop();
      DataContextChanged += (_, __) =>
      {
        UpdateAddIssueButtonLabel();
        SyncCustomFieldsUi();
        UpdateDetailsPromotion(IssueList.SelectedItem as Markup);
      };
    }

    private void IssueList_GeneratorStatusChanged(object sender, EventArgs e)
    {
      if (IssueList.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated)
        ScheduleIssueListAddLayout();
    }

    private void IssueList_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
      if (e.Action == NotifyCollectionChangedAction.Add)
      {
        // scroll the new item into view   
        IssueList.ScrollIntoView(e.NewItems[0]);
        TextBox_Title.Focus();
      }

      UpdateAddIssueButtonLabel();
      ScheduleIssueListAddLayout();
      UpdateDetailsPromotion(IssueList.SelectedItem as Markup);
    }

    /// <summary>
    /// 0 замечаний — «+ отчёт»; иначе «+ замечание».
    /// </summary>
    private void UpdateAddIssueButtonLabel()
    {
      if (AddIssueBtn == null)
        return;

      var bcf = DataContext as BcfFile;
      bool noIssues = bcf?.Issues == null || bcf.Issues.Count == 0;
      if (noIssues)
      {
        AddIssueBtn.Content = Loc.TableAddReportLink;
        AddIssueBtn.ToolTip = Loc.NewBcf;
      }
      else
      {
        AddIssueBtn.Content = Loc.TableAddIssueLink;
        AddIssueBtn.ToolTip = Loc.AddIssue;
      }
    }

    private void IssueListHost_SizeChanged(object sender, SizeChangedEventArgs e) => ScheduleIssueListAddLayout();

    private void ScheduleIssueListAddLayout()
    {
      if (_issueListLayoutScheduled)
        return;
      _issueListLayoutScheduled = true;
      // ContextIdle: карточки уже с DesiredSize/Margin, замер не занижает высоту
      Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
      {
        _issueListLayoutScheduled = false;
        UpdateIssueListAddLayout();
      }));
    }

    /// <summary>
    /// Короткий список: «+ замечание» сразу под последней карточкой (по центру).
    /// Длинный: кнопка снизу области, список со скроллом.
    /// </summary>
    private void UpdateIssueListAddLayout()
    {
      if (_updatingIssueListLayout || IssueListHost == null || IssueListContentRow == null || IssueListFillerRow == null)
        return;
      if (IssueListHost.ActualHeight <= 0)
        return;

      _updatingIssueListLayout = true;
      try
      {
        AddIssueBtn.Measure(new Size(IssueListHost.ActualWidth, double.PositiveInfinity));
        double buttonH = Math.Max(AddIssueBtn.DesiredSize.Height, AddIssueBtn.ActualHeight);
        if (buttonH <= 0)
          buttonH = 32;

        double available = IssueListHost.ActualHeight;
        double maxListH = Math.Max(0, available - buttonH);
        int itemCount = IssueList.Items.Count;

        // Быстрая оценка без материализации виртуализированных карточек:
        // фиксированная высота карточки = 84 px + Margin 4 px = 88 px.
        const double cardTotalHeight = 88.0;
        if (itemCount * cardTotalHeight > maxListH + 0.5)
        {
          ApplyIssueListScrollLayout(scrollable: true);
          return;
        }

        double contentH = MeasureIssueListContentHeight();
        ApplyIssueListScrollLayout(scrollable: contentH > maxListH + 0.5);
      }
      finally
      {
        _updatingIssueListLayout = false;
      }
    }

    private void ApplyIssueListScrollLayout(bool scrollable)
    {
      if (scrollable)
      {
        if (!IssueListContentRow.Height.IsStar || IssueListContentRow.Height.Value != 1)
          IssueListContentRow.Height = new GridLength(1, GridUnitType.Star);
        if (!IssueListFillerRow.Height.IsAbsolute || IssueListFillerRow.Height.Value != 0)
          IssueListFillerRow.Height = new GridLength(0);
        if (ScrollViewer.GetVerticalScrollBarVisibility(IssueList) != ScrollBarVisibility.Auto)
          ScrollViewer.SetVerticalScrollBarVisibility(IssueList, ScrollBarVisibility.Auto);
      }
      else
      {
        if (!IssueListContentRow.Height.IsAuto)
          IssueListContentRow.Height = GridLength.Auto;
        if (!IssueListFillerRow.Height.IsStar || IssueListFillerRow.Height.Value != 1)
          IssueListFillerRow.Height = new GridLength(1, GridUnitType.Star);
        if (ScrollViewer.GetVerticalScrollBarVisibility(IssueList) != ScrollBarVisibility.Disabled)
          ScrollViewer.SetVerticalScrollBarVisibility(IssueList, ScrollBarVisibility.Disabled);
      }
    }

    /// <summary>
    /// Высота всех карточек с учётом Margin (ActualHeight его не включает — из‑за этого
    /// раньше ряд списка получался ниже контента, появлялся лишний scrollbar и обрезалась последняя карточка).
    /// </summary>
    private double MeasureIssueListContentHeight()
    {
      int count = IssueList.Items.Count;
      if (count == 0)
        return 48;

      double width = IssueList.ActualWidth;
      if (width <= 0)
        width = IssueListHost.ActualWidth;
      if (width <= 0)
        width = 300;

      double sum = 0;
      int measured = 0;
      for (int i = 0; i < count; i++)
      {
        if (IssueList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement item)
          continue;

        double innerW = Math.Max(width - item.Margin.Left - item.Margin.Right, 1);
        item.Measure(new Size(innerW, double.PositiveInfinity));
        double rowH = item.DesiredSize.Height;
        if (rowH <= 0 && item.ActualHeight > 0)
          rowH = item.ActualHeight;
        if (rowH <= 0)
          continue;

        sum += rowH + item.Margin.Top + item.Margin.Bottom;
        measured++;
      }

      if (measured == count && sum > 0)
        return Math.Ceiling(sum);

      IssueList.Measure(new Size(width, double.PositiveInfinity));
      if (IssueList.DesiredSize.Height > 0
          && !double.IsNaN(IssueList.DesiredSize.Height)
          && !double.IsInfinity(IssueList.DesiredSize.Height))
        return Math.Ceiling(IssueList.DesiredSize.Height);

      const double fallbackRow = 92;
      return fallbackRow * count;
    }

    private void IssueList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      IssueDetailsScroll?.ScrollToTop();
      var issue = IssueList.SelectedItem as Markup;
      if (issue?.Topic == null)
      {
        _suppressLabelChange = true;
        _suppressDueDateChange = true;
        try
        {
          LabelsCombo.SelectedItem = null;
          if (PromotedLabelsCombo != null)
            PromotedLabelsCombo.SelectedItem = null;
          DueDatePicker.SelectedDate = null;
        }
        finally
        {
          _suppressLabelChange = false;
          _suppressDueDateChange = false;
        }

        DetachAttachmentsWatcher();
        DetachCommentsWatcher();
        _currentTopic = null;
        SyncCustomFieldsUi();
        UpdateDetailsPromotion(null);
        return;
      }

      // Labels[] → SelectedLabels; в ComboBox — первая метка (как Priority)
      BcfIssueHelper.SyncLabelsFromTopic(issue.Topic);
      _currentTopic = issue.Topic;
      AttachAttachmentsWatcher(issue.Topic);
      AttachCommentsWatcher(issue);

      string selected = issue.Topic.SelectedLabels?.FirstOrDefault()
                       ?? issue.Topic.Labels?.FirstOrDefault();

      _suppressLabelChange = true;
      try
      {
        LabelsCombo.SelectedItem = selected;
        if (PromotedLabelsCombo != null)
          PromotedLabelsCombo.SelectedItem = selected;
        // В XSD дата не nullable, поэтому отсутствие значения определяется отдельным флагом.
        _suppressDueDateChange = true;
        DueDatePicker.SelectedDate = issue.Topic.DueDateSpecified
          ? issue.Topic.DueDate
          : (DateTime?)null;
      }
      finally
      {
        _suppressLabelChange = false;
        _suppressDueDateChange = false;
      }

      SyncCustomFieldsUi();
      UpdateDetailsPromotion(issue);
    }

    private void AttachAttachmentsWatcher(Topic topic)
    {
      DetachAttachmentsWatcher();
      if (topic?.Attachments is INotifyCollectionChanged notify)
      {
        _attachmentsCollection = notify;
        notify.CollectionChanged += Attachments_CollectionChanged;
      }
    }

    private void DetachAttachmentsWatcher()
    {
      if (_attachmentsCollection != null)
      {
        _attachmentsCollection.CollectionChanged -= Attachments_CollectionChanged;
        _attachmentsCollection = null;
      }
    }

    private void Attachments_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
      UpdateDetailsPromotion(IssueList.SelectedItem as Markup);
    }

    private void AttachCommentsWatcher(Markup issue)
    {
      DetachCommentsWatcher();
      if (issue?.Comment is INotifyCollectionChanged notify)
      {
        _commentsCollection = notify;
        notify.CollectionChanged += Comments_CollectionChanged;
      }
    }

    private void DetachCommentsWatcher()
    {
      if (_commentsCollection != null)
      {
        _commentsCollection.CollectionChanged -= Comments_CollectionChanged;
        _commentsCollection = null;
      }
    }

    private void Comments_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
      UpdateDetailsPromotion(IssueList.SelectedItem as Markup);
    }

    /// <summary>
    /// Если поле заполнено хотя бы в одном замечании отчёта, оно вынесено из «Дополнительно»
    /// на всех карточках. «Дополнительно» не авто-раскрывается.
    /// </summary>
    private void UpdateDetailsPromotion(Markup issue)
    {
      if (PromotedDescription == null || PromotedAttachments == null)
        return;

      if (issue?.Topic == null)
      {
        SetVis(PromotedDescription, false);
        SetVis(PromotedLabelsCombo, false);
        SetVis(PromotedAttachments, false);
        SetVis(PromotedGeneralComments, false);
        SetVis(DetailsDescription, true);
        SetVis(LabelsCombo, true);
        SetVis(DetailsAttachmentsList, true);
        SetVis(DetailsAttachmentsHeader, true);
        SetVis(DetailsGeneralComments, true);
        if (IssueDetailsExpander != null)
          IssueDetailsExpander.IsExpanded = false;
        return;
      }

      IEnumerable<Markup> issues = GetReportIssues();
      bool promoteDesc = IssueOptionalFieldPromotion.HasDescription(issue.Topic)
                         || IssueOptionalFieldPromotion.ReportHasDescription(issues);
      bool promoteLabels = IssueOptionalFieldPromotion.HasLabels(issue.Topic)
                           || IssueOptionalFieldPromotion.ReportHasLabels(issues);
      bool promoteAttach = IssueOptionalFieldPromotion.HasAttachments(issue.Topic)
                           || IssueOptionalFieldPromotion.ReportHasAttachments(issues);
      bool promoteGenComments = IssueOptionalFieldPromotion.HasGeneralComments(issue)
                                || IssueOptionalFieldPromotion.ReportHasGeneralComments(issues);

      // Описание не переносим, пока пользователь печатает: иначе поле пропадает из фокуса.
      bool editingDescription = (DetailsDescription?.IsKeyboardFocusWithin == true)
                                || (PromotedDescription?.IsKeyboardFocusWithin == true);
      if (!editingDescription)
      {
        // Сначала текст, потом видимость: второе поле иначе остаётся пустым.
        SyncDescriptionEditors(issue.Topic.Description);
        SetVis(PromotedDescription, promoteDesc);
        SetVis(DetailsDescription, !promoteDesc);
      }

      SetVis(PromotedLabelsCombo, promoteLabels);
      SetVis(LabelsCombo, !promoteLabels);

      SetVis(PromotedAttachments, promoteAttach);
      SetVis(DetailsAttachmentsList, !promoteAttach);
      SetVis(DetailsAttachmentsHeader, !promoteAttach);

      SetVis(PromotedGeneralComments, promoteGenComments);
      SetVis(DetailsGeneralComments, !promoteGenComments);
    }

    private IEnumerable<Markup> GetReportIssues()
    {
      if (DataContext is BcfFile bcf && bcf.Issues != null)
        return bcf.Issues;
      return Array.Empty<Markup>();
    }

    /// <summary>
    /// Оба редактора описания держат одно значение: скрытое поле не должно затереть ввод.
    /// </summary>
    private void SyncDescriptionEditors(string description)
    {
      string text = description ?? string.Empty;
      if (PromotedDescription != null
          && !string.Equals(PromotedDescription.Text, text, StringComparison.Ordinal))
        PromotedDescription.Text = text;
      if (DetailsDescription != null
          && !string.Equals(DetailsDescription.Text, text, StringComparison.Ordinal))
        DetailsDescription.Text = text;
    }

    private static void SetVis(UIElement element, bool visible)
    {
      if (element != null)
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CustomFieldPick_Changed(object sender, RoutedEventArgs e)
    {
      if (_suppressCustomFieldPick || DataContext is not BcfFile bcf || _customFieldPickItems == null)
        return;

      CustomFieldsPicker.ApplySelection(bcf, _customFieldPickItems);
      bcf.HasBeenSaved = false;
      bcf.CustomFieldsVisible = true;
      CustomFieldsXmlStoreQuickSave(bcf);
      CustomFieldsBlock.BcfFile = bcf;
      CustomFieldsBlock.Refresh();
    }

    private void CustomFieldsBlock_FieldsChanged(object sender, EventArgs e)
    {
      if (DataContext is BcfFile bcf)
      {
        bcf.HasBeenSaved = false;
        CustomFieldsXmlStoreQuickSave(bcf);
        RefreshCustomFieldPickList(bcf);
      }
    }

    private void SyncCustomFieldsUi()
    {
      if (DataContext is not BcfFile bcf)
        return;

      CustomFieldsBlock.BcfFile = bcf;
      CustomFieldsBlock.Refresh();
      RefreshCustomFieldPickList(bcf);
    }

    private void RefreshCustomFieldPickList(BcfFile bcf)
    {
      if (CustomFieldsPickList == null)
        return;

      _suppressCustomFieldPick = true;
      try
      {
        _customFieldPickItems = CustomFieldsPicker.BuildItems(bcf);
        CustomFieldsPickList.ItemsSource = _customFieldPickItems;
        if (CustomFieldsPickEmptyHint != null)
          CustomFieldsPickEmptyHint.Visibility =
            _customFieldPickItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
      }
      finally
      {
        _suppressCustomFieldPick = false;
      }
    }

    private static void CustomFieldsXmlStoreQuickSave(BcfFile bcf)
    {
      try
      {
        Bcfier.CustomFields.CustomFieldsXmlStore.SaveCanonical(
          bcf,
          bcf.ReportLevelCustomFields,
          bcf.DocumentSettings);
      }
      catch
      {
      }
    }

    private void DueDatePicker_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
    {
      if (_suppressDueDateChange || _currentTopic == null)
        return;

      BcfIssueHelper.ApplyDueDate(_currentTopic, DueDatePicker.SelectedDate);

      if (DataContext is BcfFile bcf)
        bcf.HasBeenSaved = false;
    }

    private void LabelsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (_suppressLabelChange || _currentTopic == null)
        return;

      string selected = (sender as ComboBox)?.SelectedItem as string;

      _currentTopic.SelectedLabels.Clear();
      if (!string.IsNullOrWhiteSpace(selected))
        _currentTopic.SelectedLabels.Add(selected);

      BcfIssueHelper.SyncLabelsToTopic(_currentTopic);

      _suppressLabelChange = true;
      try
      {
        if (!ReferenceEquals(sender, LabelsCombo) && LabelsCombo != null)
          LabelsCombo.SelectedItem = selected;
        if (!ReferenceEquals(sender, PromotedLabelsCombo) && PromotedLabelsCombo != null)
          PromotedLabelsCombo.SelectedItem = selected;
      }
      finally
      {
        _suppressLabelChange = false;
      }

      if (DataContext is BcfFile bcf)
        bcf.HasBeenSaved = false;

      UpdateDetailsPromotion(IssueList.SelectedItem as Markup);
    }

    private void TextBox_OnTextChanged(object sender, DataTransferEventArgs e)
    {
      if (IssueList.SelectedIndex == -1)
        return;
      var bcf = this.DataContext as BcfFile;
      if (bcf == null)
        return;
      bcf.HasBeenSaved = false;
      if (IssueList.SelectedItem is Markup issue)
        issue.IsServerDirty = true;
    }

    private void OptionalTextField_LostFocus(object sender, RoutedEventArgs e)
    {
      // Сначала записать текст в topic, потом переносить поле из «Дополнительно».
      if (sender is TextBox box)
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

      UpdateDetailsPromotion(IssueList.SelectedItem as Markup);
    }

    private void BcfReportPanel_OnLoaded(object sender, RoutedEventArgs e)
    {
      SyncCustomFieldsUi();
      ScheduleIssueListAddLayout();
    }

    private void SearchBox_OnKeyDown(object sender, KeyEventArgs e)
    {
     if(e.Key== Key.Enter)
       Keyboard.ClearFocus();
    }
  }
}
