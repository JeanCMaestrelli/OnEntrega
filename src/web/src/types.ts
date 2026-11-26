export interface TenantSummary { id: string; name: string; isActive: boolean; legalName?: string | null }
export interface Me { id: string; email: string | null; name: string | null; phoneNumber: string | null; isPlatformAdmin: boolean; tenants: TenantSummary[] }
export interface TenantContext { tenantId: string; membershipId: string; allUnits: boolean; unitIds: string[]; permissions: string[] }
export interface AddressDetails { postalCode: string; street: string; number: string; neighborhood: string; city: string; state: string }
export interface Unit { id: string; name: string; address: string; isActive: boolean; version: number; addressDetails?: AddressDetails | null }
export interface Member { id: string; userId: string; isActive: boolean; allUnits: boolean; version: number; email: string | null; name: string | null; phoneNumber: string | null; roleNames: string[]; unitIds: string[] }
export interface Role { id: string; name: string; permissions: string[] }
export interface User { id: string; email: string | null; name: string | null; phoneNumber: string | null }

export interface PlatformMember { id: string; email: string; isActive: boolean }

export interface PlatformUser extends User { companies: TenantSummary[] }

export interface PlatformTenant extends TenantSummary { version: number }
export type VehicleType = 'motorcycle' | 'pickup' | 'other'
export interface Vehicle { id: string; name: string; plate: string; type: VehicleType; unitId: string; unitName: string; isActive: boolean; version: number }
export interface CustomerAddress { id?: string; label: string; addressDetails: AddressDetails; isPrimary: boolean; complement: string | null; reference: string | null }
export interface Customer { id: string; name: string; phoneNumber: string; notes: string | null; allowPayLater: boolean; creditPolicyVersion: number; allowContainerReturnLater: boolean; containerPolicyVersion: number; isActive: boolean; version: number; addresses: CustomerAddress[] }
export interface CustomerSummary { id: string; name: string; phoneNumber: string; isActive: boolean; allowPayLater: boolean; allowContainerReturnLater: boolean; address: string }
export interface CustomerPage { items: CustomerSummary[]; total: number; page: number; pageSize: number }
export interface ContainerDebt { id: string; productId: string; productName: string; productCode: string; quantity: number; returnedQuantity: number; pendingQuantity: number; status: 'pending' | 'partial' | 'returned'; version: number; reference: string | null; createdAt: string }
export interface ContainerBalance { productId: string; productName: string; quantity: number; returnedQuantity: number; pendingQuantity: number }
export interface ContainerDebtPage { items: ContainerDebt[]; total: number; page: number; pageSize: number; balances: ContainerBalance[] }
export interface ContainerEntry { id: string; debtId: string; productId: string; productName: string; kind: 'pending' | 'return'; quantity: number; pendingAfter: number; reason: string; reference: string | null; actorName: string; occurredAt: string; stockMovementId: string | null }
export interface ContainerEntryPage { items: ContainerEntry[]; total: number; page: number; pageSize: number }
export interface Product { id: string; code: string; name: string; exchangePrice: number | null; fullContainerPrice: number | null; emptyContainerPrice: number | null; isActive: boolean; version: number }
export interface ProductPage { items: Product[]; total: number; page: number; pageSize: number }
export interface StockBalance { productId: string; code: string; name: string; productIsActive: boolean; fullQuantity: number; emptyQuantity: number; version: number }
export interface StockBalancePage { items: StockBalance[]; total: number; page: number; pageSize: number }
export type StockMovementKind = 'entry' | 'exit' | 'count'
export interface StockMovement { id: string; unitId: string; productId: string; productName: string; kind: StockMovementKind; fullDelta: number; emptyDelta: number; fullAfter: number; emptyAfter: number; reason: string; actorName: string; occurredAt: string }
export interface StockMovementPage { items: StockMovement[]; total: number; page: number; pageSize: number }
export type SaleMode = 'exchange' | 'full_container' | 'empty_container'
export type OrderStatus = 'pending' | 'cancelled'
export interface OrderLine { id: string; productId: string; productName: string; productCode: string; productVersion: number; mode: SaleMode; quantity: number; deferredContainerQuantity: number; collectNowQuantity: number; unitPrice: number; lineTotal: number; instruction: string }
export interface OrderAddress { label: string; addressDetails: AddressDetails; complement: string | null; reference: string | null }
export interface Order { id: string; number: number; unitId: string; customerId: string; customerName: string; customerPhoneNumber: string; customerAddressId: string; address: OrderAddress; source: 'phone' | 'whatsapp' | 'other'; paymentTiming: 'on_delivery' | 'later'; paymentMethod: 'cash' | 'card' | 'pix' | 'unspecified'; allowPayLaterSnapshot: boolean; creditPolicyVersion: number; allowContainerReturnLaterSnapshot: boolean; containerPolicyVersion: number; notes: string | null; status: OrderStatus; total: number; version: number; createdAt: string; updatedAt: string; cancelledAt: string | null; cancellationReason: string | null; items: OrderLine[] }
export interface OrderSummary { id: string; number: number; customerName: string; customerPhoneNumber: string; address: string; status: OrderStatus; total: number; paymentTiming: 'on_delivery' | 'later'; createdAt: string; version: number }
export interface OrderPage { items: OrderSummary[]; total: number; page: number; pageSize: number }
export interface OrderEvent { id: string; kind: 'created' | 'updated' | 'cancelled'; version: number; actorName: string; occurredAt: string; snapshot: Order }
export interface OrderEventPage { items: OrderEvent[]; total: number; page: number; pageSize: number }
