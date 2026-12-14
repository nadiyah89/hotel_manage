namespace Dotnetdashboard.Application.Tenancy;

public sealed record TenantPropertyContext(
    int TenantId,
    int PropertyId,
    string TenantName,
    string PropertyName,
    bool IsPlatformAdmin,
    IReadOnlyList<int> PermittedPropertyIds);

public interface ITenantContext
{
    Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default);
    Task<bool> CanAccessPropertyAsync(int propertyId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessTenantAsync(int tenantId, CancellationToken cancellationToken = default);
    Task SelectPropertyAsync(int propertyId, CancellationToken cancellationToken = default);
}
