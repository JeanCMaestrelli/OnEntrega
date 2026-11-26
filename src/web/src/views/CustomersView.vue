<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { ContactRound, Plus, Search, Pencil, RefreshCw, Trash2, ChevronLeft, ChevronRight, Package } from '@lucide/vue'
import { can, session } from '../session'
import { api, ApiError, errorMessage } from '../api'
import type { Customer, CustomerAddress, CustomerPage, CustomerSummary } from '../types'
import { emptyAddress } from '../address'
import { customerPhoneDigits, formatCustomerPhone } from '../customerPhone'
import AppDialog from '../components/AppDialog.vue'
import AddressFields from '../components/AddressFields.vue'
import Notice from '../components/Notice.vue'
import ContainerLedgerDialog from '../components/ContainerLedgerDialog.vue'

type FormAddress = CustomerAddress & { key: string }
const base = `/tenants/${session.context!.tenantId}/customers`
const customers = ref<CustomerSummary[]>([]), total = ref(0), page = ref(1), query = ref(''), status = ref('active')
const loading = ref(true), error = ref(''), success = ref('')
const modal = ref(false), editingId = ref(''), editing = ref<Customer | null>(null), detailLoading = ref(false), saving = ref(false), conflict = ref(false), formError = ref('')
const name = ref(''), phone = ref(''), notes = ref(''), isActive = ref(true), allowPayLater = ref(false), addresses = ref<FormAddress[]>([])
const duplicateCount = ref(0), formGeneration = ref(0)
const mayCredit = computed(() => can('customers.credit.manage') && session.context?.allUnits)
const mayContainerPolicy = computed(() => can('customers.containers.policy.manage') && session.context?.allUnits)
const allowContainerReturnLater = ref(false), ledgerCustomer = ref<CustomerSummary | null>(null)
const pages = computed(() => Math.max(1, Math.ceil(total.value / 20)))
let listController: AbortController | null = null, detailController: AbortController | null = null, phoneController: AbortController | null = null
let timer: ReturnType<typeof setTimeout> | undefined
let disposed = false, loadGeneration = 0, phoneGeneration = 0
onScopeDispose(() => { disposed = true; clearTimeout(timer); listController?.abort(); detailController?.abort(); phoneController?.abort() })
function queueLoad() { loadGeneration++; loading.value = true; error.value = ''; clearTimeout(timer); listController?.abort(); timer = setTimeout(load, 200) }
watch([query, status], () => { page.value = 1; queueLoad() })
watch(page, queueLoad)
watch(phone, () => { phoneGeneration++; duplicateCount.value = 0; phoneController?.abort() })
async function load() {
  listController?.abort(); const controller = new AbortController(); listController = controller
  const generation = ++loadGeneration
  loading.value = true; error.value = ''
  const params = new URLSearchParams({ search: query.value, page: String(page.value), pageSize: '20' })
  if (status.value !== 'all') params.set('isActive', String(status.value === 'active'))
  try {
    const result = await api<CustomerPage>(base + '?' + params, { signal: controller.signal })
    if (!disposed && generation === loadGeneration) {
      customers.value = result.items; total.value = result.total
      if (page.value > pages.value) page.value = pages.value
    }
  } catch (e) { if (!controller.signal.aborted && !disposed) error.value = errorMessage(e) }
  finally { if (generation === loadGeneration && !disposed) loading.value = false }
}
function freshAddress(): FormAddress { return { key: crypto.randomUUID(), label: 'PRINCIPAL', addressDetails: emptyAddress(), isPrimary: true, complement: '', reference: '' } }
function addAddress() {
  if (addresses.value.length >= 10) return
  addresses.value.push({ ...freshAddress(), label: `ENDEREÇO ${addresses.value.length + 1}`, isPrimary: false })
}
function removeAddress(index: number) {
  if (addresses.value.length === 1) return
  const removed = addresses.value.splice(index, 1)[0]!
  if (removed.isPrimary) addresses.value[0]!.isPrimary = true
}
function primary(index: number) { addresses.value.forEach((address, i) => address.isPrimary = i === index) }
function resetPhoneCheck() { phoneGeneration++; phoneController?.abort(); duplicateCount.value = 0 }
function openNew() {
  detailController?.abort(); editingId.value = ''; editing.value = null; name.value = ''; phone.value = ''; notes.value = ''
  isActive.value = true; allowPayLater.value = false; addresses.value = [freshAddress()]; formGeneration.value++
  allowContainerReturnLater.value = false
  formError.value = ''; conflict.value = false; detailLoading.value = false; resetPhoneCheck(); modal.value = true
}
async function openEdit(id: string) {
  editingId.value = id; editing.value = null; modal.value = true; detailLoading.value = true; formError.value = ''; resetPhoneCheck()
  detailController?.abort(); const controller = new AbortController(); detailController = controller
  try {
    const customer = await api<Customer>(base + '/' + id, { signal: controller.signal })
    if (controller.signal.aborted || disposed) return
    editing.value = customer; name.value = customer.name; phone.value = formatCustomerPhone(customer.phoneNumber); notes.value = customer.notes ?? ''
    isActive.value = customer.isActive; allowPayLater.value = customer.allowPayLater
    allowContainerReturnLater.value = customer.allowContainerReturnLater
    addresses.value = customer.addresses.map(a => ({ ...a, addressDetails: { ...a.addressDetails }, key: crypto.randomUUID() }))
    formGeneration.value++; conflict.value = false
  } catch (e) { if (!controller.signal.aborted && !disposed) formError.value = errorMessage(e) }
  finally { if (!controller.signal.aborted && !disposed) detailLoading.value = false }
}
async function checkPhone() {
  const digits = customerPhoneDigits(phone.value)
  if (digits.length < 10) return
  resetPhoneCheck(); const generation = phoneGeneration
  const controller = new AbortController(); phoneController = controller
  const params = new URLSearchParams({ phoneNumber: digits, pageSize: '1' })
  if (editingId.value) params.set('excludeId', editingId.value)
  try {
    const result = await api<CustomerPage>(base + '?' + params, { signal: controller.signal })
    if (!controller.signal.aborted && generation === phoneGeneration && !disposed) duplicateCount.value = result.total
  } catch { /* The advisory lookup does not prevent saving a valid customer. */ }
}
async function save() {
  saving.value = true; formError.value = ''
  try {
    await api(base + (editingId.value ? '/' + editingId.value : ''), {
      method: editingId.value ? 'PUT' : 'POST',
      body: { name: name.value, phoneNumber: customerPhoneDigits(phone.value), notes: notes.value,
        addresses: addresses.value.map(({ key: _key, ...address }) => address),
        ...(mayCredit.value ? { allowPayLater: allowPayLater.value } : {}),
        ...(mayContainerPolicy.value ? { allowContainerReturnLater: allowContainerReturnLater.value } : {}),
        ...(editing.value ? { isActive: isActive.value, expectedVersion: editing.value.version } : {}) },
    })
    modal.value = false; success.value = editingId.value ? 'Cliente atualizado.' : 'Cliente cadastrado.'; await load()
  } catch (e) { formError.value = errorMessage(e); conflict.value = e instanceof ApiError && e.code === 'customer_version_conflict' }
  finally { saving.value = false }
}
onMounted(load)
</script>

<template>
  <PageHeading :icon="ContactRound" title="Clientes" eyebrow="RELACIONAMENTO" description="Contatos e endereços para cuidar de cada entrega."><button v-if="can('customers.manage')" class="button primary" :disabled="loading || !!error" @click="openNew"><Plus :size="18" /> Novo cliente</button></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <section class="panel">
    <div class="table-toolbar"><div><h2>Clientes da Empresa <span v-if="!loading" class="count">{{ total }}</span></h2><p>Cadastro disponível para as filiais desta empresa.</p></div><label class="search-input"><Search :size="18" /><input v-model="query" type="search" aria-label="Buscar clientes" placeholder="Buscar por nome ou telefone" /></label></div>
    <div class="platform-user-filters"><label>Situação<select v-model="status" aria-label="Filtrar clientes por situação"><option value="active">Ativos</option><option value="inactive">Inativos</option><option value="all">Todos</option></select></label></div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando clientes…</div>
    <div v-else-if="error" class="empty-state"><ContactRound :size="36" /><h3>Não conseguimos carregar os clientes</h3><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
    <div v-else-if="!customers.length" class="empty-state"><ContactRound :size="36" /><h3>{{ query || status !== 'active' ? 'Nenhum cliente encontrado' : 'Seu primeiro cliente começa aqui' }}</h3><p>{{ query || status !== 'active' ? 'Ajuste a busca ou a situação selecionada.' : 'Cadastre o contato e o endereço de entrega.' }}</p><button v-if="query || status !== 'active'" class="button secondary" @click="query = ''; status = 'active'">Limpar filtros</button><button v-else-if="can('customers.manage')" class="button primary" @click="openNew"><Plus :size="17" /> Cadastrar cliente</button></div>
    <div v-else class="table-scroll"><table><thead><tr><th>Cliente</th><th>Endereço Principal</th><th>Pagamento Posterior</th><th>Devolução Posterior</th><th>Situação</th><th><span class="sr-only">Ações</span></th></tr></thead><tbody><tr v-for="customer in customers" :key="customer.id"><td><div class="table-primary"><span class="avatar">{{ customer.name.slice(0, 2) }}</span><div><strong>{{ customer.name }}</strong><small>{{ formatCustomerPhone(customer.phoneNumber) }}</small></div></div></td><td class="customer-address-summary">{{ customer.address }}</td><td><span class="badge" :class="customer.allowPayLater ? 'positive' : 'muted'">{{ customer.allowPayLater ? 'Autorizado' : 'Não autorizado' }}</span></td><td><span class="badge" :class="customer.allowContainerReturnLater ? 'positive' : 'muted'">{{ customer.allowContainerReturnLater ? 'Autorizado' : 'Não autorizado' }}</span></td><td><span class="badge" :class="customer.isActive ? 'positive' : 'muted'">{{ customer.isActive ? 'Ativo' : 'Inativo' }}</span></td><td class="align-right"><div class="button-group"><button v-if="can('customers.containers.read')" class="button secondary" :aria-label="`Extrato de recipientes de ${customer.name}`" @click="ledgerCustomer = customer"><Package :size="16" /> Recipientes</button><button v-if="can('customers.manage')" class="button secondary" :aria-label="`Editar cliente ${customer.name}`" @click="openEdit(customer.id)"><Pencil :size="16" /> Editar</button></div></td></tr></tbody></table></div>
    <footer v-if="!loading && !error" class="table-footer customer-pagination"><span>{{ total }} {{ total === 1 ? 'cliente' : 'clientes' }} · Página {{ page }} de {{ pages }}</span><div class="button-group"><button class="button secondary" aria-label="Página anterior de clientes" :disabled="page <= 1" @click="page--"><ChevronLeft :size="16" /> Anterior</button><button class="button secondary" aria-label="Próxima página de clientes" :disabled="page >= pages" @click="page++">Próxima <ChevronRight :size="16" /></button></div></footer>
  </section>
  <AppDialog :icon="ContactRound" v-if="modal" :title="editingId ? 'Editar Cliente' : 'Novo Cliente'" description="Informe o contato e os locais de entrega do cliente." :busy="saving || detailLoading" @close="modal = false; resetPhoneCheck()">
    <form class="company-form" @submit.prevent="save"><div class="form dialog-body company-form-fields"><Notice :message="formError" />
      <div v-if="detailLoading" class="loading-state" role="status"><span class="spinner" /> Carregando cliente…</div>
      <div v-else-if="editingId && !editing" class="empty-state"><p>Não foi possível abrir o cadastro.</p><button type="button" class="button secondary" @click="openEdit(editingId)"><RefreshCw :size="16" /> Tentar novamente</button></div>
      <template v-else>
        <label>Nome do cliente<input v-model="name" v-uppercase required minlength="2" maxlength="160" :disabled="saving || conflict" autocomplete="name" autofocus /></label>
        <label>Telefone<input :value="phone" @input="phone = formatCustomerPhone(($event.target as HTMLInputElement).value)" @blur="checkPhone" type="tel" inputmode="tel" autocomplete="tel-national" required maxlength="15" pattern="\([1-9][0-9]\) ([0-9]{4}|9[0-9]{4})-[0-9]{4}" placeholder="(DD) 99999-9999" :disabled="saving || conflict" /></label>
        <p v-if="duplicateCount" class="form-hint" role="status">Este telefone já aparece em {{ duplicateCount }} {{ duplicateCount === 1 ? 'outro cadastro' : 'outros cadastros' }}. Confira os dados; contatos compartilhados são permitidos.</p>
        <label>Observações<textarea v-model="notes" v-uppercase maxlength="1000" rows="2" placeholder="Informações úteis para o atendimento" :disabled="saving || conflict" /></label>
        <label class="checkbox-label"><input v-model="allowPayLater" type="checkbox" :disabled="saving || conflict || !mayCredit" /> Autorizar pagamento posterior</label>
        <p class="form-hint">{{ mayCredit ? 'Autorize somente clientes que podem pagar após a entrega.' : 'A autorização de pagamento posterior é definida pelo administrador da empresa.' }}</p>
        <label class="checkbox-label"><input v-model="allowContainerReturnLater" type="checkbox" :disabled="saving || conflict || !mayContainerPolicy" /> Autorizar devolução posterior de recipiente</label>
        <p class="form-hint">Permite registrar recipientes que o cliente devolverá depois, independentemente do pagamento. {{ mayContainerPolicy ? 'Desmarcar impede novas pendências e preserva as existentes.' : 'A autorização é definida pelo administrador da empresa.' }}</p>
        <label v-if="editingId">Situação<select v-model="isActive" :disabled="saving || conflict"><option :value="true">Ativo</option><option :value="false">Inativo</option></select></label>
        <fieldset v-for="(address, index) in addresses" :key="`${formGeneration}-${address.key}`" class="customer-address-card" :disabled="saving || conflict">
          <legend>Endereço {{ index + 1 }}</legend>
          <div class="customer-address-options"><label class="checkbox-label"><input :checked="address.isPrimary" type="radio" name="customer-primary-address" @change="primary(index)" /> Principal</label><button type="button" class="icon-button danger-text" :aria-label="`Remover endereço ${index + 1}`" :disabled="saving || conflict || addresses.length === 1" @click="removeAddress(index)"><Trash2 :size="18" /></button></div>
          <label>Identificação do endereço<input v-model="address.label" v-uppercase required minlength="2" maxlength="80" placeholder="Ex.: Casa ou trabalho" /></label>
          <AddressFields v-model="address.addressDetails" title="Endereço de Entrega" :disabled="saving || conflict" />
          <label>Complemento<input v-model="address.complement" v-uppercase maxlength="160" placeholder="Apartamento, bloco ou casa" /></label>
          <label>Ponto de referência<input v-model="address.reference" v-uppercase maxlength="300" /></label>
        </fieldset>
        <button type="button" class="button secondary" :disabled="saving || conflict || addresses.length >= 10" @click="addAddress"><Plus :size="16" /> Adicionar endereço</button>
        <p v-if="conflict" class="form-hint">Carregar a versão atual substituirá os campos deste formulário.</p>
      </template>
    </div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving || detailLoading" @click="modal = false; resetPhoneCheck()">Cancelar</button><button v-if="conflict" type="button" class="button primary" :disabled="saving" @click="openEdit(editingId)"><RefreshCw :size="16" /> Carregar versão atual</button><button v-else class="button primary" :disabled="saving || detailLoading || (!!editingId && !editing)">{{ saving ? 'Salvando…' : editingId ? 'Salvar alterações' : 'Cadastrar cliente' }}</button></div></form>
  </AppDialog>
  <ContainerLedgerDialog v-if="ledgerCustomer" :customer="ledgerCustomer" @close="ledgerCustomer = null" />
</template>
