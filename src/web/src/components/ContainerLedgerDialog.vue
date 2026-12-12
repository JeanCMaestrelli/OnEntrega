<script setup lang="ts">
import { computed, nextTick, onMounted, onScopeDispose, ref, watch } from 'vue'
import { PackageCheck, Plus, RefreshCw, ChevronLeft, ChevronRight } from '@lucide/vue'
import { api, ApiError, errorMessage } from '../api'
import { can, session } from '../session'
import type { Customer, CustomerSummary, Unit, Product, ProductPage, ContainerDebt, ContainerDebtPage, ContainerEntryPage } from '../types'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'

const props = defineProps<{ customer: Pick<CustomerSummary, 'id' | 'name'>; initialUnitId?: string; orderId?: string }>()
const emit = defineEmits<{ close: []; changed: [] }>()
const root = `/tenants/${session.context!.tenantId}`
const base = `${root}/customers/${props.customer.id}/containers`
const units = ref<Unit[]>([]), unitId = ref(''), products = ref<Product[]>([]), customer = ref<Customer | null>(null)
const tab = ref<'debts' | 'history'>('debts'), status = ref(props.orderId ? 'pending' : 'all'), page = ref(1)
const debts = ref<ContainerDebtPage | null>(null), history = ref<ContainerEntryPage | null>(null)
const initializing = ref(true), loading = ref(false), saving = ref(false), error = ref(''), formError = ref(''), success = ref('')
const mode = ref<'view' | 'pending' | 'return'>('view'), selected = ref<ContainerDebt | null>(null)
const productId = ref(''), amount = ref<number | string>(''), reason = ref(''), reference = ref(''), operationId = ref(''), conflict = ref(false)
const body = ref<HTMLDivElement>()
const currentUnit = computed(() => units.value.find(u => u.id === unitId.value))
const mayManage = computed(() => can('customers.containers.manage') && currentUnit.value?.isActive)
const mayReturn = computed(() => mayManage.value && can('inventory.manage'))
const total = computed(() => (tab.value === 'debts' ? debts.value?.total : history.value?.total) ?? 0)
const pages = computed(() => Math.max(1, Math.ceil(total.value / 20)))
const title = computed(() => mode.value === 'view' ? 'Extrato de Recipientes' : mode.value === 'pending' ? 'Registrar Pendência' : 'Receber Recipientes')
const statuses = { pending: 'Pendente', partial: 'Parcialmente Devolvido', returned: 'Devolvido' }
const date = (value: string) => new Intl.DateTimeFormat('pt-BR', { dateStyle: 'short', timeStyle: 'short' }).format(new Date(value))
const number = (value: number) => new Intl.NumberFormat('pt-BR').format(value)
const lifetime = new AbortController()
let controller: AbortController | null = null, generation = 0
onScopeDispose(() => { lifetime.abort(); controller?.abort() })
watch([unitId, tab, status], () => { page.value = 1; success.value = ''; void load() })
watch(page, () => { void load() })
async function initialize() {
  initializing.value = true; error.value = ''
  try {
    const [available, record] = await Promise.all([
      api<Unit[]>(root + '/units', { signal: lifetime.signal }),
      api<Customer>(`${root}/customers/${props.customer.id}`, { signal: lifetime.signal }),
    ])
    units.value = available; customer.value = record; unitId.value = available.some(u => u.id === unitId.value) ? unitId.value : available.find(u => u.id === props.initialUnitId)?.id ?? available[0]?.id ?? ''
    if (can('customers.containers.manage')) {
      const all: Product[] = []; let current = 1
      while (true) {
        const result = await api<ProductPage>(`${root}/products?page=${current}&pageSize=100`, { signal: lifetime.signal })
        all.push(...result.items)
        if (current * result.pageSize >= result.total) break
        current++
      }
      products.value = all.filter(p => p.kind !== 'standard')
    }
  } catch (e) { if (!lifetime.signal.aborted) error.value = errorMessage(e) }
  finally { initializing.value = false }
  if (!error.value) await load()
}
async function load() {
  if (initializing.value || !unitId.value || lifetime.signal.aborted) return
  controller?.abort(); const current = new AbortController(); controller = current; const request = ++generation
  loading.value = true; error.value = ''
  const params = new URLSearchParams({ unitId: unitId.value, page: String(page.value), pageSize: '20' }); if (props.orderId) params.set('orderId', props.orderId)
  try {
    const [list, events] = await Promise.all([
      api<ContainerDebtPage>(base + '?' + new URLSearchParams({ unitId: unitId.value, status: status.value, page: String(tab.value === 'debts' ? page.value : 1), pageSize: '20', ...(props.orderId ? { orderId: props.orderId } : {}) }), { signal: current.signal }),
      api<ContainerEntryPage>(base + '/history?' + params, { signal: current.signal }),
    ])
    if (request !== generation || lifetime.signal.aborted) return
    debts.value = list; history.value = events
    if (page.value > pages.value) page.value = pages.value
  } catch (e) { if (!current.signal.aborted && !lifetime.signal.aborted) error.value = errorMessage(e) }
  finally { if (request === generation && !lifetime.signal.aborted) loading.value = false }
}
function open(kind: 'pending' | 'return', debt?: ContainerDebt) {
  mode.value = kind; selected.value = debt ?? null; productId.value = debt?.productId ?? products.value[0]?.id ?? ''
  amount.value = debt?.pendingQuantity ?? ''; reason.value = ''; reference.value = ''
  operationId.value = crypto.randomUUID(); formError.value = ''; conflict.value = false; success.value = ''
  void nextTick(() => { body.value?.scrollTo({ top: 0, left: 0 }); body.value?.querySelector<HTMLElement>('select:not(:disabled),input:not(:disabled),textarea:not(:disabled)')?.focus() })
}
async function back() { mode.value = 'view'; selected.value = null; formError.value = ''; await initialize() }
async function save() {
  const quantity = Number(amount.value)
  if (!Number.isInteger(quantity) || quantity < 1 || quantity > 2147483647) { formError.value = 'Informe uma quantidade inteira positiva.'; return }
  if (mode.value === 'return' && (!selected.value || quantity > selected.value.pendingQuantity)) { formError.value = 'A devolução não pode exceder a quantidade pendente.'; return }
  saving.value = true; formError.value = ''
  try {
    await api(base + (mode.value === 'return' ? `/${selected.value!.id}/returns` : ''), {
      method: 'POST', body: mode.value === 'return'
        ? { operationId: operationId.value, quantity, reason: reason.value, expectedVersion: selected.value!.version }
        : { operationId: operationId.value, unitId: unitId.value, productId: productId.value, quantity, reason: reason.value, reference: reference.value },
    })
    success.value = mode.value === 'return' ? 'Devolução registrada e vazios recebidos no estoque da filial.' : 'Pendência registrada no extrato do cliente.'
    mode.value = 'view'; selected.value = null; emit('changed'); await load()
  } catch (e) {
    formError.value = errorMessage(e)
    conflict.value = e instanceof ApiError && ['container_version_conflict', 'container_operation_conflict'].includes(e.code ?? '')
  } finally { saving.value = false }
}
onMounted(initialize)
</script>

<template>
  <AppDialog :icon="PackageCheck" :title="title" :description="customer?.name || props.customer.name" :busy="saving" class="container-ledger-dialog" @close="emit('close')">
    <form class="company-form" @submit.prevent="save">
      <div ref="body" class="dialog-body company-form-fields form">
        <Notice :message="error" /><Notice :message="success" kind="success" /><Notice :message="formError" />
        <div v-if="initializing" class="loading-state" role="status"><span class="spinner" /> Carregando extrato…</div>
        <template v-else-if="mode === 'view'">
          <div class="container-ledger-controls"><label>Filial<select v-model="unitId" :disabled="loading || !!orderId" aria-label="Filial do extrato"><option v-for="unit in units" :key="unit.id" :value="unit.id">{{ unit.name }}{{ unit.isActive ? '' : ' · inativa' }}</option></select></label><button type="button" class="button secondary" :disabled="loading" @click="error ? initialize() : load()"><RefreshCw :size="16" /> Atualizar</button></div>
          <p class="form-hint">{{ orderId ? 'Exibindo somente os recipientes deste pedido.' : 'Cada filial controla seus próprios recipientes.' }} Os valores abaixo representam quantidades, independentemente do pagamento.</p>
          <div v-if="error" class="empty-state"><p>Não foi possível carregar o extrato. Use Atualizar para tentar novamente.</p></div>
          <div v-else-if="!units.length" class="empty-state"><p>Nenhuma filial disponível para consulta.</p></div>
          <template v-else>
            <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Atualizando extrato…</div>
            <template v-else>
              <div v-if="debts?.balances.length" class="container-balances"><article v-for="balance in debts.balances" :key="balance.productId"><strong>{{ balance.productName }}</strong><span>{{ number(balance.pendingQuantity) }} pendentes</span><small>{{ number(balance.quantity) }} registrados · {{ number(balance.returnedQuantity) }} devolvidos</small></article></div>
              <div class="container-ledger-controls"><div class="tabs" aria-label="Listas de recipientes"><button type="button" :class="{ selected: tab === 'debts' }" @click="tab = 'debts'">Pendências</button><button type="button" :class="{ selected: tab === 'history' }" @click="tab = 'history'">Histórico</button></div><button v-if="mayManage && !orderId" type="button" class="button primary" :disabled="!customer?.isActive || !customer.allowContainerReturnLater || !products.length" @click="open('pending')"><Plus :size="16" /> Registrar pendência</button></div>
              <p v-if="!customer?.allowContainerReturnLater" class="form-hint">Cliente sem autorização para novas pendências. As devoluções existentes continuam disponíveis.</p>
              <p v-if="mayManage && !products.length" class="form-hint">Cadastre um produto no catálogo antes de registrar pendências.</p>
              <template v-if="tab === 'debts'">
                <label>Situação<select v-model="status" aria-label="Filtrar recipientes por situação"><option value="all">Todas</option><option value="pending">Pendentes, inclusive parciais</option><option value="partial">Parcialmente Devolvidos</option><option value="returned">Devolvidos</option></select></label>
                <div v-if="!debts?.items.length" class="empty-state"><p>Nenhuma pendência nesta lista.</p></div>
                <div v-else class="table-scroll"><table><thead><tr><th>Produto / Origem</th><th>Quantidade</th><th>Devolvidos</th><th>Pendentes</th><th>Situação</th><th><span class="sr-only">Ações</span></th></tr></thead><tbody><tr v-for="debt in debts.items" :key="debt.id"><td><strong>{{ debt.productName }}</strong><small class="container-detail">{{ date(debt.createdAt) }} · {{ debt.reference || 'Lançamento manual' }}</small></td><td>{{ number(debt.quantity) }}</td><td>{{ number(debt.returnedQuantity) }}</td><td>{{ number(debt.pendingQuantity) }}</td><td><span class="badge" :class="debt.status === 'returned' ? 'positive' : 'muted'">{{ statuses[debt.status] }}</span></td><td><button v-if="mayReturn && debt.pendingQuantity > 0" type="button" class="button secondary" :aria-label="`Receber recipientes de ${debt.productName} · ${debt.reference || debt.id}`" @click="open('return', debt)"><PackageCheck :size="16" /> Receber</button></td></tr></tbody></table></div>
              </template>
              <template v-else>
                <div v-if="!history?.items.length" class="empty-state"><p>Nenhuma movimentação de recipientes registrada.</p></div>
                <div v-else class="table-scroll"><table><thead><tr><th>Data / Responsável</th><th>Produto / Referência</th><th>Operação</th><th>Quantidade</th><th>Pendente na Origem</th><th>Motivo</th></tr></thead><tbody><tr v-for="entry in history.items" :key="entry.id"><td>{{ date(entry.occurredAt) }}<small class="container-detail">{{ entry.actorName }}</small></td><td>{{ entry.productName }}<small class="container-detail">{{ entry.reference || 'Lançamento manual' }}</small></td><td>{{ entry.kind === 'pending' ? 'Pendência registrada' : 'Devolução na base' }}</td><td>{{ number(entry.quantity) }}</td><td>{{ number(entry.pendingAfter) }}</td><td class="container-reason">{{ entry.reason }}</td></tr></tbody></table></div>
              </template>
              <div class="customer-pagination"><span>{{ total }} registros · Página {{ page }} de {{ pages }}</span><div class="button-group"><button type="button" class="button secondary" aria-label="Página anterior do extrato" :disabled="page <= 1" @click="page--"><ChevronLeft :size="16" /> Anterior</button><button type="button" class="button secondary" aria-label="Próxima página do extrato" :disabled="page >= pages" @click="page++">Próxima <ChevronRight :size="16" /></button></div></div>
            </template>
          </template>
        </template>
        <template v-else>
          <p class="form-hint">Filial: <strong>{{ currentUnit?.name }}</strong></p>
          <template v-if="mode === 'pending'"><p class="form-hint">Registre apenas recipientes que já ficaram com o cliente. Este lançamento não representa uma nova entrega e não altera cheios ou vazios no estoque.</p><label>Produto<select v-model="productId" required :disabled="saving || conflict"><option v-for="product in products" :key="product.id" :value="product.id">{{ product.name }} · {{ product.code }}{{ product.isActive ? '' : ' · inativo' }}</option></select></label><label>Referência da entrega<input v-model="reference" v-uppercase maxlength="160" placeholder="Ex.: Entrega de 25/11 ou anotação da central" :disabled="saving || conflict" /></label></template>
          <template v-else><p><strong>{{ selected?.productName }}</strong> · {{ selected?.pendingQuantity }} pendentes</p><p class="form-hint">Confirme somente os vazios já recebidos fisicamente nesta filial. A devolução reduzirá esta pendência e dará entrada nos vazios da base, sem alterar os cheios.</p></template>
          <label>Quantidade de recipientes<input v-model="amount" type="number" inputmode="numeric" min="1" :max="mode === 'return' ? selected?.pendingQuantity : 2147483647" step="1" required :disabled="saving || conflict" /></label>
          <label>Motivo / Observação<textarea v-model="reason" v-uppercase required minlength="3" maxlength="500" rows="2" :disabled="saving || conflict" /></label>
          <p v-if="conflict" class="form-hint">Volte ao extrato para consultar os lançamentos atuais antes de iniciar outra operação.</p>
        </template>
      </div>
      <div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="emit('close')">Cancelar</button><button v-if="mode !== 'view'" type="button" class="button secondary" :disabled="saving" @click="back">Voltar ao extrato</button><button v-if="mode !== 'view'" class="button primary" :disabled="saving || conflict">{{ saving ? 'Salvando…' : mode === 'pending' ? 'Registrar pendência' : 'Confirmar devolução' }}</button></div>
    </form>
  </AppDialog>
</template>
