using System.ComponentModel.DataAnnotations;

namespace OnEntrega.Contracts.V1;

public sealed record CustomerAddressRequest(
    Guid? Id, [property: Required, StringLength(80, MinimumLength = 2)] string Label,
    [property: Required] AddressDetails? AddressDetails, bool IsPrimary,
    [property: StringLength(160)] string? Complement = null,
    [property: StringLength(300)] string? Reference = null,
    CustomerAddressLocationRequest? Location = null);

public sealed record CustomerAddressLocationRequest(double Latitude, double Longitude, string Provider,
    [property: Required] AddressDetails? ConfirmedAddress);
public sealed record CustomerAddressLocationResponse(double Latitude, double Longitude, string Provider,
    AddressDetails ConfirmedAddress, DateTimeOffset ConfirmedAt);

public sealed record CreateCustomerRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(32)] string PhoneNumber,
    [property: Required, MinLength(1), MaxLength(10)] CustomerAddressRequest[] Addresses,
    bool AllowPayLater = false, [property: StringLength(1000)] string? Notes = null, bool AllowContainerReturnLater = false);

public sealed record UpdateCustomerRequest(
    [property: Required, StringLength(160, MinimumLength = 2)] string Name,
    [property: Required, StringLength(32)] string PhoneNumber,
    [property: Required, MinLength(1), MaxLength(10)] CustomerAddressRequest[] Addresses,
    bool IsActive, [property: Range(1, long.MaxValue)] long ExpectedVersion,
    bool? AllowPayLater = null, [property: StringLength(1000)] string? Notes = null, bool? AllowContainerReturnLater = null);

public sealed record CustomerAddressResponse(Guid Id, string Label, AddressDetails AddressDetails, bool IsPrimary, string? Complement, string? Reference,
    CustomerAddressLocationResponse? Location = null);
public sealed record CustomerResponse(Guid Id, string Name, string PhoneNumber, string? Notes,
    bool AllowPayLater, long CreditPolicyVersion, bool IsActive, long Version, CustomerAddressResponse[] Addresses,
    bool AllowContainerReturnLater = false, long ContainerPolicyVersion = 1);
public sealed record CustomerSummary(Guid Id, string Name, string PhoneNumber, bool IsActive, bool AllowPayLater, string Address,
    bool AllowContainerReturnLater = false, decimal? PendingPayment = null, long? PendingContainers = null);
public sealed record CustomerPage(CustomerSummary[] Items, int Total, int Page, int PageSize);
