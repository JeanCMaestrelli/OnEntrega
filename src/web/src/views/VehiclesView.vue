<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref } from 'vue'
import { Truck, Plus, Search, Pencil, RefreshCw } from '@lucide/vue'
import { can, session } from '../session'
import { api, ApiError, errorMessage } from '../api'
import type { Unit, Vehicle, VehicleType } from '../types'
import AppDialog from '../components/AppDialog.vue'
import Notice from '../components/Notice.vue'
import { vehicleIcon } from '../vehicle'

const base = `/tenants/${session.context!.tenantId}`
const vehicles = ref<Vehicle[]>([]), units = ref<Unit[]>([]), loading = ref(true), error = ref(''), success = ref('')
const query = ref(''), unitFilter = ref(''), statusFilter = ref('active')
const modal = ref(false), editing = ref<Vehicle | null>(null), saving = ref(false), formError = ref(''), conflict = ref(false)
const name = ref(''), plate = ref(''), type = ref<VehicleType>('motorcycle'), unitId = ref(''), isActive = ref(true)
const types: Record<VehicleType, string> = { motorcycle: 'Moto', pickup: 'Caminhonete', other: 'Outro' }
const controller = new AbortController()
onScopeDispose(() => controller.abort())
const activeUnits = computed(() => units.value.filter(u => u.isActive))
const filtered = computed(() => vehicles.value.filter(v => {
  const term = query.value.trim().toLocaleUpperCase('pt-BR')
  const normalized = term.replace(/[\s-]/g, '')
  return (!unitFilter.value || v.unitId === unitFilter.value)
    && (statusFilter.value === 'all' || v.isActive === (statusFilter.value === 'active'))
    && (!term || `${v.name} ${v.unitName} ${types[v.type]}`.toLocaleUpperCase('pt-BR').includes(term)
      || (!!normalized && v.plate.replace(/[\s-]/g, '').includes(normalized)))
}))
async function load() {
  loading.value = true; error.value = ''
  try {
    const result = await Promise.all([api<Vehicle[]>(base + '/vehicles', { signal: controller.signal }), api<Unit[]>(base + '/units', { signal: controller.signal })])
    if (!controller.signal.aborted) [vehicles.value, units.value] = result
  } catch (e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { loading.value = false }
}
function open(vehicle: Vehicle | null = null) {
  editing.value = vehicle; name.value = vehicle?.name ?? ''; plate.value = vehicle?.plate ?? ''
  type.value = vehicle?.type ?? 'motorcycle'; isActive.value = vehicle?.isActive ?? true
  unitId.value = vehicle?.unitId ?? (activeUnits.value.some(u => u.id === unitFilter.value) ? unitFilter.value : activeUnits.value.length === 1 ? activeUnits.value[0]!.id : '')
  conflict.value = false; formError.value = ''; modal.value = true
}
async function reloadVersion() {
  if (!editing.value) return
  saving.value = true
  try { open(await api<Vehicle>(base + '/vehicles/' + editing.value.id, { signal: controller.signal })) }
  catch (e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
async function save() {
  saving.value = true; formError.value = ''
  try {
    const result = await api<Vehicle>(base + '/vehicles' + (editing.value ? '/' + editing.value.id : ''), {
      method: editing.value ? 'PUT' : 'POST', signal: controller.signal,
      body: { name: name.value.trim(), plate: plate.value, type: type.value, unitId: unitId.value, ...(editing.value ? { isActive: isActive.value, expectedVersion: editing.value.version } : {}) },
    })
    vehicles.value = [...vehicles.value.filter(v => v.id !== result.id), result].sort((a, b) => a.name.localeCompare(b.name, 'pt-BR'))
    success.value = editing.value ? 'Veículo atualizado.' : 'Veículo cadastrado.'; modal.value = false
  } catch (e) { formError.value = errorMessage(e); conflict.value = e instanceof ApiError && e.code === 'vehicle_version_conflict' }
  finally { saving.value = false }
}
onMounted(load)
</script>

<template>
  <PageHeading :icon="Truck" title="Veículos" eyebrow="SUA FROTA" description="Organize as motos e caminhonetes de cada filial."><button v-if="can('vehicles.manage')" class="button primary" :disabled="loading || !!error || !activeUnits.length" @click="open()"><Plus :size="18" /> Novo veículo</button></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <section class="panel">
    <div class="table-toolbar"><div><h2>Frota da Empresa <span v-if="!loading" class="count">{{ vehicles.length }}</span></h2><p>{{ session.context?.allUnits ? 'Veículos organizados por filial.' : 'Veículos das filiais autorizadas para você.' }}</p></div><label class="search-input"><Search :size="18" /><input v-model="query" type="search" aria-label="Buscar veículos" placeholder="Buscar por nome ou placa" /></label></div>
    <div class="platform-user-filters"><label>Filial<select v-model="unitFilter" aria-label="Filtrar veículos por filial"><option value="">Todas as filiais autorizadas</option><option v-for="unit in units" :key="unit.id" :value="unit.id">{{ unit.name }}</option></select></label><label>Situação<select v-model="statusFilter" aria-label="Filtrar veículos por situação"><option value="active">Ativos</option><option value="inactive">Inativos</option><option value="all">Todos</option></select></label></div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando veículos…</div>
    <div v-else-if="error" class="empty-state"><Truck :size="36" /><h3>Não conseguimos carregar os veículos</h3><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
    <div v-else-if="!filtered.length" class="empty-state"><Truck :size="36" /><h3>{{ vehicles.length ? 'Nenhum veículo encontrado' : 'Sua frota começa aqui' }}</h3><p>{{ vehicles.length ? 'Ajuste a busca ou os filtros para encontrar o veículo.' : 'Cadastre nome, placa e filial para identificar cada veículo.' }}</p><button v-if="vehicles.length" class="button secondary" @click="query = ''; unitFilter = ''; statusFilter = 'all'">Limpar filtros</button><button v-else-if="can('vehicles.manage') && activeUnits.length" class="button primary" @click="open()"><Plus :size="17" /> Cadastrar veículo</button><p v-if="!activeUnits.length">Cadastre uma filial ativa antes de incluir veículos.</p></div>
    <div v-else class="table-scroll"><table><thead><tr><th>Veículo</th><th>Tipo</th><th>Filial</th><th>Situação</th><th v-if="can('vehicles.manage')"><span class="sr-only">Ações</span></th></tr></thead><tbody><tr v-for="vehicle in filtered" :key="vehicle.id"><td><div class="table-primary"><span class="unit-icon"><component :is="vehicleIcon(vehicle.type)" :size="20" aria-hidden="true" /></span><div><strong>{{ vehicle.name }}</strong><small>{{ vehicle.plate }}</small></div></div></td><td>{{ types[vehicle.type] }}</td><td>{{ vehicle.unitName }}</td><td><span class="badge" :class="vehicle.isActive ? 'positive' : 'muted'">{{ vehicle.isActive ? 'Ativo' : 'Inativo' }}</span></td><td v-if="can('vehicles.manage')" class="align-right"><button class="button secondary" :aria-label="`Editar veículo ${vehicle.name}`" @click="open(vehicle)"><Pencil :size="16" /> Editar</button></td></tr></tbody></table></div>
    <footer v-if="!loading && !error" class="table-footer">{{ filtered.length }} {{ filtered.length === 1 ? 'veículo' : 'veículos' }} nesta lista</footer>
  </section>
  <AppDialog :icon="vehicleIcon(type)" v-if="modal" :title="editing ? 'Editar Veículo' : 'Novo Veículo'" description="Identifique o veículo e a filial responsável por ele." :busy="saving" @close="modal = false">
    <form class="company-form" @submit.prevent="save"><div class="form dialog-body company-form-fields"><Notice :message="formError" />
      <label>Nome/apelido<input v-model="name" v-uppercase required minlength="2" maxlength="160" placeholder="Ex.: Moto azul" :disabled="saving || conflict" autofocus /></label>
      <label>Placa<input v-model="plate" v-uppercase required maxlength="8" pattern="[A-Z]{3}-?[0-9][A-Z0-9][0-9]{2}" placeholder="ABC-1234 ou ABC1D23" autocomplete="off" :disabled="saving || conflict" /></label>
      <label>Tipo<select v-model="type" required :disabled="saving || conflict"><option v-for="(label, value) in types" :key="value" :value="value">{{ label }}</option></select></label>
      <label>Filial<select v-model="unitId" required :disabled="saving || conflict"><option value="" disabled>Selecione uma filial</option><option v-for="unit in activeUnits" :key="unit.id" :value="unit.id">{{ unit.name }}</option></select></label>
      <label v-if="editing">Situação<select v-model="isActive" :disabled="saving || conflict"><option :value="true">Ativo</option><option :value="false">Inativo</option></select></label>
      <p v-if="editing && !isActive" class="form-hint">O cadastro e o histórico serão preservados. Reative o veículo quando voltar a utilizá-lo.</p>
      <p v-if="conflict" class="form-hint">Carregar a versão atual substituirá os campos deste formulário.</p>
    </div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="modal = false">Cancelar</button><button v-if="conflict" type="button" class="button primary" :disabled="saving" @click="reloadVersion"><RefreshCw :size="16" /> Carregar versão atual</button><button v-else class="button primary" :disabled="saving">{{ saving ? 'Salvando…' : editing ? 'Salvar alterações' : 'Cadastrar veículo' }}</button></div></form>
  </AppDialog>
</template>
