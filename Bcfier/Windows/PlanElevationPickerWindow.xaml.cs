using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Bcfier.Data;
using Bcfier.Localization;
using Bcfier.Themes;

namespace Bcfier.Windows
{
  public partial class PlanElevationPickerWindow : Window, INotifyPropertyChanged
  {
    private readonly IReadOnlyList<PlanElevationCandidate> _allPlans;
    private double _rangeMeters = PlanElevationPickerLogic.DefaultRangeMeters;
    private PlanElevationListItem _selectedPlan;

    public PlanElevationPickerWindow(
      double targetElevationMeters,
      IReadOnlyList<PlanElevationCandidate> plans,
      bool canOpen3D)
    {
      Loc.ApplyCultureFromSettings();
      TargetElevationMeters = targetElevationMeters;
      _allPlans = plans ?? Array.Empty<PlanElevationCandidate>();
      CanOpen3D = canOpen3D;
      FilteredPlans = new ObservableCollection<PlanElevationListItem>();

      InitializeComponent();
      DataContext = this;
      RefreshList();
      if (FilteredPlans.Count > 0)
        SelectedPlan = FilteredPlans[0];
    }

    public event PropertyChangedEventHandler PropertyChanged;

    public double TargetElevationMeters { get; }

    public string TargetElevationText =>
      Loc.Format("PlanElevationPickerTarget", TargetElevationMeters.ToString("0.###"));

    public string RangeValueText =>
      Loc.Format("PlanElevationPickerRangeValue", RangeMeters.ToString("0.##"));

    public bool CanOpen3D { get; }

    public Visibility Open3DVisibility =>
      CanOpen3D ? Visibility.Visible : Visibility.Collapsed;

    public ObservableCollection<PlanElevationListItem> FilteredPlans { get; }

    public PlanElevationListItem SelectedPlan
    {
      get => _selectedPlan;
      set
      {
        if (ReferenceEquals(_selectedPlan, value))
          return;
        _selectedPlan = value;
        OnPropertyChanged();
        OnPropertyChanged(nameof(CanOpenPlan));
      }
    }

    public bool CanOpenPlan => SelectedPlan != null;

    public double RangeMeters
    {
      get => _rangeMeters;
      set
      {
        double clamped = PlanElevationPickerLogic.ClampRangeMeters(value);
        if (Math.Abs(_rangeMeters - clamped) < 1e-9)
          return;
        _rangeMeters = clamped;
        OnPropertyChanged();
        OnPropertyChanged(nameof(RangeValueText));
        RefreshList();
      }
    }

    public double MinRangeMeters => PlanElevationPickerLogic.MinRangeMeters;
    public double MaxRangeMeters => PlanElevationPickerLogic.MaxRangeMeters;

    public PlanElevationPickerResultKind ResultKind { get; private set; } =
      PlanElevationPickerResultKind.Cancel;

    public string SelectedPlanKey => SelectedPlan?.Key;

    private void RefreshList()
    {
      string keepKey = SelectedPlan?.Key;
      FilteredPlans.Clear();
      foreach (PlanElevationListItem item in PlanElevationPickerLogic.FilterAndSort(
                 _allPlans, TargetElevationMeters, RangeMeters))
        FilteredPlans.Add(item);

      SelectedPlan = keepKey != null
        ? FilteredPlans.FirstOrDefault(p => p.Key == keepKey) ?? FilteredPlans.FirstOrDefault()
        : FilteredPlans.FirstOrDefault();
    }

    private void OpenPlan_Click(object sender, RoutedEventArgs e)
    {
      if (SelectedPlan == null)
        return;
      ResultKind = PlanElevationPickerResultKind.OpenPlan;
      DialogResult = true;
      Close();
    }

    private void Open3D_Click(object sender, RoutedEventArgs e)
    {
      ResultKind = PlanElevationPickerResultKind.Open3D;
      DialogResult = true;
      Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
      ResultKind = PlanElevationPickerResultKind.Cancel;
      try { DialogResult = false; }
      catch { try { Close(); } catch { /* ignore */ } }
    }

    private void PlanList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
      if (SelectedPlan != null)
        OpenPlan_Click(sender, e);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      try
      {
        if (e.LeftButton == MouseButtonState.Pressed)
          AppWindowChrome.DragMove(this);
      }
      catch
      {
        // ignore
      }
    }

    private void HeaderClose_Click(object sender, RoutedEventArgs e) => Cancel_Click(sender, e);

    private void Window_StateChanged(object sender, EventArgs e) => ApplyChromeClip();

    private void ChromeRoot_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyChromeClip();

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
      try
      {
        AppWindowChrome.Apply(this);
        AppWindowChrome.EnsureHittableBackground(this);
        ApplyChromeClip();
      }
      catch
      {
        // chrome не критичен
      }
    }

    private void ApplyChromeClip()
    {
      try
      {
        double radius = AppWindowChrome.GetWindowClipRadius(this);
        AppWindowChrome.ClipToRoundedRect(ChromeRoot, radius);
      }
      catch
      {
        // ignore
      }
    }

    private void OnPropertyChanged([CallerMemberName] string name = null) =>
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
  }
}
