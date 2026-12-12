<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref } from 'vue'
import { Wallet, ShoppingBag, Banknote, Clock, RefreshCw, CalendarDays, Eye, ChevronLeft, ChevronRight, Info } from '@lucide/vue'
import { api, errorMessage } from '../api'
import { currentTenant, session } from '../session'
import { formatPrice } from '../price'
import { orderNumber } from '../order'
import { businessToday, financeRange, financeBuckets, validFinanceRange } from '../finance'
import type { FinancePreset, FinanceView, FinanceDay } from '../finance'
import type { FinanceReport } from '../types'
import PageHeading from '../components/PageHeading.vue'
import Notice from '../components/Notice.vue'
import OrderDetailsDialog from '../components/OrderDetailsDialog.vue'

const tenantId = session.context!.tenantId
const today = ref(businessToday()), preset = ref<FinancePreset>('month')
const initial = financeRange('month', today.value)
const from = ref(initial.from), to = ref(initial.to), unitId = ref('')
const applied = ref({ ...initial, unitId: '' })
const data = ref<FinanceReport | null>(null), units = ref<FinanceReport['units']>([])
const loading = ref(true), error = ref(''), detailId = ref('')
const view = ref<FinanceView>('sales')
let controller: AbortController | null = null, disposed = false
onScopeDispose(() => { disposed = true; controller?.abort() })
const presets: { key: FinancePreset; label: string }[] = [
  { key: 'day', label: 'Hoje' }, { key: 'week', label: 'Esta Semana' }, { key: 'month', label: 'Este Mês' },
  { key: 'year', label: 'Este Ano' }, { key: 'custom', label: 'Personalizado' },
]
const views: { key: FinanceView; label: string }[] = [{ key: 'sales', label: 'Vendas' }, { key: 'receipts', label: 'Recebimentos' }, { key: 'receivables', label: 'A Receber' }]
const methods: Record<string, string> = { cash: 'Dinheiro', pix: 'Pix', card: 'Cartão' }
const dateLabel = (date: string) => new Intl.DateTimeFormat('pt-BR', { timeZone: 'UTC' }).format(new Date(date + 'T12:00:00Z'))
const orderDate = (date: string) => new Intl.DateTimeFormat('pt-BR', { timeZone: 'America/Sao_Paulo', dateStyle: 'short', timeStyle: 'short' }).format(new Date(date))
const period = computed(() => data.value ? `${dateLabel(data.value.from)} a ${dateLabel(data.value.to)}` : '')
const updatedAt = computed(() => data.value ? new Intl.DateTimeFormat('pt-BR', { timeZone: 'America/Sao_Paulo', hour: '2-digit', minute: '2-digit' }).format(new Date(data.value.generatedAt)) : '')
const buckets = computed(() => financeBuckets(data.value?.days ?? []))
const monthly = computed(() => (data.value?.days.length ?? 0) > 31)
const maxBar = computed(() => Math.max(1, ...buckets.value.flatMap(day => [day.sales, day.received])))
const hasMovement = computed(() => data.value && (data.value.summary.sales > 0 || data.value.summary.received > 0))
const pages = computed(() => data.value ? Math.max(1, Math.ceil(data.value.total / data.value.pageSize)) : 1)
const tableHint = computed(() => view.value === 'receivables'
  ? 'Entregas ainda não pagas até o fim do período, incluindo vendas anteriores.'
  : view.value === 'receipts' ? 'Pagamentos registrados no período, inclusive de vendas anteriores.'
  : 'Cada linha representa uma entrega realizada. Entregas parciais aparecem separadamente.')
function bucketLabel(date: string) {
  return new Intl.DateTimeFormat('pt-BR', { timeZone: 'UTC', ...(monthly.value ? { month: 'short', year: '2-digit' } : { day: '2-digit', month: '2-digit' }) }).format(new Date(date + 'T12:00:00Z'))
}
function bucketDescription(day: FinanceDay) { return `${bucketLabel(day.date)}: vendas ${formatPrice(day.sales)}; recebimentos ${formatPrice(day.received)}.` }
async function load(filters = applied.value, nextView = view.value, page = 1) {
  controller?.abort(); const current = new AbortController(); controller = current
  loading.value = true; error.value = ''; view.value = nextView
  try {
    const params = new URLSearchParams({ from: filters.from, to: filters.to, view: nextView, page: String(page), pageSize: '20' })
    if (filters.unitId) params.set('unitId', filters.unitId)
    const result = await api<FinanceReport>(`/tenants/${tenantId}/finance?${params}`, { signal: current.signal })
    if (disposed || current.signal.aborted) return
    data.value = result; units.value = result.units; applied.value = { ...filters }
  } catch (e) { if (!disposed && !current.signal.aborted) { data.value = null; error.value = errorMessage(e) } }
  finally { if (!disposed && !current.signal.aborted) loading.value = false }
}
function apply() {
  today.value = businessToday()
  if (!validFinanceRange(from.value, to.value, today.value)) {
    error.value = 'Escolha uma data inicial e final válidas, sem datas futuras, com no máximo 366 dias.'
    return
  }
  void load({ from: from.value, to: to.value, unitId: unitId.value })
}
function choosePreset(key: FinancePreset) {
  preset.value = key; today.value = businessToday()
  if (key !== 'custom') { const range = financeRange(key, today.value); from.value = range.from; to.value = range.to; apply() }
}
function refresh() {
  if (preset.value !== 'custom') {
    const range = financeRange(preset.value, businessToday())
    from.value = range.from; to.value = range.to
  }
  apply()
}
onMounted(() => load())
</script>

<template>
  <PageHeading :icon="Wallet" title="Financeiro" :eyebrow="currentTenant?.name" description="Acompanhe suas vendas, os recebimentos e o que falta receber.">
    <button type="button" class="button secondary" :disabled="loading" @click="refresh"><RefreshCw :size="16" :class="{ spinning: loading }" /> Atualizar</button>
  </PageHeading>
  <div class="finance-page">
    <section class="panel finance-filters" aria-label="Filtros do financeiro">
      <div class="finance-presets" aria-label="Períodos rápidos"><button v-for="option in presets" :key="option.key" type="button" :aria-pressed="preset === option.key" :disabled="loading" @click="choosePreset(option.key)">{{ option.label }}</button></div>
      <form class="finance-filter-fields" @submit.prevent="apply">
        <label>Filial<select v-model="unitId" :disabled="loading" aria-label="Filial do financeiro"><option value="">Todas as Filiais Autorizadas</option><option v-for="unit in units" :key="unit.id" :value="unit.id">{{ unit.name }}{{ unit.isActive ? '' : ' · inativa' }}</option></select></label>
        <label>Data Inicial<input v-model="from" type="date" min="2000-01-01" :max="today" required :disabled="loading" @input="preset = 'custom'" /></label>
        <label>Data Final<input v-model="to" type="date" :min="from || '2000-01-01'" :max="today" required :disabled="loading" @input="preset = 'custom'" /></label>
        <button type="submit" class="button primary" :disabled="loading"><CalendarDays :size="16" /> Aplicar</button>
      </form>
      <p v-if="preset === 'custom'" class="finance-range-hint">Consulte até 366 dias por vez, sem datas futuras.</p>
    </section>
    <Notice :message="error" />
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando o financeiro…</div>
    <div v-else-if="!data" class="panel empty-state"><Wallet :size="30" /><h2>Não foi possível carregar o financeiro</h2><p>Confira o período e atualize para tentar novamente.</p></div>
    <template v-else>
      <div class="finance-period"><span><CalendarDays :size="15" /> {{ period }} <span>· Horário de Brasília</span></span><small>Atualizado às {{ updatedAt }}</small></div>
      <section class="finance-metrics" aria-label="Resumo financeiro">
        <button type="button" class="finance-metric sales" @click="load(applied, 'sales')"><span class="finance-metric-title">Vendas do Período <ShoppingBag :size="19" /></span><strong>{{ formatPrice(data.summary.sales) }}</strong><small>{{ data.summary.orders }} {{ data.summary.orders === 1 ? 'pedido com entrega realizada' : 'pedidos com entregas realizadas' }}</small></button>
        <button type="button" class="finance-metric received" @click="load(applied, 'receipts')"><span class="finance-metric-title">Recebido no Período <Banknote :size="19" /></span><strong>{{ formatPrice(data.summary.received) }}</strong><small>Pagamentos na entrega e na central</small></button>
        <button type="button" class="finance-metric pending" @click="load(applied, 'receivables')"><span class="finance-metric-title">Saldo a Receber <Clock :size="19" /></span><strong>{{ formatPrice(data.summary.receivable) }}</strong><small>{{ data.summary.pendingOrders }} {{ data.summary.pendingOrders === 1 ? 'pedido pendente' : 'pedidos pendentes' }} até {{ dateLabel(data.to) }}</small></button>
      </section>
      <div class="finance-explanation"><Info :size="16" /><p>O saldo a receber inclui vendas anteriores: <strong>{{ formatPrice(data.summary.openingReceivable) }}</strong> no início do período + vendas − recebimentos. Somente produtos efetivamente entregues entram nas vendas.</p></div>
      <div class="finance-analysis">
        <section class="panel finance-evolution" aria-label="Evolução das vendas e recebimentos">
          <header class="panel-header"><div><h2>Vendas e Recebimentos</h2><p>{{ monthly ? 'Comparativo mensal dentro do período selecionado.' : 'Comparativo diário do período selecionado.' }}</p></div><div class="finance-legend"><span><i class="sales" /> Vendas</span><span><i class="received" /> Recebimentos</span></div></header>
          <div v-if="!hasMovement" class="finance-empty"><CalendarDays :size="26" /><strong>Nenhuma movimentação no período</strong><p>As entregas e os pagamentos registrados aparecerão aqui.</p></div>
          <div v-else class="finance-chart-scroll"><div class="finance-chart" :style="{ minWidth: Math.max(260, buckets.length * 44) + 'px' }">
            <div v-for="day in buckets" :key="day.date" class="finance-chart-column" tabindex="0" role="img" :aria-label="bucketDescription(day)" :title="bucketDescription(day)"><div class="finance-bars"><span class="sales" :style="{ height: day.sales / maxBar * 100 + '%' }" /><span class="received" :style="{ height: day.received / maxBar * 100 + '%' }" /></div><span class="finance-chart-label">{{ bucketLabel(day.date) }}</span></div>
          </div></div>
        </section>
        <section class="panel finance-methods" aria-label="Recebimentos por forma de pagamento"><header class="panel-header"><div><h2>Como Você Recebeu</h2><p>Pagamentos registrados no período.</p></div></header><div v-if="!data.methods.length" class="finance-empty"><Banknote :size="26" /><strong>Nenhum recebimento</strong><p>Os pagamentos aparecerão aqui.</p></div><div v-else class="finance-method-list"><div v-for="method in data.methods" :key="method.method" class="finance-method"><div><span>{{ methods[method.method] ?? method.method }}</span><strong>{{ formatPrice(method.amount) }}</strong></div><div class="finance-method-track"><span :style="{ width: method.amount / data.summary.received * 100 + '%' }" /></div></div></div></section>
      </div>
      <section class="panel finance-entries" aria-label="Detalhamento financeiro">
        <header class="panel-header"><div><h2>Detalhamento</h2><p>{{ tableHint }}</p></div><nav class="finance-tabs" aria-label="Tipo de detalhamento"><button v-for="option in views" :key="option.key" type="button" :aria-pressed="view === option.key" @click="load(applied, option.key)">{{ option.label }}</button></nav></header>
        <div v-if="!data.items.length" class="finance-empty"><Wallet :size="26" /><strong>{{ view === 'receivables' ? 'Nenhum valor pendente até esta data' : 'Nenhum registro no período' }}</strong><p>{{ view === 'receivables' ? 'As entregas realizadas até esta data estão pagas.' : 'Escolha outro período para consultar.' }}</p></div>
        <div v-else class="table-scroll"><table><thead><tr><th v-if="view !== 'receivables'">{{ view === 'sales' ? 'Entrega' : 'Recebimento' }}</th><th>Pedido / Cliente</th><th>Filial</th><template v-if="view === 'receivables'"><th class="finance-money">Entregue</th><th class="finance-money">Recebido</th><th class="finance-money">A Receber</th></template><template v-else><th v-if="view === 'receipts'">Forma / Origem</th><th class="finance-money">Valor</th></template><th><span class="sr-only">Detalhes</span></th></tr></thead><tbody><tr v-for="row in data.items" :key="row.id"><td v-if="view !== 'receivables'">{{ row.occurredAt ? orderDate(row.occurredAt) : '—' }}</td><td><strong>{{ orderNumber(row.orderNumber) }}</strong><span class="finance-cell-secondary">{{ row.customerName }}</span></td><td>{{ row.unitName }}</td><template v-if="view === 'receivables'"><td class="finance-money">{{ formatPrice(row.amount) }}</td><td class="finance-money">{{ formatPrice(row.received ?? 0) }}</td><td class="finance-money finance-debt">{{ formatPrice(row.pending ?? 0) }}</td></template><template v-else><td v-if="view === 'receipts'">{{ methods[row.method ?? ''] ?? '—' }}<span class="finance-cell-secondary">{{ row.source === 'delivery' ? 'Na entrega' : 'Na central' }}</span></td><td class="finance-money"><strong>{{ formatPrice(row.amount) }}</strong></td></template><td><button type="button" class="button secondary icon-only" :aria-label="`Detalhes do pedido ${orderNumber(row.orderNumber)}`" title="Consultar situação atual do pedido" @click="detailId = row.orderId"><Eye :size="16" /></button></td></tr></tbody></table></div>
        <footer class="finance-pagination"><span>{{ data.total }} {{ data.total === 1 ? 'registro' : 'registros' }} · Página {{ data.page }} de {{ pages }}</span><div><button type="button" class="button secondary" :disabled="data.page <= 1" @click="load(applied, view, data.page - 1)"><ChevronLeft :size="15" /> Anterior</button><button type="button" class="button secondary" :disabled="data.page >= pages" @click="load(applied, view, data.page + 1)">Próxima <ChevronRight :size="15" /></button></div></footer>
      </section>
    </template>
  </div>
  <OrderDetailsDialog v-if="detailId" :tenant-id="tenantId" :order-id="detailId" @close="detailId = ''" />
</template>
