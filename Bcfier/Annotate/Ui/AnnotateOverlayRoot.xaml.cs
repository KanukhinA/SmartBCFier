using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Bcfier.Annotate.Capture;
using Bcfier.Annotate.Core;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Bcfier.Localization;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using UserControl = System.Windows.Controls.UserControl;

namespace Bcfier.Annotate.Ui
{
  public partial class AnnotateOverlayRoot : UserControl
  {
    private static readonly string[] SpPalette =
    {
      "#005E96", "#0DA9CA", "#128085", "#DC2626", "#1A2330", "#FFFFFF"
    };

    private const string CustomColorSettingKey = "QuickBcfCustomColor";
    private const string DefaultSaveFolderKey = "QuickBcfDefaultSaveFolder";
    private const string LastToolKey = "QuickBcfLastTool";
    private const string LastStrokeKey = "QuickBcfLastStroke";
    private const string LastThicknessKey = "QuickBcfLastThickness";
    private const string LastFontSizeKey = "QuickBcfLastFontSize";
    private const string LastArrowStyleKey = "QuickBcfLastArrowStyle";
    private const string LastArrowDoubleKey = "QuickBcfLastArrowDouble";
    private static readonly Brush SwatchRingIdle = CreateFrozenBrush(0xC5, 0xCC, 0xD8);
    private static readonly Brush SwatchRingSelected = CreateFrozenBrush(0x0D, 0xA9, 0xCA);

    private static Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
      var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
      brush.Freeze();
      return brush;
    }

    private enum Phase { Selecting, Annotating }

    private Phase _phase = Phase.Selecting;
    private BitmapSource _freeze;
    private Point? _selStart;
    private Rect _selDip;
    private Int32Rect _selPx;
    private AnnotationDocument _doc;
    private readonly List<ToggleButton> _toolButtons = new List<ToggleButton>();
    private readonly List<ToggleButton> _widthButtons = new List<ToggleButton>();
    private readonly List<Button> _swatchButtons = new List<Button>();
    private Button _customSwatch;
    private string _customColorHex = "#F59E0B";
    private bool _quickBcfMode;
    private Func<bool> _canAppendCurrent;
    private bool _skipSelect;
    private VisualizationInfo _visInfo;
    private TextAnnotation _editing;
    private bool _editingIsNew;
    private string _editingOriginalText;
    private bool _restoringToolSettings;

    // Sitch DocumentCanvas crop handles: TL, TR, BR, BL, Top, Right, Bottom, Left
    private readonly Border[] _cropHandles = new Border[8];
    private int _cropHandleIndex = -1;
    private bool _cropResizing;
    private Rect _cropResizeStart;
    private Int32Rect _cropResizeStartPx;
    private const double CropHandleSize = 10;
    private const double CropMinDip = 24;

    private bool _hudPosScheduled;
    private bool _hudPosNeedsLayout;
    private Rect _cachedMonitorDip;
    private bool _hasCachedMonitor;
    private Size _cachedMonitorRootSize;

    // Sitch FontSizeCombo ItemsSource
    private static readonly double[] FontSizePresets = { 12, 14, 16, 20, 24, 28, 34, 40, 48, 64, 80, 96 };

    public AnnotateSaveDestination Destination { get; private set; } = AnnotateSaveDestination.Cancelled;
    public BitmapSource ResultImage { get; private set; }
    /// <summary>Sanitized first 30 chars of annotation text for BCF auto-name, or null.</summary>
    public string SuggestedName { get; private set; }

    public event Action RequestClose;

    public AnnotateOverlayRoot()
    {
      WpfResourceBootstrap.Ensure();
      InitializeComponent();
      Loc.ApplyCultureFromSettings();
      BuildChrome();
      CanvasHost.RequestTextEdit += BeginTextEditAt;
      CanvasHost.RequestEditExistingText += OnRequestEditExistingText;
      EditBox.LostKeyboardFocus += EditBox_LostKeyboardFocus;
      EditBox.PreviewKeyDown += EditBox_PreviewKeyDown;
    }

    public void BeginSession(
      BitmapSource freeze,
      bool quickBcfMode,
      Func<bool> canAppendCurrent,
      bool skipSelect = false,
      VisualizationInfo visInfo = null)
    {
      _freeze = freeze ?? throw new ArgumentNullException(nameof(freeze));
      _quickBcfMode = quickBcfMode;
      _canAppendCurrent = canAppendCurrent;
      _skipSelect = skipSelect;
      _visInfo = visInfo;
      // Share the frozen capture — no clone; AnnotationDocument also reuses this instance.
      if (_freeze.CanFreeze && !_freeze.IsFrozen)
        _freeze.Freeze();
      FreezeImage.Source = _freeze;
      Destination = AnnotateSaveDestination.Cancelled;
      ResultImage = null;
      SuggestedName = null;
      CopyMenuPanel.Visibility = _quickBcfMode ? Visibility.Visible : Visibility.Collapsed;
      SaveMenuPanel.Visibility = _quickBcfMode ? Visibility.Visible : Visibility.Collapsed;
      ApplySaveCopyButtonShape();
      ApplyLocalizedChrome();
      LoadQuickSettingsIntoUi();

      if (_skipSelect)
      {
        FreezeImage.Stretch = Stretch.Uniform;
        _selPx = new Int32Rect(0, 0, _freeze.PixelWidth, _freeze.PixelHeight);
        // Block region-select before Loaded: DipToPixels assumes Fill, not Uniform letterbox.
        SelectLayer.Visibility = Visibility.Collapsed;
        Loaded += OnLoadedSkipSelect;
      }
      else
      {
        FreezeImage.Stretch = Stretch.Fill;
        // Cache the full-desktop freeze while selecting; cleared in EnterAnnotate.
        FreezeImage.CacheMode = new BitmapCache { EnableClearType = false, RenderAtScale = 1 };
        _phase = Phase.Selecting;
        SelectLayer.Visibility = Visibility.Visible;
        ToolRailHost.Visibility = Visibility.Collapsed;
        ChromeHost.Visibility = Visibility.Collapsed;
        CanvasFrame.Visibility = Visibility.Collapsed;
        CropHandleLayer.Visibility = Visibility.Collapsed;
        SelRect.Visibility = Visibility.Collapsed;
        UpdateDim(Rect.Empty);
        Cursor = Cursors.Cross;
        Loaded += (_, __) => Focus();
      }
    }

    private void OnLoadedSkipSelect(object sender, RoutedEventArgs e)
    {
      Loaded -= OnLoadedSkipSelect;
      // Letterbox Uniform image inside RootGrid, then annotate that rect.
      _selDip = ComputeUniformImageRect();
      EnterAnnotate();
      Focus();
    }

    private Rect ComputeUniformImageRect()
    {
      double cw = RootGrid.ActualWidth;
      double ch = RootGrid.ActualHeight;
      if (cw <= 0 || ch <= 0 || _freeze == null)
        return new Rect(0, 0, Math.Max(1, cw), Math.Max(1, ch));
      double sx = cw / _freeze.PixelWidth;
      double sy = ch / _freeze.PixelHeight;
      double scale = Math.Min(sx, sy);
      double w = _freeze.PixelWidth * scale;
      double h = _freeze.PixelHeight * scale;
      return new Rect((cw - w) / 2, (ch - h) / 2, w, h);
    }

    private void BuildChrome()
    {
      // Force Future Cap split even if a stale BAML somehow loads.
      ToolRail.Orientation = System.Windows.Controls.Orientation.Vertical;
      ArrowPanel.Orientation = System.Windows.Controls.Orientation.Horizontal;
      ChromeStrip.Orientation = System.Windows.Controls.Orientation.Horizontal;
      SwatchPanel.Orientation = System.Windows.Controls.Orientation.Horizontal;
      WidthPanel.Orientation = System.Windows.Controls.Orientation.Horizontal;
      WidthPresets.Orientation = System.Windows.Controls.Orientation.Horizontal;
      TextPanel.Orientation = System.Windows.Controls.Orientation.Horizontal;

      ToolRail.Children.Clear();
      _toolButtons.Clear();
      foreach (var (kind, name) in SitchToolIcons.RailOrder)
      {
        var tb = new ToggleButton
        {
          Style = (Style)FindResource("HudToolButton"),
          Content = SitchToolIcons.Create(kind),
          ToolTip = name,
          Tag = kind,
          Foreground = (Brush)FindResource("SpBrush.Foreground")
        };
        tb.Click += Tool_Click;
        _toolButtons.Add(tb);
        ToolRail.Children.Add(tb);
      }

      SwatchPanel.Children.Clear();
      _swatchButtons.Clear();
      string savedCustom = UserSettings.Get(CustomColorSettingKey);
      if (!string.IsNullOrWhiteSpace(savedCustom) && TryParseColor(savedCustom, out _))
        _customColorHex = NormalizeHex(savedCustom);

      foreach (string hex in SpPalette)
        SwatchPanel.Children.Add(CreateSwatchButton(hex));

      _customSwatch = CreateColorWheelButton();
      SwatchPanel.Children.Add(_customSwatch);

      WidthPresets.Children.Clear();
      _widthButtons.Clear();
      // https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Editor/EditorWindow.xaml.cs BuildWidthPresets
      foreach (double value in SitchToolIcons.WidthPresetValues)
      {
        var bar = new Border
        {
          Width = 18,
          Height = Math.Max(2, Math.Min(14, value * 0.75)),
          CornerRadius = new CornerRadius(Math.Max(1, Math.Min(7, value * 0.35))),
          Background = new SolidColorBrush(Color.FromRgb(0x5A, 0x6B, 0x7D)),
          VerticalAlignment = VerticalAlignment.Center
        };
        var tb = new ToggleButton
        {
          Style = (Style)FindResource("WidthPresetToggle"),
          ToolTip = value + " px",
          Tag = value,
          Content = bar
        };
        tb.Click += (_, __) => SetWidth(value);
        _widthButtons.Add(tb);
        WidthPresets.Children.Add(tb);
      }

      UndoBtn.Content = SitchToolIcons.Undo();
      UndoBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");
      RedoBtn.Content = SitchToolIcons.Redo();
      RedoBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");
      GearBtn.Content = SitchToolIcons.Settings();
      GearBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");
      CopyBtn.Content = SitchToolIcons.Copy();
      CopyBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");
      CopyMenuBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");
      SaveBtn.Content = SitchToolIcons.Save();
      SaveBtn.Foreground = (Brush)FindResource("SpBrush.OnPrimary");
      SaveMenuBtn.Foreground = (Brush)FindResource("SpBrush.OnPrimary");
      CloseBtn.Content = SitchToolIcons.Close();
      CloseBtn.Foreground = (Brush)FindResource("SpBrush.Foreground");

      // Arrow style icons from Sitch ToolIcons.cs
      ArrowTapered.Content = SitchToolIcons.ArrowStyleIcon(ArrowStyle.Tapered);
      ArrowTapered.Foreground = (Brush)FindResource("SpBrush.Foreground");
      ArrowFilled.Content = SitchToolIcons.ArrowStyleIcon(ArrowStyle.Filled);
      ArrowFilled.Foreground = (Brush)FindResource("SpBrush.Foreground");
      ArrowOpen.Content = SitchToolIcons.ArrowStyleIcon(ArrowStyle.Open);
      ArrowOpen.Foreground = (Brush)FindResource("SpBrush.Foreground");
      ArrowConcave.Content = SitchToolIcons.ArrowStyleIcon(ArrowStyle.Concave);
      ArrowConcave.Foreground = (Brush)FindResource("SpBrush.Foreground");
      ArrowDouble.Content = SitchToolIcons.DoubleArrowIcon();
      ArrowDouble.Foreground = (Brush)FindResource("SpBrush.Foreground");
      ArrowTapered.IsChecked = true;

      FontSizeCombo.ItemsSource = FontSizePresets;
      FontSizeCombo.SelectedItem = 28d;
      FontSizeCombo.SelectionChanged += (_, __) => CommitFontSize();
      FontSizeCombo.LostFocus += (_, __) => CommitFontSize();

      BuildCropHandles();
    }

    private void BuildCropHandles()
    {
      CropHandleLayer.Children.Clear();
      Cursor[] cursors =
      {
        Cursors.SizeNWSE, Cursors.SizeNESW, Cursors.SizeNWSE, Cursors.SizeNESW,
        Cursors.SizeNS, Cursors.SizeWE, Cursors.SizeNS, Cursors.SizeWE
      };
      for (int i = 0; i < 8; i++)
      {
        var handle = new Border
        {
          Width = CropHandleSize,
          Height = CropHandleSize,
          Background = Brushes.White,
          BorderBrush = new SolidColorBrush(Color.FromRgb(0x0D, 0xA9, 0xCA)),
          BorderThickness = new Thickness(1.5),
          Cursor = cursors[i],
          Tag = i,
          SnapsToDevicePixels = true
        };
        handle.MouseLeftButtonDown += CropHandle_MouseLeftButtonDown;
        handle.MouseMove += CropHandle_MouseMove;
        handle.MouseLeftButtonUp += CropHandle_MouseLeftButtonUp;
        handle.LostMouseCapture += CropHandle_LostMouseCapture;
        _cropHandles[i] = handle;
        CropHandleLayer.Children.Add(handle);
      }
    }

    private Button CreateSwatchButton(string hex)
    {
      var swatch = new Button
      {
        Width = 24,
        Height = 24,
        Margin = new Thickness(3),
        Background = (Brush)new BrushConverter().ConvertFromString(hex),
        BorderThickness = NeedsIdleRing(hex) ? new Thickness(1.5) : new Thickness(0),
        BorderBrush = SwatchRingIdle,
        Tag = hex,
        Cursor = Cursors.Hand,
        ToolTip = hex
      };
      swatch.Template = CreateSwatchTemplate();
      swatch.Click += Color_Click;
      _swatchButtons.Add(swatch);
      return swatch;
    }

    /// <summary>Rainbow wheel opens the system color dialog (replaces the old “+” custom swatch).</summary>
    private Button CreateColorWheelButton()
    {
      var swatch = new Button
      {
        Width = 24,
        Height = 24,
        Margin = new Thickness(3),
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(1.5),
        BorderBrush = SwatchRingIdle,
        Tag = _customColorHex,
        Cursor = Cursors.Hand,
        ToolTip = "Цвета…",
        Content = SitchToolIcons.ColorWheel(16),
        HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center,
        Padding = new Thickness(0)
      };
      swatch.Template = CreateColorWheelTemplate();
      swatch.Click += CustomColor_Click;
      _swatchButtons.Add(swatch);
      return swatch;
    }

    private static bool NeedsIdleRing(string hex) =>
      string.Equals(hex, "#FFFFFF", StringComparison.OrdinalIgnoreCase)
      || string.Equals(hex, "#FFFFFFFF", StringComparison.OrdinalIgnoreCase);

    private static ControlTemplate CreateSwatchTemplate()
    {
      var template = new ControlTemplate(typeof(Button));
      var root = new FrameworkElementFactory(typeof(Grid));

      var ellipse = new FrameworkElementFactory(typeof(Ellipse));
      ellipse.SetBinding(Shape.FillProperty, new System.Windows.Data.Binding("Background")
      {
        RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
      });
      ellipse.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("BorderBrush")
      {
        RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
      });
      ellipse.SetBinding(Shape.StrokeThicknessProperty, new System.Windows.Data.Binding("BorderThickness.Left")
      {
        RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
      });
      root.AppendChild(ellipse);

      template.VisualTree = root;
      return template;
    }

    private static ControlTemplate CreateColorWheelTemplate()
    {
      var template = new ControlTemplate(typeof(Button));
      var root = new FrameworkElementFactory(typeof(Grid));

      var ellipse = new FrameworkElementFactory(typeof(Ellipse));
      ellipse.SetValue(Shape.FillProperty, Brushes.White);
      ellipse.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("BorderBrush")
      {
        RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
      });
      ellipse.SetBinding(Shape.StrokeThicknessProperty, new System.Windows.Data.Binding("BorderThickness.Left")
      {
        RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
      });
      root.AppendChild(ellipse);

      var content = new FrameworkElementFactory(typeof(ContentPresenter));
      content.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
      content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
      content.SetValue(UIElement.IsHitTestVisibleProperty, false);
      root.AppendChild(content);

      template.VisualTree = root;
      return template;
    }

    private void UpdateSwatchSelection()
    {
      if (_doc == null)
        return;
      string current = ColorToHex(_doc.Stroke);
      foreach (Button swatch in _swatchButtons)
      {
        string hex = swatch.Tag as string ?? string.Empty;
        bool selected = ColorsEqualHex(hex, current);
        bool isWheel = ReferenceEquals(swatch, _customSwatch);
        if (selected)
        {
          swatch.BorderBrush = SwatchRingSelected;
          swatch.BorderThickness = new Thickness(2.5);
        }
        else
        {
          swatch.BorderBrush = SwatchRingIdle;
          // Wheel + white swatch keep a light ring so they stay visible on glass HUD.
          swatch.BorderThickness = (isWheel || NeedsIdleRing(hex))
            ? new Thickness(1.5)
            : new Thickness(0);
        }
      }
    }

    private static string ColorToHex(Color c) =>
      $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static string NormalizeHex(string hex)
    {
      if (TryParseColor(hex, out Color c))
        return ColorToHex(c);
      return hex;
    }

    private static bool TryParseColor(string hex, out Color color)
    {
      color = default;
      if (string.IsNullOrWhiteSpace(hex))
        return false;
      try
      {
        color = (Color)ColorConverter.ConvertFromString(hex.Trim());
        return true;
      }
      catch
      {
        return false;
      }
    }

    private static bool ColorsEqualHex(string a, string b)
    {
      if (!TryParseColor(a, out Color ca) || !TryParseColor(b, out Color cb))
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
      return ca.R == cb.R && ca.G == cb.G && ca.B == cb.B;
    }

    private void ApplyStrokeColor(Color c)
    {
      if (_doc == null)
        return;
      _doc.Stroke = c;
      if (_editing != null)
      {
        _editing.Stroke = c;
        EditBox.Foreground = new SolidColorBrush(c);
      }
      UpdateSwatchSelection();
      PersistToolSettings();
    }

    /// <summary>
    /// Quick BCF keeps the 36×40 split half beside the chevron, host radius 20.
    /// Annotate-existing hides the chevron. The host border is what the user sees:
    /// WrapPanel stretches an unsized host to the 40px row, so a 36px button still leaves a vertical oval.
    /// </summary>
    private void ApplySaveCopyButtonShape()
    {
      if (_quickBcfMode)
      {
        CopyBtn.Style = (Style)FindResource("HudGhostSplitMainButton");
        SaveBtn.Style = (Style)FindResource("HudSplitMainButton");
        CopyBtn.ClearValue(FrameworkElement.WidthProperty);
        CopyBtn.ClearValue(FrameworkElement.HeightProperty);
        SaveBtn.ClearValue(FrameworkElement.WidthProperty);
        SaveBtn.ClearValue(FrameworkElement.HeightProperty);
        CopySplitHost.ClearValue(FrameworkElement.HeightProperty);
        SaveSplitHost.ClearValue(FrameworkElement.HeightProperty);
        // CornerRadius="20" in XAML is a local value. ClearValue drops it to the Border default 0.
        CopySplitHost.CornerRadius = new CornerRadius(20);
        SaveSplitHost.CornerRadius = new CornerRadius(20);
        CopySplitHost.ClearValue(FrameworkElement.VerticalAlignmentProperty);
        SaveSplitHost.ClearValue(FrameworkElement.VerticalAlignmentProperty);
        return;
      }

      CopyBtn.Style = (Style)FindResource("HudGhostRoundSplitMainButton");
      SaveBtn.Style = (Style)FindResource("HudRoundSplitMainButton");
      CopyBtn.Width = 36;
      CopyBtn.Height = 36;
      SaveBtn.Width = 36;
      SaveBtn.Height = 36;
      // BorderThickness 1 on copy, so the outer circle is 38. Save host has no border.
      CopySplitHost.Height = 38;
      SaveSplitHost.Height = 36;
      CopySplitHost.CornerRadius = new CornerRadius(19);
      SaveSplitHost.CornerRadius = new CornerRadius(18);
      CopySplitHost.VerticalAlignment = VerticalAlignment.Center;
      SaveSplitHost.VerticalAlignment = VerticalAlignment.Center;
    }

    private void ApplyLocalizedChrome()
    {
      SaveCurrentText.Text = Loc.Get("QuickBcfAddToCurrent");
      SaveNewText.Text = Loc.Get("QuickBcfAddToNew");
      SaveFileText.Text = Loc.Get("QuickBcfSaveFile");
      SaveFileWithImageText.Text = Loc.Get("QuickBcfSaveFileWithImage");
      CopyImageText.Text = Loc.Get("QuickBcfCopyImage");
      CopyFileText.Text = Loc.Get("QuickBcfCopyFile");
      CopyFileWithImageText.Text = Loc.Get("QuickBcfCopyFileWithImage");
      CopyBtn.ToolTip = Loc.Get("QuickBcfCopyTooltip");
      CopyMenuBtn.ToolTip = Loc.Get("QuickBcfCopyMenuTooltip");
      SaveBtn.ToolTip = Loc.Get("QuickBcfSaveTooltip");
      SaveMenuBtn.ToolTip = Loc.Get("QuickBcfSaveMenuTooltip");
      GearAuthorLabel.Text = Loc.AuthorName;
      GearTitleLabel.Text = Loc.IssueTitle;
      GearStatusLabel.Text = Loc.Status;
      GearExportFormatLabel.Text = Loc.Get("DefaultBcfExportFormat");
      GearSaveBtn.Content = Loc.Get("Save");
      PopulateExportFormatBox();
    }

    private void PopulateExportFormatBox()
    {
      ExportFormatBox.Items.Clear();
      ExportFormatBox.Items.Add(new ComboBoxItem
      {
        Content = Loc.Get("ExportFormatBcf"),
        Tag = BcfExportFormatSettings.FormatBcf
      });
      ExportFormatBox.Items.Add(new ComboBoxItem
      {
        Content = Loc.Get("ExportFormatBcfWithImage"),
        Tag = BcfExportFormatSettings.FormatBcfWithImage
      });
    }

    private void LoadQuickSettingsIntoUi()
    {
      AuthorBox.Text = BcfAuthorContext.ResolveAuthor() ?? string.Empty;
      string title = UserSettings.Get("QuickBcfDefaultTitle");
      TitleBox.Text = string.IsNullOrWhiteSpace(title) ? Loc.NewIssue : title;
      StatusBox.Items.Clear();
      foreach (string s in Globals.AvailStatuses ?? Array.Empty<string>())
        StatusBox.Items.Add(s);
      string st = UserSettings.Get("QuickBcfDefaultStatus");
      if (!string.IsNullOrWhiteSpace(st) && StatusBox.Items.Contains(st))
        StatusBox.SelectedItem = st;
      else if (StatusBox.Items.Count > 0)
        StatusBox.SelectedIndex = 0;

      string folder = UserSettings.Get(DefaultSaveFolderKey);
      if (string.IsNullOrWhiteSpace(folder))
        folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
      FolderBox.Text = folder;

      if (ExportFormatBox.Items.Count == 0)
        PopulateExportFormatBox();
      string formatTag = BcfExportFormatSettings.SaveWithImageByDefault()
        ? BcfExportFormatSettings.FormatBcfWithImage
        : BcfExportFormatSettings.FormatBcf;
      foreach (ComboBoxItem item in ExportFormatBox.Items)
      {
        if (string.Equals(item.Tag as string, formatTag, StringComparison.OrdinalIgnoreCase))
        {
          ExportFormatBox.SelectedItem = item;
          break;
        }
      }
      if (ExportFormatBox.SelectedItem == null && ExportFormatBox.Items.Count > 0)
        ExportFormatBox.SelectedIndex = ExportFormatBox.Items.Count - 1;
    }

    private void Select_MouseDown(object sender, MouseButtonEventArgs e)
    {
      if (_phase != Phase.Selecting)
        return;
      _selStart = e.GetPosition(RootGrid);
      _selDip = new Rect(_selStart.Value, new Size());
      SelRect.Visibility = Visibility.Visible;
      PlaceSelRect(_selDip);
      SelectLayer.CaptureMouse();
    }

    private void Select_MouseMove(object sender, MouseEventArgs e)
    {
      if (_phase != Phase.Selecting || _selStart == null || e.LeftButton != MouseButtonState.Pressed)
        return;
      Point p = e.GetPosition(RootGrid);
      Rect next = Normalize(_selStart.Value, p);
      // Skip no-op updates (sub-pixel jitter) to cut layout/render churn.
      if (Math.Abs(next.X - _selDip.X) < 1.0
          && Math.Abs(next.Y - _selDip.Y) < 1.0
          && Math.Abs(next.Width - _selDip.Width) < 1.0
          && Math.Abs(next.Height - _selDip.Height) < 1.0)
        return;
      _selDip = next;
      PlaceSelRect(_selDip);
      UpdateDim(_selDip);
    }

    private void Select_MouseUp(object sender, MouseButtonEventArgs e)
    {
      if (_phase != Phase.Selecting || _selStart == null)
        return;
      SelectLayer.ReleaseMouseCapture();
      Point p = e.GetPosition(RootGrid);
      _selDip = Normalize(_selStart.Value, p);
      _selStart = null;
      if (_selDip.Width < 4 || _selDip.Height < 4)
      {
        CancelAndClose();
        return;
      }
      _selPx = DipToPixels(_selDip);
      if (_selPx.Width < 4 || _selPx.Height < 4)
      {
        CancelAndClose();
        return;
      }
      EnterAnnotate();
    }

    private void Select_RightDown(object sender, MouseButtonEventArgs e) => CancelAndClose();

    private void EnterAnnotate()
    {
      _phase = Phase.Annotating;
      SelectLayer.Visibility = Visibility.Collapsed;
      Cursor = Cursors.Arrow;
      // Drop full-desktop BitmapCache — crop canvas holds the working image now.
      FreezeImage.CacheMode = null;

      // Annotate-existing: always the full freeze (letterbox is UI-only). Cropping here
      // would shrink the saved PNG when DipToPixels/Uniform disagree.
      BitmapSource baseImage = _skipSelect
        ? _freeze
        : CropFreeze(_selPx);
      if (_skipSelect)
        _selPx = new Int32Rect(0, 0, _freeze.PixelWidth, _freeze.PixelHeight);

      _doc = new AnnotationDocument(baseImage);
      CanvasHost.Document = _doc;
      _doc.Changed += () => UpdateUndoRedoEnabled();
      RestoreToolSettings();

      // Position canvas over the selected region (DIP coords of RootGrid)
      CanvasFrame.Width = Math.Max(1, _selDip.Width);
      CanvasFrame.Height = Math.Max(1, _selDip.Height);
      CanvasFrame.Margin = new Thickness(_selDip.X, _selDip.Y, 0, 0);
      CanvasFrame.Visibility = Visibility.Visible;
      SelRect.Visibility = Visibility.Collapsed;
      UpdateDim(_selDip);
      ToolRailHost.Visibility = Visibility.Visible;
      ChromeHost.Visibility = Visibility.Visible;
      CropHandleLayer.Visibility = _skipSelect ? Visibility.Collapsed : Visibility.Visible;
      PositionCropHandles();
      UpdateOptionPanelsVisibility();
      UpdateUndoRedoEnabled();
      UpdateSwatchSelection();
      ScheduleHudPosition(needsLayout: true);
      Focus();
    }

    private void PersistToolSettings()
    {
      if (_doc == null || _restoringToolSettings)
        return;

      try
      {
        AnnotateToolKind tool = CanvasHost?.Tool ?? AnnotateToolKind.Arrow;
        UserSettings.Set(LastToolKey, tool.ToString());
        UserSettings.Set(LastStrokeKey, ColorToHex(_doc.Stroke));
        UserSettings.Set(LastThicknessKey, _doc.Thickness.ToString(CultureInfo.InvariantCulture));
        UserSettings.Set(LastFontSizeKey, _doc.FontSize.ToString(CultureInfo.InvariantCulture));
        UserSettings.Set(LastArrowStyleKey, _doc.ArrowStyle.ToString());
        UserSettings.Set(LastArrowDoubleKey, _doc.ArrowDoubleHeaded ? "1" : "0");
      }
      catch
      {
        // best effort
      }
    }

    private void RestoreToolSettings()
    {
      if (_doc == null)
        return;

      _restoringToolSettings = true;
      try
      {
        AnnotateToolKind tool = AnnotateToolKind.Arrow;
        string toolRaw = UserSettings.Get(LastToolKey);
        if (!Enum.TryParse(toolRaw, ignoreCase: true, out tool)
            || tool == AnnotateToolKind.Select)
          tool = AnnotateToolKind.Arrow;

        string strokeHex = UserSettings.Get(LastStrokeKey);
        if (TryParseColor(strokeHex, out Color stroke))
          _doc.Stroke = stroke;

        double thickness = 4;
        if (double.TryParse(
              UserSettings.Get(LastThicknessKey),
              NumberStyles.Float,
              CultureInfo.InvariantCulture,
              out double parsedThickness)
            && parsedThickness > 0)
          thickness = Clamp(parsedThickness, 1, 64);

        double fontSize = 28;
        if (double.TryParse(
              UserSettings.Get(LastFontSizeKey),
              NumberStyles.Float,
              CultureInfo.InvariantCulture,
              out double parsedFont)
            && parsedFont > 0)
          fontSize = Clamp(parsedFont, 6, 300);
        _doc.FontSize = fontSize;
        FontSizeCombo.SelectedItem = null;
        foreach (double preset in FontSizePresets)
        {
          if (Math.Abs(preset - fontSize) < 0.01)
          {
            FontSizeCombo.SelectedItem = preset;
            break;
          }
        }
        if (FontSizeCombo.SelectedItem == null)
          FontSizeCombo.Text = fontSize.ToString(CultureInfo.InvariantCulture);

        ArrowStyle arrowStyle = ArrowStyle.Tapered;
        Enum.TryParse(UserSettings.Get(LastArrowStyleKey), ignoreCase: true, out arrowStyle);
        _doc.ArrowStyle = arrowStyle;
        ApplyArrowStyleUi(arrowStyle);

        string doubleRaw = UserSettings.Get(LastArrowDoubleKey);
        _doc.ArrowDoubleHeaded = doubleRaw == "1"
          || string.Equals(doubleRaw, "true", StringComparison.OrdinalIgnoreCase);
        ArrowDouble.IsChecked = _doc.ArrowDoubleHeaded;

        SetWidth(thickness);
        SelectTool(tool);
        UpdateSwatchSelection();
      }
      finally
      {
        _restoringToolSettings = false;
      }
    }

    private void ApplyArrowStyleUi(ArrowStyle style)
    {
      ArrowTapered.IsChecked = style == ArrowStyle.Tapered;
      ArrowFilled.IsChecked = style == ArrowStyle.Filled;
      ArrowOpen.IsChecked = style == ArrowStyle.Open;
      ArrowConcave.IsChecked = style == ArrowStyle.Concave;
    }

    /// <param name="needsLayout">
    /// True after tool/panel visibility changes. Crop-drag passes false to avoid
    /// RootGrid.UpdateLayout on every mouse move.
    /// </param>
    private void ScheduleHudPosition(bool needsLayout = false)
    {
      if (needsLayout)
        _hudPosNeedsLayout = true;
      if (_hudPosScheduled)
        return;
      _hudPosScheduled = true;
      Dispatcher.BeginInvoke(new Action(() =>
      {
        _hudPosScheduled = false;
        bool layout = _hudPosNeedsLayout;
        _hudPosNeedsLayout = false;
        if (layout)
          RootGrid.UpdateLayout();
        PositionHudNearSelection();
      }), System.Windows.Threading.DispatcherPriority.Render);
    }

    /// <summary>
    /// L-corner HUD: rail on one crop edge + chrome glued to the same corner
    /// (default bottom-left). Never center on the crop — that looks like the strip
    /// “grows from the middle”. Positions via Canvas so ElementHost/Grid cannot
    /// re-interpret Margin as a centered offset.
    /// </summary>
    private void PositionHudNearSelection()
    {
      if (ToolRailHost.Visibility != Visibility.Visible && ChromeHost.Visibility != Visibility.Visible)
        return;

      double rootW = RootGrid.ActualWidth;
      double rootH = RootGrid.ActualHeight;
      if (rootW < 32 || rootH < 32)
        return;

      const double gap = 6;
      const double edge = 8;

      // _selDip is source of truth (including live crop-resize preview).
      double cropX = _selDip.X;
      double cropY = _selDip.Y;
      double cropW = Math.Max(1, _selDip.Width);
      double cropH = Math.Max(1, _selDip.Height);

      Rect mon = GetMonitorDipBoundsForPoint(cropX + cropW * 0.5, cropY + cropH * 0.5);
      double monLeft = mon.X;
      double monTop = mon.Y;
      double monRight = mon.Right;
      double monBottom = mon.Bottom;
      double monW = Math.Max(64, mon.Width);
      double monH = Math.Max(64, mon.Height);

      // Clear Grid-era sizing so measure reflects content, then pin explicit size on Canvas.
      ToolRailHost.ClearValue(FrameworkElement.WidthProperty);
      ToolRailHost.ClearValue(FrameworkElement.HeightProperty);
      ToolRailHost.ClearValue(FrameworkElement.MaxHeightProperty);
      ToolRailHost.ClearValue(FrameworkElement.MarginProperty);
      ChromeHost.ClearValue(FrameworkElement.WidthProperty);
      ChromeHost.ClearValue(FrameworkElement.HeightProperty);
      ChromeHost.ClearValue(FrameworkElement.MaxWidthProperty);
      ChromeHost.ClearValue(FrameworkElement.MarginProperty);
      ChromeStrip.ClearValue(FrameworkElement.MaxWidthProperty);

      ToolRailHost.Measure(new Size(72, Math.Max(72, monH)));
      double rw = Clamp(ToolRailHost.DesiredSize.Width, 44, 72);
      double rh = Clamp(ToolRailHost.DesiredSize.Height, 44, Math.Max(44, monH - edge * 2));

      double availChromeW = Math.Max(200, monW - edge * 2);

      // Natural one-row width (infinite constraint). Cap to monitor, then remeasure if wrap needed.
      ChromeHost.Measure(new Size(double.PositiveInfinity, 80));
      double naturalW = Math.Max(200, ChromeHost.DesiredSize.Width);
      double naturalH = Math.Max(40, ChromeHost.DesiredSize.Height);

      double cw;
      double ch;
      if (naturalW <= availChromeW)
      {
        cw = naturalW;
        ch = naturalH;
      }
      else
      {
        ChromeHost.MaxWidth = availChromeW;
        ChromeStrip.MaxWidth = availChromeW;
        ChromeHost.Measure(new Size(availChromeW, 200));
        cw = Clamp(ChromeHost.DesiredSize.Width, 200, availChromeW);
        ch = Clamp(ChromeHost.DesiredSize.Height, 40, Math.Min(160, monH * 0.4));
      }

      // Rail side from space outside the crop (not from chrome width — that flipped the L
      // and made a wide strip look screen-centered).
      bool railLeft = cropX - rw - gap >= monLeft + edge
                      || cropX + cropW + gap + rw > monRight - edge;
      bool anchorLeft = railLeft;

      double railX = anchorLeft
        ? cropX - rw - gap
        : cropX + cropW + gap;
      railX = Clamp(railX, monLeft + edge, Math.Max(monLeft + edge, monRight - rw - edge));

      // Chrome grows from the L corner along the crop edge — never from crop center.
      // If it does not fit, slide along the monitor; keep the corner attachment when possible.
      double chromeX = anchorLeft ? cropX : cropX + cropW - cw;
      if (anchorLeft)
        chromeX = Math.Max(chromeX, railX + rw + gap);
      else
        chromeX = Math.Min(chromeX, railX - gap - cw);
      chromeX = Clamp(chromeX, monLeft + edge, Math.Max(monLeft + edge, monRight - cw - edge));

      bool placeBelow = cropY + cropH + gap + ch <= monBottom - edge;
      double chromeY = placeBelow
        ? cropY + cropH + gap
        : cropY - ch - gap;
      if (chromeY < monTop + edge)
        chromeY = monTop + edge;
      if (chromeY + ch > monBottom - edge)
        chromeY = Math.Max(monTop + edge, monBottom - ch - edge);

      // Rail top glued to crop; height must stop before chrome so the strips never intersect.
      const double minRailH = 44;
      double railY = cropY;
      if (railY < monTop + edge)
        railY = monTop + edge;

      double maxRailH = Math.Max(minRailH, monBottom - edge - railY);
      if (placeBelow)
        maxRailH = Math.Min(maxRailH, Math.Max(minRailH, chromeY - gap - railY));
      else
      {
        double minTop = chromeY + ch + gap;
        if (railY < minTop)
          railY = minTop;
        maxRailH = Math.Max(minRailH, monBottom - edge - railY);
      }

      rh = Clamp(rh, minRailH, maxRailH);
      if (railY + rh > monBottom - edge)
        railY = Math.Max(monTop + edge, monBottom - rh - edge);

      SeparateHudRects(
        ref railX, ref railY, ref rw, ref rh,
        ref chromeX, ref chromeY, cw, ch,
        anchorLeft, placeBelow, gap, minRailH,
        monLeft, monTop, monRight, monBottom, edge);

      ToolRailHost.Width = rw;
      ToolRailHost.Height = rh;
      ToolRailHost.MaxHeight = rh;
      ChromeHost.Width = cw;
      ChromeHost.Height = ch;
      ChromeHost.MaxWidth = cw;

      Canvas.SetLeft(ToolRailHost, railX);
      Canvas.SetTop(ToolRailHost, railY);
      Canvas.SetLeft(ChromeHost, chromeX);
      Canvas.SetTop(ChromeHost, chromeY);
    }

    /// <summary>
    /// Ensures rail and chrome axis-aligned bounds do not intersect.
    /// Prefers shortening the rail, then nudging chrome along the shared corner.
    /// </summary>
    private static void SeparateHudRects(
      ref double railX, ref double railY, ref double rw, ref double rh,
      ref double chromeX, ref double chromeY, double cw, double ch,
      bool anchorLeft, bool placeBelow, double gap, double minRailH,
      double monLeft, double monTop, double monRight, double monBottom, double edge)
    {
      for (int i = 0; i < 3; i++)
      {
        bool overlapX = chromeX < railX + rw + gap && chromeX + cw > railX - gap;
        bool overlapY = chromeY < railY + rh + gap && chromeY + ch > railY - gap;
        if (!overlapX || !overlapY)
          return;

        if (placeBelow)
        {
          double allowed = chromeY - gap - railY;
          if (allowed >= minRailH)
            rh = Math.Min(rh, allowed);
          else if (anchorLeft)
            chromeX = Math.Max(chromeX, railX + rw + gap);
          else
            chromeX = Math.Min(chromeX, railX - gap - cw);
        }
        else
        {
          double minTop = chromeY + ch + gap;
          if (minTop + minRailH <= monBottom - edge)
          {
            double bottom = railY + rh;
            railY = minTop;
            rh = Math.Max(minRailH, bottom - railY);
          }
          else if (anchorLeft)
            chromeX = Math.Max(chromeX, railX + rw + gap);
          else
            chromeX = Math.Min(chromeX, railX - gap - cw);
        }

        rh = Clamp(rh, minRailH, Math.Max(minRailH, monBottom - edge - railY));
        chromeX = Clamp(chromeX, monLeft + edge, Math.Max(monLeft + edge, monRight - cw - edge));
        if (railY < monTop + edge)
          railY = monTop + edge;
      }
    }

    /// <summary>
    /// Overlay is already one physical monitor (cursor/owner screen at launch).
    /// HUD clamps to the full RootGrid — no virtual-desktop math.
    /// </summary>
    private Rect GetMonitorDipBoundsForPoint(double dipX, double dipY)
    {
      double rootW = RootGrid.ActualWidth;
      double rootH = RootGrid.ActualHeight;
      var bounds = new Rect(0, 0, Math.Max(1, rootW), Math.Max(1, rootH));
      if (rootW < 32 || rootH < 32)
        return bounds;

      var rootSize = new Size(rootW, rootH);
      if (_hasCachedMonitor && _cachedMonitorRootSize == rootSize)
        return _cachedMonitorDip;

      _cachedMonitorDip = bounds;
      _cachedMonitorRootSize = rootSize;
      _hasCachedMonitor = true;
      return _cachedMonitorDip;
    }

    private void InvalidateMonitorCache()
    {
      _hasCachedMonitor = false;
    }

    private static double Clamp(double v, double min, double max)
    {
      if (max < min)
        return min;
      if (v < min) return min;
      if (v > max) return max;
      return v;
    }

    private void PlaceSelRect(Rect r)
    {
      Canvas.SetLeft(SelRect, r.X);
      Canvas.SetTop(SelRect, r.Y);
      SelRect.Width = Math.Max(0, r.Width);
      SelRect.Height = Math.Max(0, r.Height);
    }

    private void PositionCropHandles()
    {
      if (CropHandleLayer.Visibility != Visibility.Visible || _skipSelect)
        return;

      double x = _selDip.X;
      double y = _selDip.Y;
      double w = _selDip.Width;
      double h = _selDip.Height;
      double hs = CropHandleSize;
      Point[] centers =
      {
        new Point(x, y),
        new Point(x + w, y),
        new Point(x + w, y + h),
        new Point(x, y + h),
        new Point(x + w * 0.5, y),
        new Point(x + w, y + h * 0.5),
        new Point(x + w * 0.5, y + h),
        new Point(x, y + h * 0.5)
      };
      for (int i = 0; i < 8; i++)
      {
        Canvas.SetLeft(_cropHandles[i], centers[i].X - hs * 0.5);
        Canvas.SetTop(_cropHandles[i], centers[i].Y - hs * 0.5);
      }
    }

    private void CropHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      if (_phase != Phase.Annotating || _skipSelect || _doc == null)
        return;
      if (!(sender is Border handle) || !(handle.Tag is int index))
        return;

      CommitTextEdit();
      _cropHandleIndex = index;
      _cropResizing = true;
      _cropResizeStart = _selDip;
      _cropResizeStartPx = _selPx;
      handle.CaptureMouse();
      e.Handled = true;
    }

    private void CropHandle_MouseMove(object sender, MouseEventArgs e)
    {
      if (!_cropResizing || _cropHandleIndex < 0 || e.LeftButton != MouseButtonState.Pressed)
        return;

      Point p = e.GetPosition(RootGrid);
      Rect next = ResizeRectByHandle(_cropResizeStart, _cropHandleIndex, p);
      next = ClampRectToRoot(next);
      if (next.Width < CropMinDip || next.Height < CropMinDip)
        return;

      _selDip = next;
      // Preview only: keep CanvasFrame/doc until mouse-up so annotations do not stretch.
      SelRect.Visibility = Visibility.Visible;
      PlaceSelRect(_selDip);
      UpdateDim(_selDip);
      PositionCropHandles();
      ScheduleHudPosition();
      e.Handled = true;
    }

    private void CropHandle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
      if (!_cropResizing)
        return;

      if (sender is Border handle)
        handle.ReleaseMouseCapture();

      FinishCropResizeDrag();
      e.Handled = true;
    }

    private void CropHandle_LostMouseCapture(object sender, MouseEventArgs e)
    {
      if (_cropResizing)
        FinishCropResizeDrag();
    }

    private void FinishCropResizeDrag()
    {
      if (!_cropResizing)
        return;
      _cropResizing = false;
      _cropHandleIndex = -1;
      SelRect.Visibility = Visibility.Collapsed;
      CommitRegionResize();
    }

    private static Rect ResizeRectByHandle(Rect start, int handleIndex, Point p)
    {
      double left = start.Left;
      double top = start.Top;
      double right = start.Right;
      double bottom = start.Bottom;
      switch (handleIndex)
      {
        case 0: left = p.X; top = p.Y; break;
        case 1: right = p.X; top = p.Y; break;
        case 2: right = p.X; bottom = p.Y; break;
        case 3: left = p.X; bottom = p.Y; break;
        case 4: top = p.Y; break;
        case 5: right = p.X; break;
        case 6: bottom = p.Y; break;
        case 7: left = p.X; break;
      }
      return new Rect(
        new Point(Math.Min(left, right), Math.Min(top, bottom)),
        new Point(Math.Max(left, right), Math.Max(top, bottom)));
    }

    private Rect ClampRectToRoot(Rect r)
    {
      double rootW = Math.Max(1, RootGrid.ActualWidth);
      double rootH = Math.Max(1, RootGrid.ActualHeight);
      double x = Clamp(r.X, 0, rootW - CropMinDip);
      double y = Clamp(r.Y, 0, rootH - CropMinDip);
      double w = Clamp(r.Width, CropMinDip, rootW - x);
      double h = Clamp(r.Height, CropMinDip, rootH - y);
      return new Rect(x, y, w, h);
    }

    private void ApplySelectionFrameLive()
    {
      CanvasFrame.Width = Math.Max(1, _selDip.Width);
      CanvasFrame.Height = Math.Max(1, _selDip.Height);
      CanvasFrame.Margin = new Thickness(_selDip.X, _selDip.Y, 0, 0);
      UpdateDim(_selDip);
      PositionCropHandles();
      ScheduleHudPosition();
    }

    private void CommitRegionResize()
    {
      if (_doc == null || _freeze == null || _skipSelect)
        return;

      Int32Rect newPx = DipToPixels(_selDip);
      if (newPx.IsEmpty || newPx.Width < 1 || newPx.Height < 1)
        return;

      if (newPx.X == _cropResizeStartPx.X
          && newPx.Y == _cropResizeStartPx.Y
          && newPx.Width == _cropResizeStartPx.Width
          && newPx.Height == _cropResizeStartPx.Height)
      {
        _selPx = newPx;
        ApplySelectionFrameLive();
        return;
      }

      // Doc-space shift so annotations stay on the same freeze pixels.
      double shiftX = _cropResizeStartPx.X - newPx.X;
      double shiftY = _cropResizeStartPx.Y - newPx.Y;
      BitmapSource cropped = CropFreeze(newPx);
      _doc.RebaseCrop(cropped, shiftX, shiftY);
      _selPx = newPx;
      ApplySelectionFrameLive();
      CanvasHost.InvalidateVisual();
    }

    /// <summary>
    /// Dim outside the selection with four rectangles. Avoids CombinedGeometry.Exclude
    /// which re-tessellates the full virtual desktop on every mouse move (visible lag).
    /// </summary>
    private void UpdateDim(Rect hole)
    {
      double w = RootGrid.ActualWidth;
      double h = RootGrid.ActualHeight;
      if (w <= 0 || h <= 0)
      {
        w = SystemParameters.VirtualScreenWidth;
        h = SystemParameters.VirtualScreenHeight;
      }

      if (hole.Width <= 0 || hole.Height <= 0)
      {
        PlaceDimRect(DimTop, 0, 0, w, h);
        DimLeft.Visibility = Visibility.Collapsed;
        DimRight.Visibility = Visibility.Collapsed;
        DimBottom.Visibility = Visibility.Collapsed;
        return;
      }

      DimLeft.Visibility = Visibility.Visible;
      DimRight.Visibility = Visibility.Visible;
      DimBottom.Visibility = Visibility.Visible;

      double topH = Math.Max(0, hole.Y);
      double bottomY = hole.Y + hole.Height;
      double bottomH = Math.Max(0, h - bottomY);
      double leftW = Math.Max(0, hole.X);
      double rightX = hole.X + hole.Width;
      double rightW = Math.Max(0, w - rightX);
      double midH = Math.Max(0, hole.Height);

      PlaceDimRect(DimTop, 0, 0, w, topH);
      PlaceDimRect(DimLeft, 0, hole.Y, leftW, midH);
      PlaceDimRect(DimRight, rightX, hole.Y, rightW, midH);
      PlaceDimRect(DimBottom, 0, bottomY, w, bottomH);
    }

    private static void PlaceDimRect(System.Windows.Shapes.Rectangle rect, double x, double y, double w, double h)
    {
      if (w <= 0 || h <= 0)
      {
        rect.Visibility = Visibility.Collapsed;
        return;
      }
      rect.Visibility = Visibility.Visible;
      Canvas.SetLeft(rect, x);
      Canvas.SetTop(rect, y);
      rect.Width = w;
      rect.Height = h;
    }

    private Int32Rect DipToPixels(Rect dip)
    {
      if (_freeze == null || RootGrid.ActualWidth <= 0 || RootGrid.ActualHeight <= 0)
        return Int32Rect.Empty;
      double sx = _freeze.PixelWidth / RootGrid.ActualWidth;
      double sy = _freeze.PixelHeight / RootGrid.ActualHeight;
      int x = (int)Math.Round(dip.X * sx);
      int y = (int)Math.Round(dip.Y * sy);
      int w = (int)Math.Round(dip.Width * sx);
      int h = (int)Math.Round(dip.Height * sy);
      x = Math.Max(0, Math.Min(_freeze.PixelWidth - 1, x));
      y = Math.Max(0, Math.Min(_freeze.PixelHeight - 1, y));
      w = Math.Max(1, Math.Min(_freeze.PixelWidth - x, w));
      h = Math.Max(1, Math.Min(_freeze.PixelHeight - y, h));
      return new Int32Rect(x, y, w, h);
    }

    private BitmapSource CropFreeze(Int32Rect px)
    {
      var cropped = new CroppedBitmap(_freeze, px);
      cropped.Freeze();
      return cropped;
    }

    private static Rect Normalize(Point a, Point b)
    {
      double x1 = Math.Min(a.X, b.X);
      double y1 = Math.Min(a.Y, b.Y);
      double x2 = Math.Max(a.X, b.X);
      double y2 = Math.Max(a.Y, b.Y);
      return new Rect(x1, y1, x2 - x1, y2 - y1);
    }

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
      if (sender is ToggleButton tb && tb.Tag is AnnotateToolKind kind)
        SelectTool(kind);
    }

    private void SelectTool(AnnotateToolKind kind)
    {
      if (kind != AnnotateToolKind.Text)
        CommitTextEdit();

      foreach (ToggleButton b in _toolButtons)
        b.IsChecked = b.Tag is AnnotateToolKind k && k == kind;
      if (CanvasHost != null)
        CanvasHost.Tool = kind;
      UpdateOptionPanelsVisibility();
      ScheduleHudPosition(needsLayout: true);
      PersistToolSettings();
    }

    private void UpdateOptionPanelsVisibility()
    {
      bool arrow = CanvasHost != null && CanvasHost.Tool == AnnotateToolKind.Arrow;
      bool text = CanvasHost != null && CanvasHost.Tool == AnnotateToolKind.Text;
      ArrowPanel.Visibility = arrow ? Visibility.Visible : Visibility.Collapsed;
      // Width = stroke tools; FontSize = text (Sitch WidthPanel vs TextPanel)
      WidthPanel.Visibility = text ? Visibility.Collapsed : Visibility.Visible;
      TextPanel.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateArrowPanelVisibility() => UpdateOptionPanelsVisibility();

    private void ArrowStyle_Click(object sender, RoutedEventArgs e)
    {
      if (!(sender is ToggleButton tb) || !(tb.Tag is string tag)
          || !Enum.TryParse(tag, out ArrowStyle style) || _doc == null)
        return;
      _doc.ArrowStyle = style;
      ApplyArrowStyleUi(style);
      PersistToolSettings();
    }

    private void ArrowDouble_Click(object sender, RoutedEventArgs e)
    {
      if (_doc == null)
        return;
      _doc.ArrowDoubleHeaded = ArrowDouble.IsChecked == true;
      PersistToolSettings();
    }

    private void Color_Click(object sender, RoutedEventArgs e)
    {
      if (sender is Button b && b.Tag is string hex && TryParseColor(hex, out Color c))
        ApplyStrokeColor(c);
    }

    private void CustomColor_Click(object sender, RoutedEventArgs e)
    {
      if (_doc == null)
        return;

      Color initial = _doc.Stroke;
      if (TryParseColor(_customColorHex, out Color custom))
        initial = custom;

      using (var dlg = new System.Windows.Forms.ColorDialog())
      {
        dlg.FullOpen = true;
        dlg.AnyColor = true;
        dlg.SolidColorOnly = true;
        dlg.Color = System.Drawing.Color.FromArgb(initial.R, initial.G, initial.B);
        dlg.CustomColors = new[]
        {
          System.Drawing.ColorTranslator.ToOle(System.Drawing.Color.FromArgb(0x00, 0x5E, 0x96)),
          System.Drawing.ColorTranslator.ToOle(System.Drawing.Color.FromArgb(0x0D, 0xA9, 0xCA)),
          System.Drawing.ColorTranslator.ToOle(System.Drawing.Color.FromArgb(0x12, 0x80, 0x85)),
          System.Drawing.ColorTranslator.ToOle(System.Drawing.Color.FromArgb(0xDC, 0x26, 0x26)),
          System.Drawing.ColorTranslator.ToOle(System.Drawing.Color.FromArgb(initial.R, initial.G, initial.B))
        };

        System.Windows.Forms.DialogResult result;
        var hwndSource = System.Windows.PresentationSource.FromVisual(this)
          as System.Windows.Interop.HwndSource;
        if (hwndSource != null)
          result = dlg.ShowDialog(new ColorDialogOwner(hwndSource.Handle));
        else
          result = dlg.ShowDialog();

        if (result != System.Windows.Forms.DialogResult.OK)
          return;

        var picked = Color.FromRgb(dlg.Color.R, dlg.Color.G, dlg.Color.B);
        _customColorHex = ColorToHex(picked);
        UserSettings.Set(CustomColorSettingKey, _customColorHex);

        if (_customSwatch != null)
        {
          _customSwatch.Tag = _customColorHex;
          _customSwatch.ToolTip = "Цвета: " + _customColorHex;
        }

        ApplyStrokeColor(picked);
      }
    }

    private sealed class ColorDialogOwner : System.Windows.Forms.IWin32Window
    {
      public ColorDialogOwner(IntPtr handle) => Handle = handle;
      public IntPtr Handle { get; }
    }

    private void CommitFontSize()
    {
      double size = _doc?.FontSize ?? 28;
      if (FontSizeCombo.SelectedItem is double d)
        size = d;
      else if (double.TryParse(FontSizeCombo.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
               || double.TryParse(FontSizeCombo.Text, out parsed))
        size = parsed;
      size = Clamp(size, 6, 300);
      if (_doc != null)
        _doc.FontSize = size;
      if (_editing != null)
      {
        _editing.FontSize = size;
        double scale = CanvasHost.ViewScale;
        if (scale <= 0) scale = 1;
        EditBox.FontSize = size * scale;
        EditBox.Focus();
      }
      PersistToolSettings();
    }

    private void SetWidth(double value)
    {
      if (_doc != null)
        _doc.Thickness = value;
      foreach (ToggleButton tb in _widthButtons)
        tb.IsChecked = tb.Tag is double d && Math.Abs(d - value) < 0.5;
      PersistToolSettings();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
      _doc?.Undo();
      UpdateUndoRedoEnabled();
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
      _doc?.Redo();
      UpdateUndoRedoEnabled();
    }

    private void UpdateUndoRedoEnabled()
    {
      bool canUndo = _doc != null && _doc.CanUndo;
      bool canRedo = _doc != null && _doc.CanRedo;
      UndoBtn.IsEnabled = canUndo;
      RedoBtn.IsEnabled = canRedo;
      // Icons bind to Foreground — force muted gray when there is nothing to undo/redo.
      Brush fg = (Brush)FindResource(canUndo ? "SpBrush.Foreground" : "SpBrush.Muted");
      Brush fgRedo = (Brush)FindResource(canRedo ? "SpBrush.Foreground" : "SpBrush.Muted");
      UndoBtn.Foreground = fg;
      RedoBtn.Foreground = fgRedo;
    }

    private void Gear_Click(object sender, RoutedEventArgs e)
    {
      LoadQuickSettingsIntoUi();
      GearPopup.IsOpen = true;
    }

    private void GearSave_Click(object sender, RoutedEventArgs e)
    {
      UserSettings.Set("BCFusername", AuthorBox.Text?.Trim() ?? string.Empty);
      UserSettings.Set("QuickBcfDefaultTitle", TitleBox.Text?.Trim() ?? string.Empty);
      string st = StatusBox.SelectedItem as string;
      if (!string.IsNullOrWhiteSpace(st))
        UserSettings.Set("QuickBcfDefaultStatus", st);

      string folder = FolderBox.Text?.Trim() ?? string.Empty;
      if (!string.IsNullOrWhiteSpace(folder))
        UserSettings.Set(DefaultSaveFolderKey, folder);

      var formatItem = ExportFormatBox.SelectedItem as ComboBoxItem;
      string formatTag = formatItem?.Tag as string;
      BcfExportFormatSettings.SetSaveWithImageByDefault(
        !string.Equals(formatTag, BcfExportFormatSettings.FormatBcf, StringComparison.OrdinalIgnoreCase));

      GearPopup.IsOpen = false;
    }

    private void FolderBrowse_Click(object sender, RoutedEventArgs e)
    {
      using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
      {
        dlg.Description = "Папка сохранения BCF по умолчанию";
        dlg.ShowNewFolderButton = true;
        string current = FolderBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
          dlg.SelectedPath = current;

        System.Windows.Forms.DialogResult result;
        var hwndSource = System.Windows.PresentationSource.FromVisual(this)
          as System.Windows.Interop.HwndSource;
        if (hwndSource != null)
          result = dlg.ShowDialog(new ColorDialogOwner(hwndSource.Handle));
        else
          result = dlg.ShowDialog();

        if (result == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
          FolderBox.Text = dlg.SelectedPath;
      }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      CopyFlyout.IsOpen = false;
      if (!_quickBcfMode)
      {
        TryCopyToClipboard(includeBcf: false, includeImage: true);
        return;
      }
      bool withImage = BcfExportFormatSettings.SaveWithImageByDefault();
      TryCopyToClipboard(includeBcf: true, includeImage: withImage);
    }

    private void CopyMenu_Click(object sender, RoutedEventArgs e)
    {
      if (!_quickBcfMode)
      {
        TryCopyToClipboard(includeBcf: false, includeImage: true);
        return;
      }
      SaveFlyout.IsOpen = false;
      CopyFlyout.IsOpen = true;
    }

    private void CopyImage_Click(object sender, RoutedEventArgs e)
    {
      CopyFlyout.IsOpen = false;
      TryCopyToClipboard(includeBcf: false, includeImage: true);
    }

    private void CopyFile_Click(object sender, RoutedEventArgs e)
    {
      CopyFlyout.IsOpen = false;
      TryCopyToClipboard(includeBcf: true, includeImage: false);
    }

    private void CopyFileWithImage_Click(object sender, RoutedEventArgs e)
    {
      CopyFlyout.IsOpen = false;
      TryCopyToClipboard(includeBcf: true, includeImage: true);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
      TryApplySaveShortcut();
    }

    private void SaveMenu_Click(object sender, RoutedEventArgs e)
    {
      if (!_quickBcfMode)
      {
        Finish(AnnotateSaveDestination.ConfirmedImageOnly);
        return;
      }
      bool showCurrent = _canAppendCurrent != null && _canAppendCurrent();
      SaveCurrentBtn.Visibility = showCurrent ? Visibility.Visible : Visibility.Collapsed;
      CopyFlyout.IsOpen = false;
      SaveFlyout.IsOpen = true;
    }

    private void SaveCurrent_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      Finish(AnnotateSaveDestination.CurrentList);
    }

    private void SaveNew_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      Finish(AnnotateSaveDestination.NewList);
    }

    private void SaveFile_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      Finish(AnnotateSaveDestination.SaveFile);
    }

    private void SaveFileWithImage_Click(object sender, RoutedEventArgs e)
    {
      SaveFlyout.IsOpen = false;
      Finish(AnnotateSaveDestination.SaveFileWithImage);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CancelAndClose();

    private void Finish(AnnotateSaveDestination dest)
    {
      CommitTextEdit();
      PersistToolSettings();
      try
      {
        SuggestedName = QuickBcfIssueBuilder.MakeSuggestedName(_doc?.TryGetPrimaryText());
        ResultImage = _doc?.Flatten();
        Destination = dest;
      }
      catch
      {
        Destination = AnnotateSaveDestination.Cancelled;
        ResultImage = null;
        SuggestedName = null;
        throw;
      }
      RequestClose?.Invoke();
    }

    private void CancelAndClose()
    {
      PersistToolSettings();
      Destination = AnnotateSaveDestination.Cancelled;
      ResultImage = null;
      SuggestedName = null;
      RequestClose?.Invoke();
    }

    /// <summary>
    /// Ctrl+S / Save: Quick BCF uses the configured default export format;
    /// annotate-only confirms the image.
    /// </summary>
    public bool TryApplySaveShortcut()
    {
      if (_phase != Phase.Annotating)
        return false;

      SaveFlyout.IsOpen = false;
      CopyFlyout.IsOpen = false;
      if (_quickBcfMode)
      {
        Finish(BcfExportFormatSettings.SaveWithImageByDefault()
          ? AnnotateSaveDestination.SaveFileWithImage
          : AnnotateSaveDestination.SaveFile);
      }
      else
        Finish(AnnotateSaveDestination.ConfirmedImageOnly);
      return true;
    }

    /// <summary>
    /// Ctrl+C / Copy: Quick BCF uses the configured default export format;
    /// annotate-only copies the image. Skipped while a text field has focus.
    /// </summary>
    public bool TryApplyCopyShortcut()
    {
      if (_phase != Phase.Annotating || _editing != null || IsTextInputFocused())
        return false;

      SaveFlyout.IsOpen = false;
      CopyFlyout.IsOpen = false;
      if (_quickBcfMode)
      {
        bool withImage = BcfExportFormatSettings.SaveWithImageByDefault();
        return TryCopyToClipboard(includeBcf: true, includeImage: withImage);
      }
      return TryCopyToClipboard(includeBcf: false, includeImage: true);
    }

    private static bool IsTextInputFocused()
    {
      DependencyObject focused = Keyboard.FocusedElement as DependencyObject;
      while (focused != null)
      {
        if (focused is System.Windows.Controls.TextBox || focused is System.Windows.Controls.ComboBox)
          return true;
        focused = VisualTreeHelper.GetParent(focused);
      }
      return false;
    }

    private bool TryCopyToClipboard(bool includeBcf, bool includeImage)
    {
      if (_phase != Phase.Annotating || _doc == null)
        return false;

      CommitTextEdit();
      try
      {
        string suggested = QuickBcfIssueBuilder.MakeSuggestedName(_doc.TryGetPrimaryText());
        BitmapSource image = _doc.Flatten();
        return QuickBcfClipboard.TryCopy(image, _visInfo, suggested, includeBcf, includeImage);
      }
      catch
      {
        return false;
      }
    }

    private void Root_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key == Key.Escape)
      {
        if (_editing != null)
        {
          CancelTextEdit();
          e.Handled = true;
          return;
        }
        CancelAndClose();
        e.Handled = true;
      }
      else if (e.Key == Key.S
        && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
        && (Keyboard.Modifiers & ModifierKeys.Alt) == 0
        && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
      {
        if (TryApplySaveShortcut())
          e.Handled = true;
      }
      else if (e.Key == Key.C
        && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
        && (Keyboard.Modifiers & ModifierKeys.Alt) == 0
        && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
      {
        if (TryApplyCopyShortcut())
          e.Handled = true;
      }
      else if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
      {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
          _doc?.Redo();
        else
          _doc?.Undo();
        UpdateUndoRedoEnabled();
        e.Handled = true;
      }
      else if (e.Key == Key.Y && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
      {
        _doc?.Redo();
        UpdateUndoRedoEnabled();
        e.Handled = true;
      }
    }

    private void OnRequestEditExistingText(TextAnnotation text)
    {
      if (text == null || _doc == null)
        return;
      SelectTool(AnnotateToolKind.Text);
      BeginTextEdit(text, isNew: false);
    }

    /// <summary>
    /// Inline text edit on the capture (Sitch BeginTextEdit) — no modal prompt.
    /// Source flow: https://github.com/phalladar/Sitch/blob/main/windows/Sitch/Editor/EditorWindow.xaml.cs
    /// </summary>
    private void BeginTextEditAt(Point docPt)
    {
      if (_doc == null)
        return;

      TextAnnotation existing = null;
      for (int i = _doc.Annotations.Count - 1; i >= 0; i--)
      {
        if (_doc.Annotations[i] is TextAnnotation t && t.HitTest(docPt))
        {
          existing = t;
          break;
        }
      }

      if (existing != null)
      {
        BeginTextEdit(existing, isNew: false);
        return;
      }

      var created = new TextAnnotation
      {
        Origin = docPt,
        Text = string.Empty,
        FontSize = _doc.FontSize,
        Stroke = _doc.Stroke
      };
      BeginTextEdit(created, isNew: true);
    }

    private void BeginTextEdit(TextAnnotation t, bool isNew)
    {
      CommitTextEdit();
      _editing = t;
      _editingIsNew = isNew;
      _editingOriginalText = t.Text ?? string.Empty;
      CanvasHost.EditingText = t;
      if (!isNew)
        _doc?.SetPreviewExclude(t);

      FontSizeCombo.Text = t.FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
      if (_doc != null)
        _doc.FontSize = t.FontSize;

      double scale = CanvasHost.ViewScale;
      if (scale <= 0) scale = 1;
      Point view = CanvasHost.DocToView(t.Origin);
      Canvas.SetLeft(EditBox, view.X);
      Canvas.SetTop(EditBox, view.Y);
      EditBox.FontFamily = new FontFamily("Segoe UI");
      EditBox.FontSize = t.FontSize * scale;
      EditBox.FontWeight = FontWeights.Bold;
      EditBox.Foreground = new SolidColorBrush(t.Stroke);
      EditBox.Text = t.Text ?? string.Empty;
      EditBox.Visibility = Visibility.Visible;
      TextEditLayer.IsHitTestVisible = true;
      CanvasHost.InvalidateVisual();
      Dispatcher.BeginInvoke(new Action(() =>
      {
        EditBox.Focus();
        EditBox.SelectAll();
      }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void CommitTextEdit()
    {
      if (_editing == null)
        return;
      TextAnnotation t = _editing;
      string text = (EditBox.Text ?? string.Empty).TrimEnd('\r', '\n');
      _editing = null;
      HideEditBox();

      if (_editingIsNew)
      {
        if (!string.IsNullOrWhiteSpace(text))
        {
          t.Text = text.Trim();
          t.FontSize = _doc?.FontSize ?? t.FontSize;
          t.Stroke = _doc?.Stroke ?? t.Stroke;
          _doc?.CommitDraft(t);
        }
      }
      else if (_doc != null)
      {
        if (string.IsNullOrWhiteSpace(text))
          _doc.Remove(t);
        else if (text != t.Text)
          _doc.ReplaceText(t, text.Trim());
      }

      CanvasHost.InvalidateVisual();
      UpdateUndoRedoEnabled();
    }

    private void CancelTextEdit()
    {
      if (_editing == null)
        return;
      if (!_editingIsNew)
        _editing.Text = _editingOriginalText ?? string.Empty;
      _editing = null;
      _editingOriginalText = null;
      HideEditBox();
      CanvasHost.InvalidateVisual();
    }

    private void HideEditBox()
    {
      CanvasHost.EditingText = null;
      _doc?.SetPreviewExclude(null);
      EditBox.Visibility = Visibility.Collapsed;
      TextEditLayer.IsHitTestVisible = false;
      EditBox.Text = string.Empty;
    }

    private void EditBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
      if (IsWithinTextControls(e.NewFocus as DependencyObject))
        return;
      CommitTextEdit();
    }

    private void EditBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
      {
        CommitTextEdit();
        e.Handled = true;
      }
      else if (e.Key == Key.Escape)
      {
        CancelTextEdit();
        e.Handled = true;
      }
    }

    private bool IsWithinTextControls(DependencyObject d)
    {
      while (d != null)
      {
        if (ReferenceEquals(d, FontSizeCombo) || ReferenceEquals(d, EditBox) || ReferenceEquals(d, TextPanel))
          return true;
        d = VisualTreeHelper.GetParent(d);
      }
      return false;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
      base.OnRenderSizeChanged(sizeInfo);
      InvalidateMonitorCache();
      if (_phase == Phase.Annotating)
      {
        UpdateDim(_selDip);
        PositionCropHandles();
        PositionHudNearSelection();
      }
      else
        UpdateDim(Rect.Empty);
    }
  }
}
