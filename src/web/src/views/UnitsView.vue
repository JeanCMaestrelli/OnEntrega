<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref } from 'vue'
import { useRoute } from 'vue-router'
import { MapPin, Plus, Search, Building2, Pencil, RefreshCw } from '@lucide/vue'
import { can, session } from '../session'
import { api, ApiError, errorMessage } from '../api'
import type { Unit } from '../types'
import AppDialog from '../components/AppDialog.vue'
import AddressFields from '../components/AddressFields.vue'
import { emptyAddress, formatAddress } from '../address'
import Notice from '../components/Notice.vue'
const id = session.context!.tenantId, base = `/tenants/${id}/units`
const units = ref<Unit[]>([]), query = ref(''), loading = ref(true), error = ref(''), success = ref('')
const modal = ref(false), editing = ref<Unit | null>(null), name = ref(''), address = ref(emptyAddress()), saving = ref(false), formError = ref(''), conflict = ref(false)
const controller = new AbortController()
const route = useRoute()
onScopeDispose(() => controller.abort())
const filtered = computed(() => units.value.filter(u => `${u.name} ${u.address}`.toLocaleLowerCase('pt-BR').includes(query.value.toLocaleLowerCase('pt-BR'))))
async function load() {
  loading.value = true; error.value = ''
  try { units.value = await api<Unit[]>(base, { signal: controller.signal }) }
  catch(e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { loading.value = false }
}
function open(unit: Unit | null = null) {
  editing.value = unit; name.value = unit?.name ?? ''; address.value = unit?.addressDetails ? { ...unit.addressDetails } : emptyAddress()
  formError.value = ''; conflict.value = false; modal.value = true
}
async function reloadVersion() {
  if (!editing.value) return
  saving.value = true
  try {
    const unit = await api<Unit>(`${base}/${editing.value.id}`, { signal: controller.signal })
    editing.value = unit; name.value = unit.name; address.value = unit.addressDetails ? { ...unit.addressDetails } : emptyAddress(); conflict.value = false; formError.value = ''
  } catch(e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
async function save() {
  saving.value = true; formError.value = ''
  try {
    const result = await api<Unit>(editing.value ? `${base}/${editing.value.id}` : base, {
      method: editing.value ? 'PUT' : 'POST',
      body: { name: name.value.trim(), address: formatAddress(address.value), addressDetails: { ...address.value }, ...(editing.value ? { expectedVersion: editing.value.version } : {}) },
      signal: controller.signal,
    })
    units.value = [...units.value.filter(u => u.id !== result.id), result].sort((a,b) => a.name.localeCompare(b.name, 'pt-BR'))
    success.value = editing.value ? 'Unidade atualizada.' : 'Nova unidade cadastrada.'
    modal.value = false
  } catch(e) { formError.value = errorMessage(e); conflict.value = e instanceof ApiError && e.code === 'version_conflict' }
  finally { saving.value = false }
}
onMounted(async () => { await load(); if (route.query.nova && can('units.manage') && session.context?.allUnits) open() })
</script>

<template>
  <PageHeading :icon="Building2" title="Unidades" eyebrow="SUA ESTRUTURA" description="Organize os pontos de distribuição da sua empresa."><button v-if="can('units.manage') && session.context?.allUnits" class="button primary" @click="open()"><Plus :size="18" /> Nova unidade</button></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <section class="panel">
    <div class="table-toolbar"><div><h2>Pontos de Distribuição <span v-if="!loading" class="count">{{ units.length }}</span></h2><p>{{ session.context?.allUnits ? 'Todas as unidades da empresa.' : 'Unidades disponíveis para o seu acesso.' }}</p></div><label class="search-input"><Search :size="18" /><input v-model="query" type="search" aria-label="Buscar unidades" placeholder="Buscar unidade ou endereço" /></label></div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando unidades…</div>
    <div v-else-if="error" class="empty-state"><Building2 :size="34" /><h3>Não conseguimos carregar as unidades</h3><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
    <div v-else-if="!filtered.length" class="empty-state"><Building2 :size="36" /><h3>{{ query ? 'Nenhuma unidade encontrada' : 'Sua próxima base começa aqui' }}</h3><p>{{ query ? 'Tente buscar por outro nome ou endereço.' : 'Cadastre um ponto de distribuição para organizar sua operação.' }}</p><button v-if="query" class="button secondary" @click="query = ''">Limpar busca</button><button v-else-if="can('units.manage') && session.context?.allUnits" class="button primary" @click="open()"><Plus :size="17" /> Cadastrar unidade</button></div>
    <div v-else class="table-scroll"><table><thead><tr><th>Unidade</th><th>Endereço</th><th>Situação</th><th v-if="can('units.manage')" class="align-right"><span class="sr-only">Ações</span></th></tr></thead><tbody><tr v-for="unit in filtered" :key="unit.id"><td><div class="table-primary"><span class="unit-icon"><Building2 :size="19" /></span><strong>{{ unit.name }}</strong></div></td><td><span class="table-address"><MapPin :size="15" />{{ unit.address }}</span></td><td><span class="badge" :class="unit.isActive ? 'positive' : 'muted'">{{ unit.isActive ? 'Ativa' : 'Inativa' }}</span></td><td v-if="can('units.manage')" class="align-right"><button class="icon-button" :aria-label="`Editar ${unit.name}`" @click="open(unit)"><Pencil :size="18" /></button></td></tr></tbody></table></div>
    <footer v-if="!loading && !error && filtered.length" class="table-footer">{{ filtered.length }} {{ filtered.length === 1 ? 'unidade' : 'unidades' }}{{ query ? ' na busca' : ' cadastradas' }}</footer>
  </section>
  <AppDialog :icon="MapPin" v-if="modal" :title="editing ? 'Editar Unidade' : 'Nova Unidade'" description="Informe os dados do ponto de distribuição." :busy="saving" @close="modal = false">
    <form class="company-form unit-form" @submit.prevent="save"><div class="form dialog-body company-form-fields"><Notice :message="formError" /><label>Nome da unidade<input v-model="name" v-uppercase required minlength="2" maxlength="160" placeholder="Ex.: Base Centro" :disabled="saving || conflict" autofocus /></label>
      <p v-if="editing && !editing.addressDetails" class="form-hint">Endereço anterior: <strong>{{ editing.address }}</strong>. Complete os campos abaixo para salvar no novo padrão.</p>
      <AddressFields :key="editing?.version ?? 'new'" v-model="address" title="Endereço da Unidade" :disabled="saving || conflict" />
      <p v-if="conflict" class="form-hint">Carregar a versão atual substituirá os campos deste formulário.</p></div>
      <div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="modal = false">Cancelar</button><button v-if="conflict" type="button" class="button primary" :disabled="saving" @click="reloadVersion"><RefreshCw :size="16" /> Carregar versão atual</button><button v-else class="button primary" :disabled="saving">{{ saving ? 'Salvando…' : editing ? 'Salvar alterações' : 'Cadastrar unidade' }}</button></div></form>
  </AppDialog>
</template>
