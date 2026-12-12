import { test, expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'

test('entrega parcial mantém saldo, recebe reposição da caminhonete e conclui sem duplicar transferência', async ({ page, playwright }) => {
  test.setTimeout(90_000)
  const origin = process.env.E2E_BASE_URL ?? 'https://localhost:7243'
  const password = 'Test-Only-Strong-Password-2026!'
  const phone = '41998880191', driverPhone = '41998880192'
  const platform = await playwright.request.newContext({ baseURL: origin, ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.91.0.1' } })
  let company: string
  try {
    const h = { 'X-CSRF-TOKEN': (await (await platform.get('/api/v1/auth/csrf')).json()).token }
    expect((await platform.post('/api/v1/auth/login?useCookies=true', { headers: h, data: { email: 'platform@test.invalid', password } })).ok()).toBe(true)
    h['X-CSRF-TOKEN'] = (await (await platform.get('/api/v1/auth/csrf')).json()).token
    const owner = await (await platform.post('/api/v1/platform/users', { headers: h, data: { name: 'DONO PARCIAIS', phoneNumber: phone, password } })).json()
    const created = await platform.post('/api/v1/platform/tenants', { headers: h, data: { name: 'ENTREGAS PARCIAIS WEB', legalName: 'ENTREGAS PARCIAIS WEB LTDA', ownerUserId: owner.id, unitName: 'BASE PARCIAL', unitAddress: 'RUA TESTE, 10' } })
    expect(created.status(), await created.text()).toBe(201); company = (await created.json()).id
  } finally { await platform.dispose() }
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': '10.91.0.2' })
  await page.goto('/entrar')
  await page.getByLabel('Celular', { exact: true }).fill(phone)
  await page.getByLabel('Senha', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Entrar na central' }).click()
  await expect(page).not.toHaveURL(/\/entrar$/)
  const base = `/api/v1/tenants/${company}`
  const headers = { 'X-CSRF-TOKEN': (await (await page.request.get('/api/v1/auth/csrf')).json()).token }
  const post = async (path: string, data: unknown) => {
    const reply = await page.request.post(base + path, { headers, data }); expect(reply.ok(), await reply.text()).toBe(true); return reply.json()
  }
  const unit = (await (await page.request.get(base + '/units')).json())[0]
  const roles = await (await page.request.get(base + '/roles')).json()
  await post('/members/register', { name: 'ENTREGADOR PARCIAL', phoneNumber: driverPhone, password, roleId: roles.find((r: { name: string }) => r.name === 'Entregador').id, allUnits: false, unitIds: [unit.id] })
  const truck = await post('/vehicles', { name: 'CAMINHONETE', plate: 'REP8A11', type: 'pickup', unitId: unit.id })
  const moto = await post('/vehicles', { name: 'MOTO PARCIAL', plate: 'REP8A12', type: 'motorcycle', unitId: unit.id })
  const source = await post('/shifts', { operationId: randomUUID(), unitId: unit.id, vehicleId: truck.id })
  const product = await post('/products', { code: 'AGUA20', name: 'AGUA 20L', exchangePrice: 12 })
  await post('/inventory/movements', { operationId: randomUUID(), unitId: unit.id, productId: product.id, kind: 'entry', fullQuantity: 10, emptyQuantity: 2, reason: 'INICIAL', expectedVersion: 0 })
  await post(`/shifts/${source.id}/cargo`, { operationId: randomUUID(), productId: product.id, kind: 'load', fullQuantity: 6, emptyQuantity: 0, reason: 'CARGA CAMINHONETE', expectedCargoVersion: 0, expectedStockVersion: 1 })
  const customer = await post('/customers', { name: 'CLIENTE PARCIAL', phoneNumber: '41990001199', addresses: [{ label: 'CASA', isPrimary: true, addressDetails: { postalCode: '80000000', street: 'RUA TESTE', number: '10', neighborhood: 'CENTRO', city: 'CURITIBA', state: 'PR' } }] })
  const order = await post('/orders', { operationId: randomUUID(), details: { unitId: unit.id, customerId: customer.id, customerAddressId: customer.addresses[0].id, source: 'phone', paymentTiming: 'on_delivery', paymentMethod: 'pix', items: [{ productId: product.id, mode: 'exchange', quantity: 4, deferredContainerQuantity: 0, expectedProductVersion: product.version }] } })
  const driver = await playwright.request.newContext({ baseURL: origin, ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.91.0.3' } })
  try {
    const dh = { 'X-CSRF-TOKEN': (await (await driver.get('/api/v1/auth/csrf')).json()).token }
    expect((await driver.post('/api/v1/auth/company-login?useCookies=true', { headers: dh, data: { phoneNumber: driverPhone, password } })).ok()).toBe(true)
    dh['X-CSRF-TOKEN'] = (await (await driver.get('/api/v1/auth/csrf')).json()).token
    const driverPost = async (path: string, data: unknown) => {
      const r = await driver.post(base + path, { headers: dh, data }); expect(r.ok(), await r.text()).toBe(true); return r.json()
    }
    const destination = await driverPost('/shifts', { operationId: randomUUID(), unitId: unit.id, vehicleId: moto.id })
    const assigned = await post(`/orders/${order.id}/assign`, { operationId: randomUUID(), shiftId: destination.id, expectedVersion: order.version })
    const trip = assigned.dispatches[0]
    await driverPost(`/orders/${order.id}/dispatches/${trip.id}/start`, { operationId: randomUUID(), expectedVersion: 1, occurredAt: new Date().toISOString() })
    const dialog = page.getByRole('dialog')
    const replenish = async (full: number, empty: number, loseResponse = false) => {
      await page.goto(`/empresa/${company}/turnos`)
      await page.getByRole('button', { name: 'Carga de ENTREGADOR PARCIAL', exact: true }).click()
      await dialog.getByRole('button', { name: 'Movimentar Carga', exact: true }).click()
      await dialog.getByRole('combobox', { name: 'Operação', exact: true }).selectOption('replenish')
      await dialog.getByRole('combobox', { name: 'Origem da Reposição', exact: true }).selectOption(source.id)
      await dialog.getByRole('combobox', { name: 'Produto', exact: true }).selectOption(product.id)
      await dialog.getByLabel('Cheios Recebidos (unidades)', { exact: true }).fill(String(full))
      await dialog.getByLabel('Vazios Devolvidos à Origem (unidades)', { exact: true }).fill(String(empty))
      await dialog.getByLabel('Motivo', { exact: true }).fill('REPOSICAO DA CAMINHONETE')
      if (loseResponse) {
        let lose = true
        await page.route(`**${base}/shifts/${source.id}/cargo/replenishments`, async route => {
          if (lose) { lose = false; expect((await route.fetch()).ok()).toBe(true); await route.fulfill({ status: 503, contentType: 'application/json', body: '{}' }) }
          else await route.continue()
        })
        await page.setViewportSize({ width: 390, height: 844 })
        await expect(dialog.getByRole('button', { name: 'Registrar Transferência', exact: true })).toBeInViewport()
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
        await mkdir(resolve('../../work/qa'), { recursive: true })
        await page.screenshot({ path: resolve('../../work/qa/reposicao-caminhonete-mobile.png'), fullPage: true, animations: 'disabled' })
        await dialog.getByRole('button', { name: 'Registrar Transferência', exact: true }).click()
        await expect(dialog.getByText('A resposta não foi confirmada.', { exact: false })).toBeVisible()
        await expect(dialog.getByLabel('Cheios Recebidos (unidades)', { exact: true })).toBeDisabled()
      }
      await dialog.getByRole('button', { name: 'Registrar Transferência', exact: true }).click()
      await expect(dialog.getByText('Transferência entre veículos registrada. Cargas atualizadas.', { exact: true })).toBeVisible()
      await dialog.getByRole('button', { name: 'Cancelar', exact: true }).click()
    }
    await replenish(2, 0, true)
    const partial = await driverPost(`/orders/${order.id}/dispatches/${trip.id}/complete`, { operationId: randomUUID(), expectedVersion: 2, occurredAt: new Date().toISOString(), items: [{ orderItemId: trip.items[0].id, deliveredQuantity: 2, collectedQuantity: 2 }], paidAmount: 24, paymentMethod: 'pix' })
    expect(partial.nextTrip.items[0].quantity).toBe(2)
    await page.goto(`/empresa/${company}/pedidos`)
    await page.getByRole('combobox', { name: 'Filtrar pedidos por situação' }).selectOption('in_delivery')
    const partialRow = page.getByRole('row').filter({ hasText: 'CLIENTE PARCIAL' })
    const deliveryIcon = partialRow.getByRole('button', { name: 'Pendência de Entrega: 2 unidades · Pedido #000001', exact: true })
    await expect(deliveryIcon).toBeVisible()
    await expect(deliveryIcon).toHaveText('')
    await expect(partialRow.getByRole('cell').nth(4).locator(':scope > .order-status-chips > :not(.badge)')).toHaveCount(0)
    await expect(partialRow).not.toContainText('Viagem 1')
    await deliveryIcon.hover()
    await expect(dialog.getByRole('heading', { name: 'Pendência de Entrega', exact: true })).toBeVisible()
    await expect(dialog.getByRole('list', { name: 'Produtos pendentes de entrega' })).toContainText('2 × AGUA 20L · Carga')
    const summaryFirstTrip = dialog.getByRole('table', { name: 'Produtos da viagem 1', exact: true }).getByRole('row').filter({ hasText: 'AGUA 20L' })
    await expect(summaryFirstTrip.getByRole('cell').nth(1)).toHaveText('4')
    await expect(summaryFirstTrip.getByRole('cell').nth(2)).toHaveText('2')
    await expect(dialog.getByRole('table', { name: 'Produtos da viagem 2', exact: true })).toContainText('A confirmar')
    await page.keyboard.press('Escape'); await page.mouse.click(2, 2); await expect(dialog).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Cancelar', exact: true })).toBeInViewport()
    expect(await dialog.locator('.dialog-body').evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true)
    await page.screenshot({ path: resolve('../../work/qa/pendencia-entrega-resumo-mobile.png'), fullPage: true, animations: 'disabled' })
    await dialog.getByRole('button', { name: 'Fechar janela', exact: true }).click()
    await expect(dialog).not.toBeVisible()
    await page.getByRole('button', { name: 'Detalhes do pedido #000001', exact: true }).click()
    await expect(dialog.getByText('2 de 4 unidades entregues · 2 pendentes', { exact: true })).toBeVisible()
    await expect(dialog.locator('.cargo-pending-products > li').filter({ hasText: 'AGUA 20L' }).locator('.cargo-pending-quantities > div').filter({ hasText: 'Falta Carregar' })).toContainText('2 cheios')
    const firstTrip = dialog.getByRole('region', { name: 'Viagem 1 · ENTREGADOR PARCIAL', exact: true })
    await expect(firstTrip.getByRole('region', { name: 'Previsto para a Viagem', exact: true })).toContainText('4 × AGUA 20L')
    await expect(firstTrip.getByRole('region', { name: 'Entregue de Fato', exact: true })).toContainText('2 × AGUA 20L')
    await expect(firstTrip.getByRole('region', { name: 'Entregue de Fato', exact: true })).toContainText('Vazios recolhidos: 2')
    await expect(firstTrip.getByRole('region', { name: 'Não Entregue Nesta Viagem', exact: true })).toContainText('2 × AGUA 20L')
    await firstTrip.scrollIntoViewIfNeeded()
    await expect(dialog.getByRole('button', { name: 'Cancelar', exact: true })).toBeInViewport()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await page.screenshot({ path: resolve('../../work/qa/viagem-previsto-realizado-mobile.png'), fullPage: true, animations: 'disabled' })
    await page.setViewportSize({ width: 1440, height: 1000 })
    await firstTrip.scrollIntoViewIfNeeded()
    await page.screenshot({ path: resolve('../../work/qa/viagem-previsto-realizado-desktop.png'), fullPage: true, animations: 'disabled' })

    await dialog.getByRole('button', { name: 'Cancelar', exact: true }).click()
    await replenish(2, 2)
    await page.setViewportSize({ width: 1440, height: 1000 })
    await page.goto(`/empresa/${company}/pedidos`)
    await page.getByRole('combobox', { name: 'Filtrar pedidos por situação' }).selectOption('in_delivery')
    const pendingRow = page.getByRole('row').filter({ hasText: 'CLIENTE PARCIAL' })
    await expect(pendingRow.getByRole('button', { name: 'Pendência de Entrega: 2 unidades · Pedido #000001', exact: true })).toBeVisible()
    await expect(pendingRow).not.toContainText('2 × AGUA 20L · Carga')
    await expect(pendingRow).not.toContainText('Pendência de Carga')
    await page.screenshot({ path: resolve('../../work/qa/pedidos-pendencia-entrega.png'), fullPage: true, animations: 'disabled' })
    await pendingRow.getByRole('button', { name: 'Pendência de Entrega: 2 unidades · Pedido #000001', exact: true }).click()
    await expect(dialog.getByRole('heading', { name: 'Pendência de Entrega', exact: true })).toBeVisible()
    await expect(dialog.getByRole('list', { name: 'Produtos pendentes de entrega' })).toContainText('2 × AGUA 20L · Carga')
    await page.screenshot({ path: resolve('../../work/qa/pendencia-entrega-resumo-desktop.png'), fullPage: true, animations: 'disabled' })
    await dialog.getByRole('button', { name: 'Cancelar', exact: true }).click()
    await page.getByRole('button', { name: 'Detalhes do pedido #000001', exact: true }).click()
    await expect(dialog.getByRole('list', { name: 'Produtos pendentes de entrega' })).toContainText('2 × AGUA 20L · Carga')
    await expect(dialog.getByText('Pendência de Carga', { exact: true })).toHaveCount(0)
    await dialog.getByRole('button', { name: 'Cancelar', exact: true }).click()
    const next = partial.nextTrip
    await driverPost(`/orders/${order.id}/dispatches/${next.id}/start`, { operationId: randomUUID(), expectedVersion: 1, occurredAt: new Date().toISOString() })
    await driverPost(`/orders/${order.id}/dispatches/${next.id}/complete`, { operationId: randomUUID(), expectedVersion: 2, occurredAt: new Date().toISOString(), items: [{ orderItemId: next.items[0].id, deliveredQuantity: 2, collectedQuantity: 2 }], paidAmount: 24, paymentMethod: 'pix' })
    await page.goto(`/empresa/${company}/pedidos`)
    await page.getByRole('combobox', { name: 'Filtrar pedidos por situação' }).selectOption('delivered')
    await expect(page.getByRole('row').filter({ hasText: 'CLIENTE PARCIAL' })).toContainText('Entregue')
    await expect(page.getByRole('button', { name: /Pendência de Entrega:/ })).toHaveCount(0)
    await page.getByRole('button', { name: 'Detalhes do pedido #000001', exact: true }).click()
    await expect(dialog.getByText('4 de 4 unidades entregues · 0 pendentes', { exact: true })).toBeVisible()
    await expect(dialog.getByRole('list', { name: 'Produtos pendentes de entrega' })).toHaveCount(0)
    await expect(dialog.getByText('Todos os produtos entregues', { exact: true })).toBeVisible()
    const from = (await (await page.request.get(base + `/shifts/${source.id}/cargo`)).json()).balances[0]
    const to = (await (await page.request.get(base + `/shifts/${destination.id}/cargo`)).json()).balances[0]
    expect([from.fullQuantity, from.emptyQuantity, to.fullQuantity, to.emptyQuantity]).toEqual([2, 2, 0, 2])
    const stock = await (await page.request.get(base + `/inventory/balances/${product.id}?unitId=${unit.id}`)).json()
    expect([stock.fullQuantity, stock.emptyQuantity]).toEqual([4, 2])
  } finally { await driver.dispose() }
})
