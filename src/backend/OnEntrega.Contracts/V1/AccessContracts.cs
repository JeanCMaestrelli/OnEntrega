using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record CreateUserRequest(
    [property: Required, EmailAddress, StringLength(256)] string Email,
    [property: Required, StringLength(128, MinimumLength = 12)] string Password);
public sealed record CreateCompanyUserRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(32)] string PhoneNumber,
    [property: Required, StringLength(128, MinimumLength = 12)] string Password);
public sealed record UpdateCompanyUserRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(32)] string PhoneNumber);
public sealed record CompanyLoginRequest([property: Required] string PhoneNumber, [property: Required] string Password);
public sealed record AddMemberByPhoneRequest([property: Required] string PhoneNumber, Guid RoleId, bool AllUnits, Guid[] UnitIds,
    [property: StringLength(160, MinimumLength = 2)] string? Name = null);
public sealed record CreateMemberRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(32)] string PhoneNumber,
    [property: Required, StringLength(128, MinimumLength = 12)] string Password,
    Guid RoleId, bool AllUnits, Guid[] UnitIds);
public sealed record UserResponse(Guid Id, string? Email, string? Name = null, string? PhoneNumber = null);
public sealed record PlatformUserResponse(Guid Id, string? Email, TenantSummary[] Companies, string? Name = null, string? PhoneNumber = null);
public sealed record UpdatePlatformMemberRequest(
    [property: Required, EmailAddress, StringLength(256)] string Email, bool IsActive);
public sealed record PlatformMemberResponse(Guid Id, string Email, bool IsActive);

public sealed record AddressDetails(
    [property: Required, RegularExpression(@"^[0-9]{8}$")] string PostalCode,
    [property: Required, StringLength(160, MinimumLength = 2)] string Street,
    [property: Required, StringLength(20)] string Number,
    [property: Required, StringLength(100, MinimumLength = 2)] string Neighborhood,
    [property: Required, StringLength(100, MinimumLength = 2)] string City,
    [property: Required, RegularExpression("^(AC|AL|AP|AM|BA|CE|DF|ES|GO|MA|MT|MS|MG|PA|PB|PR|PE|PI|RJ|RN|RS|RO|RR|SC|SP|SE|TO)$")] string State);

public sealed record CreateTenantRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    Guid OwnerUserId,
    [property: Required, StringLength(160, MinimumLength = 2)] string UnitName,
    [property: Required, StringLength(500, MinimumLength = 3)] string UnitAddress,
    AddressDetails? UnitAddressDetails = null,
    [property: Required, StringLength(200, MinimumLength = 2)] string? LegalName = null);

public sealed record CreateUnitRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(500, MinimumLength = 3)] string Address,
    AddressDetails? AddressDetails = null, UnitLocationRequest? Location = null);

public sealed record UpdateUnitRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(500, MinimumLength = 3)] string Address,
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    AddressDetails? AddressDetails = null, UnitLocationRequest? Location = null);

public sealed record AddMemberRequest(Guid UserId, Guid RoleId, bool AllUnits, Guid[] UnitIds,
    [property: StringLength(160, MinimumLength = 2)] string? Name = null);
public sealed record UpdateMemberRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    Guid RoleId, bool AllUnits, Guid[] UnitIds, [property: Range(1, long.MaxValue)] long ExpectedVersion);
public sealed record UnitResponse(Guid Id, string Name, string Address, bool IsActive, long Version,
    AddressDetails? AddressDetails = null, UnitLocationResponse? Location = null);
public sealed record UnitLocationRequest(double Latitude, double Longitude, string Provider, AddressDetails? ConfirmedAddress);
public sealed record UnitLocationResponse(double Latitude, double Longitude, string Provider, AddressDetails ConfirmedAddress, DateTimeOffset ConfirmedAt);
public sealed record TenantResponse(Guid Id, string Name, Guid InitialUnitId, string? LegalName = null);
public sealed record RoleResponse(Guid Id, string Name, string[] Permissions);
public sealed record MemberResponse(Guid Id, Guid UserId, bool IsActive, bool AllUnits,
    string? Email = null, string[]? RoleNames = null, Guid[]? UnitIds = null, string? Name = null, string? PhoneNumber = null, long Version = 1);
public sealed record AddMemberByEmailRequest(
    [property: Required, EmailAddress] string Email, Guid RoleId, bool AllUnits, Guid[] UnitIds);
public sealed record TenantSummary(Guid Id, string Name, bool IsActive, string? LegalName = null);
public sealed record MeResponse(Guid Id, string? Email, bool IsPlatformAdmin, TenantSummary[] Tenants, string? Name = null, string? PhoneNumber = null);
public sealed record ContextResponse(Guid TenantId, Guid MembershipId, bool AllUnits,
    Guid[] UnitIds, string[] Permissions);

public sealed record PlatformTenantResponse(Guid Id, string Name, string? LegalName, bool IsActive, long Version);
public sealed record UpdateTenantRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(200, MinimumLength = 2)] string LegalName,
    bool IsActive, [property: Range(1, long.MaxValue)] long ExpectedVersion);
