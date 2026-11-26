<script setup lang="ts">
import { computed, onScopeDispose, ref, watch, useId } from 'vue'
import { Search } from '@lucide/vue'
import type { AddressDetails } from '../types'

const address = defineModel<AddressDetails>({ required: true })
withDefaults(defineProps<{ disabled?: boolean; title?: string }>(), { title: 'Endereço da Primeira Unidade' })
const states = ['AC', 'AL', 'AP', 'AM', 'BA', 'CE', 'DF', 'ES', 'GO', 'MA', 'MT', 'MS', 'MG', 'PA', 'PB', 'PR', 'PE', 'PI', 'RJ', 'RN', 'RS', 'RO', 'RR', 'SC', 'SP', 'SE', 'TO']
const busy = ref(false), feedback = ref(''), lookupFailed = ref(false)
const feedbackId = useId()
const postalCode = computed(() => address.value.postalCode.replace(/\D/g, ''))
const displayedPostalCode = computed(() => postalCode.value.length > 5 ? `${postalCode.value.slice(0, 5)}-${postalCode.value.slice(5)}` : postalCode.value)
let controller: AbortController | null = null
let generation = 0, lastFound = ''
let lastAutofill: Partial<AddressDetails> | null = null

function cancel() { generation++; controller?.abort(); controller = null; busy.value = false }
watch(() => address.value.postalCode, () => {
  cancel(); feedback.value = ''; lookupFailed.value = false; lastFound = ''
  for (const field of ['street', 'neighborhood', 'city', 'state'] as const) {
    if (lastAutofill?.[field] !== undefined && address.value[field] === lastAutofill[field]) address.value[field] = ''
  }
  lastAutofill = null
}, { flush: 'sync' })
onScopeDispose(cancel)
function changePostalCode(event: Event) {
  const input = event.target as HTMLInputElement
  address.value.postalCode = input.value.replace(/\D/g, '').slice(0, 8)
  input.value = displayedPostalCode.value
}

async function lookup(force = false) {
  const code = postalCode.value
  if (!code) return
  if (code.length !== 8) { feedback.value = 'Informe um CEP com 8 dígitos.'; lookupFailed.value = true; return }
  if (busy.value || (!force && lastFound === code)) return
  cancel()
  const request = generation
  const snapshot = { ...address.value }
  const pending = new AbortController()
  controller = pending
  busy.value = true; lookupFailed.value = false; feedback.value = 'Consultando CEP…'
  const timeout = window.setTimeout(() => pending.abort(), 8000)
  try {
    const response = await fetch(`https://viacep.com.br/ws/${code}/json/`, {
      signal: pending.signal, credentials: 'omit', referrerPolicy: 'no-referrer',
    })
    if (!response.ok) throw new Error('lookup_failed')
    const result = await response.json()
    if (request !== generation || postalCode.value !== code) return
    if (result.erro === true || result.erro === 'true') {
      lookupFailed.value = true; feedback.value = 'CEP não encontrado. Confira o CEP ou preencha o endereço manualmente.'
      return
    }
    if (typeof result.localidade !== 'string' || !states.includes(result.uf)) throw new Error('invalid_response')
    const values = {
      street: typeof result.logradouro === 'string' ? result.logradouro.toLocaleUpperCase('pt-BR').slice(0, 160) : '',
      neighborhood: typeof result.bairro === 'string' ? result.bairro.toLocaleUpperCase('pt-BR').slice(0, 100) : '',
      city: result.localidade.toLocaleUpperCase('pt-BR').slice(0, 100), state: result.uf as string,
    }
    // A late response must not overwrite fields manually edited during the request.
    for (const field of ['street', 'neighborhood', 'city', 'state'] as const) {
      if (address.value[field] === snapshot[field]) address.value[field] = values[field]
    }
    lastAutofill = values
    lastFound = code
    feedback.value = address.value.street && address.value.neighborhood
      ? 'CEP localizado. Confira o endereço e informe o número.'
      : 'CEP localizado. Complete os campos de endereço que estiverem vazios.'
  } catch {
    if (request === generation) {
      lookupFailed.value = true; feedback.value = 'Não foi possível consultar o CEP. Preencha o endereço manualmente ou tente novamente.'
    }
  } finally {
    window.clearTimeout(timeout)
    if (request === generation) { busy.value = false; controller = null }
  }
}
</script>

<template>
  <div class="address-fields">
    <h3 class="address-section-title">{{ title }}</h3>
    <div class="address-cep-row">
      <label>CEP<input :value="displayedPostalCode" type="text" inputmode="numeric" autocomplete="postal-code" placeholder="00000-000" maxlength="9" pattern="[0-9]{5}-?[0-9]{3}" required :disabled="disabled" :aria-describedby="feedbackId" @input="changePostalCode" @blur="lookup()" /></label>
      <button type="button" class="button secondary" :disabled="disabled || busy || postalCode.length !== 8" @click="lookup(true)"><span v-if="busy" class="spinner" /><Search v-else :size="16" />{{ busy ? 'Consultando…' : 'Consultar CEP' }}</button>
    </div>
    <p :id="feedbackId" class="form-hint address-feedback" :class="{ 'lookup-failed': lookupFailed }" role="status" aria-live="polite">{{ feedback || 'Informe o CEP para buscar o endereço pelo ViaCEP.' }}</p>
    <label>Rua<input v-model="address.street" v-uppercase autocomplete="address-line1" required minlength="2" maxlength="160" placeholder="Rua, avenida ou logradouro" :disabled="disabled" /></label>
    <div class="address-number-row"><label>Número<input v-model="address.number" v-uppercase autocomplete="off" required maxlength="20" placeholder="Ex.: 120 ou s/n" :disabled="disabled" /></label><label>Bairro<input v-model="address.neighborhood" v-uppercase required minlength="2" maxlength="100" placeholder="Bairro" :disabled="disabled" /></label></div>
    <div class="address-city-row"><label>Cidade<input v-model="address.city" v-uppercase autocomplete="address-level2" required minlength="2" maxlength="100" placeholder="Cidade" :disabled="disabled" /></label><label>UF<select v-model="address.state" autocomplete="address-level1" required :disabled="disabled"><option value="" disabled>UF</option><option v-for="state in states" :key="state" :value="state">{{ state }}</option></select></label></div>
  </div>
</template>
