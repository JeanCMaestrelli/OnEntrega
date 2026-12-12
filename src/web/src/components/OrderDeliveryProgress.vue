<script setup lang="ts">
import type { OrderDeliveryProgress } from '../types'
import { saleModes } from '../order'
defineProps<{ progress?: OrderDeliveryProgress | null; compact?: boolean }>()
</script>

<template>
  <section v-if="progress" class="order-delivery-progress" :class="{ compact, pending: progress.pendingQuantity > 0 }" aria-label="Progresso da entrega">
    <strong v-if="progress.pendingQuantity > 0" class="delivery-progress-title">Pendência de Entrega · {{ progress.pendingQuantity }} {{ progress.pendingQuantity === 1 ? 'unidade' : 'unidades' }}</strong>
    <strong v-else class="delivery-progress-title">Todos os produtos entregues</strong>
    <p>{{ progress.deliveredQuantity }} de {{ progress.orderedQuantity }} unidades entregues · {{ progress.pendingQuantity }} pendentes</p>
    <ul v-if="progress.pendingItems.length" aria-label="Produtos pendentes de entrega">
      <li v-for="item in progress.pendingItems" :key="item.orderItemId">{{ item.quantity }} × {{ item.productName }} · {{ saleModes.find(mode => mode.value === item.mode)?.label }}</li>
    </ul>
    <p v-if="!compact && progress.pendingQuantity" class="form-hint">A pendência só é resolvida ao confirmar a entrega dos produtos, mesmo que a carga já esteja completa.</p>
  </section>
</template>
