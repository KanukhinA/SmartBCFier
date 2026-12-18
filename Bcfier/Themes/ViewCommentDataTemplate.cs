using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using Bcfier.UserControls;

namespace Bcfier.Themes
{
  public partial class ViewCommentDataTemplate : ResourceDictionary
  {
    private static readonly DependencyProperty CommentTextHookedProperty =
      DependencyProperty.RegisterAttached(
        "CommentTextHooked",
        typeof(bool),
        typeof(ViewCommentDataTemplate),
        new PropertyMetadata(false));

    private static readonly DependencyProperty CommentPropertyHandlerProperty =
      DependencyProperty.RegisterAttached(
        "CommentPropertyHandler",
        typeof(PropertyChangedEventHandler),
        typeof(ViewCommentDataTemplate),
        new PropertyMetadata(null));

    private static readonly DependencyProperty CommentPropertySourceProperty =
      DependencyProperty.RegisterAttached(
        "CommentPropertySource",
        typeof(Comment),
        typeof(ViewCommentDataTemplate),
        new PropertyMetadata(null));

    public ViewCommentDataTemplate()
    {
      InitializeComponent();
    }

    /// <summary>
    /// Двойной клик по приложенной картинке (viewpoint без камеры) — раскрыть изображение.
    /// Снимки с камерой обрабатывает Command (OpenAssociatedView / OpenSnapshot).
    /// </summary>
    private void ViewpointImage_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      try
      {
        if (e.ClickCount < 2)
          return;

        if (!(sender is FrameworkElement element))
          return;

        ViewPoint view = element is ICommandSource cmdSource
          ? cmdSource.CommandParameter as ViewPoint
          : null;
        if (view == null && element.DataContext is ViewComment viewComment)
          view = viewComment.Viewpoint;
        if (view == null)
          view = element.DataContext as ViewPoint;

        if (view == null || view.HasCamera || !view.HasSnapshot)
          return;

        var target = FindAncestorElement<BcfierPanel>(element) ?? (IInputElement)element;
        if (Commands.OpenSnapshot.CanExecute(view, target))
          Commands.OpenSnapshot.Execute(view, target);

        e.Handled = true;
      }
      catch (Exception ex)
      {
        e.Handled = true;
        ExceptionUi.Show(ex);
      }
    }

    /// <summary>
    /// Enter sends; Shift+Enter inserts a new line.
    /// </summary>
    private void Compose_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key != Key.Enter || Keyboard.Modifiers == ModifierKeys.Shift)
        return;

      e.Handled = true;
      if (!(sender is TextBox textBox))
        return;

      var button = FindVisualChildByName(FindAncestor<Grid>(textBox), "AddCommButton") as ICommandSource;
      if (button?.Command == null)
        return;

      var parameter = button.CommandParameter;
      if (button.Command.CanExecute(parameter))
        button.Command.Execute(parameter);
    }

    private void EditComment_OnClick(object sender, RoutedEventArgs e)
    {
      var comment = TryGetComment(sender as DependencyObject);
      if (comment == null || !comment.CanModify)
        return;
      comment.BeginEdit();
    }

    private void DeleteCommentMenu_OnClick(object sender, RoutedEventArgs e)
    {
      var comment = TryGetComment(sender as DependencyObject);
      if (comment == null || !comment.CanModify)
        return;

      var target = FindAncestorElement<BcfierPanel>(GetPlacementTarget(sender as DependencyObject))
                   ?? FindAncestorElement<BcfierPanel>(sender as DependencyObject);
      var issue = FindIssueFromVisual(GetPlacementTarget(sender as DependencyObject) ?? sender as DependencyObject);
      var parameter = new object[] { comment, issue };

      if (target != null && Commands.DeleteComments.CanExecute(parameter, target))
        Commands.DeleteComments.Execute(parameter, target);
      else
      {
        comment.MarkDeleted(BcfAuthorContext.ResolveAuthor());
        if (issue != null && target?.SelectedBcf() is BcfFile bcf)
        {
          bcf.QueueServerCommentDelete(issue, comment);
          bcf.HasBeenSaved = false;
        }
      }
    }

    private void SaveEdit_OnClick(object sender, RoutedEventArgs e)
    {
      CommitInlineEdit(sender as DependencyObject);
    }

    private void EditComment_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key == Key.Escape)
      {
        e.Handled = true;
        var comment = TryGetComment(sender as DependencyObject);
        if (comment != null)
          comment.CancelEdit();
        return;
      }

      if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift)
      {
        e.Handled = true;
        CommitInlineEdit(sender as DependencyObject);
      }
    }

    private void CommitInlineEdit(DependencyObject source)
    {
      var comment = TryGetComment(source);
      if (comment == null || !comment.CanModify)
        return;

      var textBox = source as TextBox
                    ?? FindVisualChildByName(FindAncestor<DockPanel>(source), "EditCommentBox") as TextBox;
      if (textBox == null || string.IsNullOrWhiteSpace(textBox.Text))
        return;

      var target = FindAncestorElement<BcfierPanel>(source);
      var parameter = new object[] { comment, textBox };
      if (target != null && Commands.EditComment.CanExecute(parameter, target))
        Commands.EditComment.Execute(parameter, target);
      else
        comment.ApplyEdit(textBox.Text.Trim(), BcfAuthorContext.ResolveAuthor());
    }

    private void CopyComment_OnClick(object sender, RoutedEventArgs e)
    {
      try
      {
        var text = TryGetCommentText(sender as DependencyObject);
        if (!string.IsNullOrEmpty(text))
          Clipboard.SetText(text);
      }
      catch
      {
        // Clipboard may be locked by another process
      }
    }

    private void CommentText_OnLoaded(object sender, RoutedEventArgs e)
    {
      if (!(sender is TextBlock textBlock))
        return;

      TryEnableTextSelection(textBlock);
      if (!IsCommentBodyWithElementLinks(textBlock))
        return;

      HookCommentTextBlock(textBlock);
      ApplyCommentElementLinks(textBlock);
    }

    private void CommentText_OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
      if (sender is TextBlock textBlock && IsCommentBodyWithElementLinks(textBlock))
        ApplyCommentElementLinks(textBlock);
    }

    /// <summary>
    /// Клики по Id только в пузыре чата; системные audit-строки оставляем обычным Text.
    /// </summary>
    private static bool IsCommentBodyWithElementLinks(TextBlock textBlock)
    {
      return textBlock != null
        && string.Equals(textBlock.Name, "CommentBodyText", StringComparison.Ordinal);
    }

    /// <summary>
    /// Подписывается на смену текста комментария, чтобы обновить кликабельные Id после редактирования.
    /// </summary>
    private static void HookCommentTextBlock(TextBlock textBlock)
    {
      if (textBlock == null || (bool)textBlock.GetValue(CommentTextHookedProperty))
        return;

      textBlock.SetValue(CommentTextHookedProperty, true);
      textBlock.DataContextChanged += (_, __) =>
      {
        SubscribeCommentPropertyChanged(textBlock);
        ApplyCommentElementLinks(textBlock);
      };
      SubscribeCommentPropertyChanged(textBlock);
    }

    private static void SubscribeCommentPropertyChanged(TextBlock textBlock)
    {
      var previous = textBlock.GetValue(CommentPropertySourceProperty) as Comment;
      var previousHandler = textBlock.GetValue(CommentPropertyHandlerProperty) as PropertyChangedEventHandler;
      if (previous != null && previousHandler != null)
        previous.PropertyChanged -= previousHandler;

      textBlock.SetValue(CommentPropertySourceProperty, null);
      textBlock.SetValue(CommentPropertyHandlerProperty, null);

      if (!(textBlock.DataContext is Comment comment))
        return;

      PropertyChangedEventHandler handler = (_, args) =>
      {
        if (args?.PropertyName != null
            && args.PropertyName != nameof(Comment.Comment1)
            && args.PropertyName != "Comment1")
        {
          return;
        }

        ApplyCommentElementLinks(textBlock);
      };

      comment.PropertyChanged += handler;
      textBlock.SetValue(CommentPropertySourceProperty, comment);
      textBlock.SetValue(CommentPropertyHandlerProperty, handler);
    }

    /// <summary>
    /// Рисует текст комментария: Solibri [Имя:Тип:Id](guid) — кликабельные ссылки на ElementId.
    /// </summary>
    private static void ApplyCommentElementLinks(TextBlock textBlock)
    {
      if (textBlock == null)
        return;

      string text = (textBlock.DataContext as Comment)?.Comment1;
      if (text == null && textBlock.Text != null)
        text = textBlock.Text;

      text = text ?? string.Empty;
      textBlock.Text = null;
      textBlock.Inlines.Clear();

      // Windows Viewer: Id только как текст, без ссылок на модель.
      if (!BcfHostCapabilities.SupportsSelectInModel)
      {
        textBlock.Inlines.Add(new Run(text));
        return;
      }

      IReadOnlyList<BcfViewpointComponents.ElementIdTextHint> hints =
        BcfViewpointComponents.ParseElementIdTextHints(text);

      if (hints.Count == 0)
      {
        textBlock.Inlines.Add(new Run(text));
        return;
      }

      int lastIndex = 0;
      foreach (BcfViewpointComponents.ElementIdTextHint hint in hints)
      {
        if (hint.Index > lastIndex)
          textBlock.Inlines.Add(new Run(text.Substring(lastIndex, hint.Index - lastIndex)));

        var link = new Hyperlink(new Run(hint.Text))
        {
          Tag = hint.ElementId,
          ToolTip = Loc.SelectInModelTip,
          Cursor = Cursors.Hand,
          TextDecorations = TextDecorations.Underline
        };
        link.Click += CommentElementLink_OnClick;
        link.RequestNavigate += (_, args) => args.Handled = true;
        textBlock.Inlines.Add(link);
        lastIndex = hint.Index + hint.Length;
      }

      if (lastIndex < text.Length)
        textBlock.Inlines.Add(new Run(text.Substring(lastIndex)));
    }

    private static void CommentElementLink_OnClick(object sender, RoutedEventArgs e)
    {
      e.Handled = true;
      try
      {
        if (!(sender is Hyperlink link) || !(link.Tag is int elementId) || elementId <= 0)
          return;

        if (!BcfHostCapabilities.SupportsSelectInModel || ComponentListHost.SelectInModel == null)
          return;

        bool append = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var panel = FindAncestorElement<BcfierPanel>(link);
        if (panel != null && Commands.SelectComponent.CanExecute(elementId, panel))
        {
          Commands.SelectComponent.Execute(elementId, panel);
          return;
        }

        ComponentListHost.SelectInModel.Invoke(new List<ModelSelectTarget> { ModelSelectTarget.Host(elementId) }, append);
      }
      catch (Exception ex)
      {
        ExceptionUi.Show(ex);
      }
    }

    /// <summary>
    /// Включает выделение текста в TextBlock, если платформа поддерживает IsTextSelectionEnabled (netcore/net8+).
    /// </summary>
    private static void TryEnableTextSelection(TextBlock textBlock)
    {
      try
      {
        var prop = typeof(TextBlock).GetProperty("IsTextSelectionEnabled");
        if (prop != null && prop.CanWrite)
          prop.SetValue(textBlock, true);
      }
      catch
      {
        // Старые runtime без свойства — копирование через контекстное меню
      }
    }

    private static DependencyObject GetPlacementTarget(DependencyObject source)
    {
      if (source is MenuItem menuItem && menuItem.Parent is ContextMenu contextMenu)
        return contextMenu.PlacementTarget;
      return source;
    }

    private static string TryGetCommentText(DependencyObject source)
    {
      var comment = TryGetComment(source);
      if (comment != null && !string.IsNullOrEmpty(comment.Comment1))
        return comment.Comment1;

      if (source is MenuItem menuItem && menuItem.Parent is ContextMenu contextMenu
          && contextMenu.PlacementTarget is FrameworkElement target)
      {
        if (target is TextBox textBox && !string.IsNullOrEmpty(textBox.Text))
          return textBox.Text;
        if (target.DataContext is Comment c && !string.IsNullOrEmpty(c.Comment1))
          return c.Comment1;
        if (target.Tag is Comment tagged && !string.IsNullOrEmpty(tagged.Comment1))
          return tagged.Comment1;
      }

      return null;
    }

    private static Comment TryGetComment(DependencyObject source)
    {
      if (source == null)
        return null;

      if (source is FrameworkElement fe)
      {
        if (fe.DataContext is Comment fromDc)
          return fromDc;
        if (fe.Tag is Comment fromTag)
          return fromTag;
      }

      if (source is MenuItem menuItem && menuItem.Parent is ContextMenu contextMenu)
      {
        if (contextMenu.DataContext is Comment fromMenu)
          return fromMenu;
        if (contextMenu.PlacementTarget is FrameworkElement target)
        {
          if (target.Tag is Comment tagged)
            return tagged;
          if (target.DataContext is Comment fromTarget)
            return fromTarget;
        }
      }

      return null;
    }

    private static Markup FindIssueFromVisual(DependencyObject source)
    {
      var current = source;
      while (current != null)
      {
        if (current is FrameworkElement element)
        {
          object found = null;
          try { found = element.FindName("IssueList"); } catch { /* not a namescope owner */ }
          if (found is Selector list && list.SelectedItem is Markup markup)
            return markup;
        }
        current = GetParentObject(current);
      }
      return null;
    }

    private static T FindAncestor<T>(DependencyObject start) where T : DependencyObject
    {
      var current = start;
      while (current != null)
      {
        if (current is T match)
          return match;
        current = GetParentObject(current);
      }
      return null;
    }

    private static T FindAncestorElement<T>(DependencyObject start) where T : DependencyObject
    {
      var current = start;
      while (current != null)
      {
        if (current is T match)
          return match;
        current = GetParentObject(current);
      }
      return null;
    }

    private static DependencyObject GetParentObject(DependencyObject current)
    {
      if (current == null)
        return null;
      try
      {
        if (current is ContentElement contentElement)
          return ContentOperations.GetParent(contentElement) ?? LogicalTreeHelper.GetParent(contentElement);
        if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
          return VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        return LogicalTreeHelper.GetParent(current);
      }
      catch
      {
        try
        {
          return LogicalTreeHelper.GetParent(current);
        }
        catch
        {
          return null;
        }
      }
    }

    private static FrameworkElement FindVisualChildByName(DependencyObject parent, string name)
    {
      if (parent == null)
        return null;
      int count = VisualTreeHelper.GetChildrenCount(parent);
      for (int i = 0; i < count; i++)
      {
        var child = VisualTreeHelper.GetChild(parent, i);
        if (child is FrameworkElement fe && fe.Name == name)
          return fe;
        var nested = FindVisualChildByName(child, name);
        if (nested != null)
          return nested;
      }
      return null;
    }
  }
}
