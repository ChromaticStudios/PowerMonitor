using System.Windows.Forms; // Necesitás agregar la referencia a Windows Forms en el proyecto
using PowerMonitor.ViewModels;
using System.Drawing;

namespace PowerMonitor.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly MainViewModel _vm;

    public TrayService(MainViewModel vm, string exeDir)
    {
        _vm = vm;

        _notifyIcon = new NotifyIcon
        {
            // Asegurate de tener un archivo 'icon.ico' en tu carpeta de salida
            Icon = Icon.ExtractAssociatedIcon(System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? ""),
            Visible = true,
            Text = "PowerMonitor"
        };

        // Menú contextual
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir Monitor", null, (s, e) => _vm.RequestShowWindow?.Invoke());
        menu.Items.Add("-"); // Separador
        menu.Items.Add("Salir", null, (s, e) => _vm.RequestClose?.Invoke());

        _notifyIcon.ContextMenuStrip = menu;

        // Doble click para abrir
        _notifyIcon.DoubleClick += (s, e) => _vm.RequestShowWindow?.Invoke();
    }

    public void ShowBalloon(string title, string text)
    {
        _notifyIcon.ShowBalloonTip(3000, title, text, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _notifyIcon.Dispose();
    }
}