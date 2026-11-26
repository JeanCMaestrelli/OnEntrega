namespace OnEntrega.Application.Access;

// One instance per request; it can never be switched to a second company.
public sealed class TenantContext
{
    public Guid? TenantId { get; private set; }
    public Guid? UserId { get; private set; }
    public Guid? MembershipId { get; private set; }
    public bool AllUnits { get; private set; }
    public IReadOnlySet<Guid> UnitIds { get; private set; } = new HashSet<Guid>();
    public IReadOnlySet<string> Permissions { get; private set; } = new HashSet<string>();

    public void SetTenant(Guid tenantId, Guid userId)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty || TenantId.HasValue)
            throw new InvalidOperationException("Contexto de empresa inválido ou já definido.");
        TenantId = tenantId;
        UserId = userId;
    }

    public void SetMembership(Guid membershipId, bool allUnits,
        IEnumerable<Guid> units, IEnumerable<string> permissions)
    {
        if (!TenantId.HasValue || MembershipId.HasValue)
            throw new InvalidOperationException("Contexto de vínculo inválido.");
        MembershipId = membershipId;
        AllUnits = allUnits;
        UnitIds = units.ToHashSet();
        Permissions = permissions.ToHashSet(StringComparer.Ordinal);
    }

    public bool CanAccessUnit(Guid unitId) => AllUnits || UnitIds.Contains(unitId);
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}
