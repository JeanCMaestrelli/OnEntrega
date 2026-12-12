export type FinancePreset = 'day' | 'week' | 'month' | 'year' | 'custom'
export type FinanceView = 'sales' | 'receipts' | 'receivables'
export interface FinanceDay { date: string; sales: number; received: number }

export function businessToday(now = new Date()): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Sao_Paulo', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(now)
  return ['year', 'month', 'day'].map(type => parts.find(p => p.type === type)!.value).join('-')
}
export function financeRange(preset: Exclude<FinancePreset, 'custom'>, today: string) {
  let from = today
  if (preset === 'week') {
    const date = new Date(today + 'T12:00:00Z')
    date.setUTCDate(date.getUTCDate() - (date.getUTCDay() + 6) % 7)
    from = date.toISOString().slice(0, 10)
  } else if (preset === 'month') from = today.slice(0, 7) + '-01'
  else if (preset === 'year') from = today.slice(0, 4) + '-01-01'
  return { from, to: today }
}
export function validFinanceRange(from: string, to: string, today: string): boolean {
  const valid = (date: string) => /^\d{4}-\d{2}-\d{2}$/.test(date) && Number.isFinite(Date.parse(date)) && new Date(date).toISOString().slice(0, 10) === date
  return valid(from) && valid(to) && from >= '2000-01-01' && to >= from && to <= today && (Date.parse(to) - Date.parse(from)) / 86400000 <= 365
}
export function financeBuckets(days: FinanceDay[]): FinanceDay[] {
  if (days.length <= 31) return days
  const months = new Map<string, FinanceDay>()
  for (const day of days) {
    const key = day.date.slice(0, 7) + '-01'
    const month = months.get(key) ?? { date: key, sales: 0, received: 0 }
    month.sales += day.sales; month.received += day.received
    months.set(key, month)
  }
  return [...months.values()]
}
