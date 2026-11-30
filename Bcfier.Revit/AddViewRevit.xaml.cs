using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Localization;
using Bcfier.Revit.Data;
using Bcfier.Revit.Entry;
using Bcfier.Revit.Host;
using Bcfier.Themes;
using Bcfier.UserControls;
using BcfComponent = Bcfier.Bcf.Bcf2.Component;
using Bcfier.Data.Utils;

namespace Bcfier.Revit
{
  /// <summary>
  /// Диалог добавления viewpoint с выбором элементов.
  /// </summary>
  public partial class AddViewRevit : Window
  {
    private readonly UIDocument _uidoc;
    private readonly ElementSelectorViewModel _selectorViewModel = new ElementSelectorViewModel();
    private readonly ExtEvntPickModelElements _pickHandler;
    private readonly ExternalEvent _pickEvent;
    private bool _pickInProgress;
    private readonly HashSet<string> _initialElementIds =
      new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Id элементов до открытия диалога (для автокомментария).</summary>
    public IReadOnlyCollection<string> InitialElementIds => _initialElementIds;

    public AddViewRevit(Markup issue, string bcfTempFolder, UIDocument uidoc)
      : this(issue, bcfTempFolder, uidoc, null)
    {
    }

    /// <summary>
    /// Диалог добавления или правки viewpoint.
    /// </summary>
    public AddViewRevit(Markup issue, string bcfTempFolder, UIDocument uidoc, ViewPoint editingViewpoint)
    {
      try
      {
        _uidoc = uidoc;
        // ExternalEvent создаётся при OpenPanel (контекст API), не из modeless WPF
        RevitComponentListHost.TryGetPickModelElementsEvent(out _pickHandler, out _pickEvent);

        InitializeComponent();

        AddViewControl.Issue = issue;
        AddViewControl.TempFolder = bcfTempFolder;
        AddViewControl.TextBlockInfo.Visibility = System.Windows.Visibility.Collapsed;

        bool isEdit = editingViewpoint != null;
        if (isEdit)
        {
          Title = Loc.EditView;
          if (HeaderTitle != null)
            HeaderTitle.Text = Loc.EditView;
          AddViewControl.BeginEdit(editingViewpoint);
          foreach (string id in ViewpointEditAudit.CollectElementIds(editingViewpoint))
            _initialElementIds.Add(id);
        }

        var selectedRevitIds = uidoc.Selection.GetElementIds()
          .Where(id => RevitView.IsSelectableViewpointElement(uidoc.Document.GetElement(id)))
          .ToList();
        var selectedIdStrings = new HashSet<string>(
          isEdit
            ? _initialElementIds
            : selectedRevitIds.Select(id => id.GetValue().ToString()),
          StringComparer.OrdinalIgnoreCase);

        var candidates = RevitView.BuildCandidateComponents(
          uidoc,
          out Dictionary<string, string> familyNames,
          out Dictionary<string, string> typeNames,
          out bool exceedsLimit);

        if (exceedsLimit)
        {
          // Слишком много элементов в виде: показываем только текущий Selection / связанные.
          string versionName = uidoc.Document.Application.VersionName;
          var selectionComponents = new List<BcfComponent>();
          var selFamilyNames = new Dictionary<string, string>();
          var selTypeNames = new Dictionary<string, string>();

          IEnumerable<ElementId> seedIds = isEdit
            ? selectedIdStrings
                .Select(id => int.TryParse(id, out int n) ? RevitIdHelper.FromInt(n) : ElementId.InvalidElementId)
                .Where(id => id != ElementId.InvalidElementId)
            : selectedRevitIds;

          foreach (ElementId id in seedIds)
          {
            Element element = uidoc.Document.GetElement(id);
            if (!RevitView.IsSelectableViewpointElement(element))
              continue;
            selectionComponents.Add(RevitView.ToComponent(uidoc.Document, id, versionName));
            string key = id.GetValue().ToString();
            RevitView.GetElementDisplayNames(element, out string fn, out string tn);
            selFamilyNames[key] = fn;
            selTypeNames[key] = tn;
          }
          _selectorViewModel.LoadFromSelection(
            selectionComponents.ToArray(), selectionComponents.ToArray(),
            selFamilyNames, selTypeNames);
        }
        else
        {
          // В режиме правки дополняем кандидатов уже связанными элементами, если их нет в виде.
          var candidateList = candidates.ToList();
          if (isEdit)
          {
            string versionName = uidoc.Document.Application.VersionName;
            foreach (string idText in selectedIdStrings)
            {
              if (candidateList.Any(c => string.Equals(c.AuthoringToolId, idText, StringComparison.OrdinalIgnoreCase)))
                continue;
              if (!int.TryParse(idText, out int intId))
                continue;
              ElementId elementId = RevitIdHelper.FromInt(intId);
              Element element = uidoc.Document.GetElement(elementId);
              if (!RevitView.IsSelectableViewpointElement(element))
                continue;
              BcfComponent component = RevitView.ToComponent(uidoc.Document, elementId, versionName);
              candidateList.Add(component);
              RevitView.GetElementDisplayNames(element, out string fn, out string tn);
              familyNames[idText] = fn;
              typeNames[idText] = tn;
            }
          }

          var currentSelection = candidateList
            .Where(c => selectedIdStrings.Contains(c.AuthoringToolId))
            .ToArray();

          _selectorViewModel.LoadFromSelection(currentSelection, candidateList.ToArray(), familyNames, typeNames);
        }

        ElementSelector.Bind(_selectorViewModel);

        if (!isEdit)
          GetRevitSnapshot();
      }
      catch (System.Exception ex1)
      {
        RevitExceptionUi.Show(ex1);
      }
    }

    /// <summary>true, если элементы изменились относительно исходного viewpoint.</summary>
    public bool ElementsWereChanged =>
      ViewpointEditAudit.ElementsChanged(
        _initialElementIds,
        ViewpointEditAudit.CollectElementIds(GetSelectedComponents()));

    /// <summary>Подключает frameless chrome SP после загрузки окна.</summary>
    private void AddViewRevit_OnLoaded(object sender, RoutedEventArgs e)
    {
      try
      {
        AppWindowChrome.Apply(this);
        AppWindowChrome.EnsureHittableBackground(this);
        ApplyChromeClip();
      }
      catch (Exception ex)
      {
        RevitExceptionUi.Show(ex);
      }
    }

    /// <summary>В развёрнутом окне радиус 0, иначе как AppRadius.Window.</summary>
    private void Window_StateChanged(object sender, EventArgs e)
    {
      ApplyChromeClip();
    }

    /// <summary>Подклипляет внутренний chrome как в SP.</summary>
    private void ApplyChromeClip()
    {
      try
      {
        double radius = AppWindowChrome.GetWindowClipRadius(this);
        AppWindowChrome.ClipToRoundedRect(ChromeRoot, radius);
      }
      catch
      {
        // клип не критичен
      }
    }

    /// <summary>Клип при любом изменении размеров.</summary>
    private void ChromeRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
      ApplyChromeClip();
    }

    /// <summary>Перетаскивание окна за шапку.</summary>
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

    /// <summary>Закрывает окно кнопкой шапки SP.</summary>
    private void HeaderClose_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        DialogResult = false;
      }
      catch
      {
        try { Close(); } catch { /* ignore */ }
      }
    }

    /// <summary>Подтверждает добавление viewpoint из footer.</summary>
    private void FooterAdd_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        AddViewControl?.Confirm();
      }
      catch (Exception ex)
      {
        RevitExceptionUi.Show(ex);
      }
    }

    /// <summary>Отменяет диалог из footer.</summary>
    private void FooterCancel_Click(object sender, RoutedEventArgs e)
    {
      try
      {
        AddViewControl?.Cancel();
      }
      catch (Exception ex)
      {
        RevitExceptionUi.Show(ex);
      }
    }

    /// <summary>
    /// Скрывает modeless-диалог и запускает PickObjects (без вложенной модалки ShowDialog).
    /// </summary>
    private void SelectElements_Click(object sender, RoutedEventArgs e)
    {
      if (_pickInProgress || _pickEvent == null || _pickHandler == null)
        return;

      Window owner = Owner;
      try
      {
        _pickInProgress = true;
        try { Hide(); }
        catch { /* ignore */ }

        _pickHandler.Prompt = Loc.SelectModelElementsPrompt;
        _pickHandler.Completed = picked =>
        {
          // ExternalEvent уже на UI-потоке Revit: применяем сразу.
          void Apply()
          {
            try
            {
              if (picked != null && picked.Count > 0)
                ApplyPickedElements(picked);
              RestoreAfterModelPick(owner);
            }
            catch (Exception ex)
            {
              try { RestoreAfterModelPick(owner); } catch { /* ignore */ }
              RevitExceptionUi.Show(ex);
            }
            finally
            {
              _pickInProgress = false;
            }
          }

          if (Dispatcher.CheckAccess())
            Apply();
          else
            Dispatcher.Invoke(Apply);
        };

        ExternalEventRequest request = _pickEvent.Raise();
        if (request != ExternalEventRequest.Accepted
            && request != ExternalEventRequest.Pending)
        {
          RestoreAfterModelPick(owner);
          _pickInProgress = false;
          _pickHandler.Completed = null;
        }
      }
      catch (System.Exception ex1)
      {
        try { RestoreAfterModelPick(owner); }
        catch { /* ignore */ }

        _pickInProgress = false;
        _pickHandler.Completed = null;
        RevitExceptionUi.Show(ex1);
      }
    }

    /// <summary>
    /// Возвращает диалог после выбора в модели.
    /// </summary>
    private void RestoreAfterModelPick(Window owner)
    {
      try
      {
        if (!IsVisible)
        {
          try { Show(); }
          catch { Visibility = System.Windows.Visibility.Visible; }
        }

        if (owner != null && !owner.IsVisible)
        {
          try { owner.Show(); }
          catch { owner.Visibility = System.Windows.Visibility.Visible; }
        }

        Activate();
      }
      catch
      {
        // Фокус/Show могут бросать при закрытом окне
      }
    }

    /// <summary>
    /// Добавляет выбранные в модели (хост или связь) элементы в список viewpoint.
    /// </summary>
    private void ApplyPickedElements(IList<Reference> picked)
    {
      Document hostDoc = _uidoc.Document;
      string versionName = hostDoc.Application.VersionName;
      var resolved = new List<(Element element, Document elementDoc, int linkInstanceId)>();

      if (picked != null)
      {
        foreach (Reference reference in picked)
        {
          if (!RevitView.TryGetElementFromReference(
                hostDoc,
                reference,
                out Element element,
                out Document elementDoc,
                out ElementId linkInstanceId))
          {
            continue;
          }

          // Пик уже прошёл фильтр; не отбрасываем из‑за пустых имён семейства/типа.
          if (!RevitView.IsModelElementEligible(element))
            continue;

          resolved.Add((element, elementDoc, linkInstanceId.GetValue()));
        }
      }

      if (resolved.Count == 0)
        return;

      if (ElementSelector.ViewModel == null)
        ElementSelector.Bind(_selectorViewModel);

      if (_selectorViewModel.IsManualIdMode)
      {
        _selectorViewModel.AppendManualIds(resolved.Select(item => item.element.Id.GetValue().ToString()));
        ElementSelector.RefreshAfterModelPick();
        return;
      }

      var items = new List<ComponentSelectionItem>();
      foreach ((Element element, Document elementDoc, int linkInstanceId) in resolved)
      {
        BcfComponent component = RevitView.ToComponent(
          elementDoc,
          element.Id,
          versionName,
          linkInstanceId);
        RevitView.GetElementDisplayNames(element, out string familyName, out string typeName);
        items.Add(ComponentSelectionItem.FromComponent(component, true, familyName, typeName));
      }

      _selectorViewModel.AddOrSelect(items);
      ElementSelector.RefreshAfterModelPick();
    }

    /// <summary>
    /// Выбранные элементы для viewpoint.
    /// </summary>
    public ICollection<ElementId> SelectedElementIds =>
      RevitView.ParseSelectedIds(_uidoc.Document, GetSelectedComponents());

    public BcfComponent[] GetSelectedComponents() =>
      ElementSelector.ViewModel != null
        ? ElementSelector.GetSelectedComponents()
        : _selectorViewModel.GetSelectedComponents();

    /// <summary>Viewpoint сохранён, даже если DialogResult недоступен после Hide/Show.</summary>
    public bool AddViewConfirmed => AddViewControl != null && AddViewControl.Confirmed;

    private void GetRevitSnapshot()
    {
      string tempImg = null;
      try
      {
        string tempDir = Path.Combine(Path.GetTempPath(), "BCFier");
        Directory.CreateDirectory(tempDir);
        // FilePath без расширения: Revit сам добавляет .png по ImageFileType.
        string tempBase = Path.Combine(tempDir, "snapshot-" + Guid.NewGuid().ToString("N"));
        tempImg = tempBase + ".png";

        var options = new ImageExportOptions
        {
          FilePath = tempBase,
          HLRandWFViewsFileType = ImageFileType.PNG,
          ShadowViewsFileType = ImageFileType.PNG,
          ExportRange = ExportRange.VisibleRegionOfCurrentView,
          ZoomType = ZoomFitType.FitToPage,
          ImageResolution = ImageResolution.DPI_300,
          PixelSize = Bcfier.Data.Utils.ImagingUtils.BcfMaxPixelSize
        };
        _uidoc.Document.ExportImage(options);

        if (!File.Exists(tempImg))
        {
          // На части версий Revit путь может отличаться — берём свежий файл с этим префиксом.
          tempImg = Directory.GetFiles(tempDir, Path.GetFileName(tempBase) + ".*")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        }

        if (string.IsNullOrEmpty(tempImg) || !File.Exists(tempImg))
          throw new FileNotFoundException("Revit не создал файл снимка.");

        AddViewControl.AddViewpoint(tempImg);
      }
      catch (System.Exception ex1)
      {
        RevitExceptionUi.Show(ex1);
      }
      finally
      {
        try
        {
          if (!string.IsNullOrEmpty(tempImg) && File.Exists(tempImg))
            File.Delete(tempImg);
        }
        catch
        {
          // временный файл мог уже удалиться
        }
      }
    }
  }
}
