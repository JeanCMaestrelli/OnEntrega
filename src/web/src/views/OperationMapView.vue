<script setup lang="ts">
import { computed, nextTick, onMounted, onBeforeUnmount, ref } from 'vue'
import { useRoute } from 'vue-router'
import { Map, MapPin, Store, Truck, UserMinus, RefreshCw, LocateFixed, Clock, AlertTriangle, Wifi, Plus, Eye, Package, ChevronDown, Route } from '@lucide/vue'
import { stockQuantities } from '../product'
import PageHeading from '../components/PageHeading.vue'
import Notice from '../components/Notice.vue'
import OperationMapCanvas from '../components/OperationMapCanvas.vue'
import OperationRouteControls from '../components/OperationRouteControls.vue'
import OperationItineraryPanel from '../components/OperationItineraryPanel.vue'
import OrderDestinationDialog from '../components/OrderDestinationDialog.vue'
import OrderFormDialog from '../components/OrderFormDialog.vue'
import OrderAssignmentDialog from '../components/OrderAssignmentDialog.vue'
import OrderDetailsDialog from '../components/OrderDetailsDialog.vue'
import ShiftCargoDialog from '../components/ShiftCargoDialog.vue'
import type { Unit, Order } from '../types'
import { api, ApiError, errorMessage } from '../api'
import { can } from '../session'
import { mapStatus, locationAge, locationStale, type OperationMap, type MapMarker, type MapOrder, type MapDriver, type MapPositionUpdate, type MapRoute } from '../operation-map'
import { vehicleIcon, vehicleTypeLabel } from '../vehicle'
import { OperationMapLive, type MapLiveState } from '../operation-map-live'
const route = useRoute(), tenantId = String(route.params.tenantId)
const data = ref<OperationMap>(), unitId = ref(''), error = ref(''), loading = ref(false), now = ref(Date.now())
const assignmentError = ref('')
if (typeof route.query.unitId === 'string') unitId.value = route.query.unitId
let requestedAssignment = typeof route.query.assignOrderId === 'string' ? route.query.assignOrderId : ''
const units = ref<OperationMap['units']>([])
const selected = ref(''), tab = ref<'orders' | 'drivers' | 'itinerary'>('orders'), editing = ref<MapOrder>()
const itineraryRevisions = ref<Record<string, number>>({})
const creating = ref<Unit>(), assigning = ref<MapOrder>(), detailId = ref(''), opening = ref(false), success = ref('')
const withdrawing = ref<{ order: MapOrder; dispatchNumber: number }>()
const cargoShift = ref<{ id: string; unitId: string; driverName: string; vehicleName: string; vehiclePlate: string; status: string }>()
const modalOpen = computed(() => !!editing.value || !!creating.value || !!assigning.value || !!withdrawing.value || !!detailId.value || !!cargoShift.value || opening.value)
const lifetime = new AbortController()
const map = ref<InstanceType<typeof OperationMapCanvas>>()
const deliveryRoute = ref<MapRoute>()
async function fitDeliveryRoute() { await nextTick(); map.value?.fitRoute() }
const assignment = ref<InstanceType<typeof OrderAssignmentDialog>>(), sidebar = ref<HTMLElement>()
const refreshInterval = 10_000
const liveState = ref<MapLiveState>('polling'), lastPositionAt = ref<string>()
let snapshotAt = 0
const live = new OperationMapLive(updatePosition, value => liveState.value = value, () => load(), () => { void load(true) }, change => {
  if (change.tenantId !== tenantId || change.unitId !== data.value?.unitId) return
  itineraryRevisions.value[change.shiftId] = (itineraryRevisions.value[change.shiftId] ?? 0) + 1
  if (!modalOpen.value) void load()
})
let timer: ReturnType<typeof setInterval>, ageTimer: ReturnType<typeof setInterval>, controller: AbortController | undefined, generation = 0, disposed = false
const markers = computed<MapMarker[]>(() => [
  ...(data.value?.units.filter(u => u.id === data.value?.unitId && u.location).map(u => ({ id: `branch:${u.id}`, label: `Filial · ${u.name}`, caption: `Filial · ${u.name}`, kind: 'branch' as const, point: u.location! })) ?? []),
  ...(data.value?.orders.filter(o => o.destination).map(o => ({ id: o.id, label: `Pedido #${String(o.number).padStart(6, '0')} · ${o.customerName}`, caption: `Pedido #${String(o.number).padStart(6, '0')}`, captionDetail: o.customerName, kind: 'destination' as const, point: o.destination! })) ?? []),
  ...[...new globalThis.Map((deliveryRoute.value?.stops ?? []).filter(s => s.destination && !data.value?.orders.some(o => o.id === s.orderId)).map(s => [s.orderId, s])).values()].map(s => ({ id: s.orderId, label: `Pedido #${String(s.orderNumber).padStart(6, '0')} · ${s.customerName}`, caption: `Pedido #${String(s.orderNumber).padStart(6, '0')}`, captionDetail: s.customerName, kind: 'destination' as const, point: s.destination! })),
  ...(data.value?.drivers.filter(d => d.position).map(d => ({ id: d.shiftId, label: `${d.name} · ${vehicleTypeLabel(d.vehicleType)} · ${locationAge(d.capturedAt, now.value)}${d.isMocked ? ' · Simulação' : ''}`, kind: 'driver' as const, point: d.position!, stale: locationStale(d.capturedAt, now.value), vehicleType: d.vehicleType, caption: d.name })) ?? []),
])
const activeOrder = computed(() => data.value?.orders.find(o => o.id === selected.value))
const activeDriver = computed(() => data.value?.drivers.find(d => d.shiftId === selected.value))
const activeDriverOrders = computed(() => data.value?.orders.filter(o => o.trips.some(t => t.shiftId === activeDriver.value?.shiftId)) ?? [])
function vehicleTypeForShift(shiftId: string) { return data.value?.drivers.find(d => d.shiftId === shiftId)?.vehicleType }
const cargoQuantities = stockQuantities
function updatePosition(update: MapPositionUpdate) {
  if (disposed || document.hidden || !data.value?.canReadDrivers || update.tenantId !== tenantId || update.unitId !== data.value.unitId) return
  const driver = data.value.drivers.find(d => d.shiftId === update.shiftId)
  if (!driver) { if (!modalOpen.value) void load(); return }
  if (driver.capturedAt && Date.parse(update.capturedAt) <= Date.parse(driver.capturedAt)) return
  Object.assign(driver, { position: update.position, accuracy: update.accuracy, capturedAt: update.capturedAt, isMocked: update.isMocked })
  lastPositionAt.value = update.capturedAt; now.value = Date.now()
}
async function load(changeUnit = false): Promise<boolean> {
  if (disposed || loading.value && !changeUnit) return false
  const request = ++generation
  controller?.abort(); const abort = new AbortController(); controller = abort; loading.value = true
  const timeout = setTimeout(() => abort.abort(), 15_000)
  try {
    const query = new URLSearchParams()
    if (unitId.value) query.set('unitId', unitId.value)
    if (requestedAssignment) query.set('orderId', requestedAssignment)
    const result = await api<OperationMap>(`/tenants/${tenantId}/operation-map?${query}`, { signal: abort.signal })
    if (disposed || request !== generation) return false
    // A snapshot requested before a live event must not move a driver back to an older fix.
    if (data.value?.unitId === result.unitId) for (const driver of result.drivers) {
      const current = data.value.drivers.find(d => d.shiftId === driver.shiftId)
      if (current?.capturedAt && (!driver.capturedAt || Date.parse(current.capturedAt) > Date.parse(driver.capturedAt)))
        Object.assign(driver, { position: current.position, accuracy: current.accuracy, capturedAt: current.capturedAt, isMocked: current.isMocked })
    }
    data.value = result; units.value = result.units; unitId.value = result.unitId ?? ''; error.value = ''; now.value = Date.now()
    snapshotAt = Date.now()
    if (!document.hidden && result.canReadDrivers && result.unitId) void live.connect(tenantId, result.unitId)
    else void live.stop()
    if (requestedAssignment) {
      const order = result.orders.find(o => o.id === requestedAssignment)
      requestedAssignment = ''
      if (can('orders.manage')) {
        if (order && order.unassignedQuantity > 0) await startAssignment(order)
        else assignmentError.value = 'Este pedido não está mais disponível para atribuição. Confira a situação atual na tela Pedidos.'
      }
    }
    return true
  } catch (e) {
    if (!disposed && request === generation) {
      error.value = e instanceof DOMException && e.name === 'AbortError' ? 'A atualização demorou. Mostrando a última leitura disponível.' : errorMessage(e)
      if (e instanceof ApiError && [401, 403, 404].includes(e.status)) {
        data.value = undefined; units.value = []; selected.value = ''; unitId.value = ''; editing.value = undefined; creating.value = undefined; assigning.value = undefined; withdrawing.value = undefined; detailId.value = ''; cargoShift.value = undefined; void live.stop()
      }
    }
    return false
  }
  finally { clearTimeout(timeout); if (!disposed && request === generation) loading.value = false }
}
function changeUnit() { requestedAssignment = ''; assignmentError.value = ''; void live.stop(); data.value = undefined; selected.value = ''; success.value = ''; lastPositionAt.value = undefined; void load(true) }
function openCargo(driver: MapDriver) {
  if (modalOpen.value || !can('inventory.manage') || !data.value?.canReadDrivers || !data.value.unitId) return
  selected.value = driver.shiftId; error.value = ''; success.value = ''
  cargoShift.value = { id: driver.shiftId, unitId: data.value.unitId, driverName: driver.name,
    vehicleName: driver.vehicleName ?? driver.vehicle, vehiclePlate: driver.vehiclePlate ?? '', status: driver.status }
}
async function createOrder() {
  if (!unitId.value || modalOpen.value || !can('orders.manage')) return
  opening.value = true; error.value = ''; assignmentError.value = ''; success.value = ''
  const selectedUnit = unitId.value
  try {
    const available = await api<Unit[]>(`/tenants/${tenantId}/units`, { signal: lifetime.signal })
    if (disposed || unitId.value !== selectedUnit) return
    const unit = available.find(u => u.id === selectedUnit && u.isActive)
    if (!unit) { error.value = 'Selecione uma filial ativa para criar um pedido.'; return }
    creating.value = unit
  } catch (e) { if (!disposed) error.value = errorMessage(e) }
  finally { if (!disposed) opening.value = false }
}
async function orderSaved(id: string) {
  creating.value = undefined; success.value = 'Pedido criado. Selecione Atribuir para conferir a sugestão de entregador.'
  tab.value = 'orders'; await load(); select(id)
}
async function assignmentSaved(order: Order) {
  assigning.value = undefined; success.value = 'Viagem atribuída. A carga disponível foi reservada no turno.'
  if (order.assignment?.pendingCargo?.length) success.value = 'Viagem atribuída com Pendência de Carga. Confira os detalhes do pedido.'
  await load(); select(order.id)
}
function startWithdrawal(order: MapOrder, dispatchNumber: number) {
  if (!can('orders.manage') || modalOpen.value || !order.trips.some(t => t.status === 'assigned' && t.number === dispatchNumber)) return
  success.value = ''; withdrawing.value = { order, dispatchNumber }
}
async function withdrawalSaved(order: Order) {
  withdrawing.value = undefined
  success.value = 'Atribuição retirada. As quantidades estão disponíveis para redistribuição.'
  deliveryRoute.value = undefined
  await load(); select(order.id)
}
function select(id: string) {
  selected.value = id
  const marker = markers.value.find(m => m.id === id); if (marker) map.value?.focus(marker.point)
  if (assigning.value) { assignment.value?.selectDriver(id); return }
  if (tab.value === 'itinerary') return
  if (id.startsWith('branch:')) return
  if (data.value?.drivers.some(d => d.shiftId === id)) tab.value = 'drivers'; else tab.value = 'orders'
}
async function startAssignment(order: MapOrder) {
  success.value = ''; assignmentError.value = ''; assigning.value = order; selected.value = order.id; map.value?.fit()
  await nextTick()
  sidebar.value?.scrollIntoView({ block: 'nearest' })
}
async function closeAssignment() {
  selected.value = assigning.value?.id ?? selected.value; assigning.value = undefined; tab.value = 'orders'
  await nextTick()
  sidebar.value?.querySelector<HTMLButtonElement>('.map-list-card.selected .map-order-actions .button.primary')?.focus({ preventScroll: true })
}
function visibility() { if (document.hidden) void live.stop(); else void load() }
onMounted(() => { void load(); timer = setInterval(() => { if (!document.hidden && !modalOpen.value && (liveState.value !== 'connected' || Date.now() - snapshotAt >= 60_000)) void load() }, refreshInterval); ageTimer = setInterval(() => now.value = Date.now(), 10_000); document.addEventListener('visibilitychange', visibility) })
onBeforeUnmount(() => { disposed = true; generation++; lifetime.abort(); controller?.abort(); void live.dispose(); clearInterval(timer); clearInterval(ageTimer); document.removeEventListener('visibilitychange', visibility) })
</script>

<template>
  <PageHeading :icon="Map" title="Mapa da Operação" eyebrow="OPERAÇÃO" description="Acompanhe entregadores, crie pedidos e distribua as entregas da filial."><button v-if="can('orders.manage')" class="button primary" :disabled="!unitId || modalOpen || loading" @click="createOrder"><Plus :size="17" />{{ opening ? 'Abrindo…' : 'Novo Pedido' }}</button></PageHeading>
  <Notice :message="error || assignmentError" />
  <Notice :message="success" kind="success" />
  <section class="panel operation-map-panel">
    <div class="operation-map-toolbar"><label>Filial<select v-model="unitId" aria-label="Filial do mapa" :disabled="!units.length || modalOpen" @change="changeUnit"><option v-for="unit in units" :key="unit.id" :value="unit.id">{{ unit.name }}</option></select></label>
      <p class="map-update" :class="{ live: liveState === 'connected' }"><Wifi v-if="liveState === 'connected'" :size="14" /><Clock v-else :size="14" />{{ liveState === 'connected' ? 'Em tempo real' : liveState === 'connecting' ? 'Conectando · consulta a cada 10s' : liveState === 'reconnecting' ? 'Reconectando · consulta a cada 10s' : 'Atualização a cada 10s' }}<span v-if="data">Última consulta: {{ new Date(data.generatedAt).toLocaleTimeString('pt-BR') }}<template v-if="lastPositionAt"> · Último GPS: {{ new Date(lastPositionAt).toLocaleTimeString('pt-BR') }}</template></span></p>
      <button class="button secondary" :disabled="loading" @click="load()"><RefreshCw :size="16" />{{ loading ? 'Atualizando…' : 'Atualizar' }}</button>
    </div>
    <div class="operation-map-layout" :class="{ assigning: !!assigning }">
      <div class="operation-map-main"><OperationRouteControls v-if="data?.canReadDrivers && data.routingAvailable && tab !== 'itinerary'" :key="data.unitId ?? 'empty'" :tenant-id="tenantId" :data="data" :selected="selected" :now="now" @change="deliveryRoute = $event" @fit="fitDeliveryRoute" /><OperationMapCanvas ref="map" :key="data?.unitId ?? 'empty'" :markers="markers" :selected="selected" :route="deliveryRoute" @select="select" />
        <div class="map-legend"><span><Store :size="16" aria-hidden="true" />Filial</span><span><component :is="vehicleIcon('motorcycle')" :size="17" class="legend-driver-icon" aria-hidden="true" />Moto</span><span><component :is="vehicleIcon('pickup')" :size="17" class="legend-driver-icon" aria-hidden="true" />Caminhonete</span><span><MapPin :size="15" class="legend-destination" aria-hidden="true" />Destino</span><span><i class="legend-stale" />GPS desatualizado</span><button type="button" class="button secondary" :disabled="!markers.length" @click="map?.fit()"><LocateFixed :size="16" />Ver Todos</button></div>
      </div>
      <aside ref="sidebar" class="operation-map-sidebar" aria-label="Dados da operação no mapa">
        <OrderAssignmentDialog v-if="assigning" ref="assignment" :key="assigning.id" inline :order="assigning" :live-drivers="data?.drivers" @driver-selected="selected = $event" @close="closeAssignment" @saved="assignmentSaved" />
        <template v-else>
        <div class="map-tabs"><button type="button" :class="{ active: tab === 'orders' }" @click="tab = 'orders'"><MapPin :size="16" />Pedidos <span v-if="data">{{ data.totalOrders }}</span></button><button v-if="data?.canReadDrivers" type="button" :class="{ active: tab === 'drivers' }" @click="tab = 'drivers'"><Truck :size="16" />Entregadores <span>{{ data.totalDrivers }}</span></button><button v-if="data?.canReadDrivers" type="button" :class="{ active: tab === 'itinerary' }" @click="tab = 'itinerary'"><Route :size="16" />Itinerário</button></div>
        <OperationItineraryPanel v-if="tab === 'itinerary' && data" :key="data.unitId ?? 'empty'" :tenant-id="tenantId" :data="data" :selected="selected" :now="now" :revisions="itineraryRevisions" :live="liveState === 'connected'" @change="deliveryRoute = $event" @fit="fitDeliveryRoute" @details="detailId = $event" />
        <div v-else class="map-list">
          <p v-if="loading && !data" class="muted" role="status">Carregando operação…</p>
          <template v-if="tab === 'orders'">
            <p v-if="data && !data.orders.length" class="muted">Nenhum pedido em aberto nesta filial.</p>
            <p v-if="data && data.totalOrders > data.orders.length" class="muted">Exibindo os {{ data.orders.length }} pedidos mais antigos de {{ data.totalOrders }}.</p>
            <article v-for="order in data?.orders" :key="order.id" class="map-list-card" :class="{ selected: selected === order.id }">
              <button class="map-item-select" type="button" @click="select(order.id)"><span><strong>#{{ String(order.number).padStart(6, '0') }}</strong><span class="badge">{{ mapStatus[order.status] }}</span></span><strong>{{ order.customerName }}</strong><small>{{ order.address }}</small></button>
              <p v-if="!order.destination" class="map-no-point"><MapPin :size="14" />Destino ainda não marcado</p>
              <div class="map-order-actions"><button v-if="can('orders.manage') && order.unassignedQuantity > 0" class="button primary" type="button" @click="startAssignment(order)"><Truck :size="14" />Atribuir</button><button v-if="can('orders.manage')" class="button secondary" type="button" @click="editing = order"><MapPin :size="14" />{{ order.destination ? 'Ajustar' : 'Marcar Destino' }}</button><button class="button secondary map-order-details" type="button" :aria-label="`Detalhes do pedido #${String(order.number).padStart(6, '0')}`" title="Detalhes" @click="detailId = order.id"><Eye :size="14" aria-hidden="true" /></button></div>
              <p v-if="order.unassignedQuantity > 0" class="map-unassigned">{{ order.unassignedQuantity }} {{ order.unassignedQuantity === 1 ? 'unidade para atribuir' : 'unidades para atribuir' }}</p>
              <div v-if="activeOrder?.id === order.id" class="map-selected-info"><p v-if="!order.trips.length">Aguardando atribuição de entregador.</p><div v-for="trip in order.trips" :key="trip.shiftId + ':' + trip.number" class="map-trip-row"><button class="map-trip-select" type="button" @click="select(trip.shiftId)"><component :is="vehicleIcon(vehicleTypeForShift(trip.shiftId))" :size="14" aria-hidden="true" />Viagem {{ trip.number }} · {{ trip.driverName }}<small>{{ mapStatus[trip.status] }}</small></button><button v-if="can('orders.manage') && trip.status === 'assigned'" class="button secondary danger-text map-trip-withdraw" type="button" :aria-label="`Retirar atribuição da viagem ${trip.number} do pedido #${String(order.number).padStart(6, '0')}`" @click="startWithdrawal(order, trip.number)"><UserMinus :size="14" />Retirar</button></div></div>
            </article>
          </template>
          <template v-else>
            <p v-if="data && !data.drivers.length" class="muted">Nenhum entregador com turno ativo nesta filial.</p>
            <p v-if="data && data.totalDrivers > data.drivers.length" class="muted">Exibindo {{ data.drivers.length }} de {{ data.totalDrivers }} entregadores.</p>
            <article v-for="driver in data?.drivers" :key="driver.shiftId" class="map-list-card" :class="{ selected: selected === driver.shiftId }"><button class="map-item-select" type="button" @click="select(driver.shiftId)"><strong>{{ driver.name }}</strong><small class="vehicle-label"><component :is="vehicleIcon(driver.vehicleType)" :size="18" aria-hidden="true" />{{ driver.vehicle }} · {{ vehicleTypeLabel(driver.vehicleType) }}</small><span class="map-gps-status" :class="{ stale: locationStale(driver.capturedAt, now) }"><LocateFixed :size="14" />{{ driver.position ? `Último GPS ${locationAge(driver.capturedAt, now)}` : 'Aguardando GPS do App' }}</span></button>
              <p v-if="driver.isMocked" class="map-no-point"><AlertTriangle :size="14" />Localização simulada</p>
              <section class="map-driver-cargo" :aria-label="`Carga de ${driver.name}`">
                <details><summary><span class="map-cargo-heading"><Package :size="14" aria-hidden="true" />Carga em Posse</span><span class="map-cargo-count">{{ driver.cargo?.length ? `${driver.cargo.length} ${driver.cargo.length === 1 ? 'produto' : 'produtos'}` : driver.cargo ? 'Sem carga' : 'Indisponível' }}</span><ChevronDown :size="15" class="map-cargo-chevron" aria-hidden="true" /></summary>
                  <div class="map-driver-cargo-body"><ul v-if="driver.cargo?.length"><li v-for="item in driver.cargo" :key="item.productId"><strong>{{ item.productName }}</strong><span class="map-cargo-quantities">{{ cargoQuantities(item.fullQuantity, item.emptyQuantity, item.productKind) }}</span><small v-if="item.reservedFull || item.reservedEmpty">Reservados: {{ cargoQuantities(item.reservedFull, item.reservedEmpty, item.productKind) }}</small></li></ul>
                    <p v-else>{{ driver.cargo ? 'Sem carga em posse.' : 'Carga indisponível nesta consulta. Atualize a operação.' }}</p></div>
                </details>
              </section>
              <section v-if="!driver.pendingCargo || driver.pendingCargo.length > 0" class="map-driver-cargo map-driver-pending" :aria-label="`Pendência de carga de ${driver.name}`">
                <details><summary><span class="map-cargo-heading"><AlertTriangle :size="14" aria-hidden="true" />Pendência de Carga</span><span class="map-cargo-count">{{ driver.pendingCargo?.length ? `${driver.pendingCargo.length} ${driver.pendingCargo.length === 1 ? 'produto' : 'produtos'}` : driver.pendingCargo ? 'Sem pendências' : 'Indisponível' }}</span><ChevronDown :size="15" class="map-cargo-chevron" aria-hidden="true" /></summary>
                  <div class="map-driver-cargo-body"><ul v-if="driver.pendingCargo?.length"><li v-for="item in driver.pendingCargo" :key="item.productId"><strong>{{ item.productName }}</strong><span class="map-cargo-quantities">{{ cargoQuantities(item.missingFull, item.missingEmpty, item.productKind) }}</span></li></ul>
                    <p v-else>{{ driver.pendingCargo ? 'Sem pendência de carga.' : 'Pendência indisponível nesta consulta. Atualize a operação.' }}</p></div>
                </details>
              </section>
              <div v-if="can('inventory.manage')" class="map-driver-actions"><button type="button" class="button secondary" :aria-label="`Carga de ${driver.name}`" @click="openCargo(driver)"><Package :size="14" />Carga</button></div>
              <div v-if="activeDriver?.shiftId === driver.shiftId && activeDriverOrders.length" class="map-selected-info"><button v-for="order in activeDriverOrders" :key="order.id" type="button" @click="select(order.id)"><MapPin :size="14" />#{{ String(order.number).padStart(6, '0') }} · {{ order.customerName }}</button></div>
            </article>
            <p v-if="data?.drivers.length" class="map-cargo-hint">A carga corresponde à última consulta da operação. Use Atualizar para conferir movimentações recentes.</p>
          </template>
        </div>
        </template>
      </aside>
    </div>
  </section>
  <OrderDestinationDialog v-if="editing" :tenant-id="tenantId" :order="editing" :geocoding="data?.geocodingAvailable ?? false" @close="editing = undefined" @saved="editing = undefined; load()" />
  <OrderFormDialog v-if="creating" :unit="creating" @close="creating = undefined" @saved="orderSaved" />
  <OrderDetailsDialog v-if="detailId" :order-id="detailId" @close="detailId = ''" @changed="load()" />
  <OrderAssignmentDialog v-if="withdrawing" :order="withdrawing.order" removing :initial-dispatch-number="withdrawing.dispatchNumber" @close="withdrawing = undefined" @saved="withdrawalSaved" />
  <ShiftCargoDialog v-if="cargoShift" :shift="cargoShift" @close="cargoShift = undefined; load(true)" @changed="load(true)" />
</template>
