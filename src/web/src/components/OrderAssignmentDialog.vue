<script setup lang="ts">
import { computed, nextTick, onMounted, onScopeDispose, ref, watch } from 'vue'
import { Truck, UserMinus, RefreshCw, Sparkles, MapPin, Package, Check, ChevronLeft, ChevronRight, ClipboardCheck } from '@lucide/vue'
import AppDialog from './AppDialog.vue'
import OrderAssignmentPanel from './OrderAssignmentPanel.vue'
import Notice from './Notice.vue'
import { api, ApiError, errorMessage } from '../api'
import { session } from '../session'
import { stockQuantities } from '../product'
import type { OrderSummary, Order } from '../types'
import { orderNumber, saleModes } from '../order'
import { assignmentCandidates, coverageLabel, distanceLabel, fitAvailableCargo, type AssignmentOption, type AssignmentCargo, type AssignmentCandidate } from '../assignment'
import { locationAge, type MapDriver } from '../operation-map'
import { vehicleIcon } from '../vehicle'
const props = defineProps<{ order: Pick<OrderSummary, 'id' | 'number' | 'customerName'>; removing?: boolean; initialDispatchNumber?: number; liveDrivers?: MapDriver[]; inline?: boolean }>()
const emit = defineEmits<{ close: []; saved: [order: Order]; driverSelected: [shiftId: string] }>()
const base = `/tenants/${session.context!.tenantId}/orders/${props.order.id}`
const options = ref<AssignmentOption[]>([]), record = ref<Order | null>(null), shiftId = ref(''), dispatchId = ref('')
const now = ref(Date.now())
const ageTimer = setInterval(() => now.value = Date.now(), 5000)
onScopeDispose(() => clearInterval(ageTimer))
const loading = ref(true), saving = ref(false), error = ref(''), reason = ref(''), blocked = ref(false)
const selectedQuantities = ref<Record<string, number | string>>({})
const step = ref(1), body = ref<HTMLElement>(), stepHeading = ref<HTMLElement>()
const steps = ['Entregador', 'Quantidades', 'Conferência']
const remaining = computed(() => record.value?.unassignedItems ?? [])
const validQuantities = computed(() => remaining.value.every(i => Number.isInteger(selectedQuantities.value[i.orderItemId]) && Number(selectedQuantities.value[i.orderItemId]) >= 0 && Number(selectedQuantities.value[i.orderItemId]) <= i.quantity))
const items = computed(() => remaining.value.filter(i => Number(selectedQuantities.value[i.orderItemId]) > 0).map(i => ({ orderItemId: i.orderItemId, quantity: Number(selectedQuantities.value[i.orderItemId]) })))
const deliveryOptions = computed(() => assignmentCandidates(options.value, remaining.value, selectedQuantities.value, record.value?.destination, now.value, props.liveDrivers))
const suggested = computed(() => validQuantities.value ? deliveryOptions.value.find(o => o.coveredUnits > 0) : undefined)
const incompleteDistances = computed(() => deliveryOptions.value.some(o => o.coverage === suggested.value?.coverage && o.distance === null))
const selected = computed(() => deliveryOptions.value.find(o => o.shiftId === shiftId.value))
const selectedLines = computed(() => remaining.value.filter(i => Number(selectedQuantities.value[i.orderItemId]) > 0))
const selectedCount = computed(() => items.value.reduce((sum, i) => sum + i.quantity, 0))
const remainingCount = computed(() => remaining.value.reduce((sum, i) => sum + i.quantity, 0) - selectedCount.value)
const mayContinue = computed(() => !loading.value && !saving.value && !blocked.value && !pending.value && !!selected.value && remaining.value.length > 0
  && (step.value === 1 || validQuantities.value && items.value.length > 0))
const quantities = stockQuantities
function gpsLabel(option: AssignmentCandidate) {
  return option.locationStatus === 'restricted' ? 'Sem permissão para consultar GPS' : option.locationStatus === 'missing' ? 'Aguardando GPS do App'
    : `${option.locationStatus === 'stale' ? 'GPS desatualizado · ' : 'GPS '}${locationAge(option.location?.capturedAt ?? null, now.value)}`
}
async function changeStep(value: number) {
  if (saving.value || blocked.value || pending.value) return
  step.value = value
  await nextTick()
  body.value?.scrollTo({ top: 0 })
  stepHeading.value?.focus({ preventScroll: true })
}
function continueStep() { if (mayContinue.value && step.value < 3) void changeStep(step.value + 1) }
function selectDriver(value: string) {
  if (step.value === 1 && !loading.value && !saving.value && !blocked.value && !pending.value && options.value.some(o => o.shiftId === value)) shiftId.value = value
}
watch(shiftId, value => { if (value) emit('driverSelected', value) })
defineExpose({ selectDriver })
function submit() { if (props.removing || step.value === 3) void save(); else continueStep() }
function shortfall(item: AssignmentCargo) {
  const full = Math.max(0, item.requiredFull - item.availableFull), empty = Math.max(0, item.requiredEmpty - item.availableEmpty)
  if (item.productKind === 'standard') return full ? stockQuantities(full, 0, 'standard') : '—'
  return [full ? `${full} ${full === 1 ? 'cheio' : 'cheios'}` : '', empty ? `${empty} ${empty === 1 ? 'vazio' : 'vazios'}` : ''].filter(Boolean).join(' · ') || '—'
}
const operationId = crypto.randomUUID()
const pending = ref<Record<string, unknown> | null>(null)
const controller = new AbortController()
onScopeDispose(() => controller.abort())
async function load() {
  loading.value = true; error.value = ''; shiftId.value = ''; options.value = []; record.value = null; selectedQuantities.value = {}; dispatchId.value = ''; step.value = 1
  try {
    const [order, available] = await Promise.all([api<Order>(base, { signal: controller.signal }), props.removing ? Promise.resolve([]) : api<AssignmentOption[]>(base + '/assignment-options', { signal: controller.signal })])
    record.value = order; options.value = available
    if (props.removing) {
      const removable = order.dispatches?.filter(d => d.status === 'assigned') ?? []
      const target = removable.find(d => d.number === props.initialDispatchNumber)
      if (!removable.length || props.initialDispatchNumber !== undefined && !target) {
        blocked.value = true
        error.value = 'Esta viagem não está mais disponível para retirar a atribuição. Atualize o mapa para conferir a situação.'
      } else if (target) dispatchId.value = target.id
    }
    selectedQuantities.value = Object.fromEntries((order.unassignedItems ?? []).map(i => [i.orderItemId, i.quantity]))
    now.value = Date.now()
    shiftId.value = suggested.value?.shiftId ?? (options.value.length === 1 ? options.value[0]!.shiftId : '')
  } catch (e) { if (!controller.signal.aborted) error.value = errorMessage(e) }
  finally { loading.value = false }
}
async function save() {
  if (saving.value || loading.value || blocked.value || !record.value || (!props.removing && (step.value !== 3 || !selected.value || !validQuantities.value || !items.value.length))) return
  pending.value ??= { operationId, expectedVersion: record.value.version, ...(props.removing ? { reason: reason.value, dispatchId: dispatchId.value || null } : { shiftId: shiftId.value, items: items.value }) }
  saving.value = true; error.value = ''
  try { const result = await api<Order>(base + (props.removing ? '/unassign' : '/assign'), { method: 'POST', body: pending.value, signal: controller.signal }); emit('saved', result) }
  catch (e) { error.value = errorMessage(e); if (e instanceof ApiError && e.status < 500) blocked.value = true }
  finally { saving.value = false }
}
onMounted(async () => { await load(); if (props.inline) { await nextTick(); stepHeading.value?.focus({ preventScroll: true }) } })
</script>
<template>
  <component :is="inline ? OrderAssignmentPanel : AppDialog" :class="{ 'assignment-dialog': !inline }" :icon="removing ? UserMinus : Truck" :tone="removing ? 'danger' : undefined" :title="removing ? 'Retirar Atribuição' : 'Atribuir Pedido'" :description="orderNumber(order.number) + ' · ' + order.customerName" :busy="saving" @close="emit('close')">
    <form class="company-form" @submit.prevent="submit"><div ref="body" class="form dialog-body company-form-fields">
      <Notice :message="error" />
      <div v-if="loading" class="loading-state" role="status">Consultando entregadores e carga…</div>
      <template v-else-if="record && removing">
        <label>Viagem<select v-model="dispatchId" aria-label="Viagem para retirar atribuição" :disabled="saving || blocked || !!pending || initialDispatchNumber !== undefined"><option v-if="initialDispatchNumber === undefined" value="">Todas as viagens não iniciadas</option><option v-for="dispatch in record.dispatches?.filter(d => d.status === 'assigned')" :key="dispatch.id" :value="dispatch.id">Viagem {{ dispatch.number }} · {{ dispatch.assignment.driverName }} · {{ dispatch.assignment.vehiclePlate }}</option></select></label>
        <section class="dialog-section"><p>As quantidades das viagens selecionadas ficam disponíveis para redistribuição e a reserva é liberada. Se já houve início ou entrega parcial, o pedido continua Em Entrega; antes disso, sem outras viagens atribuídas, volta para Aguardando. Os produtos continuam fisicamente em posse do entregador.</p></section>
        <label>Motivo<textarea v-model="reason" v-uppercase required minlength="3" maxlength="500" rows="3" :disabled="saving || blocked || !!pending" /></label>
      </template>
      <template v-else-if="record && remaining.length">
        <ol class="assignment-steps" aria-label="Etapas da atribuição"><li v-for="(label, index) in steps" :key="label" :class="{ current: step === index + 1, complete: step > index + 1 }" :aria-current="step === index + 1 ? 'step' : undefined"><span><Check v-if="step > index + 1" :size="15" aria-hidden="true" /><template v-else>{{ index + 1 }}</template></span>{{ label }}</li></ol>
        <header class="assignment-step-heading"><h3 ref="stepHeading" tabindex="-1">{{ step === 1 ? 'Escolha o Entregador' : step === 2 ? 'Defina as Quantidades' : 'Confira a Atribuição' }}</h3><p>{{ step === 1 ? 'Carga completa primeiro; depois, a menor distância disponível. Sem carga completa, consideramos atendimento parcial.' : step === 2 ? 'Defina os produtos desta viagem. O restante pode ser atribuído ao mesmo entregador ou a outro entregador.' : 'Confira o entregador e os produtos antes de atribuir a viagem.' }}</p></header>
        <template v-if="step === 1">
          <fieldset v-if="deliveryOptions.length" class="assignment-driver-list" :disabled="saving || blocked || !!pending"><legend>Entregadores Disponíveis <span>{{ deliveryOptions.length }}</span></legend>
            <label v-for="option in deliveryOptions" :key="option.shiftId" class="assignment-candidate" :class="{ suggested: option.shiftId === suggested?.shiftId, selected: option.shiftId === shiftId }" :data-suggested="option.shiftId === suggested?.shiftId ? 'true' : undefined">
              <input v-model="shiftId" type="radio" name="assignment-driver" :value="option.shiftId" :aria-label="`Selecionar ${option.driverName} · ${option.vehiclePlate}`" />
              <span class="assignment-vehicle-icon" aria-hidden="true"><component :is="vehicleIcon(option.vehicleType)" :size="24" /></span>
              <span class="assignment-candidate-copy"><span class="assignment-candidate-heading"><strong>{{ option.driverName }}</strong><span v-if="option.shiftId === suggested?.shiftId" class="assignment-recommended"><Sparkles :size="13" aria-hidden="true" />Sugerido</span><span v-if="option.shiftId === shiftId" class="assignment-chosen"><Check :size="13" aria-hidden="true" />Selecionado</span></span><span class="assignment-candidate-vehicle">{{ option.vehicleName }} · {{ option.vehiclePlate }}</span>
                <span class="assignment-candidate-metrics"><span class="assignment-coverage" :class="option.coverage">{{ coverageLabel[option.coverage] }} · {{ option.coveredUnits }} de {{ option.requiredUnits }} un.</span><span><MapPin :size="14" aria-hidden="true" />{{ distanceLabel(option.distance) }}</span><span><Package :size="14" aria-hidden="true" />{{ option.activeTrips ?? 0 }} {{ option.activeTrips === 1 ? 'viagem em aberto' : 'viagens em aberto' }}</span></span>
                <small>{{ gpsLabel(option) }}<template v-if="option.location?.isMocked"> · Simulação</template></small>
              </span>
            </label>
          </fieldset>
          <p v-else class="form-hint" role="status">Nenhum entregador com turno aberto e acesso ativo nesta filial.</p>
          <p v-if="options.length" class="form-hint">Distância aproximada em linha reta, sem considerar o percurso pelas ruas. <template v-if="!record.destination">Marque o destino no mapa para comparar as distâncias.</template><template v-else-if="incompleteDistances">Há entregadores sem GPS recente; a comparação de distância está incompleta.</template> A carga livre desconta reservas de outras viagens.</p>
        </template>
        <template v-else-if="selected">
          <section class="assignment-selected-driver" aria-label="Entregador selecionado"><span class="assignment-vehicle-icon" aria-hidden="true"><component :is="vehicleIcon(selected.vehicleType)" :size="24" /></span><div><strong>{{ selected.driverName }}</strong><p>{{ selected.vehicleName }} · {{ selected.vehiclePlate }}</p><small>{{ distanceLabel(selected.distance) }} · {{ gpsLabel(selected) }}<template v-if="selected.location?.accuracy != null"> · precisão {{ Math.round(selected.location.accuracy) }} m</template><template v-if="selected.location?.isMocked"> · Simulação</template></small></div></section>
          <template v-if="step === 2">
            <section v-if="items.length" class="dialog-section assignment-cargo-section" aria-label="Carga em Posse">
              <header class="assignment-cargo-heading"><h3><Package :size="17" aria-hidden="true" /><span>Carga em Posse <span class="assignment-cargo-driver">· {{ selected.driverName }}</span></span></h3><p>A carga livre desconta as reservas de outras viagens.</p></header>
              <div class="table-scroll"><table aria-label="Disponibilidade da carga"><thead><tr><th>Produto</th><th>Necessário</th><th>Livre na Carga</th><th>Falta Carregar</th></tr></thead><tbody><tr v-for="item in selected.cargo" :key="item.productId"><td>{{ item.productName }}</td><td data-label="Necessário">{{ quantities(item.requiredFull, item.requiredEmpty, item.productKind) }}</td><td data-label="Livre na Carga">{{ quantities(item.availableFull, item.availableEmpty, item.productKind) }}</td><td data-label="Falta Carregar">{{ shortfall(item) }}</td></tr></tbody></table></div>
            </section>
            <section class="dialog-section assignment-cargo-section" aria-label="Carga a Entregar">
              <header class="assignment-cargo-heading"><h3><Truck :size="17" aria-hidden="true" />Carga a Entregar</h3></header>
              <div class="table-scroll"><table aria-label="Quantidades da viagem"><thead><tr><th>Produto</th><th>Modalidade</th><th>Falta Distribuir</th><th>Nesta Viagem</th></tr></thead><tbody><tr v-for="line in remaining" :key="line.orderItemId"><td>{{ line.productName }}</td><td data-label="Modalidade">{{ saleModes.find(m => m.value === line.mode)?.label }}</td><td data-label="Falta Distribuir">{{ line.quantity }}</td><td data-label="Nesta Viagem"><input v-model.number="selectedQuantities[line.orderItemId]" type="number" min="0" :max="line.quantity" step="1" required :aria-label="`Quantidade nesta viagem de ${line.productName} - ${saleModes.find(m => m.value === line.mode)?.label}`" :disabled="saving || blocked || !!pending" /></td></tr></tbody></table></div>
            </section>
            <section v-if="items.length && !selected.canFulfill" class="dialog-section order-cargo-pending" role="status"><h3>Carga Insuficiente</h3><p>Se mantiver estas quantidades, a viagem será atribuída com Pendência de Carga. Novos carregamentos atenderão primeiro as atribuições anteriores.</p><button v-if="selected.coveredUnits > 0 && validQuantities" type="button" class="button secondary" :disabled="saving || blocked || !!pending" @click="selectedQuantities = fitAvailableCargo(selected, remaining, selectedQuantities)">Usar Somente a Carga Disponível</button><p v-if="selected.coveredUnits > 0">Use somente a carga disponível para dividir a entrega e atribuir o restante em outra viagem.</p></section>
          </template>
          <template v-else>
            <section class="dialog-section assignment-review" aria-label="Resumo da viagem"><h3><ClipboardCheck :size="17" aria-hidden="true" />Produtos da Viagem</h3><ul><li v-for="line in selectedLines" :key="line.orderItemId"><strong>{{ selectedQuantities[line.orderItemId] }} × {{ line.productName }}</strong><span>{{ saleModes.find(m => m.value === line.mode)?.label }}</span></li></ul><p><strong>{{ selectedCount }} {{ selectedCount === 1 ? 'unidade nesta viagem' : 'unidades nesta viagem' }}</strong><span v-if="remainingCount > 0"> · {{ remainingCount }} {{ remainingCount === 1 ? 'unidade para atribuir depois' : 'unidades para atribuir depois' }}</span></p></section>
            <section v-if="!selected.canFulfill" class="dialog-section order-cargo-pending" role="status"><h3>Pendência de Carga</h3><p>A viagem ficará com pendência nas quantidades abaixo:</p><ul><li v-for="item in selected.cargo.filter(c => c.availableFull < c.requiredFull || c.availableEmpty < c.requiredEmpty)" :key="item.productId"><strong>{{ item.productName }}</strong>: {{ shortfall(item) }}</li></ul></section>
            <p class="form-hint">Ao confirmar, a carga disponível será reservada para esta viagem. A entrega e o recebimento serão registrados pelo entregador. A API confere novamente a situação do pedido e da carga.</p>
          </template>
        </template>
      </template>
      <p v-else-if="record" class="form-hint">Todos os itens já estão distribuídos. Para redistribuir, retire a atribuição da viagem correspondente e informe as novas quantidades.</p>
      <p v-if="blocked" class="form-hint">Feche esta janela, atualize os pedidos e confira a situação antes de continuar.</p>
      <p v-else-if="pending && !saving" class="form-hint">Tente novamente para confirmar o resultado da mesma operação, sem duplicar a atribuição.</p>
    </div><footer class="dialog-actions company-form-actions"><button type="button" class="button secondary" :disabled="saving" @click="emit('close')">Cancelar</button><button v-if="!removing && step === 1 && !pending && !blocked" type="button" class="button secondary" :disabled="saving || loading" @click="load"><RefreshCw :size="16" /> Atualizar</button><button v-if="!removing && step > 1 && !pending && !blocked" type="button" class="button secondary" :disabled="saving" @click="changeStep(step - 1)"><ChevronLeft :size="16" />Voltar</button><button v-if="!removing && step < 3" type="button" class="button primary" :disabled="!mayContinue" @click="continueStep">Continuar<ChevronRight :size="16" /></button><button v-else class="button" :class="removing ? 'danger' : 'primary'" :disabled="saving || loading || blocked || !record || (!removing && (!selected || !validQuantities || !items.length))">{{ saving ? 'Salvando…' : removing ? 'Retirar Atribuição' : selected && !selected.canFulfill ? 'Atribuir com Pendência' : 'Atribuir Pedido' }}</button></footer></form>
  </component>
</template>
