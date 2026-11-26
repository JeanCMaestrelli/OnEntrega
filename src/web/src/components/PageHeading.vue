<script setup lang="ts">
import type { Component } from 'vue'
defineProps<{ icon: Component; title: string; eyebrow?: string; description: string }>()
</script>

<template>
  <header class="page-heading">
    <div class="page-heading-main">
      <span class="page-icon" aria-hidden="true"><component :is="icon" :size="26" :stroke-width="1.6" /></span>
      <div class="page-heading-copy"><span v-if="eyebrow" class="eyebrow">{{ eyebrow }}</span><h1>{{ title }}</h1><p class="page-description">{{ description }}</p></div>
    </div>
    <div v-if="$slots.default" class="page-actions"><slot /></div>
  </header>
</template>
