namespace ChunapTool;

public static class WindowTitle
{
    public static string Create(string? screen = null)
    {
        var version = Core.ProductVersion.FromAssembly(typeof(WindowTitle).Assembly);
        var title = $"ChunapTool - ver {version}";
        return string.IsNullOrWhiteSpace(screen) ? title : $"{screen} - {title}";
    }
}
