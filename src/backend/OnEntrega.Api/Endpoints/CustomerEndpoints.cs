using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Api.Tenancy;
using OnEntrega.Application.Access;
using OnEntrega.Application.Maps;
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
        tenant.MapGet("/customers/address-location/config", (IAddressGeocoder geocoder) => Results.Ok(new { geocodingAvailable = geocoder.Available }))
            .AddEndpointFilter(new PermissionFilter(Permissions.CustomersManage));
        tenant.MapPost("/customers/address-location/search", SearchLocation).AddEndpointFilter(new PermissionFilter(Permissions.CustomersManage))
            .RequireRateLimiting("geocoding");
    }

    private static async Task<IResult> SearchLocation(AddressDetails request, IAddressGeocoder geocoder, CancellationToken ct)
    {
        var address = RegistrationText.Upper(request)!;
        if (!Validator.TryValidateObject(address, new ValidationContext(address), [], true))
            return Results.Problem(statusCode: 400, title: "Preencha o endereço completo antes de buscar a localização.");
        if (!geocoder.Available) return Results.Problem(statusCode: 503, title: "Busca de endereços ainda não configurada. Marque o ponto manualmente ou salve com localização pendente.");
        try
        {
            var results = await geocoder.SearchAsync(new(address.PostalCode, address.Street, address.Number, address.City, address.State), ct);
            return Results.Ok(GeocodingMatches.ForPostalCode(results, address.PostalCode)
                .Select(x => new GeocodingCandidate(x.Latitude, x.Longitude, x.Address, x.Precision, x.PostalCode!)));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        { return Results.Problem(statusCode: 503, title: "A busca está indisponível. Marque o ponto manualmente ou salve com localização pendente."); }
    }

    private static async Task<IResult> List(AppDbContext db, string? search, bool? isActive, string? phoneNumber,
        Guid? excludeId, int? page, int? pageSize, Guid? unitId, string? obligation, TenantContext ctx, CancellationToken ct)
    {
        var number = page ?? 1; var size = pageSize ?? 20;
        if (number < 1 || size is < 1 or > 100 || number > int.MaxValue / size)
            return Results.Problem(statusCode: 400, title: "Informe uma página válida e até 100 clientes por página.");
        if (unitId.HasValue && (!ctx.CanAccessUnit(unitId.Value) || !await db.Units.AnyAsync(u => u.Id == unitId, ct))) return Results.NotFound();
        if (obligation is not (null or "all" or "payment" or "containers" or "any")) return Results.BadRequest();
        var readPayments = ctx.HasPermission(Permissions.CustomerPaymentsRead);
        var readContainers = ctx.HasPermission(Permissions.CustomerContainersRead);
        if ((obligation is "payment" or "any") && !readPayments || (obligation is "containers" or "any") && !readContainers) return Results.Forbid();
        var balances = OrderObligations.Query(db).Where(o => (ctx.AllUnits || ctx.UnitIds.Contains(o.UnitId)) && (!unitId.HasValue || o.UnitId == unitId));
        var debts = db.ContainerDebts.AsNoTracking().Where(d => (ctx.AllUnits || ctx.UnitIds.Contains(d.UnitId)) && (!unitId.HasValue || d.UnitId == unitId));
        var query = db.Customers.AsNoTracking();
        if (obligation is "payment" or "containers" or "any")
            query = query.Where(c => (obligation != "containers" && balances.Any(o => o.CustomerId == c.Id && o.PendingPayment > 0))
                || (obligation != "payment" && debts.Any(d => d.CustomerId == c.Id && d.Quantity > d.ReturnedQuantity)));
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
        var payments = readPayments ? await balances.Where(o => ids.Contains(o.CustomerId)).GroupBy(o => o.CustomerId)
            .Select(g => new { Id = g.Key, Amount = g.Sum(o => o.PendingPayment) }).ToDictionaryAsync(g => g.Id, g => g.Amount, ct) : [];
        var containers = readContainers ? await debts.Where(d => ids.Contains(d.CustomerId)).GroupBy(d => d.CustomerId)
            .Select(g => new { Id = g.Key, Quantity = g.Sum(d => (long)d.Quantity - d.ReturnedQuantity) }).ToDictionaryAsync(g => g.Id, g => g.Quantity, ct) : [];
        return Results.Ok(new CustomerPage(customers.Select(c => new CustomerSummary(c.Id, c.Name, c.PhoneNumber, c.IsActive, c.AllowPayLater,
            addresses.FirstOrDefault(a => a.CustomerId == c.Id) is { } a ? $"{a.Street}, {a.Number} — {a.Neighborhood}, {a.City}/{a.State}" : "", c.AllowContainerReturnLater,
            readPayments ? payments.GetValueOrDefault(c.Id) : null, readContainers ? containers.GetValueOrDefault(c.Id) : null)).ToArray(), total, number, size));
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
        a with { Label = RegistrationText.Upper(a.Label), AddressDetails = RegistrationText.Upper(a.AddressDetails), Complement = Text(a.Complement), Reference = Text(a.Reference),
            Location = a.Location is { } location ? location with { ConfirmedAddress = RegistrationText.Upper(location.ConfirmedAddress) } : null }).ToArray() ?? [];
    private static IResult? Validate(object request, string phone, CustomerAddressRequest[] addresses)
    {
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), errors, true);
        foreach (var address in addresses)
        {
            if (address is null) { errors.Add(new ValidationResult("Endereço inválido.", ["Addresses"])); continue; }
            Validator.TryValidateObject(address, new ValidationContext(address), errors, true);
            if (address.AddressDetails is { } details) Validator.TryValidateObject(details, new ValidationContext(details), errors, true);
            if (address.Location is { } location && (!double.IsFinite(location.Latitude) || !double.IsFinite(location.Longitude)
                || Math.Abs(location.Latitude) > 90 || Math.Abs(location.Longitude) > 180 || location.Provider is not ("manual" or "geoapify")
                || location.ConfirmedAddress is null || location.ConfirmedAddress != address.AddressDetails))
                errors.Add(new ValidationResult("Confira novamente a localização deste endereço no mapa.", ["Location"]));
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
        if (request.Location is { } location)
        {
            if (Details(address) != details || address.Latitude != location.Latitude || address.Longitude != location.Longitude || address.LocationProvider != location.Provider)
                address.LocationConfirmedAt = DateTimeOffset.UtcNow;
            address.Latitude = location.Latitude; address.Longitude = location.Longitude; address.LocationProvider = location.Provider;
        }
        else if (Details(address) != details)
        {
            // An old client may omit Location: retain the point only while the physical address is unchanged.
            address.Latitude = null; address.Longitude = null; address.LocationProvider = null; address.LocationConfirmedAt = null;
        }
        address.Label = request.Label; address.PostalCode = details.PostalCode; address.Street = details.Street;
        address.Number = details.Number; address.Neighborhood = details.Neighborhood; address.City = details.City; address.State = details.State;
        address.Complement = request.Complement; address.Reference = request.Reference; address.IsPrimary = request.IsPrimary;
    }
    private static AddressDetails Details(CustomerAddress address) => new(address.PostalCode, address.Street, address.Number, address.Neighborhood, address.City, address.State);
    private static async Task<CustomerResponse> Response(AppDbContext db, Customer customer, CancellationToken ct)
    {
        var addresses = await db.CustomerAddresses.AsNoTracking().Where(a => a.CustomerId == customer.Id && a.IsActive).OrderByDescending(a => a.IsPrimary).ThenBy(a => a.Label).ThenBy(a => a.Id).ToArrayAsync(ct);
        return new(customer.Id, customer.Name, customer.PhoneNumber, customer.Notes, customer.AllowPayLater, customer.CreditPolicyVersion, customer.IsActive, customer.Version,
            addresses.Select(a => new CustomerAddressResponse(a.Id, a.Label, Details(a), a.IsPrimary, a.Complement, a.Reference,
                a.Latitude.HasValue ? new(a.Latitude.Value, a.Longitude!.Value, a.LocationProvider!, Details(a), a.LocationConfirmedAt!.Value) : null)).ToArray(), customer.AllowContainerReturnLater, customer.ContainerPolicyVersion);
    }
}
