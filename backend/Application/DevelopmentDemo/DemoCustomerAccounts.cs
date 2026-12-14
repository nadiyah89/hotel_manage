using System.Security.Cryptography;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoCustomerProfile(string CustomerId, string DisplayName, string Email, string Phone);

public sealed partial class DemoWorkspace
{
    private sealed record DemoAccount(DemoCustomerProfile Profile, byte[] Salt, byte[] PasswordHash);
    private readonly Dictionary<string, DemoAccount> accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> accountIds = new(StringComparer.Ordinal);

    public DemoCustomerProfile RegisterCustomer(string name, string email, string phone, string password)
    {
        ValidateAccount(name, email, phone, password);
        var key = email.Trim().ToUpperInvariant();
        lock (gate)
        {
            if (accounts.ContainsKey(key)) throw new DemoFault(409, "account", "Demo email is already registered.");
            var profile = new DemoCustomerProfile("DEMO-CUSTOMER-" + Guid.NewGuid().ToString("N"), name.Trim(), email.Trim(), phone.Trim());
            var salt = RandomNumberGenerator.GetBytes(32);
            accounts.Add(key, new DemoAccount(profile, salt, Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32)));
            accountIds.Add(profile.CustomerId, key);
            return profile;
        }
    }

    public DemoCustomerProfile LoginCustomer(string email, string password)
    {
        var key = (email ?? "").Trim().ToUpperInvariant();
        lock (gate)
        {
            if (!accounts.TryGetValue(key, out var account) ||
                !CryptographicOperations.FixedTimeEquals(account.PasswordHash,
                    Rfc2898DeriveBytes.Pbkdf2(password ?? "", account.Salt, 100_000, HashAlgorithmName.SHA256, 32)))
                throw new DemoFault(401, "account", "Invalid demo email or password.");
            return account.Profile;
        }
    }

    public DemoCustomerProfile CustomerProfile(string customerId)
    {
        lock (gate)
            return accountIds.TryGetValue(customerId, out var key) ? accounts[key].Profile :
                throw new DemoFault(404, "profile", "Demo profile not found.");
    }

    public DemoCustomerProfile UpdateCustomerProfile(string customerId, string name, string email, string phone)
    {
        ValidateAccount(name, email, phone, "fictional-password");
        var key = email.Trim().ToUpperInvariant();
        lock (gate)
        {
            if (!accountIds.TryGetValue(customerId, out var oldKey)) throw new DemoFault(404, "profile", "Demo profile not found.");
            if (key != oldKey && accounts.ContainsKey(key)) throw new DemoFault(409, "account", "Demo email is already registered.");
            var old = accounts[oldKey];
            var updated = old with { Profile = old.Profile with { DisplayName = name.Trim(), Email = email.Trim(), Phone = phone.Trim() } };
            accounts.Remove(oldKey);
            accounts[key] = updated;
            accountIds[customerId] = key;
            return updated.Profile;
        }
    }

    private static void ValidateAccount(string name, string email, string phone, string password)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length is < 2 or > 100 ||
            string.IsNullOrWhiteSpace(email) || email.Length > 254 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email) ||
            !System.Text.RegularExpressions.Regex.IsMatch(phone ?? "", @"^\+?[0-9]{10,15}$") ||
            string.IsNullOrWhiteSpace(password) || password.Length is < 8 or > 128)
            throw new DemoFault(400, "account", "Use fictional name, email, phone and password of 8–128 characters.");
    }
}
