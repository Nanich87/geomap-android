using GeoMap.App.ViewModels;

namespace GeoMap.App.Views;

public partial class StakeoutPage : ContentPage
{
    private readonly StakeoutViewModel _viewModel;
    private readonly StakeoutArrow _arrow = new();
    private readonly StakeoutArrow _bigArrow = new();

    public StakeoutPage(StakeoutViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        Arrow.Drawable = _arrow;
        BigArrow.Drawable = _bigArrow;
        _viewModel.Redraw += (_, _) =>
        {
            foreach (var a in new[] { _arrow, _bigArrow })
            {
                a.Angle = _viewModel.ArrowAngle;
                a.OnTarget = _viewModel.OnTarget;
                a.Colour = _viewModel.DistanceColor;
            }
            (_viewModel.IsFocus ? BigArrow : Arrow).Invalidate();
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        DeviceDisplay.Current.KeepScreenOn = true;
        try
        {
            if (Compass.Default.IsSupported && !Compass.Default.IsMonitoring)
            {
                Compass.Default.ReadingChanged += OnCompass;
                Compass.Default.Start(SensorSpeed.UI, applyLowPassFilter: true);
            }
        }
        catch (Exception)
        {
            // No compass: course over ground is still used while walking.
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        DeviceDisplay.Current.KeepScreenOn = false;
        try
        {
            if (Compass.Default.IsMonitoring)
            {
                Compass.Default.Stop();
                Compass.Default.ReadingChanged -= OnCompass;
            }
        }
        catch (Exception)
        {
        }
        _viewModel.SetCompass(null);
    }

    private void OnCompass(object? sender, CompassChangedEventArgs e) =>
        _viewModel.SetCompass(e.Reading.HeadingMagneticNorth);

    private void OnToleranceUnfocused(object? sender, FocusEventArgs e) =>
        _viewModel.SaveToleranceCommand.Execute(null);
}
