<script setup lang="ts">
import { Fragment, h, onMounted, onBeforeUnmount, ref, render, watch } from 'vue'
import { MapPin, Store } from '@lucide/vue'
import { Map as LibreMap, Marker, NavigationControl, LngLatBounds, setWorkerUrl } from 'maplibre-gl'
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url'
import 'maplibre-gl/dist/maplibre-gl.css'
import type { MapMarker, MapPoint, MapRoute } from '../operation-map'
import type { GeoJSONSource } from 'maplibre-gl'
import { vehicleIcon } from '../vehicle'
setWorkerUrl(workerUrl)
const props = defineProps<{ markers: MapMarker[]; selected?: string; editable?: boolean; route?: MapRoute }>()
const emit = defineEmits<{ select: [id: string]; point: [point: MapPoint] }>()
const container = ref<HTMLElement>(), failed = ref(false), loaded = ref(false)
let map: LibreMap | undefined, resize: ResizeObserver | undefined
let pins: Marker[] = [], fitted = false, failureTimer: ReturnType<typeof setTimeout> | undefined
function focus(point: MapPoint) { map?.flyTo({ center: [point.longitude, point.latitude], zoom: 16, essential: false }) }
function fitRoute() {
  if (!map || !props.route) return
  const bounds = new LngLatBounds()
  props.route.coordinates.forEach(line => line.forEach(point => bounds.extend(point)))
  bounds.extend([props.route.origin.longitude, props.route.origin.latitude]); bounds.extend([props.route.destination.longitude, props.route.destination.latitude])
  map.fitBounds(bounds, { padding: 70, maxZoom: 16, duration: 500 })
}
function drawRoute() {
  if (!map || !loaded.value) return
  const geometry = props.route ? { type: 'Feature' as const, properties: {}, geometry: { type: 'MultiLineString' as const, coordinates: props.route.coordinates } }
    : { type: 'FeatureCollection' as const, features: [] }
  const source = map.getSource('delivery-route') as GeoJSONSource | undefined
  if (source) source.setData(geometry)
  else {
    map.addSource('delivery-route', { type: 'geojson', data: geometry })
    map.addLayer({ id: 'delivery-route-outline', type: 'line', source: 'delivery-route', layout: { 'line-cap': 'round', 'line-join': 'round' }, paint: { 'line-color': '#ffffff', 'line-width': 8, 'line-opacity': .95 } })
    map.addLayer({ id: 'delivery-route-line', type: 'line', source: 'delivery-route', layout: { 'line-cap': 'round', 'line-join': 'round' }, paint: { 'line-color': '#2276cc', 'line-width': 5, 'line-opacity': .95 } })
  }
}
function fit() {
  if (!map || !props.markers.length) return
  const bounds = new LngLatBounds()
  props.markers.forEach(m => bounds.extend([m.point.longitude, m.point.latitude]))
  map.fitBounds(bounds, { padding: 60, maxZoom: 15, duration: 500 })
}
function clearPins() {
  pins.forEach(pin => { render(null, pin.getElement()); pin.remove() })
  pins = []
}
function draw() {
  if (!map) return
  clearPins()
  pins = props.markers.map(item => {
    const el = document.createElement('button')
    el.type = 'button'; el.className = `operation-pin ${item.kind}${item.stale ? ' stale' : ''}${props.selected === item.id ? ' selected' : ''}`
    el.setAttribute('aria-label', item.label); el.title = item.label
    render(h(Fragment, null, [
      item.kind === 'destination'
        ? h(MapPin, { size: 30, strokeWidth: 1.8, fill: 'white', 'aria-hidden': 'true' })
        : item.kind === 'branch' ? h(Store, { size: 22, strokeWidth: 1.8, 'aria-hidden': 'true' }) : h(vehicleIcon(item.vehicleType), { size: 23, strokeWidth: 1.8, 'aria-hidden': 'true' }),
      item.caption ? h('span', { class: 'operation-pin-label', 'aria-hidden': 'true' }, [
        item.caption,
        item.captionDetail ? h('span', { class: 'operation-pin-label-detail' }, item.captionDetail) : null,
      ]) : null,
      props.route?.stops?.some(stop => stop.orderId === item.id)
        ? h('span', { class: 'itinerary-pin-number', 'aria-hidden': 'true' }, props.route.stops.filter(stop => stop.orderId === item.id).map(stop => stop.position).join('/')) : null,
    ]), el)
    el.addEventListener('click', event => { event.stopPropagation(); emit('select', item.id) })
    return new Marker({ element: el, anchor: item.kind === 'destination' ? 'bottom' : 'center', offset: item.kind === 'destination' ? [0, 9.5] : [0, 0] })
      .setLngLat([item.point.longitude, item.point.latitude]).addTo(map!)
  })
  if (!fitted && props.markers.length) { fitted = true; fit() }
}
watch(() => [props.markers, props.selected], draw, { deep: true })
watch(() => props.route, () => { drawRoute(); draw() })
onMounted(() => {
  try {
    map = new LibreMap({ container: container.value!, style: 'https://tiles.openfreemap.org/styles/liberty', center: [-51.5, -14.2], zoom: 3, attributionControl: { compact: true } })
    map.addControl(new NavigationControl({ showCompass: false }), 'top-right')
    map.on('load', () => { loaded.value = true; failed.value = false; clearTimeout(failureTimer); draw(); drawRoute() })
    map.on('error', () => { if (!loaded.value) failed.value = true })
    map.on('click', event => { if (props.editable) emit('point', { latitude: event.lngLat.lat, longitude: event.lngLat.lng }) })
    failureTimer = setTimeout(() => { if (!loaded.value) failed.value = true }, 15_000)
    resize = new ResizeObserver(() => map?.resize()); resize.observe(container.value!)
    draw()
  } catch { failed.value = true }
})
onBeforeUnmount(() => { clearTimeout(failureTimer); resize?.disconnect(); clearPins(); map?.remove() })
defineExpose({ focus, fit, fitRoute })
</script>

<template>
  <div class="operation-map-canvas" :class="{ 'map-editable': editable }">
    <div ref="container" class="operation-map-surface" aria-label="Mapa da operação" />
    <p v-if="failed" class="map-unavailable" role="status">Não foi possível carregar o mapa. Confira sua conexão. Os dados da operação continuam disponíveis ao lado.</p>
    <span v-else-if="!loaded" class="map-loading" role="status">Carregando mapa…</span>
  </div>
</template>
