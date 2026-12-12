<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { Package, Search, RefreshCw } from '@lucide/vue'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'
import { stockQuantities, type ProductKind } from '../product'
import { api, ApiError, errorMessage } from '../api'
import { can, session } from '../session'
import type { StockBalance, StockBalancePage } from '../types'

const props = defineProps<{ shift: { id: string; unitId: string; driverName: string; vehicleName: string; vehiclePlate: string; status: string } }>()
const emit = defineEmits<{ close: []; changed: [] }>()
interface Balance { productKind?: ProductKind; productId: string; code: string; name: string; fullQuantity: number; emptyQuantity: number; version: number; reservedFull: number; reservedEmpty: number }
interface Movement { productKind?: ProductKind; id: string; productName: string; kind: string; fullDelta: number; emptyDelta: number; fullAfter: number; emptyAfter: number; reason: string; actorName: string; occurredAt: string }
interface Cargo { balances: Balance[]; movements: Movement[]; total: number; page: number; pageSize: number }
const base = `/tenants/${session.context!.tenantId}`
const path = base + `/shifts/${props.shift.id}/cargo`
const data = ref<Cargo | null>(null), loading = ref(true), saving = ref(false), error = ref(''), success = ref('')
const tab = ref('balances'), page = ref(1), editing = ref(false), kind = ref('load'), products = ref<StockBalance[]>([])
const search = ref(''), productId = ref(''), stockPage = ref(1), stockTotal = ref(0), stockLoading = ref(false)
const full = ref<number | string>(0), empty = ref<number | string>(0), reason = ref(''), blocked = ref(false)
const operationId = ref(crypto.randomUUID())
interface SourceShift { id: string; driverName: string; vehicleName: string; vehiclePlate: string; status: string }
const sources = ref<SourceShift[]>([]), sourceId = ref(''), sourceData = ref<Cargo | null>(null), sourceLoading = ref(false)
const sourceBalance = computed(() => sourceData.value?.balances.find(p => p.productId === productId.value))
let pendingPath = path, sourceGeneration = 0
let pending: Record<string, unknown> | null = null
const controller = new AbortController()
onScopeDispose(() => controller.abort())
const selected = computed(() => products.value.find(p => p.productId === productId.value))
watch(selected, p => { if (p?.productKind === 'standard') empty.value = 0 })
const cargo = computed(() => data.value?.balances.find(p => p.productId === productId.value))
const mayManage = computed(() => can('inventory.manage') && props.shift.status !== 'closed')
const pages = computed(() => Math.max(1, Math.ceil((data.value?.total ?? 0) / 20)))
const date = (value: string) => new Date(value).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })
const delta = (value: number) => (value > 0 ? '+' : '') + value.toLocaleString('pt-BR')
async function load() {
  loading.value = true; error.value = ''; data.value = null
  try { data.value = await api<Cargo>(path + '?page=' + page.value, { signal: controller.signal }) }
  catch (e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { loading.value = false }
}
async function loadProducts() {
  stockLoading.value = true; error.value = ''; productId.value = ''; products.value = []
  try {
    const result = await api<StockBalancePage>(base + '/inventory/balances?' + new URLSearchParams({ unitId: props.shift.unitId, search: search.value, page: String(stockPage.value), pageSize: '20' }), { signal: controller.signal })
    products.value = result.items; stockTotal.value = result.total
  } catch (e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { stockLoading.value = false }
}
async function start() {
  editing.value = true; full.value = 0; empty.value = 0; reason.value = ''; search.value = ''; stockPage.value = 1
  kind.value = props.shift.status === 'open' ? 'load' : 'return'
  operationId.value = crypto.randomUUID(); pending = null; blocked.value = false; success.value = ''
  await loadProducts()
  sources.value = await api<SourceShift[]>(base + '/shifts?unitId=' + props.shift.unitId, { signal: controller.signal }).then(rows => rows.filter(s => s.id !== props.shift.id && s.status !== 'closed')).catch(e => { if (!controller.signal.aborted) error.value = errorMessage(e); return [] })
  sourceId.value = ''; sourceData.value = null
}
async function loadSource() {
  const current = ++sourceGeneration, selectedId = sourceId.value
  sourceData.value = null
  if (!sourceId.value) return
  sourceLoading.value = true; error.value = ''
  try { const result = await api<Cargo>(base + `/shifts/${selectedId}/cargo`, { signal: controller.signal }); if (current === sourceGeneration && !controller.signal.aborted) sourceData.value = result }
  catch (e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { if (current === sourceGeneration) sourceLoading.value = false }
}
async function refreshForm() {
  pending = null; blocked.value = false; operationId.value = crypto.randomUUID()
  full.value = 0; empty.value = 0
  await load(); await loadProducts(); await loadSource(); emit('changed')
}
async function save() {
  if (blocked.value || (!pending && (!selected.value || !Number.isInteger(full.value) || !Number.isInteger(empty.value)
    || Number(full.value) < 0 || Number(empty.value) < 0 || (full.value === 0 && empty.value === 0)))) {
    error.value = 'Selecione o produto e informe ao menos uma unidade, usando quantidades inteiras.'; return
  }
  if (!pending) {
    if (kind.value === 'replenish') {
      if (!sourceId.value || !sourceData.value || sourceLoading.value) { error.value = 'Selecione a origem e carregue os saldos atuais.'; return }
      pendingPath = base + `/shifts/${sourceId.value}/cargo/replenishments`
      pending = { operationId: operationId.value, toShiftId: props.shift.id, productId: productId.value,
        fullQuantity: full.value, emptyQuantity: empty.value, reason: reason.value,
        expectedFromVersion: sourceBalance.value?.version ?? 0, expectedToVersion: cargo.value?.version ?? 0 }
    } else {
      pendingPath = path
      pending = { operationId: operationId.value, productId: productId.value, kind: kind.value, fullQuantity: full.value,
        emptyQuantity: empty.value, reason: reason.value, expectedCargoVersion: cargo.value?.version ?? 0, expectedStockVersion: selected.value!.version }
    }
  }
  saving.value = true; error.value = ''
  try {
    await api(pendingPath, { method: 'POST', body: pending, signal: controller.signal })
    pending = null; editing.value = false; success.value = kind.value === 'replenish' ? 'Transferência entre veículos registrada. Cargas atualizadas.' : 'Transferência registrada. Estoque da filial e carga atualizados.'
    page.value = 1; await load(); emit('changed')
  } catch (e) {
    error.value = errorMessage(e)
    if (e instanceof ApiError && e.status < 500) { pending = null; blocked.value = true }
    // After a network failure, keep the original payload and ID until its result can be confirmed.
  } finally { saving.value = false }
}
onMounted(load)
</script>

<template>
  <AppDialog class="shift-cargo-dialog" :icon="Package" title="Carga do Entregador" :description="`${shift.driverName} · ${shift.vehicleName} · ${shift.vehiclePlate}`" :busy="saving" @close="emit('close')">
    <form class="company-form" @submit.prevent="save">
      <div class="form dialog-body company-form-fields">
        <Notice :message="error" /><Notice :message="success" kind="success" />
        <div v-if="loading" class="loading-state" role="status">Carregando carga…</div>
        <template v-else-if="data">
          <template v-if="!editing">
            <div class="tabs"><button type="button" :class="{ selected: tab === 'balances' }" @click="tab = 'balances'">Em Posse</button><button type="button" :class="{ selected: tab === 'history' }" @click="tab = 'history'">Histórico</button></div>
            <template v-if="tab === 'balances'">
              <p class="form-hint">Quantidades em posse neste turno. Registre a reposição pela base ou a transferência entre veículos desta filial.</p>
              <div v-if="data.balances.length" class="table-scroll"><table><thead><tr><th>Produto</th><th>Em Posse</th><th>Reservados</th><th>Livres</th></tr></thead><tbody><tr v-for="b in data.balances" :key="b.productId"><td><strong>{{ b.name }}</strong><small class="cell-subtitle">{{ b.code }}</small></td><td>{{ stockQuantities(b.fullQuantity, b.emptyQuantity, b.productKind) }}</td><td>{{ stockQuantities(b.reservedFull, b.reservedEmpty, b.productKind) }}</td><td>{{ stockQuantities(b.fullQuantity - b.reservedFull, b.emptyQuantity - b.reservedEmpty, b.productKind) }}</td></tr></tbody></table></div>
              <p v-else class="form-hint">Nenhum carregamento registrado neste turno.</p>
            </template>
            <template v-else>
              <p v-if="!data.movements.length" class="form-hint">Nenhuma movimentação registrada.</p>
              <section v-for="m in data.movements" :key="m.id" class="dialog-section cargo-history-entry"><h3>{{ m.kind === 'load' ? 'Carregamento' : m.kind === 'delivery' ? 'Entrega ao Cliente' : m.kind === 'transfer' ? 'Transferência entre Veículos' : 'Devolução à Base' }} · {{ m.productName }}</h3><p>{{ date(m.occurredAt) }} · {{ m.actorName }}</p><p>{{ m.productKind === 'standard' ? 'Unidades' : 'Cheios' }}: {{ delta(m.fullDelta) }}<template v-if="m.productKind !== 'standard'"> · Vazios: {{ delta(m.emptyDelta) }}</template></p><p>Em posse após: {{ stockQuantities(m.fullAfter, m.emptyAfter, m.productKind) }}</p><p>{{ m.reason }}</p></section>
              <div v-if="data.total" class="button-group"><button type="button" class="button secondary" :disabled="page <= 1" @click="page--; load()">Anterior</button><span>Página {{ page }} de {{ pages }}</span><button type="button" class="button secondary" :disabled="page >= pages" @click="page++; load()">Próxima</button></div>
            </template>
          </template>
          <template v-else>
            <fieldset class="cargo-transfer-fields" :disabled="saving || blocked || !!pending">
              <label>Operação<select v-model="kind"><option v-if="shift.status === 'open'" value="load">Carregamento / Reposição na Base</option><option v-if="shift.status === 'open'" value="replenish">Reposição entre Veículos</option><option value="return">Devolução à Base</option></select></label>
              <label v-if="kind === 'replenish'">Origem da Reposição<select v-model="sourceId" required @change="loadSource"><option value="" disabled>Selecione o veículo de origem</option><option v-for="s in sources" :key="s.id" :value="s.id">{{ s.driverName }} · {{ s.vehicleName }} · {{ s.vehiclePlate }}</option></select></label>
              <p v-if="kind === 'replenish' && !sources.length" class="form-hint">Não há outro turno aberto ou em conferência nesta filial para fornecer a carga.</p>
              <div class="cargo-product-search"><label class="search-input"><Search :size="18" /><input v-model="search" type="search" placeholder="Buscar produto" aria-label="Buscar produto da carga" @keydown.enter.prevent="stockPage = 1; loadProducts()" /></label><button type="button" class="button secondary" :disabled="stockLoading" @click="stockPage = 1; loadProducts()">Buscar</button></div>
              <label>Produto<select v-model="productId" required :disabled="stockLoading"><option value="" disabled>Selecione o produto</option><option v-for="p in products" :key="p.productId" :value="p.productId">{{ p.name }} · {{ p.code }}{{ p.productIsActive ? '' : ' (inativo)' }}</option></select></label>
              <div v-if="stockTotal > 20" class="button-group"><button type="button" class="button secondary" :disabled="stockLoading || stockPage <= 1" @click="stockPage--; loadProducts()">Produtos anteriores</button><button type="button" class="button secondary" :disabled="stockLoading || stockPage * 20 >= stockTotal" @click="stockPage++; loadProducts()">Próximos produtos</button></div>
              <p v-if="selected" class="stock-current"><template v-if="kind === 'replenish'">Na origem: <strong>{{ sourceLoading ? 'Carregando…' : stockQuantities(sourceBalance?.fullQuantity ?? 0, sourceBalance?.emptyQuantity ?? 0, selected.productKind) }}</strong></template><template v-else>Na base: <strong>{{ stockQuantities(selected.fullQuantity, selected.emptyQuantity, selected.productKind) }}</strong></template><br />Em posse do entregador: <strong>{{ stockQuantities(cargo?.fullQuantity ?? 0, cargo?.emptyQuantity ?? 0, selected.productKind) }}</strong></p>
              <div class="cargo-quantity-grid"><label>{{ selected?.productKind === 'standard' ? 'Quantidade (unidades)' : kind === 'replenish' ? 'Cheios Recebidos (unidades)' : 'Cheios (unidades)' }}<input v-model="full" type="number" min="0" max="2147483647" step="1" required /></label><label v-if="selected?.productKind !== 'standard'">{{ kind === 'replenish' ? 'Vazios Devolvidos à Origem (unidades)' : 'Vazios (unidades)' }}<input v-model="empty" type="number" min="0" max="2147483647" step="1" required /></label></div>
              <label>Motivo<textarea v-model="reason" v-uppercase required minlength="3" maxlength="500" rows="3" placeholder="Ex.: carga inicial, reposição ou retorno à base" /></label>
            </fieldset>
            <p class="form-hint">{{ selected?.productKind === 'standard' ? 'Movimente somente as unidades transferidas fisicamente entre a base e o entregador ou entre veículos.' : kind === 'replenish' ? 'Os cheios saem do veículo de origem e entram na carga deste entregador. Os vazios fazem o caminho inverso. Confirme somente a transferência física realizada.' : kind === 'load' ? 'Retira as quantidades da filial e coloca em posse do entregador. Informe somente o que foi carregado fisicamente.' : 'Retira as quantidades da carga e devolve ao estoque da filial de origem. Confira os recipientes recebidos fisicamente.' }}</p>
            <p v-if="pending && !saving" class="form-hint">A resposta não foi confirmada. Tente novamente para consultar o resultado da mesma operação, sem duplicar a carga.</p>
          </template>
        </template>
      </div>
      <footer class="dialog-actions company-form-actions">
        <button type="button" class="button secondary" :disabled="saving" @click="editing && !pending ? editing = false : emit('close')">Cancelar</button>
        <button v-if="!editing" type="button" class="button secondary" :disabled="loading" @click="load"><RefreshCw :size="16" /> Atualizar</button>
        <button v-if="!editing && mayManage && data" type="button" class="button primary" :disabled="loading" @click="start">Movimentar Carga</button>
        <button v-if="editing && blocked" type="button" class="button primary" :disabled="loading || stockLoading" @click="refreshForm">Carregar Saldos Atuais</button>
        <button v-else-if="editing" class="button primary" :disabled="saving || stockLoading || sourceLoading || !productId || (kind === 'replenish' && !sourceId)">{{ saving ? 'Registrando…' : 'Registrar Transferência' }}</button>
      </footer>
    </form>
  </AppDialog>
</template>
