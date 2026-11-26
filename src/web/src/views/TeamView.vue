<script setup lang="ts">
import PageHeading from '../components/PageHeading.vue'
import { computed, onMounted, onScopeDispose, ref } from 'vue'
import { Users, Plus, Search, ShieldCheck, UserRoundMinus, RefreshCw, Pencil, Eye, EyeOff } from '@lucide/vue'
import { formatPhone, phoneDigits } from '../phone'
import { can, session } from '../session'
import { api, ApiError, errorMessage } from '../api'
import type { Member, Role, Unit } from '../types'
import AppDialog from '../components/AppDialog.vue'
import Notice from '../components/Notice.vue'
const id = session.context!.tenantId, base = `/tenants/${id}`
const members = ref<Member[]>([]), roles = ref<Role[]>([]), units = ref<Unit[]>([])
const loading = ref(true), error = ref(''), success = ref(''), query = ref(''), filter = ref('active')
const adding = ref(false), revoking = ref<Member | null>(null), saving = ref(false), formError = ref('')
const personName = ref(''), phone = ref(''), roleId = ref(''), allUnits = ref(false), selectedUnits = ref<string[]>([])
const editingMember = ref<Member | null>(null), conflict = ref(false)
const existingAccess = ref(false), password = ref(''), showPassword = ref(false)
const editingSelf = computed(() => editingMember.value?.userId === session.user?.id)
const controller = new AbortController()
onScopeDispose(() => controller.abort())
const mayManage = computed(() => can('members.manage') && session.context?.allUnits)
const filtered = computed(() => members.value.filter(m =>
  (filter.value === 'all' || (filter.value === 'active' ? m.isActive : !m.isActive)) &&
  `${m.name} ${m.phoneNumber} ${m.roleNames.join(' ')}`.toLocaleLowerCase('pt-BR').includes(query.value.toLocaleLowerCase('pt-BR'))))
async function load() {
  loading.value = true; error.value = ''
  try {
    const results = await Promise.all([
      api<Member[]>(base + '/members', { signal: controller.signal }),
      mayManage.value ? api<Role[]>(base + '/roles', { signal: controller.signal }) : Promise.resolve([]),
      mayManage.value ? api<Unit[]>(base + '/units', { signal: controller.signal }) : Promise.resolve([]),
    ])
    if (!controller.signal.aborted) [members.value, roles.value, units.value] = results
  } catch(e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { loading.value = false }
}
function openAdd() {
  existingAccess.value = false; password.value = ''; showPassword.value = false
  editingMember.value = null; personName.value = ''; conflict.value = false; phone.value = ''; roleId.value = roles.value.find(r => r.name === 'Atendente')?.id ?? ''; allUnits.value = false
  selectedUnits.value = units.value.filter(u => u.isActive).length === 1 ? units.value.filter(u => u.isActive).map(u => u.id) : []
  formError.value = ''; adding.value = true
}
function editMember(member: Member) {
  password.value = ''; showPassword.value = false
  editingMember.value = member; personName.value = member.name ?? ''; phone.value = formatPhone(member.phoneNumber)
  roleId.value = roles.value.find(r => member.roleNames.includes(r.name))?.id ?? ''
  allUnits.value = member.allUnits; selectedUnits.value = [...member.unitIds]
  formError.value = ''; conflict.value = false; adding.value = true
}
function changeAccessMode() { password.value = ''; showPassword.value = false; formError.value = '' }
async function reloadMember() {
  if (!editingMember.value) return
  saving.value = true
  try {
    const list = await api<Member[]>(base + '/members', { signal: controller.signal })
    const member = list.find(m => m.id === editingMember.value!.id && m.isActive)
    if (!member) { formError.value = 'Este vínculo não está mais ativo. Feche a janela e atualize a lista.'; return }
    members.value = list; editMember(member)
  } catch (e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
async function add() {
  if (!allUnits.value && !selectedUnits.value.length) { formError.value = 'Selecione pelo menos uma unidade.'; return }
  saving.value = true; formError.value = ''
  try {
    await api(editingMember.value ? base + '/members/' + editingMember.value.id : base + (existingAccess.value ? '/members/by-phone' : '/members/register'), { method: editingMember.value ? 'PUT' : 'POST', body: { name: personName.value.trim(), roleId: roleId.value, allUnits: allUnits.value, unitIds: allUnits.value ? [] : selectedUnits.value, ...(editingMember.value ? { expectedVersion: editingMember.value.version } : { phoneNumber: phoneDigits(phone.value), ...(!existingAccess.value ? { password: password.value } : {}) }) }, signal: controller.signal })
    password.value = ''; adding.value = false; success.value = editingMember.value ? 'Funcionário atualizado.' : existingAccess.value ? 'Acesso vinculado à equipe.' : 'Funcionário cadastrado. O acesso por celular e senha está disponível.'; await load()
  } catch(e) { formError.value = errorMessage(e); if (e instanceof ApiError && e.code === 'member_version_conflict') conflict.value = true }
  finally { saving.value = false }
}
async function revoke() {
  if (!revoking.value) return
  saving.value = true; formError.value = ''
  try {
    await api(base + '/members/' + revoking.value.id, { method: 'DELETE', signal: controller.signal })
    const member = members.value.find(m => m.id === revoking.value!.id)
    if (member) member.isActive = false
    revoking.value = null; success.value = 'Acesso revogado. O histórico foi preservado.'
  } catch(e) { formError.value = errorMessage(e) }
  finally { saving.value = false }
}
onMounted(load)
</script>
<template>
  <PageHeading :icon="Users" title="Equipe e Acessos" eyebrow="PESSOAS E PERMISSÕES" description="As pessoas certas, nos lugares certos da sua operação."><button v-if="mayManage" class="button primary" :disabled="loading || !!error" @click="openAdd"><Plus :size="18" /> Adicionar à equipe</button></PageHeading>
  <Notice :message="error" /><Notice :message="success" kind="success" />
  <section class="panel"><div class="table-toolbar"><div class="tabs" aria-label="Filtrar equipe"><button :class="{ selected: filter === 'active' }" @click="filter = 'active'">Ativos <span>{{ members.filter(m => m.isActive).length }}</span></button><button :class="{ selected: filter === 'revoked' }" @click="filter = 'revoked'">Revogados</button><button :class="{ selected: filter === 'all' }" @click="filter = 'all'">Todos</button></div><label class="search-input"><Search :size="18" /><input v-model="query" aria-label="Buscar pessoas" type="search" placeholder="Buscar por nome, celular ou perfil" /></label></div>
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando equipe…</div>
    <div v-else-if="error" class="empty-state"><Users :size="36" /><h3>Não conseguimos carregar a equipe</h3><button class="button secondary" @click="load"><RefreshCw :size="16" /> Tentar novamente</button></div>
    <div v-else-if="!filtered.length" class="empty-state"><Users :size="36" /><h3>Nenhuma pessoa nesta lista</h3><p>{{ query ? 'Tente outro nome, celular ou perfil.' : filter === 'revoked' ? 'Os acessos revogados aparecerão aqui.' : 'Adicione os acessos que farão parte da sua equipe.' }}</p><button v-if="query" class="button secondary" @click="query = ''">Limpar busca</button></div>
    <div v-else class="table-scroll"><table><thead><tr><th>Pessoa</th><th>Perfil</th><th>Unidades</th><th>Situação</th><th v-if="mayManage"><span class="sr-only">Ações</span></th></tr></thead><tbody><tr v-for="member in filtered" :key="member.id"><td><div class="table-primary"><span class="avatar">{{ (member.name || 'US').slice(0,2).toUpperCase() }}</span><div><strong>{{ member.name || 'Cadastro incompleto' }}</strong><small>{{ formatPhone(member.phoneNumber) || 'Celular não informado' }}</small><small v-if="member.userId === session.user?.id">Você</small></div></div></td><td><span class="role-label"><ShieldCheck :size="15" />{{ member.roleNames.join(', ') || 'Sem perfil' }}</span></td><td>{{ member.allUnits ? 'Todas as unidades' : `${member.unitIds.length} ${member.unitIds.length === 1 ? 'unidade' : 'unidades'}` }}</td><td><span class="badge" :class="member.isActive ? 'positive' : 'muted'">{{ member.isActive ? 'Ativo' : 'Revogado' }}</span></td><td v-if="mayManage" class="align-right"><div class="button-group"><button v-if="member.isActive" class="button secondary" :aria-label="`Editar funcionário ${member.name || 'sem nome'}`" @click="editMember(member)"><Pencil :size="16" /> Editar</button><button v-if="member.isActive && member.userId !== session.user?.id" class="icon-button danger-text" :aria-label="`Revogar acesso de ${member.name || 'usuário'}`" @click="revoking = member; formError = ''"><UserRoundMinus :size="18" /></button></div></td></tr></tbody></table></div>
    <footer v-if="!loading && !error" class="table-footer">{{ filtered.length }} {{ filtered.length === 1 ? 'pessoa' : 'pessoas' }} nesta lista</footer>
  </section>
  <AppDialog :icon="Users" v-if="adding" :title="editingMember ? 'Editar Funcionário' : 'Adicionar à Equipe'" :description="editingMember ? 'Atualize o nome, perfil e unidades do funcionário nesta empresa.' : 'Cadastre o funcionário, crie seu acesso e defina as permissões nesta empresa.'" :busy="saving" @close="adding = false; password = ''">
    <form class="company-form" @submit.prevent="add"><div class="form dialog-body company-form-fields"><Notice :message="formError" />
      <label>Nome do funcionário<input v-model="personName" v-uppercase required minlength="2" maxlength="160" autocomplete="name" :disabled="saving || conflict" autofocus /></label>
      <label>Celular da pessoa<input :value="phone" @input="phone = formatPhone(($event.target as HTMLInputElement).value)" type="tel" inputmode="tel" autocomplete="off" placeholder="(DD) 99999-9999" pattern="\([1-9][0-9]\) 9[0-9]{4}-[0-9]{4}" :required="!editingMember" maxlength="15" :readonly="!!editingMember" :disabled="saving || conflict" /></label>
      <template v-if="!editingMember">
        <label class="checkbox-label"><input v-model="existingAccess" type="checkbox" :disabled="saving" @change="changeAccessMode" /> Já possui acesso ao sistema</label>
        <label v-if="!existingAccess">Senha inicial<span class="password-field"><input v-model="password" :type="showPassword ? 'text' : 'password'" required minlength="12" maxlength="128" autocomplete="new-password" :disabled="saving" /><button class="icon-button" type="button" :aria-label="showPassword ? 'Ocultar senha inicial' : 'Mostrar senha inicial'" :disabled="saving" @click="showPassword = !showPassword"><EyeOff v-if="showPassword" :size="18" /><Eye v-else :size="18" /></button></span></label>
        <p class="form-hint">{{ existingAccess ? 'Informe o celular já cadastrado. O vínculo preserva a senha e os acessos existentes.' : 'O login será feito com celular e senha. Use pelo menos 12 caracteres com letras maiúsculas e minúsculas, número e símbolo. A pessoa poderá alterar a senha em Minha conta.' }}</p>
      </template>
      <label>Perfil<select v-model="roleId" required :disabled="saving || conflict || editingSelf"><option value="" disabled>Selecione um perfil</option><option v-for="role in roles" :key="role.id" :value="role.id">{{ role.name }}</option></select></label>
      <fieldset :disabled="saving || conflict || editingSelf"><legend>Unidades Autorizadas</legend><label class="checkbox-label"><input v-model="allUnits" type="checkbox" /> Todas as unidades, inclusive as novas</label><div v-if="!allUnits" class="checkbox-list"><label v-for="unit in units.filter(u => u.isActive)" :key="unit.id" class="checkbox-label"><input v-model="selectedUnits" type="checkbox" :value="unit.id" />{{ unit.name }}</label></div></fieldset>
      <p v-if="editingSelf" class="form-hint">Para preservar seu acesso, seu próprio perfil e suas unidades não podem ser alterados nesta tela.</p>
      <p v-if="editingMember" class="form-hint">O celular identifica a conta de acesso. Esta edição altera o nome, perfil e unidades nesta empresa.</p>
      <p v-if="conflict" class="form-hint">Carregar a versão atual substituirá os campos deste formulário.</p></div>
      <div class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="adding = false; password = ''">Cancelar</button><button v-if="conflict" type="button" class="button primary" :disabled="saving" @click="reloadMember"><RefreshCw :size="16" /> Carregar versão atual</button><button v-else class="button primary" :disabled="saving">{{ saving ? 'Salvando…' : editingMember ? 'Salvar alterações' : 'Adicionar à equipe' }}</button></div>
    </form>
  </AppDialog>
  <AppDialog :icon="UserRoundMinus" tone="danger" v-if="revoking" title="Revogar Este Acesso?" :busy="saving" @close="revoking = null"><div class="company-form"><div class="dialog-body company-form-fields"><Notice :message="formError" /><p class="revoke-description"><strong>{{ revoking.name || 'Este usuário' }}</strong> deixará de acessar esta empresa. O histórico das ações será preservado.</p></div><div class="dialog-actions company-form-actions"><button class="button secondary" :disabled="saving" @click="revoking = null">Cancelar</button><button class="button danger" :disabled="saving" @click="revoke">{{ saving ? 'Revogando…' : 'Revogar acesso' }}</button></div></div></AppDialog>
</template>
