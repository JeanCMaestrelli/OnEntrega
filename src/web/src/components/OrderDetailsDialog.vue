<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { ClipboardList, RefreshCw, ChevronLeft, ChevronRight } from '@lucide/vue'
import { api, errorMessage } from '../api'
import { can, session } from '../session'
import type { Order, OrderEventPage } from '../types'
import { formatPrice } from '../price'
import { formatCustomerPhone } from '../customerPhone'
import { orderDate, orderNumber, orderStatuses, orderSources, paymentTimings, paymentMethods, saleModes } from '../order'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'
import OrderCargoPending from './OrderCargoPending.vue'
import OrderDeliveryProgress from './OrderDeliveryProgress.vue'
import OrderDispatchItems from './OrderDispatchItems.vue'
import OrderObligations from './OrderObligations.vue'
import PaymentLedgerDialog from './PaymentLedgerDialog.vue'
import ContainerLedgerDialog from './ContainerLedgerDialog.vue'

const props = defineProps<{ orderId: string }>()
const emit = defineEmits<{ close: []; changed: [] }>()
const paymentOpen = ref(false), containersOpen = ref(false)
async function obligationChanged() { emit('changed'); await load() }
const base = `/tenants/${session.context!.tenantId}/orders/${props.orderId}`
const order = ref<Order | null>(null), events = ref<OrderEventPage | null>(null)
const loading = ref(true), error = ref(''), page = ref(1)
const pages = computed(() => Math.max(1, Math.ceil((events.value?.total ?? 0) / 20)))
const orderedQuantity = computed(() => order.value?.items.reduce((sum, i) => sum + i.quantity, 0) ?? 0)
const deliveredQuantity = computed(() => order.value?.dispatches?.reduce((sum, d) => sum + (d.outcome?.reduce((n, i) => n + i.deliveredQuantity, 0) ?? 0), 0) ?? 0)
const actions = { created: 'Cadastrado', updated: 'Editado', cancelled: 'Cancelado', assigned: 'Atribuído', unassigned: 'Atribuição Retirada', started: 'Entrega Iniciada', delivered: 'Entrega Registrada', located: 'Destino Confirmado' }
let controller: AbortController | null = null, disposed = false
onScopeDispose(() => { disposed = true; controller?.abort() })
async function load() {
  controller?.abort(); const current = new AbortController(); controller = current; loading.value = true; error.value = ''
  try {
    const [record, history] = await Promise.all([api<Order>(base, { signal: current.signal }), api<OrderEventPage>(base + '/events?summaryOnly=true&page=' + page.value, { signal: current.signal })])
    if (disposed || current.signal.aborted) return
    order.value = record; events.value = history
  } catch (e) { if (!disposed && !current.signal.aborted) error.value = errorMessage(e) }
  finally { if (!disposed && !current.signal.aborted) loading.value = false }
}
watch(page, load); onMounted(load)
</script>

<template>
  <AppDialog :icon="ClipboardList" :title="order ? 'Pedido ' + orderNumber(order.number) : 'Detalhes do Pedido'" :description="order?.customerName" class="order-dialog" @close="$emit('close')">
    <div class="company-form"><div class="dialog-body company-form-fields form">
      <Notice :message="error" />
      <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando pedido…</div>
      <div v-else-if="error"><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
      <template v-else-if="order">
        <div class="order-detail-top"><span class="badge" :class="order.status === 'pending' ? 'positive' : 'muted'">{{ orderStatuses[order.status] }}</span><span>Versão {{ order.version }} · {{ orderDate(order.updatedAt) }}</span></div>
        <section v-if="order.obligations && order.obligations.deliveredAmount > 0" class="dialog-section" aria-label="Pendências Atuais"><h3>Pendências Atuais</h3><div class="dialog-section-body"><OrderObligations :balance="order.obligations" :payment-action="can('customers.payments.read')" :container-action="can('customers.containers.read')" @payment="paymentOpen = true" @containers="containersOpen = true" /><p class="form-hint">Valor entregue: {{ formatPrice(order.obligations.deliveredAmount) }} · Total recebido: {{ formatPrice(order.obligations.receivedAmount) }}. As pendências são independentes da situação da entrega.</p><button v-if="can('customers.payments.read')" type="button" class="button secondary" @click="paymentOpen = true">Consultar recebimentos</button></div></section>
        <section v-if="order.dispatches?.length" class="dialog-section"><h3>Progresso da Entrega</h3><OrderDeliveryProgress v-if="order.deliveryProgress" :progress="order.deliveryProgress" /><p v-else>{{ deliveredQuantity }} de {{ orderedQuantity }} unidades entregues · {{ orderedQuantity - deliveredQuantity }} pendentes</p><p v-if="order.status === 'in_delivery' && deliveredQuantity < orderedQuantity" class="form-hint">O pedido permanece Em Entrega até a conclusão de todos os itens. Após cada entrega parcial, o saldo fica preparado em outra viagem do mesmo entregador; retire a atribuição dessa viagem para redistribuir a outro entregador da filial.</p></section>
        <section v-for="dispatch in order.dispatches" :key="dispatch.id" class="dialog-section" :aria-label="`Viagem ${dispatch.number} · ${dispatch.assignment.driverName}`">
          <h3>Viagem {{ dispatch.number }} · {{ dispatch.assignment.driverName }}</h3>
          <p><span class="badge positive">{{ dispatch.status === 'delivered' ? 'Viagem Concluída' : orderStatuses[dispatch.status] }}</span></p>
          <p>{{ dispatch.assignment.vehicleName }} · {{ dispatch.assignment.vehiclePlate }} · {{ orderDate(dispatch.assignment.assignedAt) }}</p>
          <OrderDispatchItems :dispatch="dispatch" />
          <OrderCargoPending :items="dispatch.assignment.pendingCargo ?? []" />
          <template v-if="dispatch.status === 'delivered'">
            <div class="dispatch-receipt"><h4>Recebimento da Viagem</h4><p><strong>Valor Entregue:</strong> {{ formatPrice(dispatch.deliveredAmount) }} · <strong>Recebido na Viagem:</strong> {{ formatPrice(dispatch.paidAmount) }}{{ dispatch.paymentMethod ? ' · ' + paymentMethods[dispatch.paymentMethod] : '' }}</p>
            <p><strong>Deixado para Pagar Depois nesta Viagem:</strong> {{ formatPrice(dispatch.deliveredAmount - dispatch.paidAmount) }}</p>
            <p class="form-hint">Registro da entrega. Consulte Pendências Atuais para o saldo após recebimentos na central.</p><p v-if="dispatch.deliveredAt">Registrado em {{ orderDate(dispatch.deliveredAt) }}</p></div>
          </template>
          <p v-else class="form-hint">{{ dispatch.status === 'in_delivery' ? 'Entrega iniciada; aguardando a confirmação dos itens entregues.' : 'Viagem programada. A entrega ainda não foi confirmada.' }}</p>
        </section>
        <section v-if="order.dispatches?.length && order.unassignedItems?.length" class="dialog-section order-cargo-pending"><h3>Falta Distribuir</h3><p>Programe outra viagem com o mesmo entregador ou outro desta filial:</p><p v-for="item in order.unassignedItems" :key="item.orderItemId">{{ item.quantity }} × {{ item.productName }} · {{ saleModes.find(m => m.value === item.mode)?.label }}</p></section>
        <div class="dialog-summary-grid">
          <section class="dialog-section"><h3>Cliente e Endereço</h3><div class="dialog-section-body"><p>{{ order.customerName }} · {{ formatCustomerPhone(order.customerPhoneNumber) }}</p><p>{{ order.address.label }} · {{ order.address.addressDetails.street }}, {{ order.address.addressDetails.number }}</p><p>{{ order.address.addressDetails.neighborhood }} · {{ order.address.addressDetails.city }}/{{ order.address.addressDetails.state }} · CEP {{ order.address.addressDetails.postalCode }}</p><p v-if="order.address.complement">{{ order.address.complement }}</p><p v-if="order.address.reference">Referência: {{ order.address.reference }}</p></div></section>
          <section class="dialog-section"><h3>Condições do Pedido</h3><div class="dialog-section-body"><p>{{ orderSources[order.source] }} · {{ paymentTimings[order.paymentTiming] }} · {{ paymentMethods[order.paymentMethod] }}</p><p class="form-hint">Este pedido registra o pagamento combinado; não confirma quitação ou entrega.</p></div></section>
        </div>
        <article v-for="(item, index) in order.items" :key="item.id" class="order-detail-line"><div class="order-line-total"><strong>{{ index + 1 }}. {{ item.productName }}</strong><strong>{{ formatPrice(item.lineTotal) }}</strong></div><p>{{ saleModes.find(m => m.value === item.mode)?.label }} · {{ item.quantity }} × {{ formatPrice(item.unitPrice) }}</p><p>{{ item.instruction }}</p></article>
        <p v-if="order.notes"><strong>Observações:</strong> {{ order.notes }}</p><p v-if="order.cancellationReason"><strong>Motivo do cancelamento:</strong> {{ order.cancellationReason }}</p>
        <div class="order-total"><span>Total do Pedido</span><strong>{{ formatPrice(order.total) }}</strong></div>
        <h3>Histórico do Pedido</h3>
        <div class="table-scroll"><table><thead><tr><th>Versão</th><th>Ação</th><th>Responsável</th><th>Data</th></tr></thead><tbody><tr v-for="event in events?.items" :key="event.id"><td>{{ event.version }}</td><td>{{ actions[event.kind] }}<small v-if="event.reason" class="cell-subtitle">{{ event.reason }}</small></td><td>{{ event.actorName }}</td><td>{{ orderDate(event.occurredAt) }}</td></tr></tbody></table></div>
        <div v-if="pages > 1" class="customer-pagination"><span>Página {{ page }} de {{ pages }}</span><div class="button-group"><button class="button secondary" :disabled="page <= 1" aria-label="Histórico anterior do pedido" @click="page--"><ChevronLeft :size="16" /> Anterior</button><button class="button secondary" :disabled="page >= pages" aria-label="Próximo histórico do pedido" @click="page++">Próxima <ChevronRight :size="16" /></button></div></div>
      </template>
    </div><div class="dialog-actions company-form-actions"><button class="button secondary" @click="$emit('close')">Cancelar</button></div></div>
  </AppDialog>
  <PaymentLedgerDialog v-if="paymentOpen && order" :customer="{ id: order.customerId, name: order.customerName }" :initial-unit-id="order.unitId" :order-id="order.id" @close="paymentOpen = false" @changed="obligationChanged" />
  <ContainerLedgerDialog v-if="containersOpen && order" :customer="{ id: order.customerId, name: order.customerName }" :initial-unit-id="order.unitId" :order-id="order.id" @close="containersOpen = false" @changed="obligationChanged" />
</template>
