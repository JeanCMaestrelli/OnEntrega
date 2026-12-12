<script setup lang="ts">
import { ref } from 'vue'
import AddressLocationDialog from './AddressLocationDialog.vue'
import { api, errorMessage } from '../api'
import type { MapOrder, MapPoint } from '../operation-map'
const props = defineProps<{ tenantId: string; order: MapOrder; geocoding: boolean }>()
const emit = defineEmits<{ close: []; saved: [] }>()
const busy = ref(false), error = ref('')
async function save(point: MapPoint & { provider: string }) {
  busy.value = true; error.value = ''
  try {
    await api(`/tenants/${props.tenantId}/orders/${props.order.id}/destination`, { method: 'PUT', body: { ...point, expectedOrderVersion: props.order.version, expectedDestinationVersion: props.order.destinationVersion } })
    emit('saved')
  } catch (e) { error.value = errorMessage(e) }
  finally { busy.value = false }
}
</script>

<template>
  <AddressLocationDialog title="Localização da Entrega" :description="`Pedido #${String(order.number).padStart(6, '0')} · ${order.customerName}`"
    :address="order.address" :initial-point="order.destination" :geocoding="geocoding" :search-path="`/tenants/${tenantId}/orders/${order.id}/destination/search`"
    :busy="busy" :error="error" confirm-label="Confirmar Destino" @close="emit('close')" @confirm="save" />
</template>
