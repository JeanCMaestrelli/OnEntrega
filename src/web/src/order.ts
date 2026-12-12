import type { Product, SaleMode, OrderCargoPending } from './types'
export const saleModes: { value: SaleMode; label: string; field: 'exchangePrice' | 'fullContainerPrice' | 'emptyContainerPrice' | 'unitPrice' }[] = [
  { value: 'exchange', label: 'Carga', field: 'exchangePrice' },
  { value: 'full_container', label: 'Recipiente + Carga', field: 'fullContainerPrice' },
  { value: 'empty_container', label: 'Somente Recipiente', field: 'emptyContainerPrice' },
  { value: 'unit', label: 'Venda por Unidade', field: 'unitPrice' },
]
export const orderStatuses = { pending: 'Aguardando', assigned: 'Atribuído', in_delivery: 'Em Entrega', delivered: 'Entregue', cancelled: 'Cancelado' }
export const orderSources = { phone: 'Ligação', whatsapp: 'WhatsApp', other: 'Outro' }
export const paymentTimings = { on_delivery: 'Na entrega', later: 'Pagamento posterior' }
export const paymentMethods = { cash: 'Dinheiro', card: 'Cartão', pix: 'Pix', unspecified: 'A combinar' }
export const orderNumber = (value: number) => '#' + String(value).padStart(6, '0')
export const orderDate = (value: string) => new Intl.DateTimeFormat('pt-BR', { dateStyle: 'short', timeStyle: 'short' }).format(new Date(value))
export function salePrice(product: Product | undefined, mode: SaleMode): number | null { return product?.[saleModes.find(m => m.value === mode)!.field] ?? null }
export function pendingCargoText(item: OrderCargoPending): string {
  if (item.productKind === 'standard') return `${item.missingFull} ${item.missingFull === 1 ? 'unidade' : 'unidades'}`
  return [item.missingFull ? `${item.missingFull} ${item.missingFull === 1 ? 'cheio' : 'cheios'}` : '', item.missingEmpty ? `${item.missingEmpty} ${item.missingEmpty === 1 ? 'vazio' : 'vazios'}` : ''].filter(Boolean).join(' · ')
}
