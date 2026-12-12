<script setup lang="ts">
import { computed } from 'vue'
import { ClipboardList, CircleCheck, TriangleAlert, PackageCheck } from '@lucide/vue'
import type { OrderDispatch } from '../types'
import { saleModes } from '../order'

const props = defineProps<{ dispatch: OrderDispatch }>()
const rows = computed(() => props.dispatch.items.map(item => ({
  item,
  outcome: props.dispatch.outcome?.find(result => result.orderItemId === item.id),
})))
const remaining = computed(() => rows.value.flatMap(({ item, outcome }) => outcome && outcome.deliveredQuantity < item.quantity
  ? [{ ...item, quantity: item.quantity - outcome.deliveredQuantity }] : []))
const modeName = (mode: string) => saleModes.find(m => m.value === mode)?.label
</script>

<template>
  <div class="dispatch-comparison">
    <section class="dispatch-products dispatch-planned" aria-label="Previsto para a Viagem">
      <header><h4><ClipboardList :size="17" aria-hidden="true" /> Previsto para a Viagem</h4><p>Produtos e quantidades programados.</p></header>
      <ul>
        <li v-for="{ item } in rows" :key="item.id">
          <strong>{{ item.quantity }} × {{ item.productName }}</strong><span class="dispatch-product-mode">{{ modeName(item.mode) }}</span>
          <p>{{ item.instruction }}</p>
        </li>
      </ul>
    </section>
    <section class="dispatch-products dispatch-actual" aria-label="Entregue de Fato">
      <header><h4><CircleCheck :size="17" aria-hidden="true" /> Entregue de Fato</h4><p>Quantidades confirmadas pelo entregador.</p></header>
      <ul v-if="dispatch.status === 'delivered'">
        <li v-for="{ item, outcome } in rows" :key="item.id">
          <strong><template v-if="outcome">{{ outcome.deliveredQuantity }} × </template>{{ item.productName }}</strong><span class="dispatch-product-mode">{{ modeName(item.mode) }}</span>
          <template v-if="outcome">
            <span class="dispatch-result" :class="{ partial: outcome.deliveredQuantity < item.quantity }">{{ outcome.deliveredQuantity === 0 ? 'Não Entregue' : outcome.deliveredQuantity < item.quantity ? 'Entrega Parcial' : 'Quantidade Completa' }}</span>
            <p v-if="item.mode === 'exchange'">Vazios recolhidos: {{ outcome.collectedQuantity }}</p>
          </template>
          <p v-else>Sem confirmação registrada para este produto.</p>
        </li>
      </ul>
      <p v-else class="dispatch-unconfirmed">{{ dispatch.status === 'in_delivery' ? 'Entrega em andamento. As quantidades aparecerão aqui após a confirmação.' : 'Viagem ainda não iniciada. Nenhuma entrega foi confirmada.' }}</p>
    </section>
  </div>
  <section v-if="dispatch.containerReturns?.length" class="dispatch-undelivered dispatch-previous-returns" aria-label="Devoluções Anteriores Recolhidas">
    <h4><PackageCheck :size="17" aria-hidden="true" /> Devoluções Anteriores Recolhidas</h4>
    <ul><li v-for="item in dispatch.containerReturns" :key="item.productId"><strong>{{ item.quantity }} × {{ item.productName }}</strong></li></ul>
    <p>Vazios de pendências anteriores baixados no histórico do cliente e adicionados à carga deste entregador.</p>
  </section>
  <section v-if="dispatch.status === 'delivered' && remaining.length" class="dispatch-undelivered" aria-label="Não Entregue Nesta Viagem">
    <h4><TriangleAlert :size="17" aria-hidden="true" /> Não Entregue Nesta Viagem</h4>
    <ul><li v-for="item in remaining" :key="item.id"><strong>{{ item.quantity }} × {{ item.productName }}</strong> · {{ modeName(item.mode) }}</li></ul>
    <p>Este é o saldo desta viagem. Consulte as demais viagens e o progresso do pedido para ver o que ainda falta entregar.</p>
  </section>
</template>
