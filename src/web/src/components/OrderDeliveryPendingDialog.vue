<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref } from 'vue'
import { Truck, RefreshCw } from '@lucide/vue'
import { api, errorMessage } from '../api'
import { session } from '../session'
import type { Order, OrderSummary } from '../types'
import { orderDate, orderNumber, orderStatuses, saleModes } from '../order'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'
import OrderDeliveryProgress from './OrderDeliveryProgress.vue'

const props = defineProps<{ summary: OrderSummary }>()
defineEmits<{ close: [] }>()
const order = ref<Order | null>(null), loading = ref(true), error = ref('')
const base = `/tenants/${session.context!.tenantId}/orders/${props.summary.id}`
const trips = computed(() => order.value?.dispatches ?? [])
const completed = computed(() => trips.value.filter(trip => trip.status === 'delivered').length)
let controller: AbortController | null = null, disposed = false
onScopeDispose(() => { disposed = true; controller?.abort() })
async function load() {
  controller?.abort(); const current = new AbortController(); controller = current
  loading.value = true; error.value = ''
  try {
    const record = await api<Order>(base, { signal: current.signal })
    if (!disposed && !current.signal.aborted) order.value = record
  } catch (e) { if (!disposed && !current.signal.aborted) error.value = errorMessage(e) }
  finally { if (!disposed && !current.signal.aborted) loading.value = false }
}
onMounted(load)
</script>

<template>
  <AppDialog :icon="Truck" title="Pendência de Entrega" :description="orderNumber(summary.number) + ' · ' + summary.customerName" class="delivery-pending-dialog" @close="$emit('close')">
    <div class="company-form">
      <div class="dialog-body company-form-fields">
        <Notice :message="error" />
        <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando entregas…</div>
        <button v-else-if="error" type="button" class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button>
        <template v-else-if="order">
          <OrderDeliveryProgress :progress="order.deliveryProgress" compact />
          <section class="delivery-trip-list" aria-label="Viagens do Pedido">
            <div class="delivery-trip-list-heading"><h3>Viagens do Pedido</h3><span>{{ completed }} de {{ trips.length }} concluídas</span></div>
            <article v-for="trip in trips" :key="trip.id" class="delivery-trip" :aria-label="`Viagem ${trip.number} · ${trip.assignment.driverName}`">
              <header class="delivery-trip-heading">
                <div><h4>Viagem {{ trip.number }} · {{ trip.assignment.driverName }}</h4><p>{{ trip.assignment.vehicleName }} · {{ trip.assignment.vehiclePlate }}</p></div>
                <span class="badge" :class="trip.status === 'delivered' ? 'positive' : 'muted'">{{ trip.status === 'delivered' ? 'Viagem Concluída' : orderStatuses[trip.status] }}</span>
              </header>
              <p class="delivery-trip-date">{{ trip.deliveredAt ? 'Concluída em ' + orderDate(trip.deliveredAt) : trip.startedAt ? 'Iniciada em ' + orderDate(trip.startedAt) : 'Atribuída em ' + orderDate(trip.assignment.assignedAt) }}</p>
              <div class="table-scroll"><table :aria-label="`Produtos da viagem ${trip.number}`">
                <thead><tr><th>Produto</th><th>Previsto</th><th>Entregue</th></tr></thead>
                <tbody><tr v-for="item in trip.items" :key="item.id">
                  <td><strong>{{ item.productName }}</strong><small class="cell-subtitle">{{ saleModes.find(mode => mode.value === item.mode)?.label }}</small></td>
                  <td>{{ item.quantity }}</td>
                  <td><strong v-if="trip.outcome?.some(result => result.orderItemId === item.id)">{{ trip.outcome.find(result => result.orderItemId === item.id)!.deliveredQuantity }}</strong><span v-else class="delivery-trip-unconfirmed">A confirmar</span></td>
                </tr></tbody>
              </table></div>
            </article>
            <p v-if="!trips.length" class="form-hint">Nenhuma viagem atribuída a este pedido.</p>
          </section>
        </template>
      </div>
      <div class="dialog-actions company-form-actions"><button type="button" class="button secondary" @click="$emit('close')">Cancelar</button></div>
    </div>
  </AppDialog>
</template>
