using System.Reflection;

namespace ChunapTool.Core;

/// <summary>初回版の3成分と訂正版の4成分を、ビルド時の表記どおりに返す。</summary>
public static class ProductVersion
{
    public static string FromAssembly(Assembly assembly) => Format(assembly.GetName().Version!,
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    internal static string Format(Version version, string? informational)
    {
        var declared = informational?.Split('+')[0];
        if (declared is not null && declared.Split('.').Length is 3 or 4
            && Version.TryParse(declared, out var parsed)
            && parsed.Major == version.Major && parsed.Minor == version.Minor && parsed.Build == version.Build
            && Math.Max(0, parsed.Revision) == Math.Max(0, version.Revision))
            return declared;
        return version.ToString(version.Revision > 0 ? 4 : 3);
    }
}
