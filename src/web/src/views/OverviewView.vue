<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { onMounted, onScopeDispose, ref, computed } from 'vue'
import { LayoutDashboard, Building2, Users, MapPin, ShieldCheck, Plus, RefreshCw } from '@lucide/vue'
import { can, currentTenant, session } from '../session'
import { api, errorMessage } from '../api'
import type { Unit, Member } from '../types'
import Notice from '../components/Notice.vue'
const id = session.context!.tenantId
const units = ref<Unit[]>([]), members = ref<Member[]>([]), busy = ref(true), error = ref('')
const controller = new AbortController()
onScopeDispose(() => controller.abort())
const activeUnits = computed(() => units.value.filter(u => u.isActive))
const activeMembers = computed(() => members.value.filter(m => m.isActive))
async function load() {
  busy.value = true; error.value = ''
  try {
    const result = await Promise.all([
      can('units.read') ? api<Unit[]>(`/tenants/${id}/units`, { signal: controller.signal }) : Promise.resolve([]),
      can('members.read') ? api<Member[]>(`/tenants/${id}/members`, { signal: controller.signal }) : Promise.resolve([]),
    ])
    if (!controller.signal.aborted) [units.value, members.value] = result
  } catch(e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { busy.value = false }
}
onMounted(load)
</script>
<template>
  <PageHeading :icon="LayoutDashboard" title="Visão Geral" :eyebrow="currentTenant?.name" description="Uma base organizada para cuidar de cada entrega."><RouterLink v-if="can('units.manage') && session.context?.allUnits" :to="`/empresa/${id}/unidades?nova=1`" class="button primary"><Plus :size="18" /> Nova unidade</RouterLink></PageHeading>
  <Notice :message="error" /><button v-if="error" class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button>
  <div v-if="busy" class="loading-state" role="status"><span class="spinner" /> Carregando sua central…</div>
  <template v-else-if="!error">
    <div class="stats-grid overview-stats">
      <article v-if="can('units.read')" class="stat-card"><div><span>Unidades Ativas</span><strong>{{ activeUnits.length }}</strong><small>{{ session.context?.allUnits ? 'Em toda a empresa' : 'Disponíveis para você' }}</small></div><span class="stat-icon"><Building2 :size="23" /></span></article>
      <article v-if="can('members.read')" class="stat-card"><div><span>Pessoas com Acesso</span><strong>{{ activeMembers.length }}</strong><small>Vínculos ativos na empresa</small></div><span class="stat-icon blue"><Users :size="23" /></span></article>
      <article class="stat-card scope-card"><div><span>Seu Acesso</span><strong>{{ session.context?.allUnits ? 'Todas as unidades' : 'Unidades selecionadas' }}</strong><small>Permissões definidas pelo seu responsável</small></div><span class="stat-icon neutral"><ShieldCheck :size="23" /></span></article>
    </div>
    <div class="overview-grid">
      <section v-if="can('units.read')" class="panel"><header class="panel-header"><div><h2>Suas Unidades</h2><p>As bases que fazem sua operação acontecer.</p></div><RouterLink :to="`/empresa/${id}/unidades`" class="text-link">Ver todas</RouterLink></header>
        <div v-if="!units.length" class="empty-state"><Building2 :size="32" /><h3>Nenhuma unidade por aqui</h3><p>As unidades liberadas para você aparecerão aqui.</p></div>
        <div v-for="unit in units.slice(0, 4)" :key="unit.id" class="unit-summary"><span class="unit-icon"><Building2 :size="21" /></span><div><strong>{{ unit.name }}</strong><span><MapPin :size="14" />{{ unit.address }}</span></div><span class="badge" :class="unit.isActive ? 'positive' : 'muted'">{{ unit.isActive ? 'Ativa' : 'Inativa' }}</span></div>
      </section>
      <section class="panel access-panel"><span class="access-illustration"><ShieldCheck :size="28" /></span><h2>Cada pessoa, o acesso certo.</h2><p>Unidades e permissões mantêm sua equipe organizada no dia a dia.</p>
        <template v-if="can('members.read')"><div class="role-summary" v-for="role in ['Administrador', 'Atendente', 'Entregador']" :key="role"><span>{{ role === 'Administrador' ? 'Administradores' : role === 'Atendente' ? 'Atendentes' : 'Entregadores' }}</span><strong>{{ activeMembers.filter(m => m.roleNames.includes(role)).length }}</strong></div><RouterLink :to="`/empresa/${id}/equipe`" class="button secondary full-width">Gerenciar equipe</RouterLink></template>
        <p v-else class="access-email">{{ session.user?.name || session.user?.email || 'Meu acesso' }}</p>
      </section>
    </div>
  </template>
</template>
