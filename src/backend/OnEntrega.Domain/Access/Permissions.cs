namespace OnEntrega.Domain.Access;

public static class Permissions
{
    public const string UnitsRead = "units.read";
    public const string UnitsManage = "units.manage";
    public const string MembersRead = "members.read";
    public const string MembersManage = "members.manage";
    public const string VehiclesRead = "vehicles.read";
    public const string VehiclesManage = "vehicles.manage";
    public const string CustomersRead = "customers.read";
    public const string CustomersManage = "customers.manage";
    public const string CustomerCreditManage = "customers.credit.manage";
    public const string CustomerContainerPolicyManage = "customers.containers.policy.manage";
    public const string CustomerContainersRead = "customers.containers.read";
    public const string CustomerContainersManage = "customers.containers.manage";
    public const string CustomerPaymentsRead = "customers.payments.read";
    public const string CustomerPaymentsManage = "customers.payments.manage";
    public const string CatalogRead = "catalog.read";
    public const string CatalogManage = "catalog.manage";
    public const string InventoryRead = "inventory.read";
    public const string InventoryManage = "inventory.manage";
    public const string OrdersRead = "orders.read";
    public const string OrdersManage = "orders.manage";
    public const string ShiftsRead = "shifts.read";
    public const string ShiftsManage = "shifts.manage";
    public const string ShiftsOperate = "shifts.operate";

    public static readonly IReadOnlyList<string> All =
        [UnitsRead, UnitsManage, MembersRead, MembersManage, VehiclesRead, VehiclesManage, CustomersRead, CustomersManage, CustomerCreditManage, CustomerContainerPolicyManage, CustomerContainersRead, CustomerContainersManage, CustomerPaymentsRead, CustomerPaymentsManage, CatalogRead, CatalogManage, InventoryRead, InventoryManage, OrdersRead, OrdersManage, ShiftsRead, ShiftsManage, ShiftsOperate];
}
