<script setup lang="ts">
import { TriangleAlert } from '@lucide/vue'
import type { OrderCargoPending } from '../types'
import { pendingCargoText } from '../order'
import { stockQuantities } from '../product'
defineProps<{ items: OrderCargoPending[] }>()
</script>
<template>
  <section v-if="items.length" class="dialog-section order-cargo-pending" role="status">
    <h3><TriangleAlert :size="18" /> Pendência de Carga</h3>
    <p>Carga atual do entregador e o que falta carregar para esta viagem:</p>
    <ul class="cargo-pending-products">
      <li v-for="item in items" :key="item.productId">
        <strong>{{ item.productName }}</strong>
        <dl class="cargo-pending-quantities">
          <div v-if="item.inPossessionFull != null && item.inPossessionEmpty != null">
            <dt>Em Posse do Entregador</dt>
            <dd>{{ stockQuantities(item.inPossessionFull, item.inPossessionEmpty, item.productKind) }}</dd>
          </div>
          <div><dt>Falta Carregar</dt><dd>{{ pendingCargoText(item) }}</dd></div>
        </dl>
      </li>
    </ul>
    <p class="form-hint">A pendência é atualizada conforme os carregamentos, respeitando a ordem das atribuições.</p>
  </section>
</template>
