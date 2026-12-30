using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.ReportTable;

namespace Bcfier.UserControls
{
  /// <summary>
  /// Ячейка «Комментарии + снимок»:
  /// общие комментарии, затем снимок → комментарии viewpoint; добавление с привязкой к VP.
  /// </summary>
  public partial class TableCommentsSnapshotCell : UserControl
  {
    public static readonly DependencyProperty ColumnConfigProperty =
      DependencyProperty.Register(
        nameof(ColumnConfig),
        typeof(ReportTableColumnConfig),
        typeof(TableCommentsSnapshotCell),
        new PropertyMetadata(null, OnDepsChanged));

    public static readonly DependencyProperty GroupsProperty =
      DependencyProperty.Register(
        nameof(Groups),
        typeof(IList<ReportTableUserGroup>),
        typeof(TableCommentsSnapshotCell),
        new PropertyMetadata(null, OnDepsChanged));

    public static readonly DependencyProperty SnapshotMaxHeightProperty =
      DependencyProperty.Register(
        nameof(SnapshotMaxHeight),
        typeof(double),
        typeof(TableCommentsSnapshotCell),
        new PropertyMetadata(ReportTableSettings.SnapshotMaxHeightDefault, OnDepsChanged));

    public static readonly RoutedEvent CommentsChangedEvent =
      EventManager.RegisterRoutedEvent(
        nameof(CommentsChanged),
        RoutingStrategy.Bubble,
        typeof(RoutedEventHandler),
        typeof(TableCommentsSnapshotCell));

    public event RoutedEventHandler CommentsChanged
    {
      add => AddHandler(CommentsChangedEvent, value);
      remove => RemoveHandler(CommentsChangedEvent, value);
    }

    public TableCommentsSnapshotCell()
    {
      InitializeComponent();
      DataContextChanged += (_, __) => Refresh();
    }

    public ReportTableColumnConfig ColumnConfig
    {
      get => (ReportTableColumnConfig)GetValue(ColumnConfigProperty);
      set => SetValue(ColumnConfigProperty, value);
    }

    public IList<ReportTableUserGroup> Groups
    {
      get => (IList<ReportTableUserGroup>)GetValue(GroupsProperty);
      set => SetValue(GroupsProperty, value);
    }

    public double SnapshotMaxHeight
    {
      get => (double)GetValue(SnapshotMaxHeightProperty);
      set => SetValue(SnapshotMaxHeightProperty, value);
    }

    private static void OnDepsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
      (d as TableCommentsSnapshotCell)?.Refresh();
    }

    public void Refresh()
    {
      if (BlocksList == null)
        return;

      var row = DataContext as ReportTableRow;
      ReportTableColumnConfig config = ColumnConfig;
      if (row?.Issue == null || config == null)
      {
        BlocksList.ItemsSource = null;
        if (AddSnapshotBtn != null)
          AddSnapshotBtn.Visibility = Visibility.Collapsed;
        return;
      }

      if (AddSnapshotBtn != null)
        AddSnapshotBtn.Visibility = Visibility.Visible;

      double maxH = SnapshotMaxHeight > 0
        ? SnapshotMaxHeight
        : ReportTableSettings.SnapshotMaxHeightDefault;

      bool canAdd = ReportTableCommentHelper.CanCurrentUserContribute(config, Groups);
      ComposeState state = CaptureComposeState();

      List<BlockVm> items = ReportTableCommentsSnapshotHelper
        .BuildUiBlocks(row.Issue, config, Groups)
        .Select(b => ToVm(b, row.Issue, maxH, canAdd, state))
        .ToList();

      if (canAdd && !items.Any(b => b.IsGeneral))
      {
        items.Insert(0, new BlockVm
        {
          ViewpointGuid = null,
          MaxImageHeight = maxH,
          ShowAdd = true,
          DraftText = state.Drafts.TryGetValue(DraftKey(null), out string draft) ? draft : string.Empty,
          IsComposing = state.ComposingKeys.Contains(DraftKey(null))
        });
      }

      BlocksList.ItemsSource = items;
    }

    private ComposeState CaptureComposeState()
    {
      var state = new ComposeState();
      if (BlocksList?.ItemsSource is not IEnumerable<BlockVm> existing)
        return state;

      foreach (BlockVm block in existing)
      {
        if (block == null)
          continue;

        string key = DraftKey(block.ViewpointGuid);
        if (!string.IsNullOrWhiteSpace(block.DraftText))
          state.Drafts[key] = block.DraftText;
        if (block.IsComposing)
          state.ComposingKeys.Add(key);
      }

      return state;
    }

    private static BlockVm ToVm(
      ReportTableCommentsSnapshotHelper.UiBlock block,
      Markup issue,
      double maxH,
      bool canAdd,
      ComposeState state)
    {
      string key = DraftKey(block.ViewpointGuid);
      ViewPoint vp = null;
      if (!string.IsNullOrWhiteSpace(block.ViewpointGuid) && issue?.Viewpoints != null)
      {
        vp = issue.Viewpoints.FirstOrDefault(v =>
          v != null && string.Equals(v.Guid, block.ViewpointGuid, System.StringComparison.OrdinalIgnoreCase));
      }

      return new BlockVm
      {
        ViewpointGuid = block.ViewpointGuid,
        Viewpoint = vp,
        ImagePath = block.ImagePath,
        Text = block.Text,
        MaxImageHeight = maxH,
        ShowAdd = canAdd,
        DraftText = state.Drafts.TryGetValue(key, out string draft) ? draft : string.Empty,
        IsComposing = canAdd && state.ComposingKeys.Contains(key)
      };
    }

    /// <summary>
    /// Двойной клик по приложенной картинке (viewpoint без камеры) — открыть изображение.
    /// Снимки с камерой обрабатывает Command (OpenAssociatedView / OpenSnapshot).
    /// </summary>
    private void SnapshotThumb_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      try
      {
        if (e.ClickCount < 2)
          return;

        if (sender is not FrameworkElement element)
          return;

        ViewPoint view = element is ICommandSource cmdSource
          ? cmdSource.CommandParameter as ViewPoint
          : (element.DataContext as BlockVm)?.Viewpoint;

        if (view == null || view.HasCamera || !view.HasSnapshot)
          return;

        if (Commands.OpenSnapshot.CanExecute(view, this))
          Commands.OpenSnapshot.Execute(view, this);

        e.Handled = true;
      }
      catch (System.Exception ex)
      {
        e.Handled = true;
        Bcfier.Data.Utils.ExceptionUi.Show(ex);
      }
    }

    private static string DraftKey(string viewpointGuid) =>
      string.IsNullOrWhiteSpace(viewpointGuid) ? string.Empty : viewpointGuid.Trim();

    private void CommentBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      TableCommentTextCopy.FocusOnClick(sender);
    }

    private void CopyComment_Click(object sender, RoutedEventArgs e)
    {
      TableCommentTextCopy.CopyFrom(sender);
    }

    private void AddLink_Click(object sender, RoutedEventArgs e)
    {
      if (sender is not FrameworkElement fe || fe.DataContext is not BlockVm block)
        return;

      BeginCompose(block);
    }

    /// <summary>
    /// Как в колонке снимков: Revit — диалог вида, Win — выбор изображения.
    /// </summary>
    private void AddSnapshot_Click(object sender, RoutedEventArgs e)
    {
      var row = DataContext as ReportTableRow;
      if (row?.Issue == null)
        return;

      Window owner = Window.GetWindow(this);
      IInputElement target = owner ?? (IInputElement)this;
      if (Commands.AddView.CanExecute(row.Issue, target))
        Commands.AddView.Execute(row.Issue, target);

      Refresh();
      RaiseEvent(new RoutedEventArgs(CommentsChangedEvent, this));
    }

    private void BeginCompose(BlockVm block)
    {
      if (block == null || !block.ShowAdd)
        return;

      if (BlocksList?.ItemsSource is IEnumerable<BlockVm> existing)
      {
        foreach (BlockVm other in existing)
        {
          if (other == null || ReferenceEquals(other, block))
            continue;
          other.IsComposing = false;
        }
      }

      block.IsComposing = true;
    }

    private void ComposeBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
      if (sender is not TextBox box || e.NewValue is not true)
        return;
      if (box.DataContext is not BlockVm block || !block.IsComposing)
        return;

      box.Focus();
      box.CaretIndex = box.Text?.Length ?? 0;
    }

    private void ComposeBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (sender is not TextBox box || box.DataContext is not BlockVm block)
        return;

      if (e.Key == Key.Escape)
      {
        e.Handled = true;
        CollapseCompose(block);
        return;
      }

      if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        return;

      e.Handled = true;
      CommitNewComment(block);
    }

    private void ComposeBox_LostFocus(object sender, RoutedEventArgs e)
    {
      if (sender is not TextBox box || box.DataContext is not BlockVm block)
        return;

      // Пустой черновик сворачиваем; с текстом оставляем открытым до Enter/Esc.
      if (string.IsNullOrWhiteSpace(block.DraftText))
        CollapseCompose(block);
    }

    private void CollapseCompose(BlockVm block)
    {
      if (block == null)
        return;
      block.IsComposing = false;
    }

    private void CommitNewComment(BlockVm block)
    {
      var row = DataContext as ReportTableRow;
      if (row?.Issue == null || ColumnConfig == null || block == null)
        return;
      if (!ReportTableCommentHelper.CanCurrentUserContribute(ColumnConfig, Groups))
        return;

      string text = block.DraftText?.Trim();
      if (string.IsNullOrWhiteSpace(text))
        return;

      if (row.Issue.Comment == null)
        row.Issue.Comment = new ObservableCollection<Comment>();

      row.Issue.Comment.Add(
        ReportTableCommentHelper.CreateComment(text, block.ViewpointGuid));
      block.DraftText = string.Empty;
      block.IsComposing = false;

      Refresh();
      RaiseEvent(new RoutedEventArgs(CommentsChangedEvent, this));
    }

    private sealed class ComposeState
    {
      public Dictionary<string, string> Drafts { get; } = new Dictionary<string, string>();
      public HashSet<string> ComposingKeys { get; } = new HashSet<string>();
    }

    private sealed class BlockVm : INotifyPropertyChanged
    {
      private string _draftText;
      private bool _isComposing;

      public string ViewpointGuid { get; set; }
      public ViewPoint Viewpoint { get; set; }
      public string ImagePath { get; set; }
      public string Text { get; set; }
      public double MaxImageHeight { get; set; }
      public bool ShowAdd { get; set; }

      public bool IsGeneral => string.IsNullOrWhiteSpace(ViewpointGuid);
      public bool HasImage => !string.IsNullOrWhiteSpace(ImagePath);
      public bool HasText => !string.IsNullOrWhiteSpace(Text);
      public bool ShowAddLink => ShowAdd && !IsComposing;
      public bool ShowCompose => ShowAdd && IsComposing;

      public bool IsComposing
      {
        get => _isComposing;
        set
        {
          if (_isComposing == value)
            return;
          _isComposing = value;
          OnPropertyChanged();
          OnPropertyChanged(nameof(ShowAddLink));
          OnPropertyChanged(nameof(ShowCompose));
        }
      }

      public string DraftText
      {
        get => _draftText;
        set
        {
          if (_draftText == value)
            return;
          _draftText = value;
          OnPropertyChanged();
        }
      }

      public event PropertyChangedEventHandler PropertyChanged;

      private void OnPropertyChanged([CallerMemberName] string name = null)
      {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
      }
    }
  }
}
