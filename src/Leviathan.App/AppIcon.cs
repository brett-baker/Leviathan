namespace Leviathan.App;

/// <summary>
/// Gives a window Leviathan's icon. The exe carries it for the file and the taskbar button, but a window that is not given an icon of its
/// own shows a plain default one in the title bar, the taskbar preview and Alt+Tab, so every window asks for it here. The icon file is
/// copied next to the program (<c>Assets\Leviathan.ico</c>); a missing file or a failure leaves the default icon, nothing more.
/// </summary>
internal static class AppIcon
{
    private static readonly string IconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Leviathan.ico");

    /// <summary>Sets the icon of <paramref name="window"/>.</summary>
    public static void Apply(Microsoft.UI.Xaml.Window window)
    {
        try
        {
            if (File.Exists(IconPath))
            {
                window.AppWindow.SetIcon(IconPath);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // The window keeps the default icon.
        }
    }
}
