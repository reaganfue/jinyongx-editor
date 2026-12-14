using System.Windows;

namespace JinYongX;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--selftest", ..])
        {
            try
            {
                Console.WriteLine(ItemAudit.SelfTest());
                Shutdown(0);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                Shutdown(1);
            }
            return;
        }
        var window = new MainWindow(e.Args is ["--mod", var folder] ? folder : e.Args.FirstOrDefault());
        window.Show();
        if (e.Args is ["--mod", _] && window.WorkshopButton.IsEnabled)
            window.WorkshopButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    }
}
