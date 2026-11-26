export function parseMoney(value: string): number | null {
  const text = value.trim()
  const grouped = /^-?[0-9]{1,3}(\.[0-9]{3})+(,[0-9]{1,2})?$/.test(text)
  if (!grouped && !/^-?[0-9]{1,10}([,.][0-9]{1,2})?$/.test(text)) return null
  const price = Number((grouped ? text.replaceAll('.', '') : text).replace(',', '.'))
  return Number.isFinite(price) && Math.abs(price) <= 9999999999.99 ? price : null
}
export function parsePrice(value: string): number | null {
  const price = parseMoney(value)
  return price !== null && price >= 0.01 ? price : null
}
export function priceInput(value: number): string {
  return new Intl.NumberFormat('pt-BR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value)
}
export function formatPrice(value: number): string { return new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' }).format(value) }
