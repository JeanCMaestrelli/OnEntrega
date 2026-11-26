<script setup lang="ts">
import { onMounted, onScopeDispose, ref } from 'vue'
import { Building2, RefreshCw } from '@lucide/vue'
import { api, ApiError, errorMessage } from '../api'
import type { PlatformTenant, TenantSummary } from '../types'
import AppDialog from './AppDialog.vue'
import Notice from './Notice.vue'
const props = defineProps<{ companyId: string }>()
const emit = defineEmits<{ close: []; saved: [company: TenantSummary] }>()
const name = ref(''), legalName = ref(''), active = ref(true), version = ref(0)
const loading = ref(true), saving = ref(false), conflict = ref(false), error = ref(''), loadError = ref(false)
const controller = new AbortController()
onScopeDispose(() => controller.abort())
async function load() {
  loading.value = true; error.value = ''; loadError.value = false
  try {
    const company = await api<PlatformTenant>(`/platform/tenants/${props.companyId}`, { signal: controller.signal })
    if (controller.signal.aborted) return
    name.value = company.name; legalName.value = company.legalName ?? ''; active.value = company.isActive; version.value = company.version
    conflict.value = false
  } catch (e) { if (!controller.signal.aborted) { loadError.value = true; error.value = errorMessage(e) } }
  finally { loading.value = false }
}
async function save() {
  saving.value = true; error.value = ''
  try {
    const company = await api<PlatformTenant>(`/platform/tenants/${props.companyId}`, { method: 'PUT', body: {
      name: name.value.trim(), legalName: legalName.value.trim(), isActive: active.value, expectedVersion: version.value,
    }, signal: controller.signal })
    emit('saved', company)
  } catch (e) {
    if (controller.signal.aborted) return
    error.value = errorMessage(e)
    if (e instanceof ApiError && e.code === 'tenant_version_conflict') conflict.value = true
  } finally { saving.value = false }
}
onMounted(load)
</script>
<template>
  <AppDialog :icon="Building2" title="Editar Empresa" description="Atualize os dados cadastrais e a situação da empresa." :busy="saving" @close="emit('close')">
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando empresa…</div>
    <div v-else-if="loadError" class="dialog-body"><Notice :message="error" /><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
    <form v-else class="company-form" @submit.prevent="save"><div class="form dialog-body company-form-fields"><Notice :message="error" />
      <label>Razão social<input v-model="legalName" v-uppercase required minlength="2" maxlength="200" autocomplete="organization" :disabled="saving || conflict" autofocus /></label>
      <label>Nome fantasia<input v-model="name" v-uppercase required minlength="2" maxlength="160" :disabled="saving || conflict" /></label>
      <label>Situação<select v-model="active" :disabled="saving || conflict"><option :value="true">Ativa</option><option :value="false">Inativa</option></select></label>
      <p v-if="!active" class="form-hint">Enquanto a empresa estiver inativa, seus usuários não poderão acessar a operação. Os dados e vínculos serão preservados.</p>
      <p v-if="conflict" class="form-hint">Carregar a versão atual substituirá os campos deste formulário.</p>
      </div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="emit('close')">Cancelar</button><button v-if="conflict" type="button" class="button primary" @click="load"><RefreshCw :size="16" /> Carregar versão atual</button><button v-else class="button primary" :disabled="saving">{{ saving ? 'Salvando…' : 'Salvar alterações' }}</button></div>
    </form>
  </AppDialog>
</template>
