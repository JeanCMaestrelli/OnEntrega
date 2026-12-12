<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ClipboardList, Plus, Search, Pencil, Eye, RefreshCw, ChevronLeft, ChevronRight, X, Truck } from '@lucide/vue'
import { api, ApiError, errorMessage } from '../api'
import { can, session } from '../session'
import type { Unit, OrderPage, OrderSummary, Order } from '../types'
import { formatPrice } from '../price'
import { formatCustomerPhone } from '../customerPhone'
import { orderStatuses, orderNumber, orderDate, paymentTimings } from '../order'
import AppDialog from '../components/AppDialog.vue'
import OrderFormDialog from '../components/OrderFormDialog.vue'
import OrderDetailsDialog from '../components/OrderDetailsDialog.vue'
import OrderAssignmentDialog from '../components/OrderAssignmentDialog.vue'
import Notice from '../components/Notice.vue'
import OrderDeliveryPendingDialog from '../components/OrderDeliveryPendingDialog.vue'
import OrderObligations from '../components/OrderObligations.vue'
import PaymentLedgerDialog from '../components/PaymentLedgerDialog.vue'
import ContainerLedgerDialog from '../components/ContainerLedgerDialog.vue'

const base = `/tenants/${session.context!.tenantId}`
const route = useRoute()
const router = useRouter()
const units = ref<Unit[]>([]), unitId = ref(''), query = ref(''), status = ref('pending'), page = ref(1), result = ref<OrderPage | null>(null)
const obligation = ref('all'), paymentOrder = ref<OrderSummary | null>(null), containerOrder = ref<OrderSummary | null>(null)
if (typeof route.query.unitId === 'string') unitId.value = route.query.unitId
if (typeof route.query.status === 'string' && ['pending', 'assigned', 'in_delivery', 'delivered', 'cancelled', 'all'].includes(route.query.status)) status.value = route.query.status
if (typeof route.query.obligation === 'string' && ['all', 'any', 'payment', 'containers'].includes(route.query.obligation)) obligation.value = route.query.obligation
const deliveryOrder = ref<OrderSummary | null>(null)
let deliveryHoverTimer: ReturnType<typeof setTimeout> | undefined
function cancelDeliveryPreview() { clearTimeout(deliveryHoverTimer) }
function openDeliveryPreview(order: OrderSummary) { cancelDeliveryPreview(); deliveryOrder.value = order }
function queueDeliveryPreview(order: OrderSummary) {
  cancelDeliveryPreview()
  deliveryHoverTimer = setTimeout(() => {
    if (!document.querySelector('dialog[open]')) openDeliveryPreview(order)
  }, 350)
}
function filterObligations(value: string) { obligation.value = value; status.value = 'all'; query.value = '' }
function obligationChanged() { void load() }
const loading = ref(true), error = ref(''), success = ref(''), formOpen = ref(false), editingId = ref(''), detailId = ref('')
const currentUnit = computed(() => units.value.find(u => u.id === unitId.value))
const pages = computed(() => Math.max(1, Math.ceil((result.value?.total ?? 0) / 20)))
const mayManage = computed(() => can('orders.manage'))
const cancelling = ref<OrderSummary | null>(null), reason = ref(''), operationId = ref(''), saving = ref(false), cancelError = ref(''), conflict = ref(false)
const withdrawing = ref<OrderSummary | null>(null)
function goToAssignment(order: OrderSummary) {
  void router.push({ path: `/empresa/${route.params.tenantId}/mapa`, query: { unitId: unitId.value, assignOrderId: order.id } })
}
async function withdrawalSaved(result: Order) {
  withdrawing.value = null
  if (status.value !== 'all') status.value = result.status
  success.value = 'Atribuição retirada. As quantidades estão disponíveis para redistribuição.'
  await load()
}
const lifetime = new AbortController(); let controller: AbortController | null = null, timer: ReturnType<typeof setTimeout> | undefined, generation = 0
onScopeDispose(() => { lifetime.abort(); controller?.abort(); clearTimeout(timer); cancelDeliveryPreview() })
function queueLoad() { cancelDeliveryPreview(); generation++; controller?.abort(); clearTimeout(timer); loading.value = true; timer = setTimeout(load, 200) }
watch([unitId, query, status, obligation], () => { page.value = 1; queueLoad() }); watch(page, queueLoad)
async function initialize() {
  loading.value = true; error.value = ''
  try {
    units.value = await api<Unit[]>(base + '/units', { signal: lifetime.signal }); unitId.value = units.value.some(u => u.id === unitId.value) ? unitId.value : units.value.find(u => u.isActive)?.id ?? units.value[0]?.id ?? ''; await load()
    if (!error.value && route.query.novo === '1' && mayManage.value && currentUnit.value?.isActive) open()
  }
  catch (e) { if (!lifetime.signal.aborted) error.value = errorMessage(e) }
  finally { if (!lifetime.signal.aborted) loading.value = false }
}
async function load() {
  cancelDeliveryPreview()
  clearTimeout(timer); if (!unitId.value) { loading.value = false; return }
  controller?.abort(); const current = new AbortController(); controller = current; const request = ++generation; loading.value = true; error.value = ''
  try {
    const records = await api<OrderPage>(base + '/orders?' + new URLSearchParams({ unitId: unitId.value, status: status.value, obligation: obligation.value, search: query.value, page: String(page.value), pageSize: '20' }), { signal: current.signal })
    if (request !== generation || lifetime.signal.aborted) return
    result.value = records; if (page.value > pages.value) page.value = pages.value
  } catch (e) { if (!current.signal.aborted && !lifetime.signal.aborted) error.value = errorMessage(e) }
  finally { if (request === generation && !lifetime.signal.aborted) loading.value = false }
}
function open(id = '') { editingId.value = id; formOpen.value = true; success.value = '' }
async function saved() { formOpen.value = false; success.value = editingId.value ? 'Pedido atualizado.' : 'Pedido cadastrado com a situação Aguardando.'; await load() }
function openCancel(order: OrderSummary) { cancelling.value = { ...order }; reason.value = ''; operationId.value = crypto.randomUUID(); cancelError.value = ''; conflict.value = false }
async function refreshCancel() {
  if (!cancelling.value) return
  saving.value = true; cancelError.value = ''
  try { const record = await api<Order>(base + '/orders/' + cancelling.value.id); cancelling.value.version = record.version; cancelling.value.status = record.status; operationId.value = crypto.randomUUID(); conflict.value = record.status !== 'pending'; if (conflict.value) cancelError.value = 'Este pedido não está mais em Aguardando. Atualize os pedidos para conferir a situação.' }
  catch (e) { cancelError.value = errorMessage(e) }
  finally { saving.value = false }
}
async function cancel() {
  if (!cancelling.value) return
  saving.value = true; cancelError.value = ''
  try { await api(base + `/orders/${cancelling.value.id}/cancel`, { method: 'POST', body: { operationId: operationId.value, expectedVersion: cancelling.value.version, reason: reason.value } }); cancelling.value = null; success.value = 'Pedido cancelado. O histórico foi preservado.'; await load() }
  catch (e) { cancelError.value = errorMessage(e); conflict.value = e instanceof ApiError && ['order_version_conflict', 'order_operation_conflict', 'order_not_pending'].includes(e.code ?? '') }
  finally { saving.value = false }
}
onMounted(initialize)
</script>

<template>
  <PageHeading :icon="ClipboardList" title="Pedidos" eyebrow="OPERAÇÃO" description="Registre os pedidos e acompanhe a fila de cada filial."><button v-if="mayManage" class="button primary" :disabled="loading || !!error || !currentUnit?.isActive" @click="open()"><Plus :size="18" /> Novo pedido</button></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <div v-if="result?.obligationsSummary && !loading && !error" class="obligation-shortcuts" aria-label="Pendências da filial">
    <button type="button" class="obligation-shortcut payment" :class="{ selected: obligation === 'payment' }" @click="filterObligations('payment')"><span>Pagamentos Pendentes</span><strong>{{ formatPrice(result.obligationsSummary.pendingPayment) }}</strong><small>{{ result.obligationsSummary.paymentOrders }} {{ result.obligationsSummary.paymentOrders === 1 ? 'pedido' : 'pedidos' }} · Ver todos, inclusive entregues</small></button>
    <button type="button" class="obligation-shortcut containers" :class="{ selected: obligation === 'containers' }" @click="filterObligations('containers')"><span>Recipientes a Devolver</span><strong>{{ result.obligationsSummary.pendingContainers }} recipientes</strong><small>{{ result.obligationsSummary.containerOrders }} {{ result.obligationsSummary.containerOrders === 1 ? 'pedido' : 'pedidos' }} · Ver todos, inclusive entregues</small></button>
  </div>
  <section class="panel orders-panel"><div class="table-toolbar"><h2>Fila de Pedidos</h2><label class="search-input"><Search :size="18" /><input v-model="query" type="search" aria-label="Buscar pedidos" placeholder="Número, cliente ou telefone" /></label></div>
    <div class="platform-user-filters"><label>Filial<select v-model="unitId" aria-label="Filial dos pedidos"><option v-for="unit in units" :key="unit.id" :value="unit.id">{{ unit.name }}{{ unit.isActive ? '' : ' · inativa' }}</option></select></label><label>Situação<select v-model="status" aria-label="Filtrar pedidos por situação"><option value="pending">{{ orderStatuses.pending }}</option><option value="assigned">Atribuídos</option><option value="in_delivery">Em Entrega</option><option value="delivered">Entregues</option><option value="cancelled">Cancelados</option><option value="all">Todos</option></select></label><label>Pendências<select v-model="obligation" aria-label="Filtrar pedidos por pendência" @change="status = 'all'"><option value="all">Todas</option><option value="any">Com qualquer pendência</option><option value="payment">Pagamento pendente</option><option value="containers">Recipientes a devolver</option></select></label><button class="button secondary" :disabled="loading" @click="units.length ? load() : initialize()"><RefreshCw :size="16" /> Atualizar</button></div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando pedidos…</div>
    <div v-else-if="error" class="empty-state"><ClipboardList :size="36" /><h3>Não conseguimos carregar os pedidos</h3><button class="button secondary" @click="initialize">Tentar novamente</button></div>
    <div v-else-if="!units.length" class="empty-state"><h3>Nenhuma filial disponível</h3><p>Cadastre uma filial ou solicite acesso ao responsável da empresa.</p></div>
    <div v-else-if="!result?.items.length" class="empty-state"><ClipboardList :size="36" /><h3>Nenhum pedido nesta lista</h3><p>{{ query || status !== 'pending' ? 'Ajuste os filtros para consultar outros pedidos.' : 'Cadastre o primeiro pedido desta filial.' }}</p></div>
    <div v-else class="table-scroll">
      <table>
        <thead><tr><th>Pedido / Data</th><th>Cliente / Endereço</th><th>Valor / Pagamento</th><th>Pendências</th><th>Situação</th><th><span class="sr-only">Ações</span></th></tr></thead>
        <tbody><tr v-for="order in result.items" :key="order.id">
          <td><strong>{{ orderNumber(order.number) }}</strong><small class="container-detail">{{ orderDate(order.createdAt) }}</small></td>
          <td class="customer-address-summary"><strong>{{ order.customerName }}</strong><small class="container-detail">{{ formatCustomerPhone(order.customerPhoneNumber) }} · {{ order.address }}</small></td>
          <td><strong>{{ formatPrice(order.total) }}</strong><small class="cell-subtitle">{{ paymentTimings[order.paymentTiming] }}</small></td>
          <td><div class="order-pending-icons">
            <button v-if="['assigned', 'in_delivery'].includes(order.status) && (order.deliveryProgress?.pendingQuantity ?? 0) > 0" type="button" class="delivery-pending-icon"
              :aria-label="`Pendência de Entrega: ${order.deliveryProgress!.pendingQuantity} ${order.deliveryProgress!.pendingQuantity === 1 ? 'unidade' : 'unidades'} · Pedido ${orderNumber(order.number)}`"
              aria-haspopup="dialog" :aria-expanded="deliveryOrder?.id === order.id"
              @click="openDeliveryPreview(order)" @mouseenter="queueDeliveryPreview(order)" @mouseleave="cancelDeliveryPreview">
              <Truck :size="18" aria-hidden="true" />
            </button>
            <OrderObligations :balance="order.obligations" compact :payment-action="can('customers.payments.read')" :container-action="can('customers.containers.read')" @payment="paymentOrder = order" @containers="containerOrder = order" />
          </div></td>
          <td><div class="order-status-chips">
            <span class="badge" :class="order.status === 'pending' ? 'positive' : 'muted'">{{ orderStatuses[order.status] }}</span>
            <span v-if="order.assignment?.pendingCargo?.length" class="badge cargo-pending">Pendência de Carga</span>
            <span v-if="['assigned', 'in_delivery'].includes(order.status) && order.unassignedQuantity" class="badge cargo-pending">Falta Distribuir</span>
          </div></td>
          <td><div class="button-group">
            <button v-if="mayManage && order.status === 'pending'" class="button primary" :disabled="!currentUnit?.isActive" :aria-label="`Atribuir pedido ${orderNumber(order.number)}`" @click="goToAssignment(order)">Atribuir</button>
            <button v-if="mayManage && ['assigned', 'in_delivery'].includes(order.status) && order.unassignedQuantity" class="button primary" :aria-label="`Atribuir nova viagem do pedido ${orderNumber(order.number)}`" @click="goToAssignment(order)">Nova Viagem</button>
            <button v-if="mayManage && ['assigned', 'in_delivery'].includes(order.status) && order.dispatches?.some(d => d.status === 'assigned')" class="button secondary" :aria-label="`Retirar atribuição do pedido ${orderNumber(order.number)}`" @click="withdrawing = order">Retirar Atribuição</button>
            <button class="button secondary" :aria-label="`Detalhes do pedido ${orderNumber(order.number)}`" @click="detailId = order.id"><Eye :size="16" /> Detalhes</button>
            <button v-if="mayManage && order.status === 'pending'" class="button secondary" :disabled="!currentUnit?.isActive" :aria-label="`Editar pedido ${orderNumber(order.number)}`" @click="open(order.id)"><Pencil :size="16" /> Editar</button>
            <button v-if="mayManage && order.status === 'pending'" class="button secondary danger-text" :aria-label="`Cancelar pedido ${orderNumber(order.number)}`" @click="openCancel(order)"><X :size="16" /> Cancelar</button>
          </div></td>
        </tr></tbody>
      </table>
    </div>
    <footer v-if="!loading && !error && units.length" class="table-footer customer-pagination"><span>{{ result?.total ?? 0 }} pedidos · Página {{ page }} de {{ pages }}</span><div class="button-group"><button class="button secondary" aria-label="Página anterior de pedidos" :disabled="page <= 1" @click="page--"><ChevronLeft :size="16" /> Anterior</button><button class="button secondary" aria-label="Próxima página de pedidos" :disabled="page >= pages" @click="page++">Próxima <ChevronRight :size="16" /></button></div></footer>
  </section>
  <OrderFormDialog v-if="formOpen && currentUnit" :unit="currentUnit" :order-id="editingId || undefined" @close="formOpen = false" @saved="saved" />
  <OrderDetailsDialog v-if="detailId" :order-id="detailId" @close="detailId = ''" @changed="obligationChanged" />
  <OrderDeliveryPendingDialog v-if="deliveryOrder" :key="deliveryOrder.id" :summary="deliveryOrder" @close="deliveryOrder = null" />
  <PaymentLedgerDialog v-if="paymentOrder" :customer="{ id: paymentOrder.customerId, name: paymentOrder.customerName }" :initial-unit-id="unitId" :order-id="paymentOrder.id" @close="paymentOrder = null" @changed="obligationChanged" />
  <ContainerLedgerDialog v-if="containerOrder" :customer="{ id: containerOrder.customerId, name: containerOrder.customerName }" :initial-unit-id="unitId" :order-id="containerOrder.id" @close="containerOrder = null" @changed="obligationChanged" />
  <OrderAssignmentDialog v-if="withdrawing" :order="withdrawing" removing @close="withdrawing = null" @saved="withdrawalSaved" />
  <AppDialog :icon="ClipboardList" tone="danger" v-if="cancelling" title="Cancelar Pedido" :description="orderNumber(cancelling.number) + ' · ' + cancelling.customerName" :busy="saving" @close="cancelling = null"><form class="company-form" @submit.prevent="cancel"><div class="form dialog-body company-form-fields"><Notice :message="cancelError" /><p class="form-hint">O pedido sairá da fila de distribuição. Seu histórico será preservado.</p><label>Motivo do cancelamento<textarea v-model="reason" v-uppercase required minlength="3" maxlength="500" rows="2" :disabled="saving || conflict" autofocus /></label></div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="cancelling = null">Cancelar</button><button v-if="conflict" type="button" class="button secondary" :disabled="saving" @click="refreshCancel">Carregar versão atual</button><button v-else class="button danger" :disabled="saving">{{ saving ? 'Cancelando…' : 'Confirmar cancelamento' }}</button></div></form></AppDialog>
</template>
