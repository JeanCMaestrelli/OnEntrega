<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, useId, watch } from 'vue'
import { ArrowUp, ArrowDown, Eye, Route, Save, RefreshCw, MapPin, AlertTriangle } from '@lucide/vue'
import { api, ApiError, errorMessage } from '../api'
import { locationStale, mapStatus, type Itinerary, type ItineraryStop, type MapRoute, type OperationMap } from '../operation-map'
const props = defineProps<{ tenantId: string; data: OperationMap; selected: string; now: number; revisions: Readonly<Record<string, number>>; live: boolean }>()
const emit = defineEmits<{ change: [route: MapRoute | undefined]; fit: []; driver: [id: string]; details: [id: string] }>()
const shiftId = ref(''), plan = ref<Itinerary>(), stops = ref<ItineraryStop[]>([]), result = ref<MapRoute>()
const loading = ref(false), saving = ref(false), calculating = ref(false), error = ref(''), changedElsewhere = ref(false)
const disabledReasonId = useId()
const gpsUnavailableMessage = 'Sem comunicação com o aplicativo do entregador.'
const driver = computed(() => props.data.drivers.find(d => d.shiftId === shiftId.value))
const dirty = computed(() => !!plan.value && JSON.stringify(stops.value.map(s => s.dispatchId)) !== JSON.stringify(plan.value.stops.map(s => s.dispatchId)))
let disposed = false, generation = 0, fetchRevision = 0, refreshAgain = false, timer: ReturnType<typeof setInterval>, attemptedAt = 0, enabled = false
const path = () => `/tenants/${props.tenantId}/shifts/${shiftId.value}/itinerary`
const blocked = computed(() => !plan.value?.stops.length ? 'Nenhuma entrega ativa neste itinerário.'
  : !props.data.routingAvailable ? 'Cálculo de rotas ainda não configurado.'
  : plan.value.stops.some(s => !s.destination) ? 'Marque os destinos pendentes para calcular o percurso completo.'
  : plan.value.stops.length > 50 ? 'O cálculo do percurso aceita até 50 paradas.'
  : !driver.value?.position || locationStale(driver.value.capturedAt, props.now) ? gpsUnavailableMessage : '')
const routeDisabledReason = computed(() => !shiftId.value ? 'Selecione um entregador para exibir o itinerário.'
  : !plan.value ? loading.value ? 'Carregando as paradas do entregador. Aguarde a conclusão.' : 'Não foi possível carregar o itinerário. Clique em Atualizar para tentar novamente.'
  : changedElsewhere.value ? 'Há uma atualização da operação. Atualize antes de continuar.'
  : calculating.value ? 'O percurso está sendo calculado. Aguarde a conclusão.' : blocked.value)
function clearRoute() { generation++; result.value = undefined; calculating.value = false; emit('change', undefined) }
async function load(force = false) {
  if (disposed || !shiftId.value) return
  if (loading.value || saving.value) { refreshAgain = true; return }
  if (dirty.value && !force) { changedElsewhere.value = true; clearRoute(); enabled = false; return }
  const id = shiftId.value, request = ++fetchRevision
  loading.value = true
  try {
    const value = await api<Itinerary>(path())
    if (disposed || id !== shiftId.value || request !== fetchRevision) return
    if (dirty.value && !force) { changedElsewhere.value = true; clearRoute(); enabled = false; return }
    if (plan.value?.version !== value.version || force) { clearRoute(); attemptedAt = 0 }
    plan.value = value; stops.value = [...value.stops]
    changedElsewhere.value = false; error.value = ''
  } catch (e) {
    if (!disposed && id === shiftId.value && request === fetchRevision) {
      error.value = errorMessage(e)
      if (e instanceof ApiError && [401, 403, 404].includes(e.status)) { plan.value = undefined; stops.value = []; clearRoute(); enabled = false }
    }
  } finally {
    if (!disposed && id === shiftId.value && request === fetchRevision) {
      loading.value = false
      if (refreshAgain) { refreshAgain = false; queueMicrotask(() => { void load() }) }
      else if (enabled && !result.value && !blocked.value && !changedElsewhere.value) queueMicrotask(() => { void calculate(true) })
    }
  }
}
function move(index: number, delta: number) {
  const target = index + delta
  if (!plan.value?.canEdit || saving.value || target < 0 || target >= stops.value.length) return
  const rows = [...stops.value]; [rows[index], rows[target]] = [rows[target]!, rows[index]!]; stops.value = rows
  clearRoute(); enabled = false
}
async function save() {
  if (!plan.value?.canEdit || !dirty.value || saving.value) return
  const id = shiftId.value; saving.value = true; error.value = ''
  try {
    const value = await api<Itinerary>(path(), { method: 'PUT', body: { expectedVersion: plan.value.version, dispatchIds: stops.value.map(s => s.dispatchId) } })
    if (disposed || shiftId.value !== id) return
    clearRoute(); plan.value = value; stops.value = [...value.stops]; changedElsewhere.value = false
  } catch (e) {
    if (!disposed && shiftId.value === id) { error.value = errorMessage(e); if (e instanceof ApiError && e.status === 409) changedElsewhere.value = true }
  } finally { if (!disposed && shiftId.value === id) { saving.value = false; if (refreshAgain) { refreshAgain = false; void load() } } }
}
async function calculate(automatic = false) {
  if (blocked.value || dirty.value || saving.value || calculating.value || changedElsewhere.value) return
  const id = shiftId.value, version = plan.value!.version, request = ++generation
  enabled = true; calculating.value = true; attemptedAt = Date.now(); error.value = ''
  try {
    const route = await api<MapRoute>(path() + '/route', { method: 'POST', body: {} })
    if (disposed || id !== shiftId.value || request !== generation || plan.value?.version !== version) return
    if (route.itineraryVersion !== version) { clearRoute(); await load(true); return }
    result.value = route; emit('change', route); if (!automatic) emit('fit')
  } catch (e) {
    if (!disposed && request === generation) {
      enabled = false; error.value = errorMessage(e)
      if (e instanceof ApiError && [401, 403, 404, 409].includes(e.status)) { clearRoute(); void load(true) }
    }
  } finally { if (!disposed && request === generation) calculating.value = false }
}
watch(() => props.selected, id => { if (props.data.drivers.some(d => d.shiftId === id) && !dirty.value && !saving.value) shiftId.value = id }, { immediate: true })
watch(shiftId, () => { fetchRevision++; refreshAgain = false; clearRoute(); enabled = false; plan.value = undefined; stops.value = []; loading.value = false; changedElsewhere.value = false; void load() }, { immediate: true })
watch(() => props.revisions[shiftId.value], () => { void load() })
watch(() => props.live, () => { void load() })
watch(() => props.data.generatedAt, () => { if (!dirty.value) void load() })
watch(blocked, value => { if (value) { clearRoute(); enabled = false } })
onMounted(() => { timer = setInterval(() => {
  if (document.hidden || saving.value) return
  if (!props.live) void load()
  if (enabled && !dirty.value && result.value && driver.value?.position && Date.now() - attemptedAt >= 30_000) {
    const a = result.value.origin, b = driver.value.position
    const distance = Math.hypot((a.latitude - b.latitude) * 111320, (a.longitude - b.longitude) * 111320 * Math.cos(a.latitude * Math.PI / 180))
    if (distance >= 100) void calculate(true)
  } else if (enabled && !result.value && !loading.value && !blocked.value && !changedElsewhere.value) void calculate(true)
}, 10000) })
onBeforeUnmount(() => { disposed = true; clearInterval(timer); clearRoute() })
</script>

<template>
  <section class="itinerary-panel" aria-label="Itinerário do entregador">
    <div class="itinerary-panel-heading">
    <label>Entregador<select v-model="shiftId" :disabled="saving || dirty" aria-label="Entregador do itinerário"><option value="">Selecione o entregador</option><option v-for="item in data.drivers.filter(d => d.status === 'open')" :key="item.shiftId" :value="item.shiftId">{{ item.name }}</option></select></label>
    </div>
    <div class="itinerary-panel-content">
    <p v-if="loading && !plan" role="status">Carregando paradas…</p>
    <p v-if="error" role="status" class="map-route-error">{{ error }}</p>
    <p v-if="changedElsewhere && dirty" role="status" class="map-route-error">Há uma atualização da operação. Atualize antes de continuar.</p>
    <ol v-if="plan" class="itinerary-stops">
      <li v-for="(stop, index) in stops" :key="stop.dispatchId" :data-dispatch-id="stop.dispatchId">
        <span class="itinerary-stop-position" :title="`Parada ${index + 1} do itinerário`"><span class="itinerary-number">{{ index + 1 }}</span><small>Parada</small></span>
        <div class="itinerary-stop-content"><button type="button" class="itinerary-order-link" @click="emit('details', stop.orderId)">#{{ String(stop.orderNumber).padStart(6, '0') }} · {{ stop.customerName }}</button><small>Viagem {{ stop.tripNumber }} do pedido · {{ mapStatus[stop.status] }}</small><small>{{ stop.address }}</small><small v-if="!stop.destination" class="map-route-error"><MapPin :size="13" />Destino não marcado</small></div>
        <div class="itinerary-stop-actions">
          <template v-if="plan.canEdit"><button type="button" class="icon-button" :aria-label="`Subir parada ${index + 1}`" :disabled="index === 0 || saving" @click="move(index, -1)"><ArrowUp :size="16" /></button><button type="button" class="icon-button" :aria-label="`Descer parada ${index + 1}`" :disabled="index === stops.length - 1 || saving" @click="move(index, 1)"><ArrowDown :size="16" /></button></template>
          <button type="button" class="icon-button" :aria-label="`Detalhes do pedido #${String(stop.orderNumber).padStart(6, '0')}`" :title="`Detalhes do pedido #${String(stop.orderNumber).padStart(6, '0')}`" @click="emit('details', stop.orderId)"><Eye :size="16" aria-hidden="true" /></button>
        </div>
      </li>
    </ol>
    <p v-if="plan && !stops.length" class="muted">Nenhuma entrega ativa neste turno.</p>
    </div>
    <div class="itinerary-controls">
    <p v-if="dirty" class="map-route-hint">Salve a sequência para compartilhá-la e calcular o percurso.</p>
    <div v-else-if="routeDisabledReason" :id="disabledReasonId" class="itinerary-unavailable" role="status" aria-atomic="true"><AlertTriangle :size="18" aria-hidden="true" /><div><strong>{{ calculating ? 'Calculando Itinerário' : 'Itinerário Indisponível' }}</strong><p>{{ routeDisabledReason }}</p></div></div>
    <div class="itinerary-actions"><button type="button" class="button secondary" :disabled="!shiftId || loading || saving" @click="load(true)"><RefreshCw :size="14" />{{ dirty ? 'Descartar e Atualizar' : 'Atualizar' }}</button><button v-if="dirty && plan?.canEdit" type="button" class="button primary" :disabled="saving || changedElsewhere" @click="save"><Save :size="14" />{{ saving ? 'Salvando…' : 'Salvar Ordem' }}</button><button v-else type="button" class="button primary" :disabled="!!routeDisabledReason" :aria-describedby="routeDisabledReason ? disabledReasonId : undefined" :title="routeDisabledReason || undefined" @click="calculate()"><Route :size="14" />{{ calculating ? 'Calculando…' : result ? 'Recalcular Percurso' : 'Exibir Itinerário' }}</button></div>
    <p v-if="result" class="map-route-summary" role="status"><strong>{{ (result.distanceMeters / 1000).toLocaleString('pt-BR', { maximumFractionDigits: 1 }) }} km · {{ Math.max(1, Math.ceil(result.durationSeconds / 60)) }} min</strong><small>{{ result.stops?.length }} paradas · Estimativa sem trânsito em tempo real · Geoapify</small></p>
    </div>
  </section>
</template>
