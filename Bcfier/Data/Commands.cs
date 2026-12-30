using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using Bcfier.UserControls;

namespace Bcfier.Data
{
  /// <summary>
  /// Commands used by the application
  /// </summary>
  public static class Commands
  {
    //issues
    public static readonly RoutedCommand AddIssue = new RoutedCommand("AddIssue", typeof(Button));
    public static readonly RoutedCommand AddIssues = new RoutedCommand("AddIssues", typeof(Button));
    public static readonly RoutedCommand DeleteIssues = new RoutedCommand("DeleteIssues", typeof(Button));
    //comments
    public static readonly RoutedCommand AddComment = new RoutedCommand("AddComment", typeof(Button));
    public static readonly RoutedCommand EditComment = new RoutedCommand("EditComment", typeof(Button));
    public static readonly RoutedCommand DeleteComments = new RoutedCommand("DeleteComments", typeof(Button));
    //viewpoints
    public static readonly RoutedCommand AddView = new RoutedCommand("AddView", typeof(Button));
    public static readonly RoutedCommand AttachImage = new RoutedCommand("AttachImage", typeof(Button));
    public static readonly RoutedCommand EditView = new RoutedCommand("EditView", typeof(Button));
    public static readonly RoutedCommand DeleteViews = new RoutedCommand("DeleteViews", typeof(Button));
    public static readonly RoutedCommand CopyViewpoint = new RoutedCommand("CopyViewpoint", typeof(Button));
    public static readonly RoutedCommand CutViewpoint = new RoutedCommand("CutViewpoint", typeof(Button));
    public static readonly RoutedCommand PasteViewpoint = new RoutedCommand("PasteViewpoint", typeof(Button));
    public static readonly RoutedCommand OpenView = new RoutedCommand("OpenView", typeof(Button));
    public static readonly RoutedCommand OpenViewIsolated = new RoutedCommand("OpenViewIsolated", typeof(Button));
    public static readonly RoutedCommand OpenAssociatedView = new RoutedCommand("OpenAssociatedView", typeof(Button));
    public static readonly RoutedCommand OpenSnapshot = new RoutedCommand("OpenSnapshot", typeof(Button));
    public static readonly RoutedCommand OpenComponents = new RoutedCommand("OpenComponents", typeof(Button));
    public static readonly RoutedCommand SelectComponent = new RoutedCommand("SelectComponent", typeof(Button));
    public static readonly RoutedCommand SelectViewpointComponents = new RoutedCommand("SelectViewpointComponents", typeof(Button));

    // topic documents
    public static readonly RoutedCommand AttachDocument = new RoutedCommand("AttachDocument", typeof(Button));
    public static readonly RoutedCommand AttachDocumentUrl = new RoutedCommand("AttachDocumentUrl", typeof(Button));
    public static readonly RoutedCommand OpenDocument = new RoutedCommand("OpenDocument", typeof(Button));
    public static readonly RoutedCommand DeleteDocument = new RoutedCommand("DeleteDocument", typeof(Button));

    public static readonly RoutedCommand CloseBcf = new RoutedCommand("CloseBcf", typeof(Button));
  }
}
