import { test, expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'

test('turnos: central confere encerramento, preserva modal e funciona em tela pequena', async ({ page, playwright }) => {
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': '10.88.0.1' })
  await page.goto('/entrar')
  await page.getByLabel('Celular', { exact: true }).fill('41900000001')
  await page.getByLabel('Senha', { exact: true }).fill('Test-Only-Strong-Password-2026!')
  await page.getByRole('button', { name: 'Entrar na central' }).click()
  await expect(page).not.toHaveURL(/\/entrar$/)
  // Give this scenario its own company, without changing the fleet used by other scenarios.
  const owner = await (await page.request.get('/api/v1/me')).json()
  const platform = await playwright.request.newContext({ baseURL: process.env.E2E_BASE_URL ?? 'https://localhost:7243',
    ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.88.0.2' } })
  let company: string
  try {
    const token = await (await platform.get('/api/v1/auth/csrf')).json()
    const adminHeaders = { 'X-CSRF-TOKEN': token.token }
    expect((await platform.post('/api/v1/auth/login?useCookies=true', { headers: adminHeaders,
      data: { email: 'platform@test.invalid', password: 'Test-Only-Strong-Password-2026!' } })).status()).toBe(200)
    adminHeaders['X-CSRF-TOKEN'] = (await (await platform.get('/api/v1/auth/csrf')).json()).token
    const result = await platform.post('/api/v1/platform/tenants', { headers: adminHeaders,
      data: { name: 'Empresa jornada web', legalName: 'Empresa jornada web Ltda', ownerUserId: owner.id,
        unitName: 'Base jornada web', unitAddress: 'Rua dos turnos, 1' } })
    expect(result.status()).toBe(201)
    company = (await result.json()).id
  } finally { await platform.dispose() }
  const base = `/api/v1/tenants/${company}`
  const csrf = await (await page.request.get('/api/v1/auth/csrf')).json()
  const headers = { 'X-CSRF-TOKEN': csrf.token }
  const unit = await (await page.request.post(base + '/units', { headers, data: { name: 'Filial jornada web', address: 'Rua dos turnos, 26' } })).json()
  const vehicle = await (await page.request.post(base + '/vehicles', { headers, data: { name: 'Moto jornada web', plate: 'JOR9E99', type: 'motorcycle', unitId: unit.id } })).json()
  const opening = await page.request.post(base + '/shifts', { headers, data: { operationId: randomUUID(), unitId: unit.id, vehicleId: vehicle.id } })
  expect(opening.status()).toBe(200)
  const shift = await opening.json()
  expect((await page.request.post(base + `/shifts/${shift.id}/close-requests`, { headers, data: { expectedVersion: shift.version } })).status()).toBe(200)
  await page.goto(`/empresa/${company}/turnos`)
  await expect(page.getByRole('heading', { name: 'Turnos Operacionais', exact: true })).toBeVisible()
  await page.getByRole('combobox', { name: 'Filial', exact: true }).selectOption(unit.id)
  await expect(page.getByRole('row').filter({ hasText: 'MOTO JORNADA WEB' })).toContainText('Aguardando Conferência')
  await page.getByRole('button', { name: 'Conferir e Encerrar', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('button', { name: 'Encerrar Turno', exact: true })).toBeDisabled()
  await dialog.getByLabel('Observação da Conferência').fill('Conferido na base')
  await page.keyboard.press('Escape')
  await expect(dialog).toBeVisible()
  await page.mouse.click(2, 2)
  await expect(dialog.getByLabel('Observação da Conferência')).toHaveValue('CONFERIDO NA BASE')
  await mkdir(resolve('../../work/qa'), { recursive: true })
  await page.screenshot({ path: resolve('../../work/qa/turno-conferencia-desktop.png'), fullPage: true, animations: 'disabled' })
  await page.setViewportSize({ width: 390, height: 844 })
  await dialog.getByRole('checkbox').check()
  await expect(dialog.getByRole('button', { name: 'Encerrar Turno', exact: true })).toBeInViewport()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.screenshot({ path: resolve('../../work/qa/turno-conferencia-mobile.png'), fullPage: true, animations: 'disabled' })
  await dialog.getByRole('button', { name: 'Encerrar Turno', exact: true }).click()
  await expect(dialog).not.toBeVisible()
  await page.getByRole('combobox', { name: 'Situação', exact: true }).selectOption('closed')
  await expect(page.getByRole('row').filter({ hasText: 'MOTO JORNADA WEB' })).toContainText('Encerrado')
  await expect(page.getByRole('row').filter({ hasText: 'MOTO JORNADA WEB' })).toContainText('CONFERIDO NA BASE')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.screenshot({ path: resolve('../../work/qa/turnos-central-mobile.png'), fullPage: true, animations: 'disabled' })
  expect((await page.request.post(base + '/shifts', { headers, data: { operationId: randomUUID(), unitId: unit.id, vehicleId: vehicle.id } })).status()).toBe(200)
  await page.getByRole('combobox', { name: 'Situação', exact: true }).selectOption('active')
  await page.getByRole('button', { name: 'Atualizar', exact: true }).click()
  await page.getByRole('button', { name: 'Solicitar Fechamento', exact: true }).click()
  await expect(dialog.getByRole('heading', { name: 'Solicitar Fechamento do Turno' })).toBeVisible()
  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: 'Solicitar Fechamento', exact: true }).click()
  await expect(dialog).not.toBeVisible()
  await page.getByRole('button', { name: 'Conferir e Encerrar', exact: true }).click()
  await dialog.getByRole('checkbox').check()
  await dialog.getByRole('button', { name: 'Encerrar Turno', exact: true }).click()
  await expect(dialog).not.toBeVisible()
})
