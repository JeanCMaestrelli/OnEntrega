<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref } from 'vue'
import { useRoute } from 'vue-router'
import { Clock, RefreshCw, Check, Search, Package } from '@lucide/vue'
import ShiftCargoDialog from '../components/ShiftCargoDialog.vue'
import PageHeading from '../components/PageHeading.vue'
import AppDialog from '../components/AppDialog.vue'
import Notice from '../components/Notice.vue'
import { api, errorMessage } from '../api'
import { can, session } from '../session'
import type { Unit } from '../types'

interface Shift {
  id: string; unitId: string; unitName: string; vehicleId: string; vehicleName: string; vehiclePlate: string
  driverName: string; status: 'open' | 'closing' | 'closed'; openedAt: string; closeRequestedAt: string | null
  closedAt: string | null; closingNote: string | null; version: number
}
const base = `/tenants/${session.context!.tenantId}`
const route = useRoute()
const units = ref<Unit[]>([]), unitId = ref(''), rows = ref<Shift[]>([])
const loading = ref(true), saving = ref(false), error = ref(''), success = ref(''), query = ref(''), status = ref('active')
if (typeof route.query.unitId === 'string') unitId.value = route.query.unitId
if (typeof route.query.status === 'string' && ['active', 'open', 'closing', 'closed', 'all'].includes(route.query.status)) status.value = route.query.status
if (typeof route.query.search === 'string') query.value = route.query.search
const selected = ref<Shift | null>(null), confirmed = ref(false), note = ref(''), formError = ref('')
const cargoShift = ref<Shift | null>(null)
const controller = new AbortController()
let generation = 0
onScopeDispose(() => controller.abort())
const labels = { open: 'Aberto', closing: 'Aguardando Conferência', closed: 'Encerrado' }
const filtered = computed(() => rows.value.filter(s => (status.value === 'all' || (status.value === 'active' ? s.status !== 'closed' : s.status === status.value))
  && `${s.driverName} ${s.vehicleName} ${s.vehiclePlate}`.toLocaleUpperCase('pt-BR').includes(query.value.trim().toLocaleUpperCase('pt-BR'))))
function date(value: string | null) { return value ? new Date(value).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' }) : '—' }
async function load() {
  const current = ++generation
  loading.value = true; error.value = ''; rows.value = []
  try {
    if (!units.value.length) units.value = await api<Unit[]>(base + '/units', { signal: controller.signal })
    if (!units.value.some(unit => unit.id === unitId.value)) unitId.value = units.value[0]?.id ?? ''
    const result = unitId.value ? await api<Shift[]>(base + '/shifts?unitId=' + unitId.value, { signal: controller.signal }) : []
    if (current === generation && !controller.signal.aborted) rows.value = result
  } catch (e) { if (current === generation && !controller.signal.aborted) error.value = errorMessage(e) }
  finally { if (current === generation) loading.value = false }
}
function open(shift: Shift) { selected.value = shift; confirmed.value = false; note.value = ''; formError.value = '' }
async function closeShift() {
  if (!selected.value || !confirmed.value) return
  saving.value = true; formError.value = ''
  try {
    const requesting = selected.value.status === 'open'
    await api<Shift>(base + `/shifts/${selected.value.id}/${requesting ? 'close-requests' : 'confirm-close'}`, { method: 'POST', signal: controller.signal,
      body: { expectedVersion: selected.value.version, ...(requesting ? {} : { reconciliationConfirmed: confirmed.value, note: note.value.trim() || null }) } })
    selected.value = null; success.value = requesting ? 'Fechamento solicitado. O turno aguarda a conferência final.' : 'Turno conferido e encerrado. Entregador e veículo liberados.'
    await load()
  } catch (e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
onMounted(load)
</script>

<template>
  <PageHeading :icon="Clock" title="Turnos Operacionais" eyebrow="JORNADA DO ENTREGADOR" description="Acompanhe a abertura e confira o encerramento de cada turno.">
    <button class="button secondary" :disabled="loading" @click="load"><RefreshCw :size="17" /> Atualizar</button>
  </PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <section class="panel">
    <div class="table-toolbar"><div><h2>Jornadas por Filial</h2><p>Horários de operação e rastreabilidade, sem controle de ponto.</p></div>
      <label class="search-input"><Search :size="18" /><input v-model="query" type="search" placeholder="Buscar entregador ou veículo" aria-label="Buscar turno" /></label></div>
    <div class="platform-user-filters">
      <label>Filial<select v-model="unitId" :disabled="loading" @change="load"><option v-for="unit in units" :key="unit.id" :value="unit.id">{{ unit.name }}</option></select></label>
      <label>Situação<select v-model="status"><option value="active">Em aberto ou conferência</option><option value="open">Aberto</option><option value="closing">Aguardando Conferência</option><option value="closed">Encerrado</option><option value="all">Todos</option></select></label>
    </div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando turnos…</div>
    <div v-else-if="!filtered.length" class="empty-state"><Clock :size="34" /><h3>{{ error ? 'Não foi possível carregar os turnos' : 'Nenhum turno encontrado' }}</h3><p v-if="!error">O entregador inicia seu turno pelo aplicativo.</p></div>
    <div v-else class="table-scroll"><table><thead><tr><th>Entregador e Veículo</th><th>Situação</th><th>Abertura</th><th>Solicitação de Fechamento</th><th>Encerramento</th><th><span class="sr-only">Ações</span></th></tr></thead>
      <tbody><tr v-for="shift in filtered" :key="shift.id"><td><strong>{{ shift.driverName }}</strong><small class="cell-subtitle">{{ shift.vehicleName }} · {{ shift.vehiclePlate }}</small></td>
        <td><span class="badge" :class="{ active: shift.status === 'open' }">{{ labels[shift.status] }}</span></td><td>{{ date(shift.openedAt) }}</td><td>{{ date(shift.closeRequestedAt) }}</td>
        <td>{{ date(shift.closedAt) }}<small v-if="shift.closingNote" class="cell-subtitle">{{ shift.closingNote }}</small></td>
        <td><div class="button-group"><button class="button secondary" :aria-label="`Carga de ${shift.driverName}`" @click="cargoShift = shift"><Package :size="16" /> Carga</button><button v-if="shift.status !== 'closed' && can('shifts.manage')" class="button secondary" @click="open(shift)"><Check :size="16" /> {{ shift.status === 'open' ? 'Solicitar Fechamento' : 'Conferir e Encerrar' }}</button></div></td></tr></tbody></table></div>
    <div class="table-footer"><span>Até 100 turnos por filial. Os turnos ativos aparecem primeiro.</span></div>
  </section>
  <AppDialog v-if="selected" :icon="Check" :title="selected.status === 'open' ? 'Solicitar Fechamento do Turno' : 'Conferir e Encerrar Turno'" :description="selected.status === 'open' ? 'A solicitação mantém o turno bloqueado até a conferência final.' : 'O encerramento libera o entregador e o veículo para uma nova operação.'" :busy="saving" @close="selected = null">
    <form class="company-form" @submit.prevent="closeShift"><div class="form dialog-body company-form-fields">
      <Notice :message="formError" />
      <section class="dialog-section"><h3>{{ selected.driverName }}</h3><p>{{ selected.unitName }} · {{ selected.vehicleName }} · {{ selected.vehiclePlate }}</p><p>Abertura: {{ date(selected.openedAt) }}</p></section>
      <p class="form-hint">Para encerrar, resolva os pedidos atribuídos e devolva à filial todos os produtos e recipientes em posse do entregador. Consulte e movimente pela opção Carga do turno.</p>
      <label class="checkbox-label"><input v-model="confirmed" type="checkbox" required :disabled="saving" /> {{ selected.status === 'open' ? 'Confirmei com a operação que devo solicitar o fechamento deste turno.' : 'Confirmei com a operação que este turno pode ser encerrado.' }}</label>
      <label v-if="selected.status !== 'open'">Observação da Conferência<textarea v-model="note" v-uppercase maxlength="500" rows="3" :disabled="saving" /></label>
    </div><footer class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="selected = null">Cancelar</button><button class="button primary" :disabled="saving || !confirmed">{{ saving ? 'Salvando…' : selected.status === 'open' ? 'Solicitar Fechamento' : 'Encerrar Turno' }}</button></footer></form>
  </AppDialog>
  <ShiftCargoDialog v-if="cargoShift" :shift="cargoShift" @close="cargoShift = null" @changed="load" />
</template>
