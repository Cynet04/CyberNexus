namespace CyberNexus.Server.Data;

public class Computer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string MacAddress { get; set; } = "";
    public string? HostName { get; set; }
    public string? LastIp { get; set; }
    public string? OperatingSystem { get; set; }
    public bool IsLocked { get; set; } = true;
    public bool InternetAllowed { get; set; } = true;
    public DateTime? LastSeenAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<Session> Sessions { get; set; } = [];
}

public class Customer
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<Session> Sessions { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
}

public class Session
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public Computer Computer { get; set; } = null!;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public int RatePerHour { get; set; }
    public int? BilledMinutes { get; set; }
    public int? Amount { get; set; }
    public Payment? Payment { get; set; }
}

public class Payment
{
    public int Id { get; set; }
    public int SessionId { get; set; }
    public Session Session { get; set; } = null!;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int Amount { get; set; }
    public string Method { get; set; } = "Cash";
    public string? Reference { get; set; }
    public DateTime PaidAt { get; set; } = DateTime.UtcNow;
}

public class Admin
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class BlockRule
{
    public int Id { get; set; }
    public string Kind { get; set; } = RuleKinds.Site;
    public string Value { get; set; } = "";
}

public static class RuleKinds
{
    public const string Site = "site";
    public const string App = "app";
}
