import { computed, reactive } from 'vue'
import { api, ApiError, clearCsrf, refreshCsrf } from './api'
import type { Me, TenantContext } from './types'

export const session = reactive({ user: null as Me | null, context: null as TenantContext | null, initialized: false })
let loading: Promise<void> | null = null
let generation = 0
let tenantRequest = 0

export function clearSession() {
  generation++
  session.user = null
  session.context = null
  session.initialized = true
  clearCsrf()
}

export async function loadSession(force = false) {
  if (session.initialized && !force) return
  if (loading) return loading
  const current = generation
  loading = (async () => {
    try {
      const user = await api<Me>('/me', { quiet401: true })
      if (current === generation) { session.user = user; session.initialized = true }
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) clearSession()
      else throw error
    } finally { loading = null }
  })()
  return loading
}

export async function signIn(email: string, password: string, portal: 'company' | 'platform' = 'company') {
  clearCsrf()
  await refreshCsrf()
  try {
    await api(portal === 'platform' ? '/auth/login?useCookies=true' : '/auth/company-login?useCookies=true', { method: 'POST', body: portal === 'platform' ? { email, password } : { phoneNumber: email, password }, quiet401: true })
  } catch (error) {
    if (error instanceof ApiError && error.status === 401)
      throw new ApiError(401, `${portal === 'platform' ? 'E-mail' : 'Celular'} ou senha incorretos. Confira seus dados e tente novamente.`)
    throw error
  }
  await refreshCsrf()
  session.initialized = false
  await loadSession(true)
  if (session.user?.isPlatformAdmin !== (portal === 'platform')) {
    try { await signOut() } finally { clearSession() }
    throw new ApiError(403, portal === 'platform'
      ? 'Este acesso é exclusivo da equipe da plataforma.'
      : 'Esta conta não pertence à central de uma empresa. Utilize o acesso administrativo.')
  }
}

export async function signOut() {
  // A password change can invalidate the cookie and its user-bound CSRF token.
  await refreshCsrf()
  try { await api('/auth/logout', { method: 'POST', body: {}, quiet401: true }) }
  catch (error) { if (!(error instanceof ApiError && error.status === 401)) throw error }
  clearSession()
}

export async function selectTenant(tenantId: string) {
  const request = ++tenantRequest
  // Keep the current workspace mounted while revalidating navigation within it.
  // A company change still clears it before loading the new permissions.
  if (session.context?.tenantId !== tenantId) session.context = null
  const current = generation
  const context = await api<TenantContext>(`/tenants/${tenantId}/context`)
  if (current === generation && request === tenantRequest) session.context = context
}

export const can = (permission: string) => session.context?.permissions.includes(permission) === true
export const currentTenant = computed(() => session.user?.tenants.find(t => t.id === session.context?.tenantId))
export function defaultRoute(): string {
  if (!session.user) return '/entrar'
  if (session.user.isPlatformAdmin) return '/adm/empresas'
  if (session.user.tenants.length === 1) return `/empresa/${session.user.tenants[0]!.id}`
  return '/empresas'
}
