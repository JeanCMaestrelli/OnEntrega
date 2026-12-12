<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { Route, RefreshCw, X } from '@lucide/vue'
import { api, ApiError, errorMessage } from '../api'
import { locationStale, type MapPoint, type MapRoute, type OperationMap } from '../operation-map'
const props = defineProps<{ tenantId: string; data: OperationMap; selected: string; now: number }>()
const emit = defineEmits<{ change: [route: MapRoute | undefined]; fit: [] }>()
const orderId = ref(''), shiftId = ref(''), result = ref<MapRoute>(), busy = ref(false), error = ref('')
const order = computed(() => props.data.orders.find(o => o.id === orderId.value))
const driver = computed(() => props.data.drivers.find(d => d.shiftId === shiftId.value))
let enabled = false, disposed = false, generation = 0, attemptedAt = 0, controller: AbortController | undefined
let timer: ReturnType<typeof setInterval>
const blocked = computed(() => {
  if (!order.value || !driver.value) return 'Selecione um pedido e um entregador para visualizar o percurso.'
  if (!order.value.destination) return 'Marque o destino do pedido para visualizar a rota.'
  if (driver.value.status !== 'open') return 'O entregador precisa estar com o turno aberto.'
  if (!driver.value.position || locationStale(driver.value.capturedAt, props.now) || Date.parse(driver.value.capturedAt!) > props.now + 15_000)
    return 'Aguardando GPS recente do entregador.'
  return ''
})
const distance = computed(() => result.value ? result.value.distanceMeters < 1000
  ? `${Math.round(result.value.distanceMeters)} m` : `${(result.value.distanceMeters / 1000).toLocaleString('pt-BR', { maximumFractionDigits: 1 })} km` : '')
const duration = computed(() => {
  const minutes = Math.max(1, Math.ceil((result.value?.durationSeconds ?? 0) / 60))
  return minutes < 60 ? `${minutes} min` : `${Math.floor(minutes / 60)}h${minutes % 60 ? ` ${minutes % 60} min` : ''}`
})
function reset() {
  enabled = false; generation++; controller?.abort(); busy.value = false; error.value = ''; result.value = undefined; emit('change', undefined)
}
watch(() => props.selected, id => {
  const selectedOrder = props.data.orders.find(o => o.id === id)
  if (selectedOrder) {
    orderId.value = id
    const assigned = selectedOrder.trips.find(t => props.data.drivers.some(d => d.shiftId === t.shiftId && d.status === 'open'))
    if (assigned) shiftId.value = assigned.shiftId
  } else if (props.data.drivers.some(d => d.shiftId === id)) shiftId.value = id
}, { immediate: true })
// Replacing an operation snapshot must not clear an unchanged route, but changing its context must.
watch(() => JSON.stringify([orderId.value, shiftId.value, order.value?.destination, driver.value?.vehicleType, driver.value?.status]), reset)
watch(blocked, reason => { if (reason && result.value) { result.value = undefined; emit('change', undefined) } })
async function calculate(automatic = false) {
  if (blocked.value || busy.value || disposed) return
  enabled = true; attemptedAt = Date.now(); busy.value = true; error.value = ''
  const request = ++generation, abort = new AbortController(); controller?.abort(); controller = abort
  const timeout = setTimeout(() => abort.abort(), 15_000)
  try {
    const route = await api<MapRoute>(`/tenants/${props.tenantId}/orders/${orderId.value}/route`, { method: 'POST', body: { shiftId: shiftId.value }, signal: abort.signal })
    if (disposed || request !== generation || blocked.value) return
    result.value = route; emit('change', route)
    if (!automatic) emit('fit')
  } catch (e) {
    if (!disposed && request === generation) {
      enabled = false
      error.value = e instanceof DOMException && e.name === 'AbortError' ? 'O cálculo demorou. Tente novamente.'
        : e instanceof ApiError && e.status >= 500 ? 'O serviço de rotas está indisponível. Tente novamente em instantes.' : errorMessage(e)
      result.value = undefined; emit('change', undefined)
    }
  } finally { clearTimeout(timeout); if (!disposed && request === generation) busy.value = false }
}
function meters(a: MapPoint, b: MapPoint) {
  const rad = Math.PI / 180, lat = (b.latitude - a.latitude) * rad, lon = (b.longitude - a.longitude) * rad
  const h = Math.sin(lat / 2) ** 2 + Math.cos(a.latitude * rad) * Math.cos(b.latitude * rad) * Math.sin(lon / 2) ** 2
  return 6371000 * 2 * Math.asin(Math.sqrt(Math.min(1, h)))
}
onMounted(() => { timer = setInterval(() => {
  if (!enabled || document.hidden || blocked.value || busy.value || Date.now() - attemptedAt < 30_000) return
  if (!result.value || meters(result.value.origin, driver.value!.position!) >= 100) void calculate(true)
}, 5000) })
onBeforeUnmount(() => { disposed = true; clearInterval(timer); reset() })
</script>

<template>
  <section class="map-route-controls" aria-label="Rota até a entrega">
    <div class="map-route-fields">
      <label><span><Route :size="14" aria-hidden="true" />Pedido</span><select v-model="orderId" aria-label="Pedido da rota"><option value="">Selecione o pedido</option><option v-for="item in data.orders" :key="item.id" :value="item.id">#{{ String(item.number).padStart(6, '0') }} · {{ item.customerName }}</option></select></label>
      <label>Entregador<select v-model="shiftId" aria-label="Entregador da rota"><option value="">Selecione o entregador</option><option v-for="item in data.drivers" :key="item.shiftId" :value="item.shiftId">{{ item.name }}</option></select></label>
      <button type="button" class="button secondary" :disabled="!!blocked || busy" @click="calculate()"><RefreshCw v-if="busy || result" :size="14" aria-hidden="true" /><Route v-else :size="14" aria-hidden="true" />{{ busy ? 'Calculando…' : result ? 'Recalcular' : 'Exibir Rota' }}</button>
      <button v-if="result || busy" type="button" class="icon-button" aria-label="Limpar rota" title="Limpar rota" @click="reset"><X :size="16" /></button>
    </div>
    <p v-if="blocked" class="map-route-hint">{{ blocked }}</p>
    <p v-else-if="error" class="map-route-error" role="status">{{ error }}</p>
    <div v-else-if="result" class="map-route-summary" role="status"><strong>{{ distance }} · {{ duration }}</strong><span v-if="driver?.isMocked">GPS simulado · </span><span>Estimativa sem trânsito em tempo real · <a href="https://www.geoapify.com/" target="_blank" rel="noopener noreferrer">Geoapify</a></span><small>Atualiza após deslocamento de 100 m, com intervalo mínimo de 30s.</small></div>
  </section>
</template>
