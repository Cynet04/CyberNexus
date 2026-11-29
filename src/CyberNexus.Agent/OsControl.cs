using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using CyberNexus.Shared;

namespace CyberNexus.Agent;

public static class Shell
{
    public static async Task<(int Code, string Output)> RunAsync(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        try
        {
            using var process = Process.Start(info)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, ((await stdout) + (await stderr)).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}

public sealed partial class OsControl(ILogger<OsControl> log)
{
    private const string HostsBegin = "# CyberNexus begin";
    private const string HostsEnd = "# CyberNexus end";
    private const string WindowsRule = "CyberNexus-Block";
    private const string LinuxChain = "CYBERNEXUS";

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+-]{0,99}$")]
    private static partial Regex PackageId();

    [GeneratedRegex(@"^[a-z0-9.-]+$")]
    private static partial Regex SafeDomain();

    public async Task<bool> TryLockAsync()
    {
        var (code, output) = OperatingSystem.IsWindows() ? await Shell.RunAsync("rundll32.exe", "user32.dll,LockWorkStation")
            : OperatingSystem.IsMacOS() ? await Shell.RunAsync("pmset", "displaysleepnow")
            : await Shell.RunAsync("loginctl", "lock-sessions");
        if (code != 0) log.LogWarning("Lock failed: {Output}", output);
        return code == 0;
    }

    public async Task<CommandResult> PowerAsync(string command)
    {
        var restart = command == Commands.Restart;
        var (code, output) = OperatingSystem.IsWindows()
            ? await Shell.RunAsync("shutdown", restart ? "/r" : "/s", "/t", "5", "/c", "CyberNexus")
            : await Shell.RunAsync("shutdown", restart ? "-r" : "-h", "now");
        return new CommandResult(command, code == 0, code == 0 ? (restart ? "Restarting." : "Shutting down.") : output);
    }

    public async Task<CommandResult> SetInternetAsync(bool allowed, IPAddress? adminIp)
    {
        var command = allowed ? Commands.InternetOn : Commands.InternetOff;
        if (OperatingSystem.IsMacOS()) return new CommandResult(command, false, "Internet control is not supported on macOS.");
        if (!allowed && adminIp is null) return new CommandResult(command, false, "Could not resolve the admin server address.");

        return OperatingSystem.IsWindows()
            ? await SetWindowsInternetAsync(command, allowed, adminIp)
            : await SetLinuxInternetAsync(command, allowed, adminIp);
    }

    private static async Task<CommandResult> SetWindowsInternetAsync(string command, bool allowed, IPAddress? adminIp)
    {
        await Shell.RunAsync("netsh", "advfirewall", "firewall", "delete", "rule", $"name={WindowsRule}");
        if (allowed) return new CommandResult(command, true, "Internet allowed.");

        var (code, output) = await Shell.RunAsync("netsh", "advfirewall", "firewall", "add", "rule",
            $"name={WindowsRule}", "dir=out", "action=block", $"remoteip={AllExcept(adminIp!)}", "enable=yes");
        return new CommandResult(command, code == 0, code == 0 ? "Internet blocked." : output);
    }

    private static async Task<CommandResult> SetLinuxInternetAsync(string command, bool allowed, IPAddress? adminIp)
    {
        await Shell.RunAsync("iptables", "-N", LinuxChain);
        if (allowed)
        {
            while ((await Shell.RunAsync("iptables", "-D", "OUTPUT", "-j", LinuxChain)).Code == 0) { }
            await Shell.RunAsync("iptables", "-F", LinuxChain);
            return new CommandResult(command, true, "Internet allowed.");
        }

        string[][] rules =
        [
            ["-F", LinuxChain],
            ["-A", LinuxChain, "-o", "lo", "-j", "ACCEPT"],
            ["-A", LinuxChain, "-d", adminIp!.ToString(), "-j", "ACCEPT"],
            ["-A", LinuxChain, "-p", "udp", "--dport", "67", "-j", "ACCEPT"],
            ["-A", LinuxChain, "-j", "DROP"]
        ];
        foreach (var rule in rules)
        {
            var (code, output) = await Shell.RunAsync("iptables", rule);
            if (code != 0) return new CommandResult(command, false, output);
        }
        if ((await Shell.RunAsync("iptables", "-C", "OUTPUT", "-j", LinuxChain)).Code != 0)
            await Shell.RunAsync("iptables", "-I", "OUTPUT", "1", "-j", LinuxChain);
        return new CommandResult(command, true, "Internet blocked.");
    }

    private static string AllExcept(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        var value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
        static string Format(uint n) => new IPAddress(new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }).ToString();

        var ranges = new List<string>();
        if (value > 0) ranges.Add($"0.0.0.0-{Format(value - 1)}");
        if (value < uint.MaxValue) ranges.Add($"{Format(value + 1)}-255.255.255.255");
        return string.Join(',', ranges);
    }

    public async Task<CommandResult> ApplyHostsAsync(string[] sites)
    {
        var path = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts")
            : "/etc/hosts";
        try
        {
            var lines = (await File.ReadAllLinesAsync(path)).ToList();
            var begin = lines.IndexOf(HostsBegin);
            var end = lines.IndexOf(HostsEnd);
            if (begin >= 0 && end > begin) lines.RemoveRange(begin, end - begin + 1);

            var safeSites = sites.Where(s => SafeDomain().IsMatch(s)).ToArray();
            if (safeSites.Length > 0)
            {
                lines.Add(HostsBegin);
                foreach (var site in safeSites)
                    lines.AddRange([$"127.0.0.1 {site}", $"127.0.0.1 www.{site}", $"::1 {site}", $"::1 www.{site}"]);
                lines.Add(HostsEnd);
            }
            await File.WriteAllLinesAsync(path, lines);

            if (OperatingSystem.IsWindows()) await Shell.RunAsync("ipconfig", "/flushdns");
            else if (!OperatingSystem.IsMacOS()) await Shell.RunAsync("resolvectl", "flush-caches");
            return new CommandResult(Commands.ApplyRules, true, $"{safeSites.Length} sites blocked.");
        }
        catch (Exception ex)
        {
            return new CommandResult(Commands.ApplyRules, false, $"Could not edit the hosts file (run the agent as administrator or root): {ex.Message}");
        }
    }

    public void KillBlockedApps(string[] names)
    {
        foreach (var name in names)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try { process.Kill(entireProcessTree: true); log.LogInformation("Closed blocked app {App}", name); }
                catch (Exception ex) { log.LogWarning("Could not close {App}: {Reason}", name, ex.Message); }
                finally { process.Dispose(); }
            }
        }
    }

    public async Task<CommandResult> PackageAsync(string command, string? package)
    {
        if (package is null || !PackageId().IsMatch(package)) return new CommandResult(command, false, "Invalid package ID.");
        var install = command == Commands.Install;

        string? tool = null;
        string[] toolArgs = [];
        if (OperatingSystem.IsWindows())
        {
            tool = "winget";
            toolArgs = new[] { install ? "install" : "upgrade", "--id", package, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements" };
        }
        else if (OperatingSystem.IsLinux() && File.Exists("/usr/bin/apt-get"))
        {
            Environment.SetEnvironmentVariable("DEBIAN_FRONTEND", "noninteractive");
            tool = "apt-get";
            toolArgs = install ? new[] { "install", "-y", package } : new[] { "install", "-y", "--only-upgrade", package };
        }
        else if (OperatingSystem.IsLinux() && File.Exists("/usr/bin/dnf"))
        {
            tool = "dnf";
            toolArgs = new[] { "-y", install ? "install" : "upgrade", package };
        }

        if (tool is null) return new CommandResult(command, false, "No supported package manager on this OS.");
        var (code, output) = await Shell.RunAsync(tool, toolArgs);
        var tail = output.Length > 240 ? output[^240..] : output;
        return new CommandResult(command, code == 0, code == 0 ? $"{package} {(install ? "installed" : "updated")}." : tail);
    }
}
