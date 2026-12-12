<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { Banknote, RefreshCw, ChevronLeft, ChevronRight } from '@lucide/vue'
import { api, ApiError, errorMessage } from '../api'
import { can, session } from '../session'
import type { Unit, CustomerPaymentPage, CustomerPaymentOrder, PaymentReceiptPage } from '../types'
import { formatPrice, parsePrice, priceInput } from '../price'
import { orderNumber, orderDate, orderStatuses, paymentMethods } from '../order'
import AppDialog from './AppDialog.vue'
import MoneyInput from './MoneyInput.vue'
import Notice from './Notice.vue'

const props = defineProps<{ customer: { id: string; name: string }; initialUnitId?: string; orderId?: string }>()
const emit = defineEmits<{ close: []; changed: [] }>()
const root = `/tenants/${session.context!.tenantId}`, base = `${root}/customers/${props.customer.id}/payments`
const units = ref<Unit[]>([]), unitId = ref(''), tab = ref('pending'), page = ref(1)
const focusedOrder = ref(props.orderId ?? '')
const result = ref<CustomerPaymentPage | null>(null), history = ref<PaymentReceiptPage | null>(null)
const loading = ref(true), initializing = ref(true), saving = ref(false), error = ref(''), formError = ref(''), success = ref('')
const selected = ref<CustomerPaymentOrder | null>(null), amount = ref(''), method = ref('pix'), notes = ref('')
const submitted = ref(false), conflict = ref(false), operationId = ref('')
const total = computed(() => (tab.value === 'history' ? history.value?.total : result.value?.total) ?? 0)
const pages = computed(() => Math.max(1, Math.ceil(total.value / 20)))
const lifetime = new AbortController(); let controller: AbortController | null = null, generation = 0
onScopeDispose(() => { lifetime.abort(); controller?.abort() })
watch([unitId, tab, focusedOrder], () => { page.value = 1; if (!initializing.value) void load() })
watch(page, () => { if (!initializing.value) void load() })
async function initialize() {
  initializing.value = true; error.value = ''
  try {
    units.value = await api<Unit[]>(root + '/units', { signal: lifetime.signal })
    unitId.value = units.value.find(u => u.id === props.initialUnitId)?.id ?? units.value[0]?.id ?? ''
  } catch (e) { if (!lifetime.signal.aborted) error.value = errorMessage(e) }
  finally { initializing.value = false; loading.value = false }
  if (!error.value) await load()
}
async function load() {
  if (!unitId.value || lifetime.signal.aborted) return
  controller?.abort(); const current = new AbortController(); controller = current; const request = ++generation
  loading.value = true; error.value = ''
  const params = new URLSearchParams({ unitId: unitId.value, page: String(page.value), pageSize: '20' })
  if (focusedOrder.value) params.set('orderId', focusedOrder.value)
  try {
    const [orders, receipts] = await Promise.all([
      api<CustomerPaymentPage>(base + '?' + new URLSearchParams({ unitId: unitId.value, status: tab.value === 'all' ? 'all' : 'pending', page: String(tab.value === 'history' ? 1 : page.value), pageSize: '20', ...(focusedOrder.value ? { orderId: focusedOrder.value } : {}) }), { signal: current.signal }),
      api<PaymentReceiptPage>(base + '/history?' + params, { signal: current.signal }),
    ])
    if (request !== generation || lifetime.signal.aborted) return
    result.value = orders; history.value = receipts
    if (page.value > pages.value) page.value = pages.value
  } catch (e) { if (!current.signal.aborted && !lifetime.signal.aborted) error.value = errorMessage(e) }
  finally { if (request === generation && !lifetime.signal.aborted) loading.value = false }
}
function open(order: CustomerPaymentOrder) {
  selected.value = order; amount.value = priceInput(order.pendingPayment); method.value = 'pix'; notes.value = ''
  operationId.value = crypto.randomUUID(); submitted.value = false; conflict.value = false; formError.value = ''; success.value = ''
}
async function back() { selected.value = null; formError.value = ''; await load() }
async function save() {
  if (!selected.value) return
  const value = parsePrice(amount.value)
  if (value === null || value > selected.value.pendingPayment) { formError.value = 'Informe um valor positivo de até ' + formatPrice(selected.value.pendingPayment) + ', com no máximo duas casas decimais.'; return }
  submitted.value = true; saving.value = true; formError.value = ''
  try {
    await api(`${root}/orders/${selected.value.id}/payments`, { method: 'POST', body: { operationId: operationId.value, amount: value, expectedPendingPayment: selected.value.pendingPayment, method: method.value, notes: notes.value } })
    selected.value = null; success.value = 'Recebimento registrado. O saldo do cliente foi atualizado.'; emit('changed'); await load()
  } catch (e) {
    formError.value = errorMessage(e)
    conflict.value = e instanceof ApiError && e.status === 409
    if (e instanceof ApiError && e.status === 400) submitted.value = false
  } finally { saving.value = false }
}
onMounted(initialize)
</script>

<template>
  <AppDialog :icon="Banknote" :title="selected ? 'Registrar Recebimento' : 'Pagamentos do Cliente'" :description="customer.name" :busy="saving" class="payment-ledger-dialog" @close="emit('close')">
    <form class="company-form" @submit.prevent="save">
      <div class="dialog-body company-form-fields form">
        <Notice :message="error" /><Notice :message="formError" /><Notice :message="success" kind="success" />
        <template v-if="selected">
          <section class="dialog-section"><h3>{{ orderNumber(selected.number) }} · {{ units.find(u => u.id === unitId)?.name }}</h3><div class="dialog-section-body payment-overview"><div><span>Valor Entregue</span><strong>{{ formatPrice(selected.deliveredAmount) }}</strong></div><div><span>Já Recebido</span><strong>{{ formatPrice(selected.receivedAmount) }}</strong></div><div class="payment-outstanding"><span>Saldo a Receber</span><strong>{{ formatPrice(selected.pendingPayment) }}</strong></div></div></section>
          <p class="form-hint">Confirme somente um pagamento já recebido. O lançamento reduz o saldo deste pedido e mantém o histórico dos recebimentos.</p>
          <label>Valor recebido (R$)<MoneyInput v-model="amount" required :disabled="saving || submitted" autofocus /></label>
          <label>Forma de recebimento<select v-model="method" required :disabled="saving || submitted"><option value="pix">Pix</option><option value="cash">Dinheiro</option><option value="card">Cartão</option></select></label>
          <label>Observação do recebimento<textarea v-model="notes" v-uppercase required minlength="3" maxlength="500" rows="2" placeholder="Ex.: Pagamento recebido na central" :disabled="saving || submitted" /></label>
          <p v-if="conflict" class="form-hint">Volte ao extrato para conferir o saldo e o histórico atualizados antes de registrar outro recebimento.</p>
          <p v-else-if="submitted && formError" class="form-hint">Tentar novamente reenvia o mesmo lançamento, sem duplicar o recebimento.</p>
        </template>
        <template v-else>
          <div class="container-ledger-controls"><label>Filial<select v-model="unitId" aria-label="Filial dos pagamentos" :disabled="initializing || loading || !!focusedOrder"><option v-for="unit in units" :key="unit.id" :value="unit.id">{{ unit.name }}{{ unit.isActive ? '' : ' · inativa' }}</option></select></label><button type="button" class="button secondary" :disabled="loading" @click="units.length ? load() : initialize()"><RefreshCw :size="16" /> Atualizar</button></div>
          <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando pagamentos…</div>
          <template v-else-if="!error && units.length && result">
            <div class="payment-balance-banner"><div><span>Saldo a Receber nesta Filial</span><strong>{{ formatPrice(result.pendingPayment) }}</strong></div><span>{{ result.pendingOrders }} {{ result.pendingOrders === 1 ? 'pedido pendente' : 'pedidos pendentes' }}</span></div>
            <p class="form-hint">O saldo considera somente os produtos já entregues, descontando o que foi recebido pelo entregador e os recebimentos posteriores da central.</p>
            <div v-if="focusedOrder" class="container-ledger-controls"><span class="form-hint">Exibindo somente o pedido selecionado.</span><button type="button" class="button secondary" @click="focusedOrder = ''">Ver todos os pedidos do cliente</button></div>
            <div class="tabs" aria-label="Listas de pagamentos"><button type="button" :class="{ selected: tab === 'pending' }" @click="tab = 'pending'">A Receber</button><button type="button" :class="{ selected: tab === 'all' }" @click="tab = 'all'">Todos os Pedidos</button><button type="button" :class="{ selected: tab === 'history' }" @click="tab = 'history'">Recebimentos na Central</button></div>
            <template v-if="tab !== 'history'">
              <p v-if="!result.items.length" class="empty-state">Nenhum pedido {{ tab === 'pending' ? 'com pagamento pendente' : 'com entrega registrada' }} nesta filial.</p>
              <div v-else class="table-scroll"><table><thead><tr><th>Pedido / Entrega</th><th>Entregue</th><th>Recebido</th><th>A Receber</th><th><span class="sr-only">Ações</span></th></tr></thead><tbody><tr v-for="record in result.items" :key="record.id" :class="{ 'payment-target-order': record.id === orderId }"><td><strong>{{ orderNumber(record.number) }}</strong><small class="cell-subtitle">{{ orderStatuses[record.status] }} · {{ orderDate(record.createdAt) }}</small></td><td>{{ formatPrice(record.deliveredAmount) }}</td><td>{{ formatPrice(record.receivedAmount) }}</td><td><strong :class="{ 'payment-pending-text': record.pendingPayment > 0 }">{{ formatPrice(record.pendingPayment) }}</strong></td><td><button v-if="can('customers.payments.manage') && record.pendingPayment > 0" type="button" class="button primary" :aria-label="`Receber pagamento do pedido ${orderNumber(record.number)}`" @click="open(record)">Registrar Recebimento</button><span v-else-if="!record.pendingPayment" class="badge positive">Pago</span></td></tr></tbody></table></div>
            </template>
            <template v-else><p class="form-hint">Recebimentos posteriores à entrega, com data, responsável e forma de pagamento. Os valores recebidos pelo entregador permanecem nos detalhes de cada viagem.</p><p v-if="!history?.items.length" class="empty-state">Nenhum recebimento registrado na central.</p><div v-else class="table-scroll"><table><thead><tr><th>Pedido / Data</th><th>Recebido</th><th>Forma</th><th>Responsável / Observação</th></tr></thead><tbody><tr v-for="receipt in history.items" :key="receipt.id"><td>{{ orderNumber(receipt.orderNumber) }}<small class="cell-subtitle">{{ orderDate(receipt.receivedAt) }}</small></td><td><strong>{{ formatPrice(receipt.amount) }}</strong></td><td>{{ paymentMethods[receipt.method] }}</td><td>{{ receipt.actorName }}<small class="cell-subtitle">{{ receipt.notes }}</small></td></tr></tbody></table></div></template>
            <div class="customer-pagination"><span>{{ total }} registros · Página {{ page }} de {{ pages }}</span><div class="button-group"><button type="button" class="button secondary" aria-label="Página anterior de pagamentos" :disabled="page <= 1" @click="page--"><ChevronLeft :size="16" /> Anterior</button><button type="button" class="button secondary" aria-label="Próxima página de pagamentos" :disabled="page >= pages" @click="page++">Próxima <ChevronRight :size="16" /></button></div></div>
          </template>
          <p v-else-if="!error" class="empty-state">Nenhuma filial disponível para consulta.</p>
        </template>
      </div>
      <div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="emit('close')">Cancelar</button><button v-if="selected" type="button" class="button secondary" :disabled="saving" @click="back">Voltar ao extrato</button><button v-if="selected" class="button primary" :disabled="saving || conflict">{{ saving ? 'Registrando…' : submitted && formError ? 'Tentar novamente' : 'Confirmar recebimento' }}</button></div>
    </form>
  </AppDialog>
</template>
