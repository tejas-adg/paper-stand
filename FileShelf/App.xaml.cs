using Microsoft.UI.Xaml;

namespace FileShelf;
public partial class App : Application
{
    private MainWindow? _window;
    public App() => InitializeComponent();
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
        var arguments = Environment.GetCommandLineArgs();
        if (arguments.Length == 2)
            await _window.OpenArgumentAsync(arguments[1]);
    }
}
