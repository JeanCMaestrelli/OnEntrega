<script setup lang="ts">
import { KeyRound } from '@lucide/vue'
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { api, errorMessage } from '../api'
import { session, signOut } from '../session'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'

defineEmits<{ close: [] }>()
const router = useRouter()
const entry = session.user?.isPlatformAdmin ? '/adm' : '/entrar'
const oldPassword = ref(''), newPassword = ref(''), confirmation = ref('')
const busy = ref(false), error = ref(''), changed = ref(false)

async function save() {
  error.value = ''
  if (!changed.value && newPassword.value !== confirmation.value) {
    error.value = 'A confirmação deve ser igual à nova senha.'
    return
  }
  busy.value = true
  try {
    if (!changed.value) {
      await api('/auth/manage/info', { method: 'POST', body: { oldPassword: oldPassword.value, newPassword: newPassword.value } })
      changed.value = true
      oldPassword.value = ''; newPassword.value = ''; confirmation.value = ''
    }
    await signOut()
    await router.replace(`${entry}?passwordChanged=1`)
  } catch (e) { error.value = changed.value ? 'Sua senha já foi alterada. Tente novamente para encerrar a sessão.' : errorMessage(e) }
  finally { busy.value = false }
}
</script>

<template>
  <AppDialog :icon="KeyRound" title="Alterar Minha Senha" description="Atualize a senha usada para entrar na sua conta." :busy="busy" @close="$emit('close')">
    <form class="company-form" @submit.prevent="save"><div class="form dialog-body company-form-fields">
      <Notice :message="error" />
      <template v-if="!changed">
        <label>Senha atual<input v-model="oldPassword" type="password" autocomplete="current-password" required maxlength="128" :disabled="busy" autofocus /></label>
        <label>Nova senha<input v-model="newPassword" type="password" autocomplete="new-password" required minlength="12" maxlength="128" :disabled="busy" /></label>
        <label>Confirmar nova senha<input v-model="confirmation" type="password" autocomplete="new-password" required minlength="12" maxlength="128" :disabled="busy" /></label>
        <p class="form-hint">Use pelo menos 12 caracteres com letras maiúsculas e minúsculas, número e símbolo. Depois de salvar, entre novamente com a nova senha.</p>
      </template>
      </div><div class="dialog-actions company-form-actions"><button v-if="!changed" type="button" class="button secondary" :disabled="busy" @click="$emit('close')">Cancelar</button><button class="button primary" :disabled="busy">{{ busy ? 'Salvando…' : changed ? 'Sair e entrar novamente' : 'Salvar nova senha' }}</button></div>
    </form>
  </AppDialog>
</template>
