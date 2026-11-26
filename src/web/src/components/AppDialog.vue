<script setup lang="ts">
import { onMounted, onBeforeUnmount, ref, useId, type Component } from 'vue'
import { SquarePen, X } from '@lucide/vue'
const props = defineProps<{ title: string; description?: string; busy?: boolean; icon?: Component; tone?: 'default' | 'danger' }>()
const emit = defineEmits<{ close: [] }>()
const dialog = ref<HTMLDialogElement>()
const titleId = useId()
const descriptionId = titleId + '-description'
function close() { if (!props.busy) emit('close') }
onMounted(() => dialog.value?.showModal())
onBeforeUnmount(() => dialog.value?.close())
</script>

<template>
  <dialog ref="dialog" class="dialog" :class="{ 'dialog-danger': tone === 'danger' }" closedby="none" :aria-labelledby="titleId" :aria-describedby="description ? descriptionId : undefined" :aria-busy="busy || undefined" @cancel.prevent>
    <header class="dialog-heading"><div class="dialog-heading-main"><span class="dialog-icon" aria-hidden="true"><component :is="icon || SquarePen" :size="22" :stroke-width="1.7" /></span><div class="dialog-heading-copy"><h2 :id="titleId">{{ title }}</h2><p v-if="description" :id="descriptionId">{{ description }}</p></div></div>
      <button type="button" class="icon-button" aria-label="Fechar janela" :disabled="busy" @click="close"><X :size="20" /></button>
    </header>
    <slot />
  </dialog>
</template>
