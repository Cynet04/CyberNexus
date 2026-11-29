using System.Text.RegularExpressions;

namespace CyberNexus.Server.Services;

public static class Validation
{
    public static readonly Regex PackageId = new(@"^[A-Za-z0-9][A-Za-z0-9._+-]{0,99}$", RegexOptions.Compiled);
    public static readonly Regex Username = new(@"^[a-z0-9][a-z0-9._-]{2,31}$", RegexOptions.Compiled);
    private static readonly Regex Domain = new(@"^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,24}$", RegexOptions.Compiled);
    private static readonly Regex ProcessName = new(@"^[A-Za-z0-9][A-Za-z0-9._ -]{0,63}$", RegexOptions.Compiled);

    public static string? NormalizeSite(string? input)
    {
        var value = (input ?? "").Trim().ToLowerInvariant();
        value = Regex.Replace(value, @"^[a-z]+://", "");
        value = value.Split('/', '?', '#')[0];
        if (value.StartsWith("www.")) value = value[4..];
        return Domain.IsMatch(value) ? value : null;
    }

    public static string? NormalizeApp(string? input)
    {
        var value = (input ?? "").Trim();
        if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) value = value[..^4];
        return ProcessName.IsMatch(value) ? value : null;
    }
}
