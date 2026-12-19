namespace GeoMap.App;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        Routing.RegisterRoute("calibration", typeof(Views.CalibrationPage));
        Routing.RegisterRoute("ntrip", typeof(Views.NtripPage));
        Routing.RegisterRoute("data", typeof(Views.DataPage));
        Routing.RegisterRoute("layers", typeof(Views.LayersPage));
    }
}
