<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { LayoutDashboard, Building2, Users, Truck, Package, ClipboardList, Clock, LogOut, ChevronDown, ChevronRight, ShieldCheck, Menu, X, Layers, KeyRound, ContactRound, ShoppingBasket, Map, Wallet } from '@lucide/vue'
import { can, currentTenant, session, signOut } from '../session'
import { formatPhone } from '../phone'
import { errorMessage } from '../api'
import Notice from './Notice.vue'
import ChangePasswordDialog from './ChangePasswordDialog.vue'

const route = useRoute()
const router = useRouter()
const isPlatform = computed(() => route.meta.platform === true)
const base = computed(() => `/empresa/${route.params.tenantId}`)
const initials = computed(() => (session.user?.name || session.user?.email || 'US').slice(0, 2).toUpperCase())
const mobileOpen = ref(false)
const leaving = ref(false)
const error = ref('')
const changingPassword = ref(false)
async function logout() {
  leaving.value = true; error.value = ''
  try { await signOut(); await router.replace(isPlatform.value ? '/adm' : '/entrar') }
  catch (e) { error.value = errorMessage(e) }
  finally { leaving.value = false }
}
</script>

<template>
  <div class="app-layout">
    <button v-if="mobileOpen" class="sidebar-overlay" aria-label="Fechar menu" @click="mobileOpen = false" />
    <aside id="app-sidebar" class="sidebar" :class="{ open: mobileOpen }">
      <RouterLink :to="isPlatform ? '/adm/empresas' : base" class="brand" aria-label="OnEntrega — início">
        <span class="brand-mark"><svg viewBox="0 0 32 32" aria-hidden="true"><path d="M7 8h9l8 8-8 8H7l8-8z" /></svg></span><span>On<span class="brand-light">Entrega</span></span>
      </RouterLink>
      <div v-if="isPlatform" class="workspace-switch"><span class="workspace-avatar"><ShieldCheck :size="20" /></span><span class="workspace-text"><small>Administração</small><strong>Plataforma OnEntrega</strong></span></div>
      <button v-else class="workspace-switch" @click="router.push('/empresas'); mobileOpen = false">
        <span class="workspace-avatar"><Building2 :size="20" /></span>
        <span class="workspace-text"><small>Empresa Atual</small><strong>{{ currentTenant?.name }}</strong></span><ChevronDown :size="16" />
      </button>
      <nav aria-label="Navegação principal" @click="mobileOpen = false">
        <p class="nav-label">{{ isPlatform ? 'PLATAFORMA' : 'CENTRAL' }}</p>
        <template v-if="isPlatform"><RouterLink to="/adm/empresas" class="nav-link" active-class="active"><Layers :size="20" /> Empresas Contratantes</RouterLink><RouterLink to="/adm/equipe" class="nav-link" active-class="active"><Users :size="20" /> Equipe da Plataforma</RouterLink></template>
        <template v-else>
          <RouterLink :to="base" class="nav-link" exact-active-class="active"><LayoutDashboard :size="20" /> Visão Geral</RouterLink>
          <RouterLink v-if="can('orders.read') && can('customers.payments.read')" :to="base + '/financeiro'" class="nav-link" active-class="active"><Wallet :size="20" /> Financeiro</RouterLink>
          <RouterLink v-if="can('units.read')" :to="base + '/unidades'" class="nav-link" active-class="active"><Building2 :size="20" /> Unidades</RouterLink>
          <RouterLink v-if="can('members.read')" :to="base + '/equipe'" class="nav-link" active-class="active"><Users :size="20" /> Equipe e Acessos</RouterLink>
          <p class="nav-label spaced">OPERAÇÃO</p>
          <RouterLink v-if="can('customers.read')" :to="base + '/clientes'" class="nav-link" active-class="active"><ContactRound :size="20" /> Clientes</RouterLink>
          <RouterLink v-if="can('catalog.read')" :to="base + '/produtos'" class="nav-link" active-class="active"><ShoppingBasket :size="20" /> Produtos</RouterLink>
          <RouterLink v-if="can('orders.read')" :to="base + '/pedidos'" class="nav-link" active-class="active"><ClipboardList :size="20" /> Pedidos</RouterLink>
          <RouterLink v-if="can('orders.read')" :to="base + '/mapa'" class="nav-link" active-class="active"><Map :size="20" /> Mapa da Operação</RouterLink>
          <RouterLink v-if="can('vehicles.read')" :to="base + '/veiculos'" class="nav-link" active-class="active"><Truck :size="20" /> Veículos</RouterLink>
          <RouterLink v-if="can('shifts.read')" :to="base + '/turnos'" class="nav-link" active-class="active"><Clock :size="20" /> Turnos Operacionais</RouterLink>
          <RouterLink v-if="can('inventory.read')" :to="base + '/estoque'" class="nav-link" active-class="active"><Package :size="20" /> Estoque</RouterLink>
        </template>
      </nav>
      <div class="sidebar-bottom">
        <div class="account"><span class="avatar">{{ initials }}</span><div><strong>{{ session.user?.name || 'Minha Conta' }}</strong><span>{{ session.user?.isPlatformAdmin ? session.user?.email : formatPhone(session.user?.phoneNumber) }}</span></div></div>
        <button class="logout" @click="changingPassword = true; mobileOpen = false"><KeyRound :size="18" /> Alterar Senha</button>
        <button class="logout" :disabled="leaving" @click="logout"><LogOut :size="18" />{{ leaving ? 'Saindo…' : 'Sair da Conta' }}</button>
      </div>
    </aside>
    <div class="main-layout" :class="{ 'operation-map-workspace': route.meta.workspaceLayout === 'map' }">
      <header class="topbar">
        <div class="topbar-title"><button class="icon-button mobile-menu" aria-label="Abrir menu" aria-controls="app-sidebar" :aria-expanded="mobileOpen" @click="mobileOpen = !mobileOpen"><X v-if="mobileOpen" :size="22" /><Menu v-else :size="22" /></button>
          <div class="workspace-breadcrumb"><span class="topbar-context">{{ isPlatform ? 'Administração da Plataforma' : 'Central de Distribuição' }}</span><ChevronRight :size="14" aria-hidden="true" /><span class="topbar-page">{{ route.meta.pageTitle }}</span></div></div>
        <span class="topbar-security"><ShieldCheck :size="16" /> Acesso seguro</span>
      </header>
      <main id="conteudo" class="main-content"><Notice :message="error" /><div v-if="!isPlatform && session.context?.tenantId !== route.params.tenantId" class="loading-state" role="status"><span class="spinner" /> Carregando empresa…</div><RouterView v-else :key="route.fullPath" /></main>
      <footer class="app-footer"><span>OnEntrega</span><span>Sua distribuição, conectada.</span></footer>
    </div>
    <ChangePasswordDialog v-if="changingPassword" @close="changingPassword = false" />
  </div>
</template>
