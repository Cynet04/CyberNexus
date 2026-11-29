namespace CyberNexus.Shared;

public static class Commands
{
    public const string Lock = "lock";
    public const string Unlock = "unlock";
    public const string Restart = "restart";
    public const string Shutdown = "shutdown";
    public const string InternetOff = "internet-off";
    public const string InternetOn = "internet-on";
    public const string ApplyRules = "apply-rules";
    public const string Install = "install";
    public const string Update = "update";

    public static readonly string[] AdminTriggerable =
        [Lock, Unlock, Restart, Shutdown, InternetOff, InternetOn, Install, Update];
}

public record AgentHello(string MacAddress, string HostName, string OperatingSystem, string IpAddress, string Token);
public record RegistrationResult(bool Accepted, string Message);
public record Heartbeat(int UptimeMinutes, string[] OpenWindows);
public record RulesPayload(string[] BlockedSites, string[] BlockedApps);
public record CommandRequest(string Name, string? Argument = null, RulesPayload? Rules = null);
public record CommandResult(string Command, bool Ok, string Message);

public static class MacAddress
{
    public static bool TryNormalize(string? input, out string mac)
    {
        mac = "";
        if (string.IsNullOrWhiteSpace(input)) return false;
        var hex = new string(input.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length != 12 || hex.All(c => c == '0')) return false;
        mac = string.Join(':', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
        return true;
    }

    public static string Normalize(string input) =>
        TryNormalize(input, out var mac) ? mac : throw new FormatException($"'{input}' is not a valid MAC address.");
}
