<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { ShoppingBasket, Plus, Search, Pencil, RefreshCw, ChevronLeft, ChevronRight } from '@lucide/vue'
import { can, session } from '../session'
import { api, ApiError, errorMessage } from '../api'
import type { Product, ProductPage } from '../types'
import { formatPrice, parsePrice, priceInput } from '../price'
import AppDialog from '../components/AppDialog.vue'
import Notice from '../components/Notice.vue'
import MoneyInput from '../components/MoneyInput.vue'
import { productKindLabel, type ProductKind } from '../product'

const base = `/tenants/${session.context!.tenantId}/products`
const modes = [
  { key: 'exchangePrice', label: 'Carga', description: 'Entrega um cheio e recolhe um vazio.' },
  { key: 'fullContainerPrice', label: 'Recipiente + Carga', description: 'Entrega um cheio, sem recolher vazio. Informe o preço total.' },
  { key: 'emptyContainerPrice', label: 'Somente Recipiente', description: 'Entrega um vazio, sem recolher outro recipiente.' },
] as const
type ModeKey = typeof modes[number]['key']
const products = ref<Product[]>([]), total = ref(0), page = ref(1), query = ref(''), status = ref('all')
const loading = ref(true), error = ref(''), success = ref(''), modal = ref(false), editing = ref<Product | null>(null)
const kind = ref<ProductKind>('container'), unitPrice = ref('')
const code = ref(''), name = ref(''), isActive = ref(true), saving = ref(false), conflict = ref(false), formError = ref('')
const enabled = ref<Record<ModeKey, boolean>>({ exchangePrice: true, fullContainerPrice: false, emptyContainerPrice: false })
const prices = ref<Record<ModeKey, string>>({ exchangePrice: '', fullContainerPrice: '', emptyContainerPrice: '' })
const mayManage = computed(() => can('catalog.manage') && session.context?.allUnits)
const pages = computed(() => Math.max(1, Math.ceil(total.value / 20)))
let controller: AbortController | null = null, generation = 0, timer: ReturnType<typeof setTimeout> | undefined
const lifetime = new AbortController()
onScopeDispose(() => { clearTimeout(timer); controller?.abort(); lifetime.abort() })
function queueLoad() { generation++; loading.value = true; error.value = ''; controller?.abort(); clearTimeout(timer); timer = setTimeout(load, 200) }
watch([query, status], () => { page.value = 1; queueLoad() })
watch(page, queueLoad)
async function load() {
  controller?.abort(); const current = new AbortController(); controller = current; const request = ++generation
  loading.value = true; error.value = ''
  const params = new URLSearchParams({ search: query.value, page: String(page.value), pageSize: '20' })
  if (status.value !== 'all') params.set('isActive', String(status.value === 'active'))
  try {
    const result = await api<ProductPage>(base + '?' + params, { signal: current.signal })
    if (!lifetime.signal.aborted && request === generation) {
      products.value = result.items; total.value = result.total
      if (page.value > pages.value) page.value = pages.value
    }
  } catch (e) { if (!current.signal.aborted && !lifetime.signal.aborted) error.value = errorMessage(e) }
  finally { if (request === generation && !lifetime.signal.aborted) loading.value = false }
}
function open(product: Product | null = null) {
  kind.value = product?.kind ?? 'container'; unitPrice.value = product?.unitPrice == null ? '' : priceInput(product.unitPrice)
  editing.value = product; code.value = product?.code ?? ''; name.value = product?.name ?? ''; isActive.value = product?.isActive ?? true
  for (const mode of modes) {
    const value = product?.[mode.key]
    enabled.value[mode.key] = product ? value != null : mode.key === 'exchangePrice'
    prices.value[mode.key] = value == null ? '' : priceInput(value)
  }
  formError.value = ''; conflict.value = false; modal.value = true
}
async function reloadVersion() {
  saving.value = true
  try { open(await api<Product>(base + '/' + editing.value!.id, { signal: lifetime.signal })) }
  catch (e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
async function save() {
  const values: Record<ModeKey, number | null> = { exchangePrice: null, fullContainerPrice: null, emptyContainerPrice: null }
  for (const mode of kind.value === 'standard' ? [] : modes) {
    if (!enabled.value[mode.key]) continue
    const parsed = parsePrice(prices.value[mode.key])
    if (parsed === null) { formError.value = `Informe um preço maior que zero com até duas casas decimais para ${mode.label.toLowerCase()}.`; return }
    values[mode.key] = parsed
  }
  const ordinaryPrice = kind.value === 'standard' && unitPrice.value.trim() ? parsePrice(unitPrice.value) : null
  if (kind.value === 'standard' && unitPrice.value.trim() && ordinaryPrice === null) { formError.value = 'Informe um preço de venda maior que zero, com até duas casas decimais.'; return }
  if (isActive.value && (kind.value === 'standard' ? ordinaryPrice === null : Object.values(values).every(value => value === null))) { formError.value = 'Habilite e informe o preço de pelo menos uma modalidade para ativar o produto.'; return }
  saving.value = true; formError.value = ''
  try {
    const record = editing.value
    await api(base + (record ? '/' + record.id : ''), { method: record ? 'PUT' : 'POST', signal: lifetime.signal,
      body: { code: code.value, name: name.value, kind: kind.value, unitPrice: ordinaryPrice, ...values, isActive: isActive.value, ...(record ? { expectedVersion: record.version } : {}) } })
    modal.value = false; success.value = record ? 'Produto atualizado.' : 'Produto cadastrado.'
    await load()
  } catch (e) { formError.value = errorMessage(e); conflict.value = e instanceof ApiError && e.code === 'product_version_conflict' }
  finally { saving.value = false }
}
onMounted(load)
</script>

<template>
  <PageHeading :icon="ShoppingBasket" title="Produtos" eyebrow="CATÁLOGO" description="Cadastre produtos comuns e produtos com controle de recipiente."><button v-if="mayManage" class="button primary" :disabled="loading || !!error" @click="open()"><Plus :size="18" /> Novo produto</button></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <section class="panel">
    <div class="table-toolbar"><h2>Catálogo da Empresa</h2><label class="search-input"><Search :size="18" /><input v-model="query" type="search" aria-label="Buscar produtos" placeholder="Buscar nome ou código" /></label></div>
    <div class="platform-user-filters"><label>Situação<select v-model="status" aria-label="Filtrar produtos por situação"><option value="all">Todos</option><option value="active">Ativos</option><option value="inactive">Inativos</option></select></label><p class="form-hint catalog-explanation">Produtos comuns usam unidades. Produtos com recipiente controlam cheios, vazios e devoluções.</p></div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando catálogo…</div>
    <div v-else-if="error" class="empty-state"><ShoppingBasket :size="36" /><h3>Não conseguimos carregar o catálogo</h3><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
    <template v-else>
      <div v-if="!products.length" class="empty-state"><ShoppingBasket :size="36" /><h3>Nenhum produto encontrado</h3><p>{{ query || status !== 'all' ? 'Ajuste a busca ou a situação selecionada.' : 'Cadastre gás, água e outros produtos com suas modalidades de venda.' }}</p><button v-if="query || status !== 'all'" class="button secondary" @click="query = ''; status = 'all'">Limpar filtros</button><button v-else-if="mayManage" class="button primary" @click="open()"><Plus :size="17" /> Cadastrar produto</button></div>
      <div v-else class="table-scroll"><table><thead><tr><th>Produto</th><th>Tipo</th><th>Preços de Venda</th><th>Situação</th><th v-if="mayManage"><span class="sr-only">Ações</span></th></tr></thead><tbody><tr v-for="product in products" :key="product.id"><td><div class="table-primary"><span class="unit-icon"><ShoppingBasket :size="19" /></span><div><strong>{{ product.name }}</strong><small>{{ product.code }}</small><small v-if="product.kind === 'standard' ? product.unitPrice == null : modes.every(mode => product[mode.key] === null)">Preços não definidos</small></div></div></td><td>{{ productKindLabel(product.kind) }}</td><td><div class="catalog-price-list"><template v-if="product.kind === 'standard'"><span>Venda por Unidade</span><strong v-if="product.unitPrice != null">{{ formatPrice(product.unitPrice) }}</strong><span v-else class="muted-text">Não definido</span></template><template v-else v-for="mode in modes" :key="mode.key"><span>{{ mode.label }}</span><strong v-if="product[mode.key] !== null">{{ formatPrice(product[mode.key]!) }}</strong><span v-else class="muted-text">Não habilitada</span></template></div></td><td><span class="badge" :class="product.isActive ? 'positive' : 'muted'">{{ product.isActive ? 'Ativo' : 'Inativo' }}</span></td><td v-if="mayManage"><button class="button secondary" :aria-label="`Editar produto ${product.name}`" @click="open(product)"><Pencil :size="16" /> Editar</button></td></tr></tbody></table></div>
      <footer class="table-footer customer-pagination"><span>{{ total }} {{ total === 1 ? 'produto' : 'produtos' }} · Página {{ page }} de {{ pages }}</span><div class="button-group"><button class="button secondary" aria-label="Página anterior de produtos" :disabled="page <= 1" @click="page--"><ChevronLeft :size="16" /> Anterior</button><button class="button secondary" aria-label="Próxima página de produtos" :disabled="page >= pages" @click="page++">Próxima <ChevronRight :size="16" /></button></div></footer>
    </template>
  </section>
  <AppDialog :icon="ShoppingBasket" v-if="modal" :title="editing ? 'Editar Produto' : 'Novo Produto'" description="Cadastre uma vez e habilite as modalidades que sua empresa oferece." :busy="saving" class="catalog-dialog" @close="modal = false">
    <form class="company-form" @submit.prevent="save"><div class="form dialog-body company-form-fields"><Notice :message="formError" />
      <div class="catalog-identity"><label>Código<input v-model="code" v-uppercase required maxlength="40" pattern="[A-Z0-9][A-Z0-9._\-]{0,39}" placeholder="Ex.: AGUA20" :disabled="saving || conflict" autofocus /></label>
      <label>Nome do produto<input v-model="name" v-uppercase required minlength="2" maxlength="160" placeholder="Ex.: Água 20 L" :disabled="saving || conflict" /></label></div>
      <label>Tipo do Produto<select v-model="kind" :disabled="saving || conflict || !!editing"><option value="container">Com Recipiente</option><option value="standard">Produto Comum</option></select></label>
      <p class="form-hint">{{ editing ? 'O tipo é definido no cadastro e preserva o estoque e o histórico. Para um tipo diferente, cadastre outro produto.' : kind === 'standard' ? 'Ex.: carvão 3 kg, gelo ou acendedor. Cada pacote ou peça corresponde a uma unidade.' : 'Ex.: botijão de gás ou galão de água, com controle de cheios e vazios.' }}</p>
      <section v-if="kind === 'standard'" class="dialog-section"><h3>Venda por Unidade</h3><label>Preço de Venda (R$)<MoneyInput v-model="unitPrice" :required="isActive" :disabled="saving || conflict" /></label><p class="form-hint">O estoque e a entrega serão controlados em unidades, sem devolução de recipiente.</p></section>
      <div v-else class="catalog-modes"><fieldset v-for="mode in modes" :key="mode.key" class="catalog-sale-mode"><legend>{{ mode.label }}</legend><label class="checkbox-label"><input v-model="enabled[mode.key]" type="checkbox" :disabled="saving || conflict" /> Habilitar {{ mode.label.toLowerCase() }}</label><p class="form-hint">{{ mode.description }}</p><label v-if="enabled[mode.key]">Preço — {{ mode.label }} (R$)<MoneyInput v-model="prices[mode.key]" required :disabled="saving || conflict" /></label></fieldset></div>
      <label>Situação<select v-model="isActive" :disabled="saving || conflict"><option :value="true">Ativo</option><option :value="false">Inativo</option></select></label><p class="form-hint">Para ativar, habilite ao menos uma modalidade e informe seu preço. Sem preços, salve como inativo para configurar depois.</p>
      <p v-if="conflict" class="form-hint">Carregar a versão atual substituirá os campos deste formulário.</p>
    </div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="modal = false">Cancelar</button><button v-if="conflict" type="button" class="button primary" :disabled="saving" @click="reloadVersion"><RefreshCw :size="16" /> Carregar versão atual</button><button v-else class="button primary" :disabled="saving">{{ saving ? 'Salvando…' : editing ? 'Salvar alterações' : 'Cadastrar produto' }}</button></div></form>
  </AppDialog>
</template>
