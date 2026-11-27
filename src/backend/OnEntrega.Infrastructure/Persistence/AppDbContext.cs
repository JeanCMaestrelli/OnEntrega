using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Application.Access;
using OnEntrega.Domain.Access;
using OnEntrega.Domain.Fleet;
using OnEntrega.Domain.Customers;
using OnEntrega.Domain.Catalog;
using OnEntrega.Domain.Inventory;
using OnEntrega.Domain.Orders;
using OnEntrega.Domain.Operations;
using OnEntrega.Infrastructure.Authentication;

namespace OnEntrega.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, TenantContext tenant)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public Guid? CurrentTenantId => tenant.TenantId;
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<TenantMembership> Memberships => Set<TenantMembership>();
    public DbSet<MembershipUnit> MembershipUnits => Set<MembershipUnit>();
    public DbSet<TenantRole> TenantRoles => Set<TenantRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<MembershipRole> MembershipRoles => Set<MembershipRole>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<UnitStockBalance> UnitStockBalances => Set<UnitStockBalance>();
    public DbSet<UnitStockMovement> UnitStockMovements => Set<UnitStockMovement>();
    public DbSet<ContainerDebt> ContainerDebts => Set<ContainerDebt>();
    public DbSet<ContainerLedgerEntry> ContainerLedgerEntries => Set<ContainerLedgerEntry>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderEvent> OrderEvents => Set<OrderEvent>();
    public DbSet<OperationalShift> OperationalShifts => Set<OperationalShift>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<AppUser>().ToTable("auth_users");
        b.Entity<AppUser>().Property(u => u.Name).HasMaxLength(160);
        b.Entity<AppUser>().Property(u => u.PhoneNumber).HasMaxLength(11);
        b.Entity<AppUser>().HasIndex(u => u.PhoneNumber).IsUnique()
            .HasFilter("phone_number IS NOT NULL AND NOT is_platform_admin");
        b.Entity<IdentityRole<Guid>>().ToTable("auth_roles");
        b.Entity<IdentityUserRole<Guid>>().ToTable("auth_user_roles");
        b.Entity<IdentityUserClaim<Guid>>().ToTable("auth_user_claims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("auth_user_logins");
        b.Entity<IdentityRoleClaim<Guid>>().ToTable("auth_role_claims");
        b.Entity<IdentityUserToken<Guid>>().ToTable("auth_user_tokens");

        b.Entity<Tenant>(e =>
        {
            e.ToTable("tenants"); e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.LegalName).HasMaxLength(200);
            e.Property(x => x.TimeZone).HasMaxLength(100);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasQueryFilter(x => x.Id == CurrentTenantId);
        });
        b.Entity<Unit>(e =>
        {
            e.ToTable("units"); e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.PostalCode).HasMaxLength(8);
            e.Property(x => x.Street).HasMaxLength(160);
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Neighborhood).HasMaxLength(100);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.State).HasMaxLength(2);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<Vehicle>(e =>
        {
            e.ToTable("vehicles", t =>
            {
                t.HasCheckConstraint("ck_vehicles_plate", "plate ~ '^[A-Z]{3}[0-9][A-Z0-9][0-9]{2}$'");
                t.HasCheckConstraint("ck_vehicles_type", "type IN ('motorcycle', 'pickup', 'other')");
            });
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Plate).HasMaxLength(7);
            e.Property(x => x.Type).HasMaxLength(20);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.TenantId, x.Plate }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.UnitId });
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<OperationalShift>(e =>
        {
            e.ToTable("operational_shifts", t =>
            {
                t.HasCheckConstraint("ck_shift_state", "status IN ('open','closing','closed') AND version > 0 AND (status <> 'open') = (close_requested_at IS NOT NULL) AND (status = 'closed') = (closed_at IS NOT NULL) AND (status = 'closed') = (closed_by_membership_id IS NOT NULL)");
                t.HasCheckConstraint("ck_shift_times", "(close_requested_at IS NULL OR close_requested_at >= opened_at) AND (closed_at IS NULL OR closed_at >= close_requested_at)");
            });
            e.HasKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.DriverName).HasMaxLength(160);
            e.Property(x => x.VehicleName).HasMaxLength(160);
            e.Property(x => x.VehiclePlate).HasMaxLength(7);
            e.Property(x => x.ClosingNote).HasMaxLength(500);
            e.Property(x => x.Version).IsConcurrencyToken();
            // PostgreSQL unique indexes see conflicting rows even when RLS hides another company.
            e.HasIndex(x => x.DriverUserId).IsUnique().HasFilter("status <> 'closed'").HasDatabaseName("ux_shift_active_driver");
            e.HasIndex(x => new { x.TenantId, x.VehicleId }).IsUnique().HasFilter("status <> 'closed'").HasDatabaseName("ux_shift_active_vehicle");
            e.HasIndex(x => new { x.TenantId, x.VehicleId, x.OpenedAt });
            e.HasIndex(x => new { x.TenantId, x.UnitId, x.OpenedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.MembershipId, x.DriverUserId });
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => new { x.TenantId, x.VehicleId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TenantMembership>().WithMany().HasForeignKey(x => new { x.TenantId, x.MembershipId, UserId = x.DriverUserId }).HasPrincipalKey(x => new { x.TenantId, x.Id, x.UserId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TenantMembership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClosedByMembershipId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<Customer>(e =>
        {
            e.ToTable("customers", t => t.HasCheckConstraint("ck_customers_phone", "phone_number ~ '^[1-9][0-9]([0-9]{8}|9[0-9]{8})$'"));
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.PhoneNumber).HasMaxLength(11);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.AllowContainerReturnLater).HasDefaultValue(false);
            e.Property(x => x.ContainerPolicyVersion).HasDefaultValue(1L);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.TenantId, x.Name, x.Id });
            e.HasIndex(x => new { x.TenantId, x.PhoneNumber });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<CustomerAddress>(e =>
        {
            e.ToTable("customer_addresses", t => t.HasCheckConstraint("ck_customer_address_primary_active", "NOT is_primary OR is_active")); e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.TenantId, x.CustomerId, x.Id });
            e.Property(x => x.Label).HasMaxLength(80);
            e.Property(x => x.PostalCode).HasMaxLength(8);
            e.Property(x => x.Street).HasMaxLength(160);
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Neighborhood).HasMaxLength(100);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.State).HasMaxLength(2);
            e.Property(x => x.Complement).HasMaxLength(160);
            e.Property(x => x.Reference).HasMaxLength(300);
            e.HasIndex(x => new { x.TenantId, x.CustomerId }).IsUnique()
                .HasFilter("is_active AND is_primary").HasDatabaseName("ux_customer_addresses_primary");
            e.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<Product>(e =>
        {
            e.ToTable("catalog_products", t =>
            {
                t.HasCheckConstraint("ck_catalog_products_prices", "(exchange_price IS NULL OR exchange_price > 0) AND (full_container_price IS NULL OR full_container_price > 0) AND (empty_container_price IS NULL OR empty_container_price > 0)");
                t.HasCheckConstraint("ck_catalog_products_active_modes", "NOT is_active OR exchange_price IS NOT NULL OR full_container_price IS NOT NULL OR empty_container_price IS NOT NULL");
                t.HasCheckConstraint("ck_catalog_products_code", "code ~ '^[A-Z0-9][A-Z0-9._-]{0,39}$'");
            });
            e.HasKey(x => x.Id); e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Code).HasMaxLength(40); e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.ExchangePrice).HasPrecision(12, 2); e.Property(x => x.FullContainerPrice).HasPrecision(12, 2);
            e.Property(x => x.EmptyContainerPrice).HasPrecision(12, 2); e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Name, x.Id });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<UnitStockBalance>(e =>
        {
            e.ToTable("unit_stock_balances", t => t.HasCheckConstraint("ck_unit_stock_nonnegative", "full_quantity >= 0 AND empty_quantity >= 0 AND version > 0"));
            e.HasKey(x => new { x.TenantId, x.UnitId, x.ProductId });
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<UnitStockMovement>(e =>
        {
            e.ToTable("unit_stock_movements", t =>
            {
                t.HasCheckConstraint("ck_unit_stock_movement_kind", "kind IN ('entry','exit','count')");
                t.HasCheckConstraint("ck_unit_stock_movement_after", "full_after >= 0 AND empty_after >= 0 AND full_after::bigint - full_delta >= 0 AND empty_after::bigint - empty_delta >= 0");
                t.HasCheckConstraint("ck_unit_stock_movement_direction", "kind = 'count' OR (kind = 'entry' AND full_delta >= 0 AND empty_delta >= 0 AND (full_delta > 0 OR empty_delta > 0)) OR (kind = 'exit' AND full_delta <= 0 AND empty_delta <= 0 AND (full_delta < 0 OR empty_delta < 0))");
            });
            e.HasKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Kind).HasMaxLength(10); e.Property(x => x.Reason).HasMaxLength(500); e.Property(x => x.RequestHash).HasMaxLength(64);
            e.HasIndex(x => new { x.TenantId, x.UnitId, x.OccurredAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.UnitId, x.ProductId, x.OccurredAt, x.Id }).HasDatabaseName("ix_stock_product_history");
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TenantMembership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorMembershipId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<ContainerDebt>(e =>
        {
            e.ToTable("customer_container_debts", t => t.HasCheckConstraint("ck_container_debt_quantities", "quantity > 0 AND returned_quantity >= 0 AND returned_quantity <= quantity AND version > 0 AND policy_version > 0"));
            e.HasKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Version).IsConcurrencyToken(); e.Property(x => x.Reference).HasMaxLength(160);
            e.HasIndex(x => new { x.TenantId, x.CustomerId, x.UnitId, x.CreatedAt, x.Id });
            e.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<ContainerLedgerEntry>(e =>
        {
            e.ToTable("customer_container_entries", t => t.HasCheckConstraint("ck_container_entry_kind", "quantity > 0 AND pending_after >= 0 AND ((kind = 'pending' AND pending_after = quantity AND stock_movement_id IS NULL) OR (kind = 'return' AND stock_movement_id IS NOT NULL))"));
            e.HasKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Kind).HasMaxLength(10); e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.RequestHash).HasMaxLength(64); e.Property(x => x.ActorName).HasMaxLength(256);
            e.HasIndex(x => new { x.TenantId, x.DebtId, x.OccurredAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.StockMovementId }).IsUnique();
            e.HasOne<ContainerDebt>().WithMany().HasForeignKey(x => new { x.TenantId, x.DebtId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TenantMembership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorMembershipId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<UnitStockMovement>().WithMany().HasForeignKey(x => new { x.TenantId, x.StockMovementId }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<Order>(e =>
        {
            e.ToTable("orders", t =>
            {
                t.HasCheckConstraint("ck_order_state", "status IN ('pending','cancelled') AND version > 0 AND number > 0 AND (status = 'cancelled') = (cancelled_at IS NOT NULL) AND (status = 'cancelled') = (cancellation_reason IS NOT NULL)");
                t.HasCheckConstraint("ck_order_payment", "total > 0 AND credit_policy_version > 0 AND container_policy_version > 0 AND source IN ('phone','whatsapp','other') AND payment_timing IN ('on_delivery','later') AND payment_method IN ('cash','card','pix','unspecified') AND (payment_timing <> 'later' OR allow_pay_later_snapshot)");
            });
            e.HasKey(x => new { x.TenantId, x.Id }); e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.UnitId, x.CreatedAt, x.Id }); e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.TenantId, x.UnitId, x.Status, x.CreatedAt, x.Id }).HasDatabaseName("ix_orders_unit_status_created");
            e.HasIndex(x => new { x.TenantId, x.CustomerId, x.UnitId, x.CreatedAt, x.Id }).HasDatabaseName("ix_orders_customer_history");
            e.Property(x => x.CustomerName).HasMaxLength(160); e.Property(x => x.CustomerPhoneNumber).HasMaxLength(11);
            e.Property(x => x.Source).HasMaxLength(16); e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.PaymentTiming).HasMaxLength(16); e.Property(x => x.PaymentMethod).HasMaxLength(16);
            e.Property(x => x.Total).HasPrecision(12, 2); e.Property(x => x.Notes).HasMaxLength(1000); e.Property(x => x.CancellationReason).HasMaxLength(500);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CustomerAddress>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId, x.CustomerAddressId }).HasPrincipalKey(x => new { x.TenantId, x.CustomerId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.OwnsOne(x => x.Address, a =>
            {
                a.WithOwner().HasForeignKey("TenantId", "OrderId");
                a.Property(x => x.Label).HasMaxLength(80); a.Property(x => x.PostalCode).HasMaxLength(8);
                a.Property(x => x.Street).HasMaxLength(160); a.Property(x => x.Number).HasMaxLength(20);
                a.Property(x => x.Neighborhood).HasMaxLength(100); a.Property(x => x.City).HasMaxLength(100); a.Property(x => x.State).HasMaxLength(2);
                a.Property(x => x.Complement).HasMaxLength(160); a.Property(x => x.Reference).HasMaxLength(300);
            });
            e.Navigation(x => x.Address).IsRequired();
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => new { x.TenantId, x.OrderId }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<OrderItem>(e =>
        {
            e.ToTable("order_items", t => t.HasCheckConstraint("ck_order_item", "quantity > 0 AND position >= 0 AND product_version > 0 AND unit_price > 0 AND line_total = quantity * unit_price AND deferred_container_quantity >= 0 AND deferred_container_quantity <= quantity AND mode IN ('exchange','full_container','empty_container') AND (mode = 'exchange' OR deferred_container_quantity = 0)"));
            e.HasKey(x => new { x.TenantId, x.Id }); e.HasIndex(x => new { x.TenantId, x.OrderId, x.ProductId, x.Mode }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.OrderId, x.Position }).IsUnique();
            e.Property(x => x.ProductName).HasMaxLength(160); e.Property(x => x.ProductCode).HasMaxLength(40); e.Property(x => x.Mode).HasMaxLength(16);
            e.Property(x => x.UnitPrice).HasPrecision(12, 2); e.Property(x => x.LineTotal).HasPrecision(12, 2);
            e.HasOne<OnEntrega.Domain.Catalog.Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<OrderEvent>(e =>
        {
            e.ToTable("order_events", t =>
            {
                t.HasCheckConstraint("ck_order_event", "version > 0 AND kind IN ('created','updated','cancelled')");
                t.HasCheckConstraint("ck_order_event_snapshot", "jsonb_typeof(snapshot_json) = 'object' AND snapshot_json @> jsonb_build_object('id', order_id::text, 'version', version)");
            });
            e.HasKey(x => new { x.TenantId, x.Id }); e.HasIndex(x => new { x.TenantId, x.OrderId, x.Version }).IsUnique();
            e.Property(x => x.Kind).HasMaxLength(16); e.Property(x => x.ActorName).HasMaxLength(256); e.Property(x => x.RequestHash).HasMaxLength(64);
            e.Property(x => x.SnapshotJson).HasColumnType("jsonb");
            e.HasOne<Order>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TenantMembership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorMembershipId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<TenantMembership>(e =>
        {
            e.ToTable("tenant_memberships"); e.HasKey(x => x.Id);
            e.Property(x => x.DisplayName).HasMaxLength(160);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
            e.HasAlternateKey(x => new { x.TenantId, x.Id, x.UserId });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<TenantRole>(e =>
        {
            e.ToTable("tenant_roles"); e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.Name).HasMaxLength(80);
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<MembershipUnit>(e =>
        {
            e.ToTable("membership_units"); e.HasKey(x => new { x.TenantId, x.MembershipId, x.UnitId });
            e.HasOne<TenantMembership>().WithMany().HasForeignKey(x => new { x.TenantId, x.MembershipId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<RolePermission>(e =>
        {
            e.ToTable("role_permissions"); e.HasKey(x => new { x.TenantId, x.RoleId, x.Permission });
            e.Property(x => x.Permission).HasMaxLength(100);
            e.HasOne<TenantRole>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<MembershipRole>(e =>
        {
            e.ToTable("membership_roles"); e.HasKey(x => new { x.TenantId, x.MembershipId, x.RoleId });
            e.HasOne<TenantMembership>().WithMany().HasForeignKey(x => new { x.TenantId, x.MembershipId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TenantRole>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
        b.Entity<AuditEvent>(e =>
        {
            e.ToTable("audit_events"); e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(100);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.OccurredAt });
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        foreach (var entity in b.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
                property.SetColumnName(entity.ClrType == typeof(OrderAddress)
                    ? property.Name switch { "TenantId" => "tenant_id", "OrderId" => "id", _ => "delivery_" + ToSnakeCase(property.Name) }
                    : ToSnakeCase(property.Name));
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateTenantWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        ValidateTenantWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    private void ValidateTenantWrites()
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State is
                     EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (entry.Entity is ITenantOwned owned)
            {
                if (!CurrentTenantId.HasValue || owned.TenantId != CurrentTenantId)
                    throw new InvalidOperationException("Escrita fora da empresa autorizada.");
                if (entry.State != EntityState.Added && entry.Property(nameof(ITenantOwned.TenantId)).IsModified)
                    throw new InvalidOperationException("Não é permitido transferir um registro para outra empresa.");
            }
            if (entry.Entity is Tenant company && company.Id != CurrentTenantId)
                throw new InvalidOperationException("Escrita fora da empresa autorizada.");
        }
    }

    private static string ToSnakeCase(string name) =>
        string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
