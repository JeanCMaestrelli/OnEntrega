<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { ClipboardList, RefreshCw, ChevronLeft, ChevronRight } from '@lucide/vue'
import { api, errorMessage } from '../api'
import { session } from '../session'
import type { Order, OrderEventPage } from '../types'
import { formatPrice } from '../price'
import { formatCustomerPhone } from '../customerPhone'
import { orderDate, orderNumber, orderStatuses, orderSources, paymentTimings, paymentMethods, saleModes } from '../order'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'

const props = defineProps<{ orderId: string }>()
defineEmits<{ close: [] }>()
const base = `/tenants/${session.context!.tenantId}/orders/${props.orderId}`
const order = ref<Order | null>(null), events = ref<OrderEventPage | null>(null)
const loading = ref(true), error = ref(''), page = ref(1)
const pages = computed(() => Math.max(1, Math.ceil((events.value?.total ?? 0) / 20)))
const actions = { created: 'Cadastrado', updated: 'Editado', cancelled: 'Cancelado' }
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
        <div class="dialog-summary-grid">
          <section class="dialog-section"><h3>Cliente e Endereço</h3><div class="dialog-section-body"><p>{{ order.customerName }} · {{ formatCustomerPhone(order.customerPhoneNumber) }}</p><p>{{ order.address.label }} · {{ order.address.addressDetails.street }}, {{ order.address.addressDetails.number }}</p><p>{{ order.address.addressDetails.neighborhood }} · {{ order.address.addressDetails.city }}/{{ order.address.addressDetails.state }} · CEP {{ order.address.addressDetails.postalCode }}</p><p v-if="order.address.complement">{{ order.address.complement }}</p><p v-if="order.address.reference">Referência: {{ order.address.reference }}</p></div></section>
          <section class="dialog-section"><h3>Condições do Pedido</h3><div class="dialog-section-body"><p>{{ orderSources[order.source] }} · {{ paymentTimings[order.paymentTiming] }} · {{ paymentMethods[order.paymentMethod] }}</p><p class="form-hint">Este pedido registra o pagamento combinado; não confirma quitação ou entrega.</p></div></section>
        </div>
        <article v-for="(item, index) in order.items" :key="item.id" class="order-detail-line"><div class="order-line-total"><strong>{{ index + 1 }}. {{ item.productName }}</strong><strong>{{ formatPrice(item.lineTotal) }}</strong></div><p>{{ saleModes.find(m => m.value === item.mode)?.label }} · {{ item.quantity }} × {{ formatPrice(item.unitPrice) }}</p><p>{{ item.instruction }}</p></article>
        <p v-if="order.notes"><strong>Observações:</strong> {{ order.notes }}</p><p v-if="order.cancellationReason"><strong>Motivo do cancelamento:</strong> {{ order.cancellationReason }}</p>
        <div class="order-total"><span>Total do Pedido</span><strong>{{ formatPrice(order.total) }}</strong></div>
        <h3>Histórico do Pedido</h3>
        <div class="table-scroll"><table><thead><tr><th>Versão</th><th>Ação</th><th>Responsável</th><th>Data</th></tr></thead><tbody><tr v-for="event in events?.items" :key="event.id"><td>{{ event.version }}</td><td>{{ actions[event.kind] }}</td><td>{{ event.actorName }}</td><td>{{ orderDate(event.occurredAt) }}</td></tr></tbody></table></div>
        <div v-if="pages > 1" class="customer-pagination"><span>Página {{ page }} de {{ pages }}</span><div class="button-group"><button class="button secondary" :disabled="page <= 1" aria-label="Histórico anterior do pedido" @click="page--"><ChevronLeft :size="16" /> Anterior</button><button class="button secondary" :disabled="page >= pages" aria-label="Próximo histórico do pedido" @click="page++">Próxima <ChevronRight :size="16" /></button></div></div>
      </template>
    </div><div class="dialog-actions company-form-actions"><button class="button secondary" @click="$emit('close')">Cancelar</button></div></div>
  </AppDialog>
</template>
