<script setup lang="ts">
import { ref } from 'vue'
import { Building2, LogOut, RefreshCw, KeyRound } from '@lucide/vue'
import { useRouter, useRoute } from 'vue-router'
import { loadSession, session, signOut } from '../session'
import { errorMessage } from '../api'
import Notice from '../components/Notice.vue'
import ChangePasswordDialog from '../components/ChangePasswordDialog.vue'
const router = useRouter(), route = useRoute()
const busy = ref(false), error = ref('')
const changingPassword = ref(false)
async function refresh() { busy.value = true; error.value = ''; try { await loadSession(true) } catch(e) { error.value = errorMessage(e) } finally { busy.value = false } }
async function logout() { busy.value = true; try { await signOut(); await router.replace('/entrar') } catch(e) { error.value = errorMessage(e) } finally { busy.value = false } }
</script>
<template><div class="company-picker">
  <header><a class="brand" href="/"><img src="/favicon.svg" alt="" width="36" height="36" /><span>On<span class="brand-light">Entrega</span></span></a><button class="button text" :disabled="busy" @click="logout"><LogOut :size="17" /> Sair</button></header>
  <main><span class="eyebrow">SEU ESPAÇO DE TRABALHO</span><h1>Onde vamos trabalhar?</h1><p class="page-description">Escolha uma empresa para abrir sua central.</p>
    <Notice v-if="route.query.unavailable" message="Não foi possível abrir a empresa. Atualize seus acessos e tente novamente." /><Notice :message="error" />
    <RouterLink v-for="company in session.user?.tenants" :key="company.id" :to="`/empresa/${company.id}`" class="company-choice"><span class="choice-icon"><Building2 :size="23" /></span><div><strong>{{ company.name }}</strong><p>Central de Distribuição</p></div><span class="choice-action">Abrir</span></RouterLink>
    <div v-if="!session.user?.tenants.length && !session.user?.isPlatformAdmin" class="panel empty-state"><Building2 :size="36" /><h2>Seu acesso está criado</h2><p>Você ainda não está vinculado a uma empresa.<br />Peça ao responsável para liberar seu acesso.</p></div>
    <button class="button text picker-refresh" :disabled="busy" @click="refresh"><RefreshCw :size="16" :class="{ spinning: busy }" /> Atualizar meus acessos</button>
    <button class="button text picker-refresh" @click="changingPassword = true"><KeyRound :size="16" /> Alterar senha</button>
  </main><footer>{{ session.user?.name || session.user?.email || 'Meu acesso' }}</footer>
  <ChangePasswordDialog v-if="changingPassword" @close="changingPassword = false" />
</div></template>
