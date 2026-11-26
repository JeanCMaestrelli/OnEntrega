import { test, expect, type Page } from '@playwright/test'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'
import type { Product, Unit, Role, StockBalance, StockMovementPage } from '../src/types'

const password = 'Test-Only-Strong-Password-2026!'
const base = () => `/api/v1/tenants/${process.env.E2E_TENANT_A}`
async function login(page: Page, ip: string) {
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': ip }); await page.goto('/entrar')
  await page.getByLabel('Celular', { exact: true }).fill('41900000001'); await page.getByLabel('Senha', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Entrar na central' }).click(); await expect(page).not.toHaveURL(/\/entrar$/)
  await page.goto(`/empresa/${process.env.E2E_TENANT_A}`)
}

test('estoque separa filiais, mantém histórico e não duplica uma operação cuja resposta foi perdida', async ({ page, browser }) => {
  test.setTimeout(60000)
  await login(page, '10.80.0.1')
  const csrf = await (await page.request.get('/api/v1/auth/csrf')).json(); const headers = { 'X-CSRF-TOKEN': csrf.token }
  const created = await page.request.post(base() + '/products', { headers, data: { code: 'EST-AGUA', name: 'Água estoque web', exchangePrice: 12, fullContainerPrice: null, emptyContainerPrice: null } })
  expect(created.status()).toBe(201); const product: Product = await created.json()
  const units: Unit[] = await (await page.request.get(base() + '/units')).json(); const unit = units[0]!
  const extra: Unit = await (await page.request.post(base() + '/units', { headers, data: { name: 'Filial estoque web', address: 'Rua teste, 1' } })).json()
  await page.route(`**${base()}/inventory/balances?*`, route => route.abort())
  await page.getByRole('link', { name: 'Estoque', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Não conseguimos carregar o estoque' })).toBeVisible()
  await page.unroute(`**${base()}/inventory/balances?*`)
  await page.getByRole('button', { name: 'Tentar novamente', exact: true }).click()
  await page.getByRole('combobox', { name: 'Selecionar filial do estoque', exact: true }).selectOption(unit.id)
  await page.getByRole('searchbox', { name: 'Buscar produtos no estoque', exact: true }).fill('Água estoque web')
  const row = page.getByRole('row').filter({ hasText: 'ÁGUA ESTOQUE WEB' })
  await expect(row.getByRole('cell').nth(1)).toHaveText('0')
  await page.getByRole('button', { name: 'Movimentar estoque de ÁGUA ESTOQUE WEB', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('Cheios (unidades)', { exact: true }).fill('10'); await dialog.getByLabel('Vazios (unidades)', { exact: true }).fill('2')
  await dialog.getByLabel('Motivo', { exact: true }).fill('Recebimento inicial web')
  await page.route(`**${base()}/inventory/movements`, async route => {
    if (route.request().method() !== 'POST') { await route.continue(); return }
    await route.fetch(); await route.abort()
  })
  await dialog.getByRole('button', { name: 'Registrar movimentação', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText('Não foi possível conectar')
  await page.unroute(`**${base()}/inventory/movements`)
  await dialog.getByRole('button', { name: 'Registrar movimentação', exact: true }).click()
  await expect(dialog).not.toBeVisible(); await expect(row.getByRole('cell').nth(1)).toHaveText('10')
  const balanceUrl = `${base()}/inventory/balances/${product.id}?unitId=${unit.id}`
  expect(((await (await page.request.get(balanceUrl)).json()) as StockBalance).version).toBe(1)
  const log: StockMovementPage = await (await page.request.get(`${base()}/inventory/movements?unitId=${unit.id}&productId=${product.id}`)).json()
  expect(log.total).toBe(1)
  await page.getByRole('button', { name: 'Movimentar estoque de ÁGUA ESTOQUE WEB', exact: true }).click()
  await dialog.getByRole('combobox', { name: 'Operação', exact: true }).selectOption('exit')
  await dialog.getByLabel('Cheios (unidades)', { exact: true }).fill('11'); await dialog.getByLabel('Motivo', { exact: true }).fill('Saída maior que o saldo')
  await dialog.getByRole('button', { name: 'Registrar movimentação', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText('Saldo insuficiente')
  await dialog.getByRole('combobox', { name: 'Operação', exact: true }).selectOption('count')
  await expect(dialog.getByRole('alert')).toHaveCount(0)
  await expect(dialog.getByLabel('Cheios (unidades)', { exact: true })).toHaveValue('10')
  await dialog.getByLabel('Cheios (unidades)', { exact: true }).fill('7'); await dialog.getByLabel('Vazios (unidades)', { exact: true }).fill('5')
  await dialog.getByLabel('Motivo', { exact: true }).fill('Conferência física web')
  await mkdir(resolve('../../work/qa'), { recursive: true })
  await page.screenshot({ path: resolve('../../work/qa/estoque-contagem-desktop.png'), fullPage: true, animations: 'disabled' })
  await page.setViewportSize({ width: 390, height: 844 }); await dialog.getByLabel('Motivo', { exact: true }).scrollIntoViewIfNeeded()
  await expect(dialog.getByRole('button', { name: 'Registrar movimentação', exact: true })).toBeInViewport()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
  await page.screenshot({ path: resolve('../../work/qa/estoque-contagem-mobile.png'), fullPage: true, animations: 'disabled' })
  await dialog.getByRole('button', { name: 'Registrar movimentação', exact: true }).click(); await expect(dialog).not.toBeVisible()
  await page.setViewportSize({ width: 1440, height: 1000 }); await expect(row.getByRole('cell').nth(1)).toHaveText('7')
  await page.getByRole('button', { name: 'Movimentar estoque de ÁGUA ESTOQUE WEB', exact: true }).click()
  await dialog.getByLabel('Cheios (unidades)', { exact: true }).fill('2'); await dialog.getByLabel('Motivo', { exact: true }).fill('Entrada final web')
  expect((await page.request.post(base() + '/inventory/movements', { headers, data: { operationId: crypto.randomUUID(), unitId: unit.id, productId: product.id, kind: 'entry', fullQuantity: 1, emptyQuantity: 0, reason: 'Outra entrada web', expectedVersion: 2 } })).status()).toBe(201)
  await dialog.getByRole('button', { name: 'Registrar movimentação', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText('estoque foi movimentado por outra pessoa')
  await dialog.getByRole('button', { name: 'Carregar saldo atual', exact: true }).click()
  await expect(dialog.getByText('8 cheios · 5 vazios', { exact: true })).toBeVisible()
  await dialog.getByLabel('Cheios (unidades)', { exact: true }).fill('2')
  await dialog.getByRole('button', { name: 'Registrar movimentação', exact: true }).click(); await expect(dialog).not.toBeVisible()
  await expect(row.getByRole('cell').nth(1)).toHaveText('10'); await expect(row.getByRole('cell').nth(2)).toHaveText('5')
  await page.getByRole('button', { name: 'Histórico de ÁGUA ESTOQUE WEB', exact: true }).click()
  await expect(page.getByText('4 registros · Página 1 de 1', { exact: true })).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: 'CONFERÊNCIA FÍSICA WEB' })).toContainText('-3')
  await page.screenshot({ path: resolve('../../work/qa/estoque-historico-desktop.png'), fullPage: true, animations: 'disabled' })
  await page.getByRole('combobox', { name: 'Selecionar filial do estoque', exact: true }).selectOption(extra.id)
  await expect(page.getByRole('heading', { name: 'Nenhuma movimentação registrada' })).toBeVisible()
  await page.getByRole('button', { name: 'Saldos', exact: true }).click()
  await page.getByRole('searchbox', { name: 'Buscar produtos no estoque', exact: true }).fill('Água estoque web')
  await expect(row.getByRole('cell').nth(1)).toHaveText('0')
  await page.getByRole('button', { name: 'Movimentar estoque de ÁGUA ESTOQUE WEB', exact: true }).click()
  await dialog.getByLabel('Cheios (unidades)', { exact: true }).fill('4'); await dialog.getByLabel('Motivo', { exact: true }).fill('Entrada na outra filial')
  await dialog.getByRole('button', { name: 'Registrar movimentação', exact: true }).click(); await expect(dialog).not.toBeVisible()
  expect(((await (await page.request.get(balanceUrl)).json()) as StockBalance).fullQuantity).toBe(10)
  const roles: Role[] = await (await page.request.get(base() + '/roles')).json()
  expect((await page.request.post(base() + '/members/register', { headers, data: { name: 'Atendente estoque web', phoneNumber: '41955558888', password, roleId: roles.find(r => r.name === 'Atendente')!.id, allUnits: false, unitIds: [extra.id] } })).status()).toBe(201)
  const context = await browser.newContext({ baseURL: process.env.E2E_BASE_URL ?? 'https://localhost:7243', ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.80.0.2' } })
  try {
    const reader = await context.newPage(); await reader.goto('/entrar')
    await reader.getByLabel('Celular', { exact: true }).fill('41955558888'); await reader.getByLabel('Senha', { exact: true }).fill(password)
    await reader.getByRole('button', { name: 'Entrar na central' }).click(); await reader.getByRole('link', { name: 'Estoque', exact: true }).click()
    await reader.getByRole('searchbox', { name: 'Buscar produtos no estoque', exact: true }).fill('Água estoque web')
    await expect(reader.getByRole('row').filter({ hasText: 'ÁGUA ESTOQUE WEB' }).getByRole('cell').nth(1)).toHaveText('4')
    await expect(reader.getByRole('button', { name: /Movimentar estoque de/ })).toHaveCount(0)
    expect((await reader.request.get(balanceUrl)).status()).toBe(404)
  } finally { await context.close() }
})

test('estoque pagina produtos e histórico no servidor', async ({ page }) => {
  await login(page, '10.80.0.3')
  const csrf = await (await page.request.get('/api/v1/auth/csrf')).json(); const headers = { 'X-CSRF-TOKEN': csrf.token }
  const units: Unit[] = await (await page.request.get(base() + '/units')).json(); const unit = units[0]!
  let first: Product | null = null
  for (let i = 0; i < 21; i++) {
    const response = await page.request.post(base() + '/products', { headers, data: { code: `PAG-EST-${i}`, name: `Paginado estoque web ${String(i).padStart(2, '0')}`, exchangePrice: 10 } })
    expect(response.status()).toBe(201); if (i === 0) first = await response.json()
  }
  for (let i = 0; i < 21; i++) expect((await page.request.post(base() + '/inventory/movements', { headers, data: { operationId: crypto.randomUUID(), unitId: unit.id, productId: first!.id, kind: 'entry', fullQuantity: 1, emptyQuantity: 0, reason: `Paginado ${i}`, expectedVersion: i } })).status()).toBe(201)
  await page.getByRole('link', { name: 'Estoque', exact: true }).click()
  await page.getByRole('combobox', { name: 'Selecionar filial do estoque', exact: true }).selectOption(unit.id)
  await page.getByRole('searchbox', { name: 'Buscar produtos no estoque', exact: true }).fill('paginado estoque web')
  await expect(page.getByText('21 produtos · Página 1 de 2', { exact: true })).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: 'PAGINADO ESTOQUE WEB' })).toHaveCount(20)
  await page.getByRole('button', { name: 'Próxima página do estoque', exact: true }).click()
  await expect(page.getByRole('row').filter({ hasText: 'PAGINADO ESTOQUE WEB' })).toHaveCount(1)
  await page.getByRole('searchbox', { name: 'Buscar produtos no estoque', exact: true }).fill('paginado estoque web 00')
  await page.getByRole('button', { name: 'Histórico de PAGINADO ESTOQUE WEB 00', exact: true }).click()
  await expect(page.getByText('21 registros · Página 1 de 2', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Próxima página do estoque', exact: true }).click()
  await expect(page.getByRole('row').filter({ hasText: 'PAGINADO ESTOQUE WEB 00' })).toHaveCount(1)
})
