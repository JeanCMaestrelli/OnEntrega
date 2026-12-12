<script setup lang="ts">
import { computed, defineAsyncComponent, ref } from 'vue'
import { MapPin, Store, Search, Check } from '@lucide/vue'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'
import { api, ApiError, errorMessage } from '../api'
import type { MapPoint, MapMarker } from '../operation-map'

const OperationMapCanvas = defineAsyncComponent(() => import('./OperationMapCanvas.vue'))
const props = withDefaults(defineProps<{
  title: string; description: string; address: string; initialPoint: MapPoint | null
  initialProvider?: string; searchPath: string; searchBody?: unknown; geocoding: boolean
  markerKind?: 'destination' | 'branch'; busy?: boolean; error?: string; confirmLabel?: string; hint?: string
}>(), { markerKind: 'destination', initialProvider: 'manual', confirmLabel: 'Confirmar Localização' })
const emit = defineEmits<{ close: []; confirm: [point: MapPoint & { provider: string }] }>()
const map = ref<{ focus: (point: MapPoint) => void }>()
const point = ref<MapPoint | null>(props.initialPoint), provider = ref(props.initialProvider)
const searching = ref(false), searchError = ref(''), searched = ref(false), pointFromSearch = ref(false)
const candidates = ref<(MapPoint & { address: string; precision: string; postalCode: string })[]>([])
const markers = computed<MapMarker[]>(() => point.value ? [{ id: 'destination', label: props.markerKind === 'branch' ? 'Filial a confirmar' : 'Destino a confirmar', kind: props.markerKind, point: point.value }] : [])
function choose(value: MapPoint, source: string) { point.value = { latitude: value.latitude, longitude: value.longitude }; provider.value = source; pointFromSearch.value = source === 'geoapify'; map.value?.focus(value) }
function formatPostalCode(value: string) { return value.replace(/^(\d{5})(\d{3})$/, '$1-$2') }
async function search() {
  searching.value = true; searchError.value = ''; candidates.value = []; searched.value = false
  if (pointFromSearch.value) { point.value = null; pointFromSearch.value = false; provider.value = 'manual' }
  try {
    const results = await api<typeof candidates.value>(props.searchPath, { method: 'POST', body: props.searchBody })
    candidates.value = results.filter(candidate => /^[0-9]{5}-?[0-9]{3}$/.test(candidate.postalCode ?? ''))
    searched.value = true
    if (candidates.value[0]) choose(candidates.value[0], 'geoapify')
  } catch (e) { searchError.value = e instanceof ApiError && e.status === 503
    ? 'A busca de endereços está indisponível. Marque o ponto manualmente ou tente novamente mais tarde.' : errorMessage(e) }
  finally { searching.value = false }
}
</script>

<template>
  <AppDialog class="destination-dialog" :title="title" :description="description" :icon="markerKind === 'branch' ? Store : MapPin" :busy="busy || searching" @close="emit('close')">
    <div class="company-form">
      <div class="dialog-body company-form-fields">
        <Notice :message="error || searchError" />
        <section class="dialog-section"><strong>{{ address }}</strong><p>Confira a entrada do imóvel. Clique no mapa para ajustar o marcador antes de confirmar.</p>
          <button v-if="geocoding" type="button" class="button secondary" :disabled="searching || busy" @click="search"><Search :size="16" />{{ searching ? 'Buscando…' : 'Buscar Endereço' }}</button>
          <p v-else class="muted">Busca automática não configurada. Você pode marcar o destino no mapa.</p>
          <p v-if="searched && !candidates.length" role="status">Não encontramos um resultado compatível com o CEP informado. Confira o endereço ou marque o ponto manualmente.</p>
          <div v-if="candidates.length" class="map-candidates"><button v-for="(candidate, i) in candidates" :key="i" type="button" :disabled="busy || searching" @click="choose(candidate, 'geoapify')"><MapPin :size="16" /><span>{{ candidate.address }}<small>CEP {{ formatPostalCode(candidate.postalCode) }} · {{ candidate.precision === 'building' ? 'Imóvel encontrado — confira o ponto' : 'Localização aproximada — ajuste o ponto no mapa' }}</small></span></button></div>
          <a v-if="searched" href="https://www.geoapify.com/" target="_blank" rel="noopener noreferrer" class="map-attribution">Busca de endereços por Geoapify</a>
        </section>
        <OperationMapCanvas ref="map" :markers="markers" :editable="!busy && !searching" @point="value => choose(value, 'manual')" />
        <p role="status">{{ point ? `Ponto selecionado: ${point.latitude.toFixed(6)}, ${point.longitude.toFixed(6)}` : 'Nenhum ponto selecionado.' }}</p>
        <p v-if="hint" class="form-hint">{{ hint }}</p>
      </div>
      <footer class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="busy || searching" @click="emit('close')">Cancelar</button><button type="button" class="button primary" :disabled="!point || busy || searching" @click="point && emit('confirm', { ...point, provider })"><Check :size="16" />{{ busy ? 'Salvando…' : confirmLabel }}</button></footer>
    </div>
  </AppDialog>
</template>
