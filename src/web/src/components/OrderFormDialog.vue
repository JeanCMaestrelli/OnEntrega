<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { ClipboardList, Plus, Trash2, Search, RefreshCw } from '@lucide/vue'
import { api, ApiError, errorMessage } from '../api'
import { session } from '../session'
import type { Unit, Product, ProductPage, Customer, CustomerPage, CustomerSummary, Order, SaleMode } from '../types'
import { formatCustomerPhone } from '../customerPhone'
import { formatPrice } from '../price'
import { saleModes, salePrice, orderSources, paymentMethods } from '../order'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'

const props = defineProps<{ unit: Unit; orderId?: string }>()
const emit = defineEmits<{ close: []; saved: [id: string] }>()
type Line = { key: string; productId: string; mode: SaleMode; quantity: number | string; deferred: number | string }
const root = `/tenants/${session.context!.tenantId}`
const products = ref<Product[]>([]), customer = ref<Customer | null>(null), customerQuery = ref(''), matches = ref<CustomerSummary[]>([])
const customerChoice = ref('')
const customerTotal = ref(0)
const addressId = ref(''), lines = ref<Line[]>([]), source = ref(''), timing = ref<'on_delivery' | 'later'>('on_delivery'), method = ref('unspecified'), notes = ref('')
const loading = ref(true), searching = ref(false), selecting = ref(false), saving = ref(false), error = ref(''), searchError = ref(''), blocked = ref(false), referencesChanged = ref(false)
const original = ref<Order | null>(null), operationId = ref(crypto.randomUUID())
const initialFailed = ref(false)
const lifetime = new AbortController(); let lookup: AbortController | null = null, selection: AbortController | null = null, timer: ReturnType<typeof setTimeout> | undefined, generation = 0
onScopeDispose(() => { lifetime.abort(); lookup?.abort(); selection?.abort(); clearTimeout(timer) })
const address = computed(() => customer.value?.addresses.find(a => a.id === addressId.value))
const current = (line: Line) => products.value.find(p => p.id === line.productId)
const subtotal = (line: Line) => Math.round((salePrice(current(line), line.mode) ?? 0) * 100) * Number(line.quantity) / 100
const total = computed(() => lines.value.reduce((sum, line) => sum + Math.round(subtotal(line) * 100), 0) / 100)
const disabled = computed(() => saving.value || blocked.value)
watch(customerQuery, () => { if (!customer.value && !loading.value) { clearTimeout(timer); lookup?.abort(); generation++; matches.value = []; customerChoice.value = ''; searching.value = true; timer = setTimeout(findCustomers, 200) } })
async function loadProducts() {
  const all: Product[] = []; let page = 1
  while (true) {
    const result = await api<ProductPage>(`${root}/products?isActive=true&pageSize=100&page=${page}`, { signal: lifetime.signal })
    all.push(...result.items); if (page * result.pageSize >= result.total) break; page++
  }
  products.value = all
}
async function findCustomers() {
  clearTimeout(timer)
  lookup?.abort(); const controller = new AbortController(); lookup = controller; const request = ++generation
  searching.value = true; searchError.value = ''
  try {
    const result = await api<CustomerPage>(root + '/customers?' + new URLSearchParams({ search: customerQuery.value, isActive: 'true', pageSize: '20' }), { signal: controller.signal })
    if (!lifetime.signal.aborted && request === generation && !customer.value) { matches.value = result.items; customerTotal.value = result.total }
  } catch (e) { if (!controller.signal.aborted && !lifetime.signal.aborted) searchError.value = errorMessage(e) }
  finally { if (request === generation && !lifetime.signal.aborted) searching.value = false }
}
async function chooseCustomer(id: string, keepAddress = false) {
  selection?.abort(); lookup?.abort(); clearTimeout(timer); generation++; searching.value = false
  const controller = new AbortController(); selection = controller; selecting.value = true; searchError.value = ''
  try {
    const record = await api<Customer>(`${root}/customers/${id}`, { signal: controller.signal })
    if (controller.signal.aborted || lifetime.signal.aborted) return
    customer.value = record; customerQuery.value = record.name; matches.value = []
    addressId.value = keepAddress && record.addresses.some(a => a.id === addressId.value) ? addressId.value : record.addresses.find(a => a.isPrimary)?.id ?? record.addresses[0]?.id ?? ''
    if (!record.allowPayLater) timing.value = 'on_delivery'
    if (!record.allowContainerReturnLater) lines.value.forEach(line => line.deferred = 0)
  } catch (e) { if (!controller.signal.aborted && !lifetime.signal.aborted) { customerChoice.value = ''; searchError.value = errorMessage(e) } }
  finally { if (!controller.signal.aborted && !lifetime.signal.aborted) selecting.value = false }
}
function changeCustomer() { customer.value = null; customerChoice.value = ''; customerQuery.value = ''; addressId.value = ''; timing.value = 'on_delivery'; lines.value.forEach(line => line.deferred = 0); void findCustomers() }
function addLine() { if (lines.value.length < 50) lines.value.push({ key: crypto.randomUUID(), productId: '', mode: 'exchange', quantity: 1, deferred: 0 }) }
function changeProduct(line: Line) { line.mode = saleModes.find(mode => salePrice(current(line), mode.value) !== null)?.value ?? 'exchange'; line.deferred = 0 }
async function initialize() {
  loading.value = true; error.value = ''; initialFailed.value = false; blocked.value = false; referencesChanged.value = false; operationId.value = crypto.randomUUID()
  try {
    await loadProducts()
    if (props.orderId) {
      const order = await api<Order>(root + '/orders/' + props.orderId, { signal: lifetime.signal }); original.value = order
      if (order.status !== 'pending') { blocked.value = true; error.value = 'Este pedido não está mais na situação Aguardando.'; return }
      lines.value = order.items.map(i => ({ key: crypto.randomUUID(), productId: i.productId, mode: i.mode, quantity: i.quantity, deferred: i.deferredContainerQuantity }))
      source.value = order.source; timing.value = order.paymentTiming; method.value = order.paymentMethod; notes.value = order.notes ?? ''; addressId.value = order.customerAddressId
      await chooseCustomer(order.customerId, true)
    } else { lines.value = []; addLine() }
  } catch (e) { if (!lifetime.signal.aborted) { error.value = errorMessage(e); initialFailed.value = true } }
  finally { loading.value = false }
  if (!props.orderId && !error.value) await findCustomers()
}
async function refreshReferences() {
  saving.value = true; error.value = ''
  try { await loadProducts(); if (customer.value) await chooseCustomer(customer.value.id, true); referencesChanged.value = false }
  catch (e) { error.value = errorMessage(e) }
  finally { saving.value = false }
}
async function save() {
  error.value = ''
  if (!customer.value?.isActive || !address.value) { error.value = 'Selecione um cliente ativo e um endereço de entrega.'; return }
  if (!lines.value.length || lines.value.some(line => !current(line) || salePrice(current(line), line.mode) === null || !Number.isInteger(Number(line.quantity)) || Number(line.quantity) < 1 || Number(line.quantity) > 2147483647 || !Number.isInteger(Number(line.deferred)) || Number(line.deferred) < 0 || Number(line.deferred) > Number(line.quantity))) { error.value = 'Confira produtos, modalidades e quantidades inteiras dos itens.'; return }
  if (new Set(lines.value.map(line => line.productId + '/' + line.mode)).size !== lines.value.length) { error.value = 'Agrupe a quantidade dos itens que possuem o mesmo produto e modalidade.'; return }
  if (!Number.isFinite(total.value) || total.value <= 0 || total.value > 9999999999.99) { error.value = 'Confira o valor total do pedido.'; return }
  saving.value = true
  try {
    const result = await api<Order>(root + '/orders' + (props.orderId ? '/' + props.orderId : ''), { method: props.orderId ? 'PUT' : 'POST', body: {
      operationId: operationId.value, ...(original.value ? { expectedVersion: original.value.version } : {}),
      details: { unitId: props.unit.id, customerId: customer.value.id, customerAddressId: addressId.value, source: source.value, paymentTiming: timing.value, paymentMethod: method.value, notes: notes.value,
        items: lines.value.map(line => ({ productId: line.productId, mode: line.mode, quantity: Number(line.quantity), deferredContainerQuantity: line.mode === 'exchange' ? Number(line.deferred) : 0, expectedProductVersion: current(line)!.version })) },
    } })
    emit('saved', result.id)
  } catch (e) {
    error.value = errorMessage(e)
    if (e instanceof ApiError) { blocked.value = ['order_version_conflict', 'order_operation_conflict', 'order_not_pending'].includes(e.code ?? ''); referencesChanged.value = ['order_catalog_changed', 'order_credit_not_authorized', 'order_containers_not_authorized', 'order_customer_inactive'].includes(e.code ?? '') }
  } finally { saving.value = false }
}
onMounted(initialize)
</script>

<template>
  <AppDialog :icon="ClipboardList" :title="orderId ? 'Editar Pedido' : 'Novo Pedido'" :description="unit.name" :busy="saving" class="order-dialog" @close="emit('close')">
    <form class="company-form" @submit.prevent="save">
      <div class="dialog-body company-form-fields form">
        <Notice :message="error" /><Notice :message="searchError" />
        <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando cadastro…</div>
        <div v-else-if="initialFailed" class="empty-state"><p>Não foi possível preparar o cadastro do pedido.</p><button type="button" class="button secondary" @click="initialize">Tentar novamente</button></div>
        <template v-else>
          <p v-if="orderId" class="form-hint">A edição usa os preços e o endereço atuais dos cadastros. Confira o total e o endereço antes de salvar. As versões anteriores ficam no histórico.</p>
          <section class="dialog-section">
          <h3>Cliente e Entrega</h3>
          <template v-if="!customer">
            <div class="order-customer-search"><label class="search-input"><Search :size="18" aria-hidden="true" /><input v-model="customerQuery" type="search" aria-label="Buscar cliente do pedido" placeholder="Nome ou telefone do cliente" :disabled="disabled || selecting" @keydown.enter.prevent="findCustomers" /></label><button type="button" class="button secondary" :disabled="disabled || selecting" @click="findCustomers"><Search :size="16" /> Buscar</button></div>
            <label>Cliente<select v-model="customerChoice" required aria-label="Cliente do pedido" :disabled="disabled || searching || selecting || !matches.length" @change="chooseCustomer(customerChoice)"><option value="" disabled>{{ searching ? 'Buscando clientes…' : matches.length ? `Selecione o cliente · ${customerTotal} encontrado${customerTotal === 1 ? '' : 's'}` : 'Nenhum cliente encontrado' }}</option><option v-for="match in matches" :key="match.id" :value="match.id">{{ match.name }} · {{ formatCustomerPhone(match.phoneNumber) }}</option></select></label>
            <p v-if="searching || selecting" role="status" class="form-hint">Buscando cliente…</p>
            <p v-else-if="!matches.length && !searchError" class="form-hint">Nenhum cliente ativo encontrado. Cadastre o cliente em Clientes ou ajuste a busca.</p>
            <p v-else-if="!searchError" class="form-hint" role="status">{{ customerTotal === 1 ? '1 cliente encontrado.' : `${customerTotal} clientes encontrados.` }} Abra o campo Cliente para selecionar.<template v-if="customerTotal > matches.length"> Exibindo os primeiros {{ matches.length }}; refine a busca por nome ou telefone.</template></p>
            <button v-if="searchError" type="button" class="button secondary" :disabled="disabled || searching || selecting" @click="findCustomers">Tentar novamente</button>
          </template>
          <template v-else>
            <div class="order-customer-selected"><div><strong>{{ customer.name }}</strong><small>{{ formatCustomerPhone(customer.phoneNumber) }}</small></div><button type="button" class="button secondary" :disabled="disabled || selecting" @click="changeCustomer">Trocar cliente</button></div>
            <label>Endereço de entrega<select v-model="addressId" required :disabled="disabled || selecting"><option value="" disabled>Selecione o endereço</option><option v-for="place in customer.addresses" :key="place.id" :value="place.id">{{ place.label }} · {{ place.addressDetails.street }}, {{ place.addressDetails.number }}</option></select></label>
            <p v-if="address" class="form-hint">{{ address.addressDetails.street }}, {{ address.addressDetails.number }} · {{ address.addressDetails.neighborhood }} · {{ address.addressDetails.city }}/{{ address.addressDetails.state }}<template v-if="address.complement"> · {{ address.complement }}</template><template v-if="address.reference"> · {{ address.reference }}</template></p>
          </template>
          </section>
          <section class="dialog-section">
          <h3>Condições do Pedido</h3>
          <div class="order-field-grid"><label>Canal do pedido<select v-model="source" required :disabled="disabled"><option value="" disabled>Selecione</option><option v-for="(label, value) in orderSources" :key="value" :value="value">{{ label }}</option></select></label><label>Pagamento combinado<select v-model="timing" :disabled="disabled || !customer"><option value="on_delivery">Na entrega</option><option value="later" :disabled="!customer?.allowPayLater">Pagamento posterior</option></select></label><label>Forma de pagamento<select v-model="method" :disabled="disabled"><option v-for="(label, value) in paymentMethods" :key="value" :value="value">{{ label }}</option></select></label></div>
          <p class="form-hint">O pagamento combinado não registra quitação. {{ customer?.allowPayLater ? 'Cliente autorizado para pagamento posterior.' : 'Pagamento posterior exige autorização no cadastro do cliente.' }}</p>
          </section>
          <fieldset v-for="(line, index) in lines" :key="line.key" class="order-line" :disabled="disabled"><legend>Item {{ index + 1 }}</legend><div class="order-line-heading"><label>Produto<select v-model="line.productId" required :aria-label="`Produto do item ${index + 1}`" @change="changeProduct(line)"><option value="" disabled>Selecione o produto</option><option v-if="line.productId && !current(line)" :value="line.productId" disabled>Produto indisponível — selecione outro</option><option v-for="product in products" :key="product.id" :value="product.id">{{ product.name }} · {{ product.code }}</option></select></label><button type="button" class="icon-button danger-text" :aria-label="`Remover item ${index + 1}`" :disabled="disabled || lines.length === 1" @click="lines.splice(index, 1)"><Trash2 :size="18" /></button></div>
            <div class="order-field-grid"><label>Modalidade<select v-model="line.mode" :aria-label="`Modalidade do item ${index + 1}`" @change="line.deferred = 0"><option v-for="mode in saleModes.filter(m => (m.value === 'unit') === (current(line)?.kind === 'standard'))" :key="mode.value" :value="mode.value" :disabled="salePrice(current(line), mode.value) === null">{{ mode.label }}</option></select></label><label>Quantidade<input v-model="line.quantity" type="number" inputmode="numeric" min="1" max="2147483647" step="1" required :aria-label="`Quantidade do item ${index + 1}`" /></label><label v-if="line.mode === 'exchange'">Devolver depois<input v-model="line.deferred" type="number" inputmode="numeric" min="0" :max="Number(line.quantity)" step="1" required :disabled="!customer?.allowContainerReturnLater || disabled" :aria-label="`Recipientes para devolver depois do item ${index + 1}`" /></label></div>
            <p class="form-hint" v-if="line.mode === 'exchange'">Entregar {{ line.quantity || 0 }} cheio(s), recolher {{ Math.max(0, Number(line.quantity) - Number(line.deferred)) }} vazio(s) e deixar {{ line.deferred || 0 }} para devolver depois. {{ customer?.allowContainerReturnLater ? '' : 'Devolução posterior exige autorização no cadastro do cliente.' }}</p><p v-else class="form-hint">{{ line.mode === 'unit' ? 'Entregar as unidades do produto.' : line.mode === 'full_container' ? 'Entregar cheio, sem recolher recipiente.' : 'Entregar recipiente vazio, sem recolher outro.' }}</p>
            <div class="order-line-total"><span>Unitário: {{ salePrice(current(line), line.mode) === null ? '—' : formatPrice(salePrice(current(line), line.mode)!) }}</span><strong>Subtotal: {{ formatPrice(subtotal(line)) }}</strong></div>
          </fieldset>
          <p v-if="!products.length" class="form-hint">Cadastre e ative os produtos com preços antes de criar pedidos.</p><button type="button" class="button secondary" :disabled="disabled || lines.length >= 50" @click="addLine"><Plus :size="16" /> Adicionar item</button>
          <label>Observações<textarea v-model="notes" v-uppercase maxlength="1000" rows="2" :disabled="disabled" /></label>
          <div class="order-total"><span>Total do Pedido</span><strong>{{ formatPrice(total) }}</strong></div>
          <p v-if="blocked" class="form-hint">Carregar a versão atual descarta as alterações deste formulário. Se houve falha de conexão, consulte os pedidos antes de iniciar outro cadastro.</p>
        </template>
      </div>
      <div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="emit('close')">Cancelar</button><button v-if="blocked && orderId" type="button" class="button primary" :disabled="saving" @click="initialize"><RefreshCw :size="16" /> Carregar versão atual</button><button v-else-if="referencesChanged" type="button" class="button primary" :disabled="saving" @click="refreshReferences">Atualizar cadastros</button><button v-else-if="!blocked" class="button primary" :disabled="saving || loading || selecting || !customer || !products.length">{{ saving ? 'Salvando…' : orderId ? 'Salvar alterações' : 'Cadastrar pedido' }}</button></div>
    </form>
  </AppDialog>
</template>
