import { createRouter, createWebHistory } from 'vue-router'
import { defaultRoute, loadSession, selectTenant, session } from './session'
import { ApiError } from './api'
import Shell from './components/AppShell.vue'

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/entrar', component: () => import('./views/LoginView.vue'), meta: { public: true } },
    { path: '/adm', component: () => import('./views/LoginView.vue'), meta: { public: true, adminLogin: true } },
    { path: '/empresas', component: () => import('./views/CompaniesView.vue') },
    { path: '/plataforma', redirect: '/adm/empresas' },
    { path: '/adm/empresas', component: Shell, children: [
      { path: '', component: () => import('./views/PlatformView.vue'), meta: { platform: true, pageTitle: 'Empresas Contratantes' } },
    ] },
    { path: '/adm/equipe', component: Shell, children: [
      { path: '', component: () => import('./views/PlatformTeamView.vue'), meta: { platform: true, pageTitle: 'Equipe da Plataforma' } },
    ] },
    { path: '/empresa/:tenantId', component: Shell, children: [
      { path: '', component: () => import('./views/OverviewView.vue'), meta: { pageTitle: 'Visão Geral' } },
      { path: 'financeiro', component: () => import('./views/FinanceView.vue'), meta: { permissions: ['orders.read', 'customers.payments.read'], pageTitle: 'Financeiro' } },
      { path: 'unidades', component: () => import('./views/UnitsView.vue'), meta: { permission: 'units.read', pageTitle: 'Unidades' } },
      { path: 'equipe', component: () => import('./views/TeamView.vue'), meta: { permission: 'members.read', pageTitle: 'Equipe e Acessos' } },
      { path: 'veiculos', component: () => import('./views/VehiclesView.vue'), meta: { permission: 'vehicles.read', pageTitle: 'Veículos' } },
      { path: 'turnos', component: () => import('./views/ShiftsView.vue'), meta: { permission: 'shifts.read', pageTitle: 'Turnos Operacionais' } },
      { path: 'clientes', component: () => import('./views/CustomersView.vue'), meta: { permission: 'customers.read', pageTitle: 'Clientes' } },
      { path: 'produtos', component: () => import('./views/CatalogView.vue'), meta: { permission: 'catalog.read', pageTitle: 'Produtos' } },
      { path: 'estoque', component: () => import('./views/InventoryView.vue'), meta: { permission: 'inventory.read', pageTitle: 'Estoque por Filial' } },
      { path: 'pedidos', component: () => import('./views/OrdersView.vue'), meta: { permission: 'orders.read', pageTitle: 'Pedidos' } },
      { path: 'mapa', component: () => import('./views/OperationMapView.vue'), meta: { permission: 'orders.read', pageTitle: 'Mapa da Operação', workspaceLayout: 'map' } },
    ] },
    { path: '/', redirect: () => defaultRoute() },
    { path: '/:pathMatch(.*)*', component: () => import('./views/NotFoundView.vue'), meta: { public: true } },
  ],
  scrollBehavior: () => ({ top: 0 }),
})

router.beforeEach(async to => {
  const loginPath = to.meta.platform || to.meta.adminLogin ? '/adm' : '/entrar'
  try { await loadSession() }
  catch { return to.path === loginPath ? true : { path: loginPath, query: { connection: '1' } } }
  if (to.path === '/entrar' || to.meta.adminLogin) return session.user ? defaultRoute() : true
  if (to.meta.public) return true
  if (!session.user) return { path: loginPath }
  if (to.meta.platform && !session.user.isPlatformAdmin) return defaultRoute()
  if (!to.meta.platform && session.user.isPlatformAdmin) return '/adm/empresas'
  const tenantId = to.params.tenantId as string | undefined
  if (tenantId) {
    if (!session.user.tenants.some(t => t.id === tenantId)) return '/empresas'
    try {
      await selectTenant(tenantId)
      if (to.meta.permission && !session.context?.permissions.includes(to.meta.permission as string))
        return `/empresa/${tenantId}`
      if (Array.isArray(to.meta.permissions) && !to.meta.permissions.every(p => session.context?.permissions.includes(p)))
        return `/empresa/${tenantId}`
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) return '/entrar'
      if (error instanceof ApiError && error.status === 404) {
        await loadSession(true)
        return '/empresas'
      }
      return { path: '/empresas', query: { unavailable: '1' } }
    }
  } else session.context = null
  return true
})
