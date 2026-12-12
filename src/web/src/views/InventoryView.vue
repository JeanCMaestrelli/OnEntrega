<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { ArrowRightLeft, Package, Search, RefreshCw, History, ChevronLeft, ChevronRight } from '@lucide/vue'
import { can, session } from '../session'
import { api, ApiError, errorMessage } from '../api'
import type { Unit, StockBalance, StockBalancePage, StockMovement, StockMovementPage, StockMovementKind } from '../types'
import AppDialog from '../components/AppDialog.vue'
import Notice from '../components/Notice.vue'
import { stockQuantities } from '../product'

const base = `/tenants/${session.context!.tenantId}`
const units = ref<Unit[]>([]), unitId = ref(''), tab = ref<'balances' | 'history'>('balances'), query = ref('')
const route = useRoute()
if (typeof route.query.unitId === 'string') unitId.value = route.query.unitId
const balances = ref<StockBalance[]>([]), movements = ref<StockMovement[]>([]), total = ref(0), page = ref(1)
const loading = ref(true), error = ref(''), success = ref(''), historyProduct = ref<StockBalance | null>(null)
const modal = ref(false), selected = ref<StockBalance | null>(null), operationId = ref(''), kind = ref<StockMovementKind>('entry')
const full = ref<number | string>(0), empty = ref<number | string>(0), reason = ref(''), saving = ref(false), formError = ref(''), conflict = ref(false)
const labels: Record<StockMovementKind, string> = { entry: 'Entrada', exit: 'Saída', count: 'Contagem / ajuste' }
const currentUnit = computed(() => units.value.find(u => u.id === unitId.value))
const mayManage = computed(() => can('inventory.manage') && currentUnit.value?.isActive)
const pages = computed(() => Math.max(1, Math.ceil(total.value / 20)))
const quantity = (value: number) => new Intl.NumberFormat('pt-BR').format(value)
const delta = (value: number) => (value > 0 ? '+' : '') + quantity(value)
const date = (value: string) => new Intl.DateTimeFormat('pt-BR', { dateStyle: 'short', timeStyle: 'short' }).format(new Date(value))
const lifetime = new AbortController()
let controller: AbortController | null = null, generation = 0, timer: ReturnType<typeof setTimeout> | undefined
onScopeDispose(() => { clearTimeout(timer); controller?.abort(); lifetime.abort() })
function queueLoad() { generation++; controller?.abort(); loading.value = true; error.value = ''; clearTimeout(timer); timer = setTimeout(load, 200) }
watch(unitId, () => { page.value = 1; historyProduct.value = null; query.value = ''; success.value = ''; queueLoad() })
watch([tab, query], () => { page.value = 1; queueLoad() })
watch(page, queueLoad)
async function load() {
  if (!unitId.value) { loading.value = false; return }
  clearTimeout(timer); controller?.abort(); const current = new AbortController(); controller = current; const request = ++generation
  loading.value = true; error.value = ''
  const params = new URLSearchParams({ unitId: unitId.value, page: String(page.value), pageSize: '20' })
  if (tab.value === 'balances') params.set('search', query.value)
  else if (historyProduct.value) params.set('productId', historyProduct.value.productId)
  try {
    const result = await api<StockBalancePage | StockMovementPage>(base + '/inventory/' + (tab.value === 'balances' ? 'balances?' : 'movements?') + params, { signal: current.signal })
    if (!lifetime.signal.aborted && request === generation) {
      if (tab.value === 'balances') balances.value = (result as StockBalancePage).items
      else movements.value = (result as StockMovementPage).items
      total.value = result.total
      if (page.value > pages.value) page.value = pages.value
    }
  } catch (e) { if (!current.signal.aborted && !lifetime.signal.aborted) error.value = errorMessage(e) }
  finally { if (request === generation && !lifetime.signal.aborted) loading.value = false }
}
async function initialize() {
  loading.value = true; error.value = ''
  try {
    units.value = await api<Unit[]>(base + '/units', { signal: lifetime.signal })
    if (!units.value.some(unit => unit.id === unitId.value)) {
      unitId.value = units.value.find(u => u.isActive)?.id ?? units.value[0]?.id ?? ''
      if (!unitId.value) loading.value = false
    } else await load()
  } catch (e) { if (!lifetime.signal.aborted) { error.value = errorMessage(e); loading.value = false } }
}
function resetQuantities() {
  full.value = kind.value === 'count' ? selected.value!.fullQuantity : 0
  empty.value = kind.value === 'count' ? selected.value!.emptyQuantity : 0
}
watch(kind, () => { if (modal.value) { resetQuantities(); formError.value = '' } })
function open(balance: StockBalance) {
  selected.value = balance; kind.value = 'entry'; full.value = 0; empty.value = 0; reason.value = ''
  operationId.value = crypto.randomUUID(); formError.value = ''; conflict.value = false; modal.value = true
}
function history(balance: StockBalance) { historyProduct.value = balance; page.value = 1; tab.value = 'history'; queueLoad() }
async function reloadBalance() {
  saving.value = true
  try {
    selected.value = await api<StockBalance>(base + '/inventory/balances/' + selected.value!.productId + '?unitId=' + unitId.value, { signal: lifetime.signal })
    resetQuantities(); operationId.value = crypto.randomUUID(); conflict.value = false; formError.value = ''
  } catch (e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
async function save() {
  if (typeof full.value !== 'number' || typeof empty.value !== 'number' || !Number.isInteger(full.value) || !Number.isInteger(empty.value) || full.value < 0 || empty.value < 0 || (kind.value !== 'count' && full.value === 0 && empty.value === 0)) {
    formError.value = 'Informe quantidades inteiras. Entradas e saídas precisam de ao menos uma unidade.'; return
  }
  saving.value = true; formError.value = ''
  try {
    await api(base + '/inventory/movements', { method: 'POST', signal: lifetime.signal,
      body: { operationId: operationId.value, unitId: unitId.value, productId: selected.value!.productId, kind: kind.value,
        fullQuantity: full.value, emptyQuantity: empty.value, reason: reason.value, expectedVersion: selected.value!.version } })
    modal.value = false; success.value = 'Movimentação registrada.'; await load()
  } catch (e) { formError.value = errorMessage(e); conflict.value = e instanceof ApiError && ['stock_version_conflict', 'stock_operation_conflict'].includes(e.code ?? '') }
  finally { saving.value = false }
}
onMounted(initialize)
</script>

<template>
  <PageHeading :icon="Package" title="Estoque por Filial" eyebrow="SUA BASE" description="Confira as unidades e os recipientes de cada produto na base."><button class="button secondary" :disabled="loading" @click="units.length ? load() : initialize()"><RefreshCw :size="17" /> Atualizar</button></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <section class="panel">
    <div class="platform-user-filters"><label>Filial<select v-model="unitId" aria-label="Selecionar filial do estoque"><option value="" disabled>Selecione uma filial</option><option v-for="unit in units" :key="unit.id" :value="unit.id">{{ unit.name }}{{ unit.isActive ? '' : ' (inativa)' }}</option></select></label><p class="form-hint">As quantidades desta tela representam o estoque na base da filial selecionada.</p></div>
    <div class="table-toolbar"><div class="tabs" aria-label="Seções do estoque"><button :class="{ selected: tab === 'balances' }" @click="tab = 'balances'">Saldos</button><button :class="{ selected: tab === 'history' }" @click="tab = 'history'">Histórico</button></div><label v-if="tab === 'balances'" class="search-input"><Search :size="18" /><input v-model="query" type="search" aria-label="Buscar produtos no estoque" placeholder="Buscar nome ou código" /></label><button v-else-if="historyProduct" class="button secondary" @click="historyProduct = null; page = 1; queueLoad()">Todos os produtos</button></div>
    <p v-if="tab === 'history' && historyProduct" class="stock-history-filter">Histórico de {{ historyProduct.name }}</p>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando estoque…</div>
    <div v-else-if="error" class="empty-state"><Package :size="36" /><h3>Não conseguimos carregar o estoque</h3><button class="button secondary" @click="units.length ? load() : initialize()">Tentar novamente</button></div>
    <div v-else-if="!units.length" class="empty-state"><Package :size="36" /><h3>Nenhuma filial disponível</h3><p>Cadastre uma filial ou solicite acesso ao responsável da empresa.</p></div>
    <template v-else-if="tab === 'balances'">
      <div v-if="!balances.length" class="empty-state"><Package :size="36" /><h3>Nenhum produto nesta lista</h3><p>{{ query ? 'Ajuste a busca para encontrar o produto.' : 'Cadastre os produtos no catálogo para registrar as quantidades da filial.' }}</p></div>
      <div v-else class="table-scroll"><table><thead><tr><th>Produto</th><th>Unidades / Cheios</th><th>Vazios</th><th><span class="sr-only">Ações</span></th></tr></thead><tbody><tr v-for="balance in balances" :key="balance.productId"><td><div class="table-primary"><span class="unit-icon"><Package :size="19" /></span><div><strong>{{ balance.name }}</strong><small>{{ balance.code }}</small><small v-if="!balance.productIsActive">Inativo no catálogo</small></div></div></td><td class="stock-quantity">{{ quantity(balance.fullQuantity) }}</td><td class="stock-quantity">{{ balance.productKind === 'standard' ? '—' : quantity(balance.emptyQuantity) }}</td><td><div class="button-group"><button v-if="mayManage" class="button secondary" :aria-label="`Movimentar estoque de ${balance.name}`" @click="open(balance)"><ArrowRightLeft :size="16" /> Movimentar</button><button class="button secondary" :aria-label="`Histórico de ${balance.name}`" @click="history(balance)"><History :size="16" /> Histórico</button></div></td></tr></tbody></table></div>
    </template>
    <template v-else>
      <div v-if="!movements.length" class="empty-state"><History :size="36" /><h3>Nenhuma movimentação registrada</h3><p>Entradas, saídas e contagens desta filial aparecerão aqui.</p></div>
      <div v-else class="table-scroll"><table><thead><tr><th>Data e produto</th><th>Operação</th><th>Unidades / Cheios</th><th>Vazios</th><th>Responsável e motivo</th></tr></thead><tbody><tr v-for="movement in movements" :key="movement.id"><td><strong>{{ movement.productName }}</strong><small class="stock-detail">{{ date(movement.occurredAt) }}</small></td><td>{{ labels[movement.kind] }}</td><td class="stock-quantity">{{ delta(movement.fullDelta) }}<small class="stock-detail">Após: {{ quantity(movement.fullAfter) }}</small></td><td class="stock-quantity"><template v-if="movement.productKind !== 'standard'">{{ delta(movement.emptyDelta) }}<small class="stock-detail">Após: {{ quantity(movement.emptyAfter) }}</small></template><span v-else>—</span></td><td class="stock-reason"><strong>{{ movement.actorName }}</strong><small class="stock-detail">{{ movement.reason }}</small></td></tr></tbody></table></div>
    </template>
    <footer v-if="!loading && !error && units.length" class="table-footer customer-pagination"><span>{{ total }} {{ tab === 'balances' ? 'produtos' : 'registros' }} · Página {{ page }} de {{ pages }}</span><div class="button-group"><button class="button secondary" aria-label="Página anterior do estoque" :disabled="page <= 1" @click="page--"><ChevronLeft :size="16" /> Anterior</button><button class="button secondary" aria-label="Próxima página do estoque" :disabled="page >= pages" @click="page++">Próxima <ChevronRight :size="16" /></button></div></footer>
  </section>
  <AppDialog :icon="ArrowRightLeft" v-if="modal && selected" title="Movimentar Estoque" :description="`${currentUnit?.name} · ${selected.name}`" :busy="saving" @close="modal = false">
    <form class="company-form" @submit.prevent="save"><div class="form dialog-body company-form-fields"><Notice :message="formError" />
      <p class="stock-current">Saldo consultado: <strong>{{ stockQuantities(selected.fullQuantity, selected.emptyQuantity, selected.productKind) }}</strong></p>
      <label>Operação<select v-model="kind" :disabled="saving || conflict"><option v-for="(label, key) in labels" :key="key" :value="key">{{ label }}</option></select></label>
      <p class="form-hint">{{ kind === 'count' ? 'Informe as quantidades físicas contadas na base. A diferença ficará registrada como ajuste.' : kind === 'entry' ? 'Informe as quantidades que estão entrando na base.' : 'Informe as quantidades que estão saindo da base.' }}</p>
      <label>{{ selected.productKind === 'standard' ? 'Quantidade (unidades)' : 'Cheios (unidades)' }}<input v-model="full" type="number" min="0" max="2147483647" step="1" required :disabled="saving || conflict" /></label>
      <label v-if="selected.productKind !== 'standard'">Vazios (unidades)<input v-model="empty" type="number" min="0" max="2147483647" step="1" required :disabled="saving || conflict" /></label>
      <label>Motivo<textarea v-model="reason" v-uppercase required minlength="3" maxlength="500" rows="3" placeholder="Descreva a origem, destino ou motivo da contagem" :disabled="saving || conflict" /></label>
      <p class="form-hint">O registro manterá o motivo, o horário e seu nome no histórico da filial.</p><p v-if="conflict" class="form-hint">Carregar o saldo atual substituirá as quantidades deste formulário. Confira também o histórico antes de registrar uma nova operação.</p>
    </div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="modal = false">Cancelar</button><button v-if="conflict" type="button" class="button primary" :disabled="saving" @click="reloadBalance">Carregar saldo atual</button><button v-else class="button primary" :disabled="saving">{{ saving ? 'Registrando…' : 'Registrar movimentação' }}</button></div></form>
  </AppDialog>
</template>
