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
        // Если пользователь выделил фрагмент в RichTextBox — копируем именно его.
        if (GetPlacementTarget(sender as DependencyObject) is RichTextBox rtb
            && rtb.Selection != null
            && !rtb.Selection.IsEmpty)
        {
          string selected = rtb.Selection.Text;
          if (!string.IsNullOrEmpty(selected))
          {
            Clipboard.SetText(selected);
            return;
          }
        }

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
      // Системные audit-строки оставляем обычным TextBlock.
    }

    private void CommentRichText_OnLoaded(object sender, RoutedEventArgs e)
    {
      if (!(sender is RichTextBox richTextBox))
        return;

      HookCommentRichTextBox(richTextBox);
      ApplyCommentElementLinks(richTextBox);
    }

    private void CommentRichText_OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
      if (sender is RichTextBox richTextBox)
      {
        SubscribeCommentPropertyChanged(richTextBox);
        ApplyCommentElementLinks(richTextBox);
      }
    }

    /// <summary>
    /// Пробрасывает колесо мыши родительскому ScrollViewer, чтобы RichTextBox без скроллбаров не «заедал» прокрутку.
    /// </summary>
    private void CommentRichText_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
      if (e.Handled || !(sender is UIElement element))
        return;

      DependencyObject parent = GetParentObject(element);
      while (parent != null && !(parent is UIElement))
        parent = GetParentObject(parent);

      if (parent is UIElement parentElement)
      {
        e.Handled = true;
        var wheelEvent = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
          RoutedEvent = UIElement.MouseWheelEvent,
          Source = sender
        };
        parentElement.RaiseEvent(wheelEvent);
      }
    }

    /// <summary>
    /// Подписывается на смену текста комментария, чтобы обновить кликабельные Id после редактирования.
    /// </summary>
    private static void HookCommentRichTextBox(RichTextBox richTextBox)
    {
      if (richTextBox == null || (bool)richTextBox.GetValue(CommentTextHookedProperty))
        return;

      richTextBox.SetValue(CommentTextHookedProperty, true);
      SubscribeCommentPropertyChanged(richTextBox);
    }

    private static void SubscribeCommentPropertyChanged(RichTextBox richTextBox)
    {
      var previous = richTextBox.GetValue(CommentPropertySourceProperty) as Comment;
      var previousHandler = richTextBox.GetValue(CommentPropertyHandlerProperty) as PropertyChangedEventHandler;
      if (previous != null && previousHandler != null)
        previous.PropertyChanged -= previousHandler;

      richTextBox.SetValue(CommentPropertySourceProperty, null);
      richTextBox.SetValue(CommentPropertyHandlerProperty, null);

      if (!(richTextBox.DataContext is Comment comment))
        return;

      PropertyChangedEventHandler handler = (_, args) =>
      {
        if (args?.PropertyName != null
            && args.PropertyName != nameof(Comment.Comment1)
            && args.PropertyName != "Comment1")
        {
          return;
        }

        ApplyCommentElementLinks(richTextBox);
      };

      comment.PropertyChanged += handler;
      richTextBox.SetValue(CommentPropertySourceProperty, comment);
      richTextBox.SetValue(CommentPropertyHandlerProperty, handler);
    }

    /// <summary>
    /// Рисует текст комментария в RichTextBox: выделение/копирование участков текста + кликабельные ссылки Solibri.
    /// </summary>
    private static void ApplyCommentElementLinks(RichTextBox richTextBox)
    {
      if (richTextBox == null)
        return;

      string text = (richTextBox.DataContext as Comment)?.Comment1 ?? string.Empty;

      var paragraph = new Paragraph
      {
        Margin = new Thickness(0),
        TextAlignment = TextAlignment.Left
      };

      if (!BcfHostCapabilities.SupportsSelectInModel)
      {
        paragraph.Inlines.Add(new Run(text));
      }
      else
      {
        IReadOnlyList<BcfViewpointComponents.ElementIdTextHint> hints =
          BcfViewpointComponents.ParseElementIdTextHints(text);

        if (hints.Count == 0)
        {
          paragraph.Inlines.Add(new Run(text));
        }
        else
        {
          int lastIndex = 0;
          foreach (BcfViewpointComponents.ElementIdTextHint hint in hints)
          {
            if (hint.Index > lastIndex)
              paragraph.Inlines.Add(new Run(text.Substring(lastIndex, hint.Index - lastIndex)));

            var link = new Hyperlink(new Run(hint.Text))
            {
              Tag = hint.ElementId,
              ToolTip = Loc.SelectInModelTip,
              Cursor = Cursors.Hand,
              TextDecorations = TextDecorations.Underline
            };
            link.Click += CommentElementLink_OnClick;
            link.RequestNavigate += (_, args) => args.Handled = true;
            paragraph.Inlines.Add(link);
            lastIndex = hint.Index + hint.Length;
          }

          if (lastIndex < text.Length)
            paragraph.Inlines.Add(new Run(text.Substring(lastIndex)));
        }
      }

      var doc = new FlowDocument(paragraph)
      {
        PagePadding = new Thickness(0),
        FontFamily = richTextBox.FontFamily,
        FontSize = richTextBox.FontSize
      };
      richTextBox.Document = doc;

      // Подгоняем ширину коротких пузырей по тексту; длинные переносятся по MaxWidth родителя (340 - padding 20 = 320).
      const double maxBubbleTextWidth = 318.0;
      double measuredWidth = MeasureCommentTextWidth(richTextBox, text);
      if (measuredWidth > 0 && measuredWidth < maxBubbleTextWidth)
        richTextBox.Width = Math.Ceiling(measuredWidth) + 8;
      else
        richTextBox.Width = maxBubbleTextWidth;
    }

    private static double MeasureCommentTextWidth(RichTextBox richTextBox, string text)
    {
      if (string.IsNullOrEmpty(text))
        return 24;

      try
      {
        var typeface = new Typeface(
          richTextBox.FontFamily,
          richTextBox.FontStyle,
          richTextBox.FontWeight,
          richTextBox.FontStretch);
        double dpi = VisualTreeHelper.GetDpi(richTextBox).PixelsPerDip;
        double maxLineWidth = 0;
        string[] lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
        foreach (string line in lines)
        {
          if (string.IsNullOrEmpty(line))
            continue;
          var ft = new FormattedText(
            line,
            System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            richTextBox.FontSize,
            Brushes.Black,
            dpi);
          if (ft.WidthIncludingTrailingWhitespace > maxLineWidth)
            maxLineWidth = ft.WidthIncludingTrailingWhitespace;
        }
        return maxLineWidth;
      }
      catch
      {
        return 0;
      }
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
