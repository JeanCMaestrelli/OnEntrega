<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { MapPin, Plus, Search, Building2, Pencil, RefreshCw } from '@lucide/vue'
import { can, session } from '../session'
import { api, ApiError, errorMessage } from '../api'
import type { Unit, CustomerAddressLocation } from '../types'
import AppDialog from '../components/AppDialog.vue'
import AddressFields from '../components/AddressFields.vue'
import { addressSignature, completeAddress, emptyAddress, formatAddress } from '../address'
import Notice from '../components/Notice.vue'
import AddressLocationDialog from '../components/AddressLocationDialog.vue'
import type { MapPoint } from '../operation-map'
const id = session.context!.tenantId, base = `/tenants/${id}/units`
const units = ref<Unit[]>([]), query = ref(''), loading = ref(true), error = ref(''), success = ref('')
const modal = ref(false), editing = ref<Unit | null>(null), name = ref(''), address = ref(emptyAddress()), saving = ref(false), formError = ref(''), conflict = ref(false)
const location = ref<CustomerAddressLocation | null>(null), locationDraft = ref<ReturnType<typeof emptyAddress> | null>(null), geocoding = ref(false)
watch(address, value => {
  if (location.value && addressSignature(location.value.confirmedAddress) !== addressSignature(value)) location.value = null
  if (locationDraft.value && addressSignature(locationDraft.value) !== addressSignature(value)) locationDraft.value = null
}, { deep: true, flush: 'sync' })
watch(modal, value => { if (!value) locationDraft.value = null })
function confirmLocation(point: MapPoint & { provider: string }) {
  if (!modal.value || !locationDraft.value || addressSignature(locationDraft.value) !== addressSignature(address.value)) return
  location.value = { ...point, confirmedAddress: { ...locationDraft.value } }; locationDraft.value = null
}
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
  editing.value = unit; name.value = unit?.name ?? ''; address.value = unit?.addressDetails ? { ...unit.addressDetails } : emptyAddress(); location.value = unit?.location ?? null
  formError.value = ''; conflict.value = false; modal.value = true
}
async function reloadVersion() {
  if (!editing.value) return
  saving.value = true
  try {
    const unit = await api<Unit>(`${base}/${editing.value.id}`, { signal: controller.signal })
    editing.value = unit; name.value = unit.name; address.value = unit.addressDetails ? { ...unit.addressDetails } : emptyAddress(); location.value = unit.location ?? null; conflict.value = false; formError.value = ''
  } catch(e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
async function save() {
  saving.value = true; formError.value = ''
  try {
    const result = await api<Unit>(editing.value ? `${base}/${editing.value.id}` : base, {
      method: editing.value ? 'PUT' : 'POST',
      body: { name: name.value.trim(), address: formatAddress(address.value), addressDetails: { ...address.value }, location: location.value, ...(editing.value ? { expectedVersion: editing.value.version } : {}) },
      signal: controller.signal,
    })
    units.value = [...units.value.filter(u => u.id !== result.id), result].sort((a,b) => a.name.localeCompare(b.name, 'pt-BR'))
    success.value = editing.value ? 'Unidade atualizada.' : 'Nova unidade cadastrada.'
    modal.value = false
  } catch(e) { formError.value = errorMessage(e); conflict.value = e instanceof ApiError && e.code === 'version_conflict' }
  finally { saving.value = false }
}
onMounted(async () => { if (can('units.manage')) { try { geocoding.value = (await api<{ geocodingAvailable: boolean }>(base + '/address-location/config')).geocodingAvailable } catch { geocoding.value = false } } await load(); if (route.query.nova && can('units.manage') && session.context?.allUnits) open() })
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
      <section class="dialog-section"><h3>Localização da Filial</h3><p>{{ location ? 'Localização confirmada. Salve o cadastro para aplicar este ponto aos mapas.' : 'Use o endereço e o CEP acima para buscar e conferir a entrada da filial no mapa.' }}</p><button type="button" class="button secondary" :disabled="!completeAddress(address) || saving || conflict" @click="locationDraft = { ...address }"><MapPin :size="16" />{{ location ? 'Conferir Localização' : 'Localizar no Mapa' }}</button></section>
      <p v-if="conflict" class="form-hint">Carregar a versão atual substituirá os campos deste formulário.</p></div>
      <div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="modal = false">Cancelar</button><button v-if="conflict" type="button" class="button primary" :disabled="saving" @click="reloadVersion"><RefreshCw :size="16" /> Carregar versão atual</button><button v-else class="button primary" :disabled="saving">{{ saving ? 'Salvando…' : editing ? 'Salvar alterações' : 'Cadastrar unidade' }}</button></div></form>
  </AppDialog>
  <AddressLocationDialog v-if="modal && locationDraft" title="Localização da Filial" :description="name" marker-kind="branch"
    :address="formatAddress(locationDraft)" :initial-point="location" :initial-provider="location?.provider"
    :geocoding="geocoding" :search-path="base + '/address-location/search'" :search-body="locationDraft"
    hint="O ponto será salvo junto com o cadastro da unidade e aparecerá nos mapas da central e do app."
    @close="locationDraft = null" @confirm="confirmLocation" />
</template>
