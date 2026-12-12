<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref } from 'vue'
import { LayoutDashboard, ShieldCheck, Plus, RefreshCw, ClipboardList, Clock, Truck, CircleCheck, UserCheck, ArrowUpRight, Banknote, PackageCheck, Package, Users, ContactRound, Tag, CalendarDays } from '@lucide/vue'
import { can, currentTenant, session } from '../session'
import { api, errorMessage } from '../api'
import type { Overview } from '../types'
import { formatPrice } from '../price'
import { orderDate, orderNumber, orderStatuses } from '../order'
import PageHeading from '../components/PageHeading.vue'
import OrderDetailsDialog from '../components/OrderDetailsDialog.vue'
import Notice from '../components/Notice.vue'

const tenantId = session.context!.tenantId
const base = `/empresa/${tenantId}`
const data = ref<Overview | null>(null), unitId = ref(''), loading = ref(true), error = ref(''), detailId = ref('')
let controller: AbortController | null = null, disposed = false
onScopeDispose(() => { disposed = true; controller?.abort() })
const selectedUnit = computed(() => data.value?.units.find(unit => unit.id === unitId.value))
const openOrders = computed(() => data.value?.orders ? data.value.orders.pending + data.value.orders.assigned + data.value.orders.inDelivery : 0)
const updatedAt = computed(() => data.value ? new Intl.DateTimeFormat('pt-BR', { hour: '2-digit', minute: '2-digit', second: '2-digit', timeZone: 'America/Sao_Paulo' }).format(new Date(data.value.generatedAt)) : '')
const businessDate = computed(() => data.value ? new Intl.DateTimeFormat('pt-BR', { day: 'numeric', month: 'long', timeZone: 'America/Sao_Paulo' }).format(new Date(data.value.businessDate + 'T12:00:00-03:00')) : '')
const orderCards = computed(() => data.value?.orders ? [
  { status: 'pending', label: 'Aguardando', count: data.value.orders.pending, hint: 'Para atribuir a um entregador', icon: Clock },
  { status: 'assigned', label: 'Atribuídos', count: data.value.orders.assigned, hint: 'Aguardando início da viagem', icon: UserCheck },
  { status: 'in_delivery', label: 'Em Entrega', count: data.value.orders.inDelivery, hint: 'Inclui entregas parciais', icon: Truck },
] : [])
const shortcuts = computed(() => [
  { permission: 'inventory.read', path: 'estoque', label: 'Consultar Estoque', icon: Package },
  { permission: 'customers.read', path: 'clientes', label: 'Gerenciar Clientes', icon: ContactRound },
  { permission: 'catalog.read', path: 'produtos', label: 'Produtos e Preços', icon: Tag },
  { permission: 'members.read', path: 'equipe', label: 'Gerenciar Equipe', icon: Users },
].filter(item => can(item.permission)))
function ordersLink(status: string, extra: Record<string, string> = {}) { return { path: base + '/pedidos', query: { unitId: unitId.value, status, ...extra } } }
function shiftsLink(status = 'active', search = '') { return { path: base + '/turnos', query: { unitId: unitId.value, status, ...(search ? { search } : {}) } } }
async function load() {
  controller?.abort(); const current = new AbortController(); controller = current
  loading.value = true; error.value = ''
  try {
    const result = await api<Overview>(`/tenants/${tenantId}/overview` + (unitId.value ? '?' + new URLSearchParams({ unitId: unitId.value }) : ''), { signal: current.signal })
    if (disposed || current.signal.aborted) return
    data.value = result; unitId.value = result.unitId ?? ''
  } catch (e) { if (!disposed && !current.signal.aborted) { data.value = null; error.value = errorMessage(e) } }
  finally { if (!disposed && !current.signal.aborted) loading.value = false }
}
onMounted(load)
</script>

<template>
  <PageHeading :icon="LayoutDashboard" title="Visão Geral" :eyebrow="currentTenant?.name" description="O que precisa da sua atenção para a operação seguir em frente.">
    <RouterLink v-if="can('orders.manage') && selectedUnit?.isActive" :to="ordersLink('pending', { novo: '1' })" class="button primary"><Plus :size="18" /> Novo Pedido</RouterLink>
  </PageHeading>
  <div class="operation-overview">
    <section class="overview-scope" aria-label="Escopo da operação">
      <label v-if="data?.units.length">Filial<select v-model="unitId" :disabled="loading" aria-label="Filial da visão geral" @change="load"><option v-for="unit in data.units" :key="unit.id" :value="unit.id">{{ unit.name }}{{ unit.isActive ? '' : ' · inativa' }}</option></select></label>
      <div class="overview-scope-copy"><CalendarDays :size="19" aria-hidden="true" /><div><strong>{{ businessDate ? 'Hoje, ' + businessDate : 'Sua operação' }}</strong><span>Indicadores da filial · horário de Brasília</span></div></div>
      <div class="overview-refresh"><span v-if="data && !loading && !error"><Clock :size="13" aria-hidden="true" />Atualizado às {{ updatedAt }}</span><button type="button" class="button secondary" :disabled="loading" @click="load"><RefreshCw :size="16" :class="{ spinning: loading }" /> Atualizar</button></div>
    </section>
    <Notice :message="error" />
    <div v-if="loading" class="loading-state" role="status"><span class="spinner" /> Carregando a operação…</div>
    <div v-else-if="error" class="panel empty-state"><h2>Não foi possível carregar a operação</h2><p>Atualize para tentar novamente.</p></div>
    <template v-else-if="data">
      <section v-if="data.orders" class="overview-metrics" aria-label="Situação dos Pedidos">
        <RouterLink v-for="card in orderCards" :key="card.status" :to="ordersLink(card.status)" class="overview-metric" :class="card.status" :aria-label="`${card.label}: ${card.count} pedidos. Ver pedidos`">
          <div class="overview-metric-top"><span>{{ card.label }}</span><span class="overview-metric-icon"><component :is="card.icon" :size="18" aria-hidden="true" /></span></div><strong>{{ card.count }}</strong><div class="overview-metric-bottom"><span>{{ card.hint }}</span><ArrowUpRight :size="15" aria-hidden="true" /></div>
        </RouterLink>
        <article class="overview-metric delivered"><div class="overview-metric-top"><span>Entregues Hoje</span><span class="overview-metric-icon"><CircleCheck :size="18" aria-hidden="true" /></span></div><strong>{{ data.orders.deliveredToday }}</strong><div class="overview-metric-bottom"><span>Pedidos totalmente concluídos</span></div></article>
      </section>

      <section v-if="data.payments || data.containers" class="overview-attention" aria-label="Pendências para Acompanhar">
        <div class="overview-section-heading"><h2>Pendências para Acompanhar</h2><p>Inclui pedidos já entregues, enquanto houver saldo pendente.</p></div>
        <div class="overview-attention-grid">
          <RouterLink v-if="data.payments" :to="ordersLink('all', { obligation: 'payment' })" class="overview-attention-card payment"><span class="overview-attention-icon"><Banknote :size="22" aria-hidden="true" /></span><div><span>Pagamentos Pendentes</span><strong>{{ formatPrice(data.payments.amount) }}</strong><small>{{ data.payments.orders }} {{ data.payments.orders === 1 ? 'pedido para acompanhar' : 'pedidos para acompanhar' }}</small></div><ArrowUpRight :size="19" aria-hidden="true" /></RouterLink>
          <RouterLink v-if="data.containers" :to="ordersLink('all', { obligation: 'containers' })" class="overview-attention-card containers"><span class="overview-attention-icon"><PackageCheck :size="22" aria-hidden="true" /></span><div><span>Recipientes a Devolver</span><strong>{{ data.containers.quantity }} {{ data.containers.quantity === 1 ? 'recipiente' : 'recipientes' }}</strong><small>{{ data.containers.orders }} {{ data.containers.orders === 1 ? 'pedido com devolução pendente' : 'pedidos com devolução pendente' }}</small></div><ArrowUpRight :size="19" aria-hidden="true" /></RouterLink>
        </div>
      </section>

      <div v-if="data.orders || data.shifts" class="overview-operation-grid">
        <section v-if="data.orders" class="panel overview-orders" aria-label="Pedidos em Aberto">
          <header class="panel-header"><div><h2><ClipboardList :size="18" aria-hidden="true" /> Pedidos em Aberto <span class="overview-count">{{ openOrders }}</span></h2><p>Aguardando primeiro, com os mais antigos no topo.</p></div><RouterLink :to="ordersLink('all')" class="text-link">Ver pedidos <ArrowUpRight :size="15" /></RouterLink></header>
          <div v-if="!data.activeOrders.length" class="overview-empty"><CircleCheck :size="26" /><strong>Nenhum pedido em aberto</strong><p>Os próximos pedidos aparecerão aqui.</p></div>
          <button v-for="order in data.activeOrders" :key="order.id" type="button" class="overview-order-row" :aria-label="`Consultar pedido ${orderNumber(order.number)} de ${order.customerName}`" @click="detailId = order.id">
            <span class="overview-order-icon" :class="order.status"><component :is="order.status === 'pending' ? Clock : order.status === 'assigned' ? UserCheck : Truck" :size="17" aria-hidden="true" /></span>
            <div class="overview-order-copy"><span class="overview-order-number">{{ orderNumber(order.number) }} <span>· {{ orderDate(order.createdAt) }}</span></span><strong>{{ order.customerName }}</strong><span v-if="order.deliveryProgress.deliveredQuantity > 0" class="overview-partial">{{ order.deliveryProgress.deliveredQuantity }} de {{ order.deliveryProgress.orderedQuantity }} entregues · {{ order.deliveryProgress.pendingQuantity }} {{ order.deliveryProgress.pendingQuantity === 1 ? 'pendente' : 'pendentes' }}</span></div>
            <div class="overview-order-status"><span class="badge overview-status" :class="order.status">{{ orderStatuses[order.status] }}</span><ArrowUpRight :size="16" aria-hidden="true" /></div>
          </button>
          <footer class="overview-panel-footer"><span>{{ data.activeOrders.length }} de {{ openOrders }} pedidos em aberto</span><span>{{ data.orders.cancelledToday }} {{ data.orders.cancelledToday === 1 ? 'cancelado hoje' : 'cancelados hoje' }}</span></footer>
        </section>

        <section v-if="data.shifts" class="panel overview-shifts" aria-label="Entregadores e Turnos">
          <header class="panel-header"><div><h2><Truck :size="18" aria-hidden="true" /> Entregadores e Turnos</h2><p><strong>{{ data.shifts.activeDrivers }}</strong> {{ data.shifts.activeDrivers === 1 ? 'entregador com turno aberto' : 'entregadores com turno aberto' }}</p></div><RouterLink :to="shiftsLink()" class="text-link" aria-label="Ver turnos operacionais"><ArrowUpRight :size="18" /></RouterLink></header>
          <div class="overview-shift-counts"><RouterLink :to="shiftsLink('open')"><span>Turnos Abertos</span><strong>{{ data.shifts.open }}</strong></RouterLink><RouterLink :to="shiftsLink('closing')" :class="{ attention: data.shifts.closing > 0 }"><span>Aguardando Conferência</span><strong>{{ data.shifts.closing }}</strong></RouterLink></div>
          <div v-if="!data.shifts.items.length" class="overview-empty"><Truck :size="26" /><strong>Nenhum turno em operação</strong><p>Os turnos abertos no aplicativo aparecerão aqui.</p></div>
          <RouterLink v-for="shift in data.shifts.items" :key="shift.id" :to="shiftsLink('active', shift.driverName)" class="overview-driver-row">
            <span class="overview-driver-icon"><Truck :size="17" aria-hidden="true" /></span><div><strong>{{ shift.driverName }}</strong><span>{{ shift.vehicleName }} · {{ shift.vehiclePlate }}</span></div><span class="overview-shift-status" :class="shift.status">{{ shift.status === 'open' ? 'Aberto' : 'Conferir' }}</span>
          </RouterLink>
          <footer v-if="data.shifts.items.length" class="overview-panel-footer"><span>{{ data.shifts.items.length }} de {{ data.shifts.open + data.shifts.closing }} turnos ativos</span><RouterLink :to="shiftsLink()" class="text-link">Acompanhar turnos <ArrowUpRight :size="13" aria-hidden="true" /></RouterLink></footer>
        </section>
      </div>

      <div v-if="!data.orders && !data.shifts" class="panel overview-empty"><ShieldCheck :size="28" /><strong>{{ data.units.length ? 'Seu acesso está pronto' : 'Nenhuma filial disponível' }}</strong><p>{{ data.units.length ? 'As informações operacionais aparecerão conforme as permissões do seu perfil.' : 'Solicite ao administrador acesso a uma filial para acompanhar a operação.' }}</p></div>
      <nav v-if="shortcuts.length" class="overview-shortcuts" aria-label="Atalhos da operação"><span>Atalhos da Operação</span><div class="overview-shortcut-grid"><RouterLink v-for="item in shortcuts" :key="item.path" :to="{ path: base + '/' + item.path, query: item.path === 'estoque' ? { unitId } : {} }"><span class="overview-shortcut-icon"><component :is="item.icon" :size="18" aria-hidden="true" /></span><span>{{ item.label }}</span><ArrowUpRight :size="14" aria-hidden="true" /></RouterLink></div></nav>
    </template>
    <aside class="overview-access"><ShieldCheck :size="15" aria-hidden="true" /><span><strong>Seu Acesso</strong> · {{ session.context?.allUnits ? 'Todas as filiais da empresa' : 'Somente as filiais autorizadas' }}</span></aside>
  </div>
  <OrderDetailsDialog v-if="detailId" :order-id="detailId" @close="detailId = ''" @changed="load" />
</template>
