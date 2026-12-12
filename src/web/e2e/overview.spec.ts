import { test, expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'

test('visão geral mostra operação real por filial, respeita permissões e abre atalhos filtrados', async ({ page, playwright }) => {
  test.setTimeout(90_000)
  const password = 'Test-Only-Strong-Password-2026!'
  const origin = process.env.E2E_BASE_URL ?? 'https://localhost:7243'
  const platform = await playwright.request.newContext({ baseURL: origin, ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.94.0.1' } })
  let tenant: string
  try {
    const headers = { 'X-CSRF-TOKEN': (await (await platform.get('/api/v1/auth/csrf')).json()).token }
    expect((await platform.post('/api/v1/auth/login?useCookies=true', { headers, data: { email: 'platform@test.invalid', password } })).ok()).toBe(true)
    headers['X-CSRF-TOKEN'] = (await (await platform.get('/api/v1/auth/csrf')).json()).token
    const user = await platform.post('/api/v1/platform/users', { headers, data: { name: 'RESPONSAVEL PAINEL', phoneNumber: '41998880401', password } })
    expect(user.ok()).toBe(true)
    const company = await platform.post('/api/v1/platform/tenants', { headers, data: { name: 'EMPRESA PAINEL', legalName: 'EMPRESA PAINEL LTDA', ownerUserId: (await user.json()).id, unitName: 'BASE CENTRAL', unitAddress: 'RUA TESTE, 10' } })
    expect(company.ok()).toBe(true); tenant = (await company.json()).id
  } finally { await platform.dispose() }
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': '10.94.0.2' })
  await page.goto('/entrar')
  await page.getByLabel('Celular', { exact: true }).fill('41998880401')
  await page.getByLabel('Senha', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Entrar na central' }).click()
  await expect(page.getByRole('heading', { name: 'Visão Geral', exact: true })).toBeVisible()
  const root = `/api/v1/tenants/${tenant}`
  const headers = { 'X-CSRF-TOKEN': (await (await page.request.get('/api/v1/auth/csrf')).json()).token }
  const post = async (path: string, data: unknown) => { const result = await page.request.post(root + path, { headers, data }); expect(result.ok(), await result.text()).toBe(true); return result.json() }
  const initial = (await (await page.request.get(root + '/units')).json())[0]
  const unit = await post('/units', { name: 'FILIAL NORTE', address: 'RUA NORTE, 20' })
  const product = await post('/products', { code: 'AGUA20', name: 'AGUA 20L', exchangePrice: 12 })
  const customer = await post('/customers', { name: 'CLIENTE PAINEL', phoneNumber: '41998880403', addresses: [{ label: 'CASA', isPrimary: true, addressDetails: { postalCode: '80000000', street: 'RUA TESTE', number: '10', neighborhood: 'CENTRO', city: 'CURITIBA', state: 'PR' } }] })
  const createOrder = (unitId: string) => post('/orders', { operationId: randomUUID(), details: { unitId, customerId: customer.id, customerAddressId: customer.addresses[0].id, source: 'whatsapp', paymentTiming: 'on_delivery', paymentMethod: 'pix', items: [{ productId: product.id, mode: 'exchange', quantity: 1, deferredContainerQuantity: 0, expectedProductVersion: product.version }] } })
  await createOrder(initial.id); await createOrder(unit.id); await createOrder(unit.id)
  const assigned = await createOrder(unit.id)
  const vehicle = await post('/vehicles', { name: 'MOTO PAINEL', plate: 'OVR2A23', type: 'motorcycle', unitId: unit.id })
  const shift = await post('/shifts', { operationId: randomUUID(), unitId: unit.id, vehicleId: vehicle.id })
  await post(`/orders/${assigned.id}/assign`, { operationId: randomUUID(), expectedVersion: assigned.version, shiftId: shift.id })
  const driverRole = (await (await page.request.get(root + '/roles')).json()).find((role: { name: string }) => role.name === 'Entregador')
  await post('/members/register', { name: 'ENTREGADOR PAINEL', phoneNumber: '41998880402', password, roleId: driverRole.id, allUnits: false, unitIds: [unit.id] })
  const errors: string[] = []
  page.on('pageerror', error => errors.push(error.message))
  const dashboard = `/empresa/${tenant}`
  await page.goto(dashboard)
  const branch = page.getByRole('combobox', { name: 'Filial da visão geral', exact: true })
  await expect(page.getByRole('link', { name: 'Aguardando: 1 pedidos. Ver pedidos', exact: true })).toBeVisible()
  await expect(branch).toBeEnabled(); await branch.selectOption(unit.id)
  await expect(page.getByRole('link', { name: 'Aguardando: 2 pedidos. Ver pedidos', exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Atribuídos: 1 pedidos. Ver pedidos', exact: true })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Entregadores e Turnos', exact: true })).toContainText('1 entregador com turno aberto')
  await expect(page.getByText('Pessoas com Acesso', { exact: true })).toHaveCount(0)
  await expect(page.getByText('Seu Acesso', { exact: true })).toBeVisible()
  await mkdir(resolve('../../work/qa'), { recursive: true })
  await page.setViewportSize({ width: 1440, height: 1100 })
  await page.screenshot({ path: resolve('../../work/qa/visao-geral-operacao-desktop.png'), fullPage: true, animations: 'disabled' })
  await page.setViewportSize({ width: 390, height: 844 })
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.screenshot({ path: resolve('../../work/qa/visao-geral-operacao-mobile.png'), fullPage: true, animations: 'disabled' })
  await page.getByRole('link', { name: 'Atribuídos: 1 pedidos. Ver pedidos', exact: true }).click()
  await expect(page.getByRole('combobox', { name: 'Filial dos pedidos' })).toHaveValue(unit.id)
  await expect(page.getByRole('combobox', { name: 'Filtrar pedidos por situação' })).toHaveValue('assigned')
  await expect(page.getByRole('row').filter({ hasText: '#000004' })).toContainText('CLIENTE PAINEL')
  async function showNorth() {
    await page.goto(dashboard); await expect(branch).toBeEnabled(); await branch.selectOption(unit.id)
    await expect(page.getByRole('link', { name: 'Aguardando: 2 pedidos. Ver pedidos', exact: true })).toBeVisible()
  }
  await showNorth()
  await page.getByRole('button', { name: 'Consultar pedido #000002 de CLIENTE PAINEL', exact: true }).click()
  await expect(page.getByRole('dialog')).toContainText('Pedido #000002')
  await page.getByRole('dialog').getByRole('button', { name: 'Cancelar', exact: true }).click()
  await page.getByRole('link', { name: 'Novo Pedido', exact: true }).click()
  await expect(page.getByRole('dialog').getByRole('heading', { name: 'Novo Pedido', exact: true })).toBeVisible()
  await expect(page.getByRole('combobox', { name: 'Filial dos pedidos' })).toHaveValue(unit.id)
  await page.getByRole('dialog').getByRole('button', { name: 'Cancelar', exact: true }).click()
  await showNorth()
  await page.getByRole('link', { name: /Pagamentos Pendentes/ }).click()
  await expect(page.getByRole('combobox', { name: 'Filtrar pedidos por situação' })).toHaveValue('all')
  await expect(page.getByRole('combobox', { name: 'Filtrar pedidos por pendência' })).toHaveValue('payment')
  await expect(page.getByRole('combobox', { name: 'Filial dos pedidos' })).toHaveValue(unit.id)
  await showNorth()
  await page.getByRole('link', { name: 'Consultar Estoque', exact: true }).click()
  await expect(page.getByRole('combobox', { name: 'Selecionar filial do estoque', exact: true })).toHaveValue(unit.id)
  await showNorth()
  await page.getByRole('link', { name: 'Turnos Abertos 1', exact: true }).click()
  await expect(page.getByRole('combobox', { name: 'Filial', exact: true })).toHaveValue(unit.id)
  await expect(page.getByRole('combobox', { name: 'Situação', exact: true })).toHaveValue('open')
  await expect(page.getByRole('row').filter({ hasText: 'MOTO PAINEL' })).toBeVisible()
  await page.route(`**${root}/overview`, route => route.fulfill({ status: 503, contentType: 'application/json', body: '{}' }), { times: 1 })
  await page.goto(dashboard)
  await expect(page.getByRole('heading', { name: 'Não foi possível carregar a operação' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Situação dos Pedidos' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Atualizar', exact: true }).click()
  await expect(page.getByRole('region', { name: 'Situação dos Pedidos' })).toBeVisible()
  await page.getByRole('button', { name: 'Abrir menu', exact: true }).click()
  await page.getByRole('button', { name: 'Sair da Conta', exact: true }).click()
  await page.getByLabel('Celular', { exact: true }).fill('41998880402')
  await page.getByLabel('Senha', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Entrar na central' }).click()
  await expect(page.getByText('Seu acesso está pronto', { exact: true })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Situação dos Pedidos' })).toHaveCount(0)
  await expect(page.getByRole('region', { name: 'Entregadores e Turnos' })).toHaveCount(0)
  await expect(page.getByRole('region', { name: 'Pendências para Acompanhar' })).toHaveCount(0)
  expect(errors).toEqual([])
})
