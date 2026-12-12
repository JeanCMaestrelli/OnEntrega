<script setup lang="ts">
import { Banknote, PackageCheck, CheckCheck, Minus } from '@lucide/vue'
import type { OrderObligations } from '../types'
import { formatPrice } from '../price'
defineProps<{ balance?: OrderObligations | null; compact?: boolean; paymentAction?: boolean; containerAction?: boolean }>()
defineEmits<{ payment: []; containers: [] }>()
</script>

<template>
  <div v-if="balance" class="order-obligations" :class="{ compact }" aria-label="Pendências do pedido">
    <component :is="paymentAction ? 'button' : 'div'" v-if="balance.pendingPayment > 0" :type="paymentAction ? 'button' : undefined" class="obligation payment"
      :title="compact ? 'Pagamento Pendente: ' + formatPrice(balance.pendingPayment) : undefined"
      :aria-label="compact ? 'Pagamento Pendente: ' + formatPrice(balance.pendingPayment) : undefined"
      :role="compact && !paymentAction ? 'img' : undefined" :tabindex="compact && !paymentAction ? 0 : undefined" @click="paymentAction && $emit('payment')">
      <Banknote :size="18" aria-hidden="true" /><span v-if="!compact"><strong>Pagamento Pendente</strong><span>{{ formatPrice(balance.pendingPayment) }}</span></span>
    </component>
    <component :is="containerAction ? 'button' : 'div'" v-if="balance.pendingContainers > 0" :type="containerAction ? 'button' : undefined" class="obligation containers"
      :title="compact ? `Recipientes a Devolver: ${balance.pendingContainers} ${balance.pendingContainers === 1 ? 'recipiente' : 'recipientes'}` : undefined"
      :aria-label="compact ? `Recipientes a Devolver: ${balance.pendingContainers} ${balance.pendingContainers === 1 ? 'recipiente' : 'recipientes'}` : undefined"
      :role="compact && !containerAction ? 'img' : undefined" :tabindex="compact && !containerAction ? 0 : undefined" @click="containerAction && $emit('containers')">
      <PackageCheck :size="18" aria-hidden="true" /><span v-if="!compact"><strong>Recipientes a Devolver</strong><span>{{ balance.pendingContainers }} {{ balance.pendingContainers === 1 ? 'recipiente' : 'recipientes' }}</span></span>
    </component>
    <span v-if="balance.deliveredAmount > 0 && !balance.pendingPayment && !balance.pendingContainers" class="obligation-clear"
      :title="compact ? 'Pagamento e recipientes em dia' : undefined" :aria-label="compact ? 'Pagamento e recipientes em dia' : undefined"
      :role="compact ? 'img' : undefined" :tabindex="compact ? 0 : undefined"><CheckCheck :size="18" aria-hidden="true" /><span v-if="!compact">Pagamento e recipientes em dia</span></span>
    <template v-else-if="!balance.deliveredAmount && !balance.pendingPayment && !balance.pendingContainers">
      <span v-if="compact" class="obligation-unconfirmed" title="Aguardando confirmação da entrega" aria-label="Aguardando confirmação da entrega" role="img" tabindex="0"><Minus :size="18" aria-hidden="true" /></span>
      <span v-else class="cell-subtitle">Aguardando confirmação da entrega</span>
    </template>
  </div>
</template>
