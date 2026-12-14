using System.Security.Claims;

namespace Dotnetdashboard.Application.Authorization;

public enum HotelScopeKind { Platform, Organization, Property }

public sealed record HotelAuthorizationScope(HotelScopeKind Kind, int? OrganizationId = null, int? PropertyId = null)
{
    public static HotelAuthorizationScope Platform() => new(HotelScopeKind.Platform);
    public static HotelAuthorizationScope Organization(int id) => new(HotelScopeKind.Organization, id);
    public static HotelAuthorizationScope Property(int organizationId, int propertyId) => new(HotelScopeKind.Property, organizationId, propertyId);
    public bool IsValid => Kind switch
    {
        HotelScopeKind.Platform => OrganizationId is null && PropertyId is null,
        HotelScopeKind.Organization => OrganizationId is > 0 && PropertyId is null,
        HotelScopeKind.Property => OrganizationId is > 0 && PropertyId is > 0,
        _ => false
    };
}

public sealed record HotelOrganizationScope(int Id, bool IsActive, bool IsSetup = false, string Name = "");
public sealed record HotelPropertyScope(int OrganizationId, int Id, bool IsActive, bool IsSetup = false, string Name = "");
public sealed record HotelScopedGrant(HotelAuthorizationScope Scope, IReadOnlyList<string> Roles,
    IReadOnlyList<string>? Permissions = null, bool CanConfigureProperty = true);

/// <summary>Server-owned read projection, not an EF entity or client request DTO.</summary>
public sealed record HotelAuthorizationSnapshot(string ActorId, bool IsActive,
    IReadOnlyList<HotelOrganizationScope> Organizations, IReadOnlyList<HotelPropertyScope> Properties,
    IReadOnlyList<HotelScopedGrant> Grants, int? SelectedPropertyId = null)
{
    public static HotelAuthorizationSnapshot Denied { get; } = new("", false, [], [], []);
    public bool IsConsistent => !string.IsNullOrWhiteSpace(ActorId) &&
        Organizations.All(o => o.Id > 0) && Organizations.Select(o => o.Id).Distinct().Count() == Organizations.Count &&
        Properties.All(p => p.Id > 0 && Organizations.Any(o => o.Id == p.OrganizationId)) &&
        Properties.Select(p => p.Id).Distinct().Count() == Properties.Count;
}

/// <summary>Trusted live source. Never implement production authorization with preview/mock data.</summary>
public interface IHotelAuthorizationSource
{
    Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
}

public interface IHotelPermissionEvaluator
{
    Task<bool> HasAsync(ClaimsPrincipal principal, string permission, HotelAuthorizationScope scope,
        CancellationToken cancellationToken = default);
}

/// <summary>Set only by server code after resolving an MVC/API resource. Never bind from a request body.</summary>
public sealed record HotelAuthorizationResource(HotelAuthorizationScope Scope)
{
    public static readonly object HttpContextKey = new();
}

