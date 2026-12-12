<script setup lang="ts">
import { useId, type Component } from 'vue'
import { X } from '@lucide/vue'

defineProps<{ title: string; description?: string; busy?: boolean; icon?: Component }>()
const emit = defineEmits<{ close: [] }>()
const titleId = useId()
</script>

<template>
  <section class="map-assignment-panel" :aria-labelledby="titleId" :aria-busy="busy || undefined">
    <header class="map-assignment-heading">
      <div><h2 :id="titleId"><component :is="icon" v-if="icon" :size="18" aria-hidden="true" />{{ title }}</h2><p v-if="description">{{ description }}</p></div>
      <button type="button" class="icon-button" aria-label="Fechar atribuição" :disabled="busy" @click="emit('close')"><X :size="18" /></button>
    </header>
    <slot />
  </section>
</template>
