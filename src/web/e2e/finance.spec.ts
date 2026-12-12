import { test, expect, type Page } from '@playwright/test'
import type { FinanceReport, Role, Unit } from '../src/types'

const tenant = process.env.E2E_TENANT_A!
const root = `/api/v1/tenants/${tenant}`
const password = 'Test-Only-Strong-Password-2026!'
let address = 0
async function login(page: Page, phone = '41900000001') {
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': `10.93.0.${++address}` })
  await page.goto('/entrar')
  await page.getByLabel('Celular', { exact: true }).fill(phone)
  await page.getByLabel('Senha', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Entrar na central', exact: true }).click()
  await expect(page).not.toHaveURL(/\/entrar$/)
  await page.goto(`/empresa/${tenant}`)
}

test('financeiro aplica período e filial, exibe saldo histórico e adapta os filtros ao celular', async ({ page }) => {
  await login(page)
  await page.getByRole('link', { name: 'Financeiro', exact: true }).click()
  await expect(page.getByRole('region', { name: 'Resumo financeiro' })).toBeVisible()
  const units: Unit[] = await (await page.request.get(root + '/units')).json()
  const unit = units.find(u => u.isActive)!
  await page.getByRole('combobox', { name: 'Filial do financeiro', exact: true }).selectOption(unit.id)
  await page.getByLabel('Data Inicial', { exact: true }).fill('2020-12-01')
  await page.getByLabel('Data Final', { exact: true }).fill('2020-12-31')
  const reply = page.waitForResponse(r => r.url().includes('/finance?') && new URL(r.url()).searchParams.get('from') === '2020-12-01')
  await page.getByRole('button', { name: 'Aplicar', exact: true }).click()
  const response = await reply
  expect(response.ok()).toBe(true)
  const report: FinanceReport = await response.json()
  expect(new URL(response.url()).searchParams.get('unitId')).toBe(unit.id)
  expect(report.from).toBe('2020-12-01'); expect(report.to).toBe('2020-12-31')
  expect(report.summary.sales).toBe(0); expect(report.summary.received).toBe(0); expect(report.summary.receivable).toBe(0)
  await expect(page.getByRole('button', { name: 'Personalizado', exact: true })).toHaveAttribute('aria-pressed', 'true')
  await expect(page.getByText('Nenhuma movimentação no período', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'A Receber', exact: true }).click()
  await expect(page.getByText('Nenhum valor pendente até esta data', { exact: true })).toBeVisible()
  const current = page.waitForResponse(r => r.url().includes('/finance?') && new URL(r.url()).searchParams.get('from') !== '2020-12-01')
  await page.getByRole('button', { name: 'Hoje', exact: true }).click()
  const today: FinanceReport = await (await current).json()
  expect(today.from).toBe(today.to); expect(today.days).toHaveLength(1)
  await expect(page.getByRole('region', { name: 'Resumo financeiro' })).toBeVisible()
  await page.setViewportSize({ width: 390, height: 844 })
  await expect(page.getByRole('combobox', { name: 'Filial do financeiro', exact: true })).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true)
  await expect(page.getByRole('button', { name: 'Aplicar', exact: true })).toBeVisible()
})

test('entregador não recebe acesso à tela nem aos dados financeiros', async ({ page }) => {
  await login(page)
  const roles: Role[] = await (await page.request.get(root + '/roles')).json()
  const units: Unit[] = await (await page.request.get(root + '/units')).json()
  const token = (await (await page.request.get('/api/v1/auth/csrf')).json()).token
  const created = await page.request.post(root + '/members/register', { headers: { 'X-CSRF-TOKEN': token }, data: {
    name: 'ENTREGADOR FINANCEIRO RESTRITO', phoneNumber: '41997813451', password,
    roleId: roles.find(r => r.name === 'Entregador')!.id, allUnits: false, unitIds: [units.find(u => u.isActive)!.id],
  } })
  expect(created.status()).toBe(201)
  await page.getByRole('button', { name: 'Sair da Conta', exact: true }).click()
  await expect(page).toHaveURL('/entrar')
  await login(page, '41997813451')
  await expect(page.getByRole('link', { name: 'Financeiro', exact: true })).toHaveCount(0)
  await page.goto(`/empresa/${tenant}/financeiro`)
  await expect(page).toHaveURL(`/empresa/${tenant}`)
  expect((await page.request.get(root + '/finance?from=2020-12-01&to=2020-12-31')).status()).toBe(403)
})
