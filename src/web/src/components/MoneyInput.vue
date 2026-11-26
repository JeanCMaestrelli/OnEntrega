<script setup lang="ts">
import { parseMoney, priceInput } from '../price'

const value = defineModel<string>({ required: true })
function format() {
  const parsed = parseMoney(value.value)
  if (parsed !== null) value.value = priceInput(parsed)
}
</script>

<template>
  <input v-model="value" type="text" inputmode="decimal" maxlength="17" placeholder="0,00" @blur="format" />
</template>
