<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref } from 'vue'
import { ShieldCheck, Plus, Search, Users, RefreshCw, Pencil } from '@lucide/vue'
import { api, errorMessage } from '../api'
import { session } from '../session'
import type { PlatformMember } from '../types'
import AppDialog from '../components/AppDialog.vue'
import Notice from '../components/Notice.vue'
const members = ref<PlatformMember[]>([]), query = ref(''), loading = ref(true), saving = ref(false), open = ref(false)
const email = ref(''), password = ref(''), error = ref(''), formError = ref(''), success = ref('')
const editing = ref<PlatformMember | null>(null), active = ref(true)
const controller = new AbortController()
onScopeDispose(() => { controller.abort(); password.value = '' })
const filtered = computed(() => members.value.filter(m => m.email.toLowerCase().includes(query.value.toLowerCase())))
async function load() {
  loading.value = true; error.value = ''
  try { members.value = await api<PlatformMember[]>('/platform/team', { signal: controller.signal }) }
  catch (e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { loading.value = false }
}
function close() { open.value = false; password.value = '' }
function edit(member: PlatformMember) { editing.value = member; email.value = member.email; active.value = member.isActive; password.value = ''; formError.value = ''; open.value = true }
function newMember() { editing.value = null; active.value = true; email.value = ''; password.value = ''; formError.value = ''; open.value = true }
async function create() {
  saving.value = true; formError.value = ''
  try {
    if (editing.value) {
      await api(`/platform/team/${editing.value.id}`, { method: 'PUT', body: { email: email.value.trim(), isActive: active.value }, signal: controller.signal })
      if (session.user?.id === editing.value.id) session.user.email = email.value.trim()
      success.value = 'Integrante atualizado.'
    } else {
      await api('/platform/team', { method: 'POST', body: { email: email.value.trim(), password: password.value }, signal: controller.signal })
      success.value = 'Integrante cadastrado. O acesso é feito em /adm.'
    }
    close(); await load()
  } catch (e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
onMounted(load)
</script>
<template>
  <PageHeading :icon="ShieldCheck" title="Equipe da Plataforma" eyebrow="ADMINISTRAÇÃO ONENTREGA" description="Contas da sua equipe de administração e suporte."><button class="button primary" @click="newMember"><Plus :size="18" /> Novo integrante</button></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <section class="panel"><div class="table-toolbar"><span class="role-label"><ShieldCheck :size="18" /> Acesso exclusivo em /adm</span><label class="search-input"><Search :size="18" /><input v-model="query" type="search" aria-label="Buscar equipe da plataforma" placeholder="Buscar por e-mail" /></label></div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando equipe…</div>
    <div v-else-if="error" class="empty-state"><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
    <div v-else-if="!filtered.length" class="empty-state"><Users :size="36" /><h3>Nenhum integrante encontrado</h3><p>Tente buscar por outro e-mail.</p></div>
    <div v-else class="table-scroll"><table><thead><tr><th>E-mail</th><th>Permissão</th><th>Situação</th><th class="align-right">Ações</th></tr></thead><tbody><tr v-for="member in filtered" :key="member.id"><td><strong>{{ member.email }}</strong> <span v-if="member.id === session.user?.id" class="badge muted">Você</span></td><td>Administração da plataforma</td><td><span class="badge" :class="member.isActive ? 'positive' : 'muted'">{{ member.isActive ? 'Ativo' : 'Inativo' }}</span></td><td class="align-right"><button class="button secondary" :aria-label="`Editar ${member.email}`" @click="edit(member)"><Pencil :size="16" /> Editar</button></td></tr></tbody></table></div>
    <p class="table-footer">Essas contas podem cadastrar empresas, usuários e integrantes da plataforma. Não recebem vínculo automático com as operações das distribuidoras.</p>
  </section>
  <AppDialog :icon="ShieldCheck" v-if="open" :title="editing ? 'Editar Integrante da Plataforma' : 'Novo Integrante da Plataforma'" :description="editing ? 'Atualize o e-mail e a situação do acesso.' : 'Libere o acesso à administração e ao suporte do OnEntrega.'" :busy="saving" @close="close">
    <form class="company-form" @submit.prevent="create"><div class="form dialog-body company-form-fields"><Notice :message="formError" /><label>E-mail<input v-model="email" type="email" required maxlength="256" autocomplete="off" :disabled="saving" autofocus /></label><label v-if="!editing">Senha inicial<input v-model="password" type="password" required minlength="12" maxlength="128" autocomplete="new-password" :disabled="saving" /></label><label v-if="editing">Situação<select v-model="active" :disabled="saving || editing.id === session.user?.id"><option :value="true">Ativo</option><option :value="false">Inativo</option></select></label><p v-if="editing?.id === session.user?.id" class="form-hint">Seu próprio acesso deve permanecer ativo.</p><p v-if="!editing" class="form-hint">Use pelo menos 12 caracteres com letras maiúsculas e minúsculas, número e símbolo. Este integrante terá permissão para administrar empresas e criar outros administradores.</p></div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="close">Cancelar</button><button class="button primary" :disabled="saving">{{ saving ? 'Salvando…' : editing ? 'Salvar alterações' : 'Cadastrar integrante' }}</button></div></form>
  </AppDialog>
</template>
