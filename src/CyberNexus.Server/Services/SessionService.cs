using CyberNexus.Server.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CyberNexus.Server.Services;

public sealed class BillingOptions
{
    public int RatePerHour { get; set; } = 60;
    public int MinimumMinutes { get; set; } = 5;
    public string Currency { get; set; } = "KES";
}

public sealed record StartSessionRequest(int ComputerId, int? CustomerId, string? FullName, string? Phone);
public sealed record EndSessionRequest(string Method, string? Reference);
public sealed record Bill(int Minutes, int Amount);

public sealed class SessionService(CyberNexusDb db, AgentRegistry registry, Dispatcher dispatcher, IOptions<BillingOptions> billing)
{
    private static readonly string[] PaymentMethods = ["Cash", "M-Pesa", "Card"];

    public Bill Calculate(Session session, DateTime nowUtc)
    {
        var elapsed = (int)Math.Ceiling((nowUtc - session.StartedAt).TotalMinutes);
        var minutes = Math.Max(billing.Value.MinimumMinutes, elapsed);
        var amount = (int)Math.Round(minutes * session.RatePerHour / 60m, MidpointRounding.AwayFromZero);
        return new Bill(minutes, amount);
    }

    public async Task<(Session? Session, string? Error)> StartAsync(StartSessionRequest request)
    {
        var computer = await db.Computers.FindAsync(request.ComputerId);
        if (computer is null) return (null, "Computer not found.");
        if (registry.Get(computer.MacAddress) is null) return (null, $"{computer.Name} is offline. Start its agent first.");
        if (await db.Sessions.AnyAsync(s => s.ComputerId == computer.Id && s.EndedAt == null))
            return (null, $"{computer.Name} already has an open session.");

        Customer? customer;
        if (request.CustomerId is int id)
        {
            customer = await db.Customers.FindAsync(id);
            if (customer is null) return (null, "Customer not found.");
        }
        else if (!string.IsNullOrWhiteSpace(request.FullName))
        {
            customer = new Customer { FullName = request.FullName.Trim(), Phone = request.Phone?.Trim() };
            db.Customers.Add(customer);
        }
        else return (null, "Pick an existing customer or enter a name.");

        var session = new Session
        {
            Computer = computer,
            Customer = customer,
            StartedAt = DateTime.UtcNow,
            RatePerHour = billing.Value.RatePerHour
        };
        computer.IsLocked = false;
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        await dispatcher.SyncAsync(computer);
        await dispatcher.NotifyFloorChangedAsync();
        return (session, null);
    }

    public async Task<(Session? Session, Bill? Bill)> PreviewAsync(int sessionId)
    {
        var session = await db.Sessions.Include(s => s.Customer).Include(s => s.Computer)
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.EndedAt == null);
        return session is null ? (null, null) : (session, Calculate(session, DateTime.UtcNow));
    }

    public async Task<(Bill? Bill, string? Error)> EndAsync(int sessionId, EndSessionRequest request)
    {
        if (!PaymentMethods.Contains(request.Method)) return (null, "Choose Cash, M-Pesa or Card.");
        if (request.Method != "Cash" && string.IsNullOrWhiteSpace(request.Reference))
            return (null, $"Enter the {request.Method} reference.");

        var session = await db.Sessions.Include(s => s.Computer)
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.EndedAt == null);
        if (session is null) return (null, "That session is already closed.");

        var now = DateTime.UtcNow;
        var bill = Calculate(session, now);
        session.EndedAt = now;
        session.BilledMinutes = bill.Minutes;
        session.Amount = bill.Amount;
        session.Computer.IsLocked = true;
        db.Payments.Add(new Payment
        {
            SessionId = session.Id,
            CustomerId = session.CustomerId,
            Amount = bill.Amount,
            Method = request.Method,
            Reference = request.Reference?.Trim(),
            PaidAt = now
        });
        await db.SaveChangesAsync();
        await dispatcher.SyncAsync(session.Computer);
        await dispatcher.NotifyFloorChangedAsync();
        return (bill, null);
    }
}
