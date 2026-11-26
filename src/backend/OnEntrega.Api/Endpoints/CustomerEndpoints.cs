using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Contracts.V1;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Customers;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Endpoints;

public static class CustomerEndpoints
{
    public static void MapCustomerEndpoints(this RouteGroupBuilder tenant)
    {
        tenant.MapGet("/customers", List).AddEndpointFilter(new PermissionFilter(Permissions.CustomersRead));
        tenant.MapGet("/customers/{customerId:guid}", Get).AddEndpointFilter(new PermissionFilter(Permissions.CustomersRead));
        tenant.MapPost("/customers", Create).AddEndpointFilter(new PermissionFilter(Permissions.CustomersManage));
        tenant.MapPut("/customers/{customerId:guid}", Update).AddEndpointFilter(new PermissionFilter(Permissions.CustomersManage));
    }

    private static async Task<IResult> List(AppDbContext db, string? search, bool? isActive, string? phoneNumber,
        Guid? excludeId, int? page, int? pageSize, CancellationToken ct)
    {
        var number = page ?? 1; var size = pageSize ?? 20;
        if (number < 1 || size is < 1 or > 100 || number > int.MaxValue / size)
            return Results.Problem(statusCode: 400, title: "Informe uma página válida e até 100 clientes por página.");
        var query = db.Customers.AsNoTracking();
        if (isActive.HasValue) query = query.Where(c => c.IsActive == isActive.Value);
        if (excludeId.HasValue) query = query.Where(c => c.Id != excludeId);
        if (!string.IsNullOrWhiteSpace(phoneNumber))
        {
            var phone = NormalizePhone(phoneNumber);
            if (!ValidPhone(phone)) return InvalidPhone();
            query = query.Where(c => c.PhoneNumber == phone);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            var digits = Regex.Replace(term, "[^0-9]", "");
            query = query.Where(c => c.Name.Contains(term) || (digits.Length > 0 && c.PhoneNumber.Contains(digits)));
        }
        var total = await query.CountAsync(ct);
        var customers = await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Skip((number - 1) * size).Take(size).ToArrayAsync(ct);
        var ids = customers.Select(c => c.Id).ToArray();
        var addresses = await db.CustomerAddresses.AsNoTracking().Where(a => ids.Contains(a.CustomerId) && a.IsActive && a.IsPrimary).ToArrayAsync(ct);
        return Results.Ok(new CustomerPage(customers.Select(c => new CustomerSummary(c.Id, c.Name, c.PhoneNumber, c.IsActive, c.AllowPayLater,
            addresses.FirstOrDefault(a => a.CustomerId == c.Id) is { } a ? $"{a.Street}, {a.Number} — {a.Neighborhood}, {a.City}/{a.State}" : "", c.AllowContainerReturnLater)).ToArray(), total, number, size));
    }

    private static async Task<IResult> Get(Guid customerId, AppDbContext db, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct);
        return customer is null ? Results.NotFound() : Results.Ok(await Response(db, customer, ct));
    }

    private static async Task<IResult> Create(CreateCustomerRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Name = RegistrationText.Upper(request.Name), PhoneNumber = NormalizePhone(request.PhoneNumber),
            Notes = Text(request.Notes), Addresses = Normalize(request.Addresses) };
        if (Validate(request, request.PhoneNumber, request.Addresses) is { } error) return error;
        if (request.Addresses.Any(a => a.Id.HasValue)) return InvalidAddresses();
        if (request.AllowPayLater && !MayChangeCredit(ctx)) return Results.Forbid();
        if (request.AllowContainerReturnLater && !MayChangeContainers(ctx)) return Results.Forbid();
        var customer = new Customer { TenantId = ctx.TenantId!.Value, Name = request.Name, PhoneNumber = request.PhoneNumber, Notes = request.Notes, AllowPayLater = request.AllowPayLater, AllowContainerReturnLater = request.AllowContainerReturnLater };
        db.Customers.Add(customer);
        foreach (var address in request.Addresses) db.CustomerAddresses.Add(NewAddress(customer, address));
        Audit(db, ctx, customer, "customer.created");
        if (customer.AllowPayLater) Audit(db, ctx, customer, "customer.credit_policy.updated");
        if (customer.AllowContainerReturnLater) Audit(db, ctx, customer, "customer.container_policy.updated");
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/tenants/{customer.TenantId}/customers/{customer.Id}", await Response(db, customer, ct));
    }

    private static async Task<IResult> Update(Guid customerId, UpdateCustomerRequest request, AppDbContext db, TenantContext ctx, CancellationToken ct)
    {
        request = request with { Name = RegistrationText.Upper(request.Name), PhoneNumber = NormalizePhone(request.PhoneNumber),
            Notes = Text(request.Notes), Addresses = Normalize(request.Addresses) };
        if (Validate(request, request.PhoneNumber, request.Addresses) is { } error) return error;
        // Serialize address changes for this customer before releasing the unique primary-address slot.
        var customer = await db.Customers.FromSqlInterpolated($"SELECT * FROM customers WHERE tenant_id = {ctx.TenantId!.Value} AND id = {customerId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (customer is null) return Results.NotFound();
        if (customer.Version != request.ExpectedVersion) return Conflict();
        var creditChanged = request.AllowPayLater.HasValue && customer.AllowPayLater != request.AllowPayLater;
        if (creditChanged && !MayChangeCredit(ctx)) return Results.Forbid();
        var containersChanged = request.AllowContainerReturnLater.HasValue && customer.AllowContainerReturnLater != request.AllowContainerReturnLater;
        if (containersChanged && !MayChangeContainers(ctx)) return Results.Forbid();
        var addresses = await db.CustomerAddresses.Where(a => a.CustomerId == customerId && a.IsActive).ToArrayAsync(ct);
        if (request.Addresses.Any(a => a.Id.HasValue && !addresses.Any(old => old.Id == a.Id))) return InvalidAddresses();
        // The enclosing tenant transaction keeps this intermediate state invisible and rolls it back on failure.
        foreach (var old in addresses) old.IsPrimary = false;
        await db.SaveChangesAsync(ct);
        foreach (var old in addresses.Where(old => !request.Addresses.Any(a => a.Id == old.Id))) { old.IsActive = false; old.IsPrimary = false; }
        foreach (var address in request.Addresses)
        {
            if (address.Id is { } addressId) Apply(addresses.Single(a => a.Id == addressId), address);
            else db.CustomerAddresses.Add(NewAddress(customer, address));
        }
        customer.Name = request.Name; customer.PhoneNumber = request.PhoneNumber; customer.Notes = request.Notes;
        customer.IsActive = request.IsActive; customer.Version++;
        if (creditChanged)
        {
            customer.AllowPayLater = request.AllowPayLater!.Value; customer.CreditPolicyVersion++;
            Audit(db, ctx, customer, "customer.credit_policy.updated");
        }
        if (containersChanged)
        {
            customer.AllowContainerReturnLater = request.AllowContainerReturnLater!.Value; customer.ContainerPolicyVersion++;
            Audit(db, ctx, customer, "customer.container_policy.updated");
        }
        Audit(db, ctx, customer, "customer.updated");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return Results.Ok(await Response(db, customer, ct));
    }

    private static bool MayChangeCredit(TenantContext ctx) => ctx.AllUnits && ctx.HasPermission(Permissions.CustomerCreditManage);
    private static bool MayChangeContainers(TenantContext ctx) => ctx.AllUnits && ctx.HasPermission(Permissions.CustomerContainerPolicyManage);
    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : RegistrationText.Upper(value);
    private static string NormalizePhone(string? value) => Regex.IsMatch(value ?? "", @"^[0-9 ()+\-]+$") ? Regex.Replace(value!, "[^0-9]", "") : "";
    private static bool ValidPhone(string phone) => Regex.IsMatch(phone, "^[1-9][0-9]([0-9]{8}|9[0-9]{8})$");
    private static CustomerAddressRequest[] Normalize(CustomerAddressRequest[]? addresses) => addresses?.Select(a => a is null ? null! :
        a with { Label = RegistrationText.Upper(a.Label), AddressDetails = RegistrationText.Upper(a.AddressDetails), Complement = Text(a.Complement), Reference = Text(a.Reference) }).ToArray() ?? [];
    private static IResult? Validate(object request, string phone, CustomerAddressRequest[] addresses)
    {
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), errors, true);
        foreach (var address in addresses)
        {
            if (address is null) { errors.Add(new ValidationResult("Endereço inválido.", ["Addresses"])); continue; }
            Validator.TryValidateObject(address, new ValidationContext(address), errors, true);
            if (address.AddressDetails is { } details) Validator.TryValidateObject(details, new ValidationContext(details), errors, true);
        }
        if (errors.Count > 0) return Results.ValidationProblem(errors.SelectMany(e => e.MemberNames.Select(name => (name, e.ErrorMessage)))
            .GroupBy(e => e.name).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage ?? "Valor inválido.").ToArray()));
        if (!ValidPhone(phone)) return InvalidPhone();
        if (addresses.Count(a => a.IsPrimary) != 1 || addresses.Where(a => a.Id.HasValue).Select(a => a.Id).Distinct().Count() != addresses.Count(a => a.Id.HasValue)) return InvalidAddresses();
        return null;
    }
    private static IResult InvalidPhone() => Results.Problem(statusCode: 400, title: "Informe um telefone com DDD e 8 ou 9 dígitos.");
    private static IResult InvalidAddresses() => Results.Problem(statusCode: 400, title: "Confira os endereços do cliente e selecione exatamente um endereço principal.");
    private static IResult Conflict() => Results.Conflict(new { code = "customer_version_conflict" });
    private static void Audit(AppDbContext db, TenantContext ctx, Customer customer, string action) => db.AuditEvents.Add(new AuditEvent { TenantId = customer.TenantId, ActorUserId = ctx.UserId!.Value, EntityId = customer.Id, Action = action });
    private static CustomerAddress NewAddress(Customer c, CustomerAddressRequest request)
    {
        var address = new CustomerAddress { TenantId = c.TenantId, CustomerId = c.Id, Label = "", PostalCode = "", Street = "", Number = "", Neighborhood = "", City = "", State = "" };
        Apply(address, request); return address;
    }
    private static void Apply(CustomerAddress address, CustomerAddressRequest request)
    {
        var details = request.AddressDetails!;
        address.Label = request.Label; address.PostalCode = details.PostalCode; address.Street = details.Street;
        address.Number = details.Number; address.Neighborhood = details.Neighborhood; address.City = details.City; address.State = details.State;
        address.Complement = request.Complement; address.Reference = request.Reference; address.IsPrimary = request.IsPrimary;
    }
    private static async Task<CustomerResponse> Response(AppDbContext db, Customer customer, CancellationToken ct)
    {
        var addresses = await db.CustomerAddresses.AsNoTracking().Where(a => a.CustomerId == customer.Id && a.IsActive).OrderByDescending(a => a.IsPrimary).ThenBy(a => a.Label).ThenBy(a => a.Id).ToArrayAsync(ct);
        return new(customer.Id, customer.Name, customer.PhoneNumber, customer.Notes, customer.AllowPayLater, customer.CreditPolicyVersion, customer.IsActive, customer.Version,
            addresses.Select(a => new CustomerAddressResponse(a.Id, a.Label, new AddressDetails(a.PostalCode, a.Street, a.Number, a.Neighborhood, a.City, a.State), a.IsPrimary, a.Complement, a.Reference)).ToArray(), customer.AllowContainerReturnLater, customer.ContainerPolicyVersion);
    }
}
