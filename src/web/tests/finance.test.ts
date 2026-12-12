import { test } from 'node:test'
import assert from 'node:assert/strict'
import { businessToday, financeRange, financeBuckets, validFinanceRange } from '../src/finance.ts'

test('finance periods use the Brazil date and weeks starting on Monday across years', () => {
  assert.equal(businessToday(new Date('2026-01-01T02:59:59Z')), '2025-12-31')
  assert.equal(businessToday(new Date('2026-01-01T03:00:00Z')), '2026-01-01')
  assert.deepEqual(financeRange('week', '2026-01-01'), { from: '2025-12-29', to: '2026-01-01' })
  assert.deepEqual(financeRange('week', '2026-12-13'), { from: '2026-12-07', to: '2026-12-13' })
  assert.deepEqual(financeRange('month', '2026-12-11'), { from: '2026-12-01', to: '2026-12-11' })
  assert.deepEqual(financeRange('year', '2024-12-31'), { from: '2024-01-01', to: '2024-12-31' })
})
test('custom finance periods reject invalid dates, reversed, future and oversized ranges', () => {
  assert.equal(validFinanceRange('2024-01-01', '2024-12-31', '2026-12-11'), true)
  for (const [from, to] of [['2026-02-30', '2026-03-01'], ['', '2026-12-01'], ['2026-12-11', '2026-12-10'], ['2026-12-01', '2026-12-12'], ['2025-12-10', '2026-12-11']])
    assert.equal(validFinanceRange(from!, to!, '2026-12-11'), false)
})
test('long finance charts preserve partial-month totals without mixing different years', () => {
  const days = Array.from({ length: 33 }, (_, i) => ({ date: new Date(Date.UTC(2025, 11, 20 + i)).toISOString().slice(0, 10), sales: i, received: i * 2 }))
  assert.deepEqual(financeBuckets(days), [{ date: '2025-12-01', sales: 66, received: 132 }, { date: '2026-01-01', sales: 462, received: 924 }])
})
