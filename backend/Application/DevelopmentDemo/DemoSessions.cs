using System.Security.Cryptography;
using System.Text;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoSession(string Token, string Customer, bool Staff, string Csrf, DateTimeOffset Expires, string Role = "");
public sealed class DemoSessions(TimeProvider clock)
{
    public const string SessionClaim = "SharannOS.DevelopmentDemo.Session";
    private readonly object gate = new();
    private readonly Dictionary<string, DemoSession> sessions = new();
    public IReadOnlyDictionary<string, string> StaffAccessCodes { get; } = new[] {
        HotelRoles.SharannOSSuperAdmin, HotelRoles.OrganizationAdmin, HotelRoles.HotelManager, HotelRoles.FrontDesk, HotelRoles.Accounts,
        HotelRoles.Housekeeping, HotelRoles.KitchenChef, HotelRoles.FnbService, HotelRoles.Maintenance, HotelRoles.Concierge
    }.ToDictionary(role => role, _ => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
    public string StaffAccessCode => StaffAccessCodes[HotelRoles.FrontDesk];
    public const string StaffProperty = "DEMO-PROPERTY-1";
    public DemoSession CreateCustomer(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100) throw new DemoFault(400, "name", "Use a fictional display name of 1–100 characters.");
        return Create(false);
    }
    public DemoSession CreateCustomerAccountSession(string customerId)
    {
        if (string.IsNullOrWhiteSpace(customerId)) throw new DemoFault(401, "account", "Demo account unavailable.");
        return Create(false, customerId: customerId);
    }
    public DemoSession LoginStaff(string code)
    {
        var role = StaffAccessCodes.SingleOrDefault(pair => CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(code ?? "")), SHA256.HashData(Encoding.UTF8.GetBytes(pair.Value)))).Key;
        if (role == null)
            throw new DemoFault(401, "staff", "Invalid demo staff access code.");
        return Create(true, role);
    }
    private DemoSession Create(bool staff, string role = "", string? customerId = null)
    {
        lock (gate)
        {
            foreach (var x in sessions.Values.Where(s => s.Expires <= clock.GetUtcNow()).ToArray()) sessions.Remove(x.Token);
            if (sessions.Count >= 1000) throw new DemoFault(429, "sessions", "Demo session capacity reached; restart the demo host.");
            var s = new DemoSession(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), customerId ?? "DEMO-CUSTOMER-" + Guid.NewGuid().ToString("N"),
                staff, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), clock.GetUtcNow().AddHours(8), role);
            sessions.Add(s.Token, s); return s;
        }
    }
    public DemoSession Require(string? token, bool staff)
    {
        lock (gate)
            return token != null && sessions.TryGetValue(token, out var s) && s.Staff == staff && s.Expires > clock.GetUtcNow()
                ? s : throw new DemoFault(401, "session", "Demo session missing or expired. Sign in again.");
    }
    public void Revoke(string token) { lock (gate) sessions.Remove(token); }
    public static void AuthorizeStaff(DemoSession session, string permission)
    {
        // Reuse the approved permission rules, with an explicit isolated FrontDesk grant.
        if (!session.Staff) throw new DemoFault(403, "staff", "Staff demo session required.");
        var scope = permission == HotelPermissions.PlatformManage ? HotelAuthorizationScope.Platform() :
            HotelPermissions.IsOrganizationPermission(permission) ? HotelAuthorizationScope.Organization(1) : HotelAuthorizationScope.Property(1, 1);
        var snapshot = new HotelAuthorizationSnapshot("DEMO-FRONT-DESK", true,
            [new(1, true)], [new(1, 1, true)], [new(scope, [session.Role])], 1);
        if (!HotelAuthorizationRules.Has(snapshot, permission, scope)) throw new DemoFault(403, "permission", "Demo Front Desk lacks this approved permission.");
    }
}
