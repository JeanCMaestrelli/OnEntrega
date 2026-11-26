<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref, watch } from 'vue'
import { Building2, Plus, Search, Users, ShieldCheck, RefreshCw, Eye, EyeOff, Pencil } from '@lucide/vue'
import { api, errorMessage } from '../api'
import type { TenantSummary, User, PlatformUser } from '../types'
import EditCompanyDialog from '../components/EditCompanyDialog.vue'
import AppDialog from '../components/AppDialog.vue'
import Notice from '../components/Notice.vue'
import AddressFields from '../components/AddressFields.vue'
import { formatPhone, phoneDigits } from '../phone'
import { emptyAddress, formatAddress } from '../address'
const companies = ref<TenantSummary[]>([]), users = ref<User[]>([]), tab = ref('companies'), query = ref(''), loading = ref(true), saving = ref(false), error = ref(''), success = ref(''), formError = ref('')
const showCompany = ref(false), showUser = ref(false), showPassword = ref(false)
const companyName = ref(''), ownerId = ref(''), unitName = ref(''), address = ref(emptyAddress()), personName = ref(''), phone = ref(''), password = ref('')
const editingUser = ref<User | null>(null)
const editingCompany = ref<TenantSummary | null>(null)
function companySaved(company: TenantSummary) {
  companies.value = companies.value.map(c => c.id === company.id ? company : c).sort((a,b) => a.name.localeCompare(b.name))
  editingCompany.value = null; success.value = 'Empresa atualizada.'
}
const legalName = ref('')
const userRows = ref<PlatformUser[]>([]), companyFilter = ref(''), usersLoading = ref(false), usersError = ref('')
let userController: AbortController | undefined
let userTimer: ReturnType<typeof setTimeout> | undefined
const controller = new AbortController()
onScopeDispose(() => { controller.abort(); userController?.abort(); clearTimeout(userTimer) })
const filteredCompanies = computed(() => companies.value.filter(c => `${c.name} ${c.legalName ?? ''}`.toLocaleLowerCase('pt-BR').includes(query.value.toLocaleLowerCase('pt-BR'))))
async function loadUsers() {
  userController?.abort()
  const request = new AbortController(); userController = request
  usersLoading.value = true; usersError.value = ''
  const params = new URLSearchParams()
  if (query.value.trim()) params.set('search', query.value.trim())
  if (companyFilter.value === 'unassigned') params.set('unassigned', 'true')
  else if (companyFilter.value) params.set('tenantId', companyFilter.value)
  try {
    const result = await api<PlatformUser[]>(`/platform/users?${params}`, { signal: request.signal })
    if (!request.signal.aborted) userRows.value = result
  } catch (e) { if (!request.signal.aborted) usersError.value = errorMessage(e) }
  finally { if (!request.signal.aborted) usersLoading.value = false }
}
watch([tab, query, companyFilter], () => {
  clearTimeout(userTimer); userController?.abort()
  if (tab.value !== 'users') { usersLoading.value = false; return }
  usersLoading.value = true
  userTimer = setTimeout(loadUsers, 250)
})
async function load() {
  loading.value = true; error.value = ''
  try {
    const result = await Promise.all([api<TenantSummary[]>('/platform/tenants', { signal: controller.signal }), api<PlatformUser[]>('/platform/users', { signal: controller.signal })])
    if (!controller.signal.aborted) { [companies.value, users.value] = result; if (tab.value === 'users') await loadUsers() }
  } catch(e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { loading.value = false }
}
function openCompany() { companyName.value = ''; legalName.value = ''; ownerId.value = ''; unitName.value = ''; address.value = emptyAddress(); formError.value = ''; showCompany.value = true }
function editUser(user: User) { editingUser.value = user; personName.value = user.name ?? ''; phone.value = formatPhone(user.phoneNumber); password.value = ''; formError.value = ''; showUser.value = true }
function openUser() { editingUser.value = null; personName.value = ''; phone.value = ''; password.value = ''; showPassword.value = false; formError.value = ''; showUser.value = true }
async function createCompany() {
  saving.value = true; formError.value = ''
  try {
    await api<{ id: string; name: string; legalName: string | null }>('/platform/tenants', { method: 'POST', body: { name: companyName.value.trim(), legalName: legalName.value.trim(), ownerUserId: ownerId.value, unitName: unitName.value.trim(), unitAddress: formatAddress(address.value), unitAddressDetails: { ...address.value } }, signal: controller.signal })
    showCompany.value = false; success.value = 'Empresa cadastrada. O responsável já pode entrar na central.'; await load()
  } catch(e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
async function createUser() {
  saving.value = true; formError.value = ''
  try {
    const user = await api<User>(editingUser.value ? `/platform/users/${editingUser.value.id}` : '/platform/users', { method: editingUser.value ? 'PUT' : 'POST', body: { name: personName.value.trim(), phoneNumber: phoneDigits(phone.value), ...(!editingUser.value ? { password: password.value } : {}) }, signal: controller.signal })
    users.value = [...users.value.filter(u => u.id !== user.id), user].sort((a,b) => (a.name ?? '').localeCompare(b.name ?? ''))
    password.value = ''; showUser.value = false; success.value = editingUser.value ? 'Usuário atualizado. O login é feito pelo celular cadastrado.' : 'Acesso cadastrado. Vincule a pessoa à empresa correspondente.'; if (tab.value === 'users') await loadUsers()
  } catch(e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
function closeUser() { showUser.value = false; password.value = '' }
onMounted(load)
</script>
<template>
  <PageHeading :icon="Building2" title="Empresas Contratantes" eyebrow="ADMINISTRAÇÃO ONENTREGA" description="Prepare o espaço de cada distribuidor na plataforma."><div class="button-group"><button class="button secondary" :disabled="loading" @click="openUser"><Users :size="17" /> Novo usuário</button><button class="button primary" :disabled="loading || !!error" @click="openCompany"><Plus :size="18" /> Nova empresa</button></div></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <div v-if="!loading && !error" class="stats-grid platform-stats"><article class="stat-card"><div><span>Empresas Cadastradas</span><strong>{{ companies.length }}</strong><small>{{ companies.filter(c => c.isActive).length }} ativas na plataforma</small></div><span class="stat-icon"><Building2 :size="23" /></span></article><article class="stat-card"><div><span>Usuários das Empresas</span><strong>{{ users.length }}{{ users.length >= 100 ? '+' : '' }}</strong><small>Usuários das distribuidoras</small></div><span class="stat-icon blue"><Users :size="23" /></span></article></div>
  <section class="panel"><div class="table-toolbar"><div class="tabs" aria-label="Listas da plataforma"><button :class="{ selected: tab === 'companies' }" @click="tab = 'companies'; query = ''">Empresas</button><button :class="{ selected: tab === 'users' }" @click="tab = 'users'; query = ''">Usuários das Empresas</button></div><label class="search-input"><Search :size="18" /><input v-model="query" type="search" :aria-label="tab === 'companies' ? 'Buscar empresas' : 'Buscar usuários por nome ou celular'" :placeholder="tab === 'companies' ? 'Buscar empresa' : 'Buscar por nome ou celular'" /></label></div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando plataforma…</div>
    <div v-else-if="error" class="empty-state"><Building2 :size="36" /><h3>Não conseguimos carregar a plataforma</h3><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
    <template v-else-if="tab === 'companies'">
      <div v-if="!filteredCompanies.length" class="empty-state"><Building2 :size="38" /><h3>{{ query ? 'Nenhuma empresa encontrada' : 'A primeira empresa começa aqui' }}</h3><p>{{ query ? 'Tente buscar por outro nome.' : 'Cadastre o acesso do responsável e prepare a central do distribuidor.' }}</p><button v-if="!query" class="button primary" @click="openCompany"><Plus :size="17" /> Cadastrar empresa</button><button v-else class="button secondary" @click="query = ''">Limpar busca</button></div>
      <div v-else class="table-scroll"><table><thead><tr><th>Empresa</th><th>Situação</th><th class="align-right">Ações</th></tr></thead><tbody><tr v-for="company in filteredCompanies" :key="company.id"><td><div class="table-primary"><span class="unit-icon"><Building2 :size="20" /></span><div><strong>{{ company.name }}</strong><small class="company-legal-name">{{ company.legalName || 'Razão social não informada' }}</small></div></div></td><td><span class="badge" :class="company.isActive ? 'positive' : 'muted'">{{ company.isActive ? 'Ativa' : 'Inativa' }}</span></td><td class="align-right"><button class="button secondary" :aria-label="`Editar empresa ${company.name}`" @click="editingCompany = company"><Pencil :size="16" /> Editar</button></td></tr></tbody></table></div>
    </template>
    <template v-else>
      <div class="platform-user-filters"><label>Empresa<select v-model="companyFilter" aria-label="Filtrar usuários por empresa"><option value="">Todas as empresas</option><option value="unassigned">Sem empresa vinculada</option><option v-for="company in companies" :key="company.id" :value="company.id">{{ company.name }}{{ company.isActive ? '' : ' (inativa)' }}</option></select></label><button v-if="companyFilter || query" class="button secondary" @click="companyFilter = ''; query = ''">Limpar filtros</button></div>
      <Notice :message="usersError" />
      <div v-if="usersLoading" class="loading-state" role="status"><span class="spinner" /> Buscando usuários…</div>
      <div v-else-if="usersError" class="empty-state"><p>Não foi possível buscar os usuários.</p><button class="button secondary" @click="loadUsers">Tentar novamente</button></div>
      <div v-else-if="!userRows.length" class="empty-state"><Users :size="36" /><h3>Nenhum acesso encontrado</h3><p>Confira o nome, celular e a empresa selecionados ou cadastre um novo usuário.</p><button class="button secondary" @click="openUser">Cadastrar usuário</button></div>
      <div v-else class="table-scroll"><table><thead><tr><th>Nome</th><th>Celular</th><th>Empresa · Nome Fantasia</th><th>Cadastro</th><th class="align-right">Ações</th></tr></thead><tbody><tr v-for="user in userRows" :key="user.id"><td><div class="table-primary"><span class="avatar">{{ (user.name || 'US').slice(0,2).toUpperCase() }}</span><strong>{{ user.name || user.email || 'Cadastro incompleto' }}</strong></div></td><td>{{ formatPhone(user.phoneNumber) || 'Celular não informado' }}</td><td><div v-if="user.companies.length" class="user-company-list"><span v-for="company in user.companies" :key="company.id">{{ company.name }}<small v-if="!company.isActive"> (inativa)</small></span></div><span v-else class="table-secondary">Sem empresa vinculada</span></td><td><span class="role-label"><ShieldCheck :size="15" /> {{ !user.phoneNumber ? 'Completar cadastro' : user.companies.length ? 'Vinculado' : 'Aguardando vínculo' }}</span></td><td class="align-right"><button class="button secondary" :aria-label="`Editar usuário ${user.name || user.email || 'sem nome'}`" @click="editUser(user)"><Pencil :size="16" /> Editar</button></td></tr></tbody></table></div>
      <p v-if="userRows.length >= 100" class="table-footer">Mostrando os primeiros 100 usuários encontrados. Refine os filtros por empresa, nome e celular.</p>
    </template>
  </section>
  <EditCompanyDialog v-if="editingCompany" :company-id="editingCompany.id" @close="editingCompany = null" @saved="companySaved" />
  <AppDialog :icon="Building2" v-if="showCompany" title="Nova Empresa" description="Crie a central do distribuidor com sua primeira unidade." :busy="saving" @close="showCompany = false">
    <form class="company-form" @submit.prevent="createCompany"><div class="form dialog-body company-form-fields"><Notice :message="formError" /><label>Razão social<input v-model="legalName" v-uppercase required minlength="2" maxlength="200" placeholder="Ex.: Boa Água Comércio e Distribuição Ltda." autocomplete="organization" :disabled="saving" autofocus /></label><label>Nome fantasia<input v-model="companyName" v-uppercase required minlength="2" maxlength="160" placeholder="Ex.: Distribuidora Boa Água" :disabled="saving" /></label><label>Responsável<select v-model="ownerId" required :disabled="saving"><option value="" disabled>Selecione um acesso cadastrado</option><option v-for="user in users" :key="user.id" :value="user.id">{{ user.name || user.email || 'Cadastro incompleto' }}{{ user.phoneNumber ? ' · ' + formatPhone(user.phoneNumber) : ' · completar cadastro' }}</option></select></label><p class="form-hint">O responsável administrará a equipe e todas as unidades. Se necessário, cadastre primeiro o nome e o celular em “Novo usuário”.</p><div class="form-divider" /><label>Nome da primeira unidade<input v-model="unitName" v-uppercase required minlength="2" maxlength="160" placeholder="Ex.: Base Centro" :disabled="saving" /></label><AddressFields v-model="address" :disabled="saving" /></div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="showCompany = false">Cancelar</button><button class="button primary" :disabled="saving || !users.length">{{ saving ? 'Cadastrando…' : 'Cadastrar empresa' }}</button></div></form>
  </AppDialog>
  <AppDialog :icon="Users" v-if="showUser" :title="editingUser ? 'Editar Usuário da Empresa' : 'Novo Usuário da Empresa'" description="Identifique a pessoa pelo nome e celular com DDD. O login da central será feito com celular e senha." :busy="saving" @close="closeUser">
    <form class="company-form" @submit.prevent="createUser"><div class="form dialog-body company-form-fields"><Notice :message="formError" /><label>Nome<input v-model="personName" v-uppercase required minlength="2" maxlength="160" autocomplete="name" placeholder="Nome da pessoa" :disabled="saving" autofocus /></label><label>Celular<input :value="phone" @input="phone = formatPhone(($event.target as HTMLInputElement).value)" type="tel" inputmode="tel" autocomplete="tel-national" placeholder="(DD) 99999-9999" pattern="\([1-9][0-9]\) 9[0-9]{4}-[0-9]{4}" required maxlength="15" :disabled="saving" /></label><label v-if="!editingUser">Senha inicial<span class="password-field"><input v-model="password" :type="showPassword ? 'text' : 'password'" required minlength="12" maxlength="128" autocomplete="new-password" :disabled="saving" /><button class="icon-button" type="button" :aria-label="showPassword ? 'Ocultar senha inicial' : 'Mostrar senha inicial'" @click="showPassword = !showPassword"><EyeOff v-if="showPassword" :size="18" /><Eye v-else :size="18" /></button></span></label><p v-if="!editingUser" class="form-hint">Use pelo menos 12 caracteres com letras maiúsculas e minúsculas, número e símbolo. Compartilhe a senha com a pessoa por um canal seguro.</p></div><div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="closeUser">Cancelar</button><button class="button primary" :disabled="saving">{{ saving ? 'Salvando…' : editingUser ? 'Salvar alterações' : 'Cadastrar usuário' }}</button></div></form>
  </AppDialog>
</template>
