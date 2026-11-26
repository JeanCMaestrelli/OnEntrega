<script setup lang="ts">
import { CircleAlert, CircleCheck } from '@lucide/vue'
withDefaults(defineProps<{ message: string; kind?: 'error' | 'success' }>(), { kind: 'error' })
</script>
<template><div v-if="message" class="notice" :class="kind" :role="kind === 'error' ? 'alert' : 'status'">
  <CircleAlert v-if="kind === 'error'" :size="19" /><CircleCheck v-else :size="19" /><span>{{ message }}</span>
</div></template>
