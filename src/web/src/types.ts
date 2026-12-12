import type { ProductKind } from './product'
export interface TenantSummary { id: string; name: string; isActive: boolean; legalName?: string | null }
export interface Me { id: string; email: string | null; name: string | null; phoneNumber: string | null; isPlatformAdmin: boolean; tenants: TenantSummary[] }
export interface TenantContext { tenantId: string; membershipId: string; allUnits: boolean; unitIds: string[]; permissions: string[] }
export interface AddressDetails { postalCode: string; street: string; number: string; neighborhood: string; city: string; state: string }
export interface Unit { id: string; name: string; address: string; isActive: boolean; version: number; addressDetails?: AddressDetails | null; location?: CustomerAddressLocation | null }
export interface Member { id: string; userId: string; isActive: boolean; allUnits: boolean; version: number; email: string | null; name: string | null; phoneNumber: string | null; roleNames: string[]; unitIds: string[] }
export interface Role { id: string; name: string; permissions: string[] }
export interface User { id: string; email: string | null; name: string | null; phoneNumber: string | null }

export interface PlatformMember { id: string; email: string; isActive: boolean }

export interface PlatformUser extends User { companies: TenantSummary[] }

export interface PlatformTenant extends TenantSummary { version: number }
export type VehicleType = 'motorcycle' | 'pickup' | 'other'
export interface Vehicle { id: string; name: string; plate: string; type: VehicleType; unitId: string; unitName: string; isActive: boolean; version: number }
export interface CustomerAddressLocation { latitude: number; longitude: number; provider: string; confirmedAddress: AddressDetails; confirmedAt?: string }
export interface CustomerAddress { id?: string; label: string; addressDetails: AddressDetails; isPrimary: boolean; complement: string | null; reference: string | null; location?: CustomerAddressLocation | null }
export interface Customer { id: string; name: string; phoneNumber: string; notes: string | null; allowPayLater: boolean; creditPolicyVersion: number; allowContainerReturnLater: boolean; containerPolicyVersion: number; isActive: boolean; version: number; addresses: CustomerAddress[] }
export interface CustomerSummary { id: string; name: string; phoneNumber: string; isActive: boolean; allowPayLater: boolean; allowContainerReturnLater: boolean; address: string; pendingPayment?: number | null; pendingContainers?: number | null }
export interface CustomerPage { items: CustomerSummary[]; total: number; page: number; pageSize: number }
export interface ContainerDebt { id: string; productId: string; productName: string; productCode: string; quantity: number; returnedQuantity: number; pendingQuantity: number; status: 'pending' | 'partial' | 'returned'; version: number; reference: string | null; createdAt: string }
export interface ContainerBalance { productId: string; productName: string; quantity: number; returnedQuantity: number; pendingQuantity: number }
export interface ContainerDebtPage { items: ContainerDebt[]; total: number; page: number; pageSize: number; balances: ContainerBalance[] }
export interface ContainerEntry { id: string; debtId: string; productId: string; productName: string; kind: 'pending' | 'return'; quantity: number; pendingAfter: number; reason: string; reference: string | null; actorName: string; occurredAt: string; stockMovementId: string | null }
export interface ContainerEntryPage { items: ContainerEntry[]; total: number; page: number; pageSize: number }
export interface Product { kind?: ProductKind; unitPrice?: number | null; id: string; code: string; name: string; exchangePrice: number | null; fullContainerPrice: number | null; emptyContainerPrice: number | null; isActive: boolean; version: number }
export interface ProductPage { items: Product[]; total: number; page: number; pageSize: number }
export interface StockBalance { productKind?: ProductKind; productId: string; code: string; name: string; productIsActive: boolean; fullQuantity: number; emptyQuantity: number; version: number }
export interface StockBalancePage { items: StockBalance[]; total: number; page: number; pageSize: number }
export type StockMovementKind = 'entry' | 'exit' | 'count'
export interface StockMovement { productKind?: ProductKind; id: string; unitId: string; productId: string; productName: string; kind: StockMovementKind; fullDelta: number; emptyDelta: number; fullAfter: number; emptyAfter: number; reason: string; actorName: string; occurredAt: string }
export interface StockMovementPage { items: StockMovement[]; total: number; page: number; pageSize: number }
export type SaleMode = 'exchange' | 'full_container' | 'empty_container' | 'unit'
export type OrderStatus = 'pending' | 'assigned' | 'in_delivery' | 'delivered' | 'cancelled'
export interface OrderCargoPending { productKind?: ProductKind; productId: string; productName: string; missingFull: number; missingEmpty: number; inPossessionFull?: number | null; inPossessionEmpty?: number | null }
export interface OrderAssignment { shiftId: string; driverName: string; vehicleName: string; vehiclePlate: string; assignedAt: string; pendingCargo?: OrderCargoPending[] | null }
export interface OrderDispatchSummary { id: string; number: number; assignment: OrderAssignment; status: 'assigned' | 'in_delivery' | 'delivered' }
export interface OrderDispatch extends OrderDispatchSummary { items: OrderLine[]; version: number; startedAt: string | null; deliveredAt: string | null; deliveredAmount: number; paidAmount: number; paymentMethod: 'cash' | 'card' | 'pix' | 'unspecified' | null; outcome: { orderItemId: string; deliveredQuantity: number; collectedQuantity: number }[] | null; containerReturns?: { productId: string; productName: string; quantity: number }[] | null }
export interface OrderUnassignedItem { orderItemId: string; productId: string; productName: string; mode: SaleMode; quantity: number }
export interface OrderDeliveryProgress { orderedQuantity: number; deliveredQuantity: number; pendingQuantity: number; pendingItems: OrderUnassignedItem[] }
export interface OrderLine { id: string; productId: string; productName: string; productCode: string; productVersion: number; mode: SaleMode; quantity: number; deferredContainerQuantity: number; collectNowQuantity: number; unitPrice: number; lineTotal: number; instruction: string }
export interface OrderAddress { label: string; addressDetails: AddressDetails; complement: string | null; reference: string | null }
export interface Order { id: string; number: number; unitId: string; customerId: string; customerName: string; customerPhoneNumber: string; customerAddressId: string; address: OrderAddress; source: 'phone' | 'whatsapp' | 'other'; paymentTiming: 'on_delivery' | 'later'; paymentMethod: 'cash' | 'card' | 'pix' | 'unspecified'; allowPayLaterSnapshot: boolean; creditPolicyVersion: number; allowContainerReturnLaterSnapshot: boolean; containerPolicyVersion: number; notes: string | null; status: OrderStatus; total: number; version: number; createdAt: string; updatedAt: string; cancelledAt: string | null; cancellationReason: string | null; items: OrderLine[]; assignment?: OrderAssignment | null; dispatches?: OrderDispatch[] | null; unassignedItems?: OrderUnassignedItem[] | null; deliveryProgress?: OrderDeliveryProgress | null; obligations?: OrderObligations | null; destination?: { latitude: number; longitude: number; provider: string; confirmedAt: string; version: number } | null }
export interface OrderSummary { id: string; customerId: string; number: number; customerName: string; customerPhoneNumber: string; address: string; status: OrderStatus; total: number; paymentTiming: 'on_delivery' | 'later'; createdAt: string; version: number; assignment?: OrderAssignment | null; dispatches?: OrderDispatchSummary[] | null; unassignedQuantity?: number; deliveryProgress?: OrderDeliveryProgress | null; obligations?: OrderObligations | null }
export interface OrderPage { items: OrderSummary[]; total: number; page: number; pageSize: number; obligationsSummary?: { paymentOrders: number; pendingPayment: number; containerOrders: number; pendingContainers: number } | null }
export interface Overview {
  generatedAt: string; businessDate: string; timeZone: string; unitId: string | null
  units: Pick<Unit, 'id' | 'name' | 'isActive'>[]
  orders: { pending: number; assigned: number; inDelivery: number; deliveredToday: number; cancelledToday: number } | null
  activeOrders: { id: string; number: number; customerName: string; status: OrderStatus; createdAt: string; deliveryProgress: OrderDeliveryProgress }[]
  shifts: { open: number; closing: number; activeDrivers: number; items: { id: string; driverName: string; vehicleName: string; vehiclePlate: string; status: 'open' | 'closing'; openedAt: string }[] } | null
  payments: { amount: number; orders: number } | null
  containers: { quantity: number; orders: number } | null
}
export interface OrderEvent { id: string; kind: 'created' | 'updated' | 'cancelled' | 'assigned' | 'unassigned' | 'started' | 'delivered' | 'located'; reason?: string | null; version: number; actorName: string; occurredAt: string }
export interface OrderEventPage { items: OrderEvent[]; total: number; page: number; pageSize: number }

export interface OrderObligations { deliveredAmount: number; receivedAmount: number; pendingPayment: number; pendingContainers: number; receiptCount: number }
export interface CustomerPaymentOrder { id: string; number: number; status: OrderStatus; createdAt: string; total: number; deliveredAmount: number; receivedAmount: number; pendingPayment: number }
export interface CustomerPaymentPage { items: CustomerPaymentOrder[]; total: number; page: number; pageSize: number; pendingPayment: number; pendingOrders: number }
export interface PaymentReceipt { id: string; orderId: string; orderNumber: number; amount: number; method: 'cash' | 'card' | 'pix'; notes: string; actorName: string; receivedAt: string }
export interface PaymentReceiptPage { items: PaymentReceipt[]; total: number; page: number; pageSize: number }
export interface FinanceReport {
  generatedAt: string; from: string; to: string; timeZone: string
  units: { id: string; name: string; isActive: boolean }[]
  summary: { sales: number; orders: number; received: number; openingReceivable: number; receivable: number; pendingOrders: number }
  days: import('./finance').FinanceDay[]
  methods: { method: string; amount: number }[]
  view: import('./finance').FinanceView
  items: { id: string; orderId: string; orderNumber: number; customerName: string; unitName: string; occurredAt: string | null; amount: number; received: number | null; pending: number | null; method: string | null; source: string | null }[]
  total: number; page: number; pageSize: number
}
