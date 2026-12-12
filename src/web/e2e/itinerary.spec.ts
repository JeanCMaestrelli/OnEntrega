import { test, expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'

test('itinerary shares central and driver ordering, detects conflicts and removes completed or withdrawn stops', async ({ page, playwright }) => {
  test.setTimeout(100_000)
  page.setDefaultTimeout(15_000)
  const password = 'Test-Only-Strong-Password-2026!'
  const options = { baseURL: process.env.E2E_BASE_URL ?? 'https://localhost:7243', ignoreHTTPSErrors: true }
  const platform = await playwright.request.newContext({ ...options, extraHTTPHeaders: { 'X-Test-Client-IP': '10.109.0.1' } })
  let tenant: string, courierId: string
  try {
    const headers = { 'X-CSRF-TOKEN': (await (await platform.get('/api/v1/auth/csrf')).json()).token }
    expect((await platform.post('/api/v1/auth/login?useCookies=true', { headers, data: { email: 'platform@test.invalid', password } })).ok()).toBe(true)
    headers['X-CSRF-TOKEN'] = (await (await platform.get('/api/v1/auth/csrf')).json()).token
    async function user(name: string, phoneNumber: string) {
      const response = await platform.post('/api/v1/platform/users', { headers, data: { name, phoneNumber, password } })
      expect(response.ok(), await response.text()).toBe(true); return response.json()
    }
    const owner = await user('CENTRAL ITINERÁRIO', '41998880901')
    courierId = (await user('ENTREGADOR ITINERÁRIO', '41998880902')).id
    const response = await platform.post('/api/v1/platform/tenants', { headers, data: { name: 'EMPRESA ITINERÁRIO', legalName: 'EMPRESA ITINERÁRIO LTDA', ownerUserId: owner.id, unitName: 'BASE ITINERÁRIO', unitAddress: 'RUA FICTÍCIA, 100' } })
    expect(response.ok(), await response.text()).toBe(true); tenant = (await response.json()).id
  } finally { await platform.dispose() }
  await page.route('https://tiles.openfreemap.org/styles/liberty', route => route.fulfill({ json: { version: 8, sources: {}, layers: [{ id: 'background', type: 'background', paint: { 'background-color': '#e9f0ed' } }] } }))
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': '10.109.0.2' })
  await page.goto('/entrar'); await page.getByLabel('Celular', { exact: true }).fill('41998880901'); await page.getByLabel('Senha', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Entrar na central' }).click()
  await expect(page.getByRole('heading', { name: 'Visão Geral', exact: true })).toBeVisible()
  const root = `/api/v1/tenants/${tenant}`
  const headers = { 'X-CSRF-TOKEN': (await (await page.request.get('/api/v1/auth/csrf')).json()).token }
  const post = async (path: string, data: unknown) => { const response = await page.request.post(root + path, { headers, data }); expect(response.ok(), await response.text()).toBe(true); return response.json() }
  const unit = (await (await page.request.get(root + '/units')).json())[0]
  const roles = await (await page.request.get(root + '/roles')).json()
  await post('/members', { userId: courierId, roleId: roles.find((r: { name: string }) => r.name === 'Entregador').id, allUnits: false, unitIds: [unit.id] })
  const product = await post('/products', { code: 'TESTE', name: 'PRODUTO FICTÍCIO', exchangePrice: 120 })
  const commonProduct = await post('/products', { code: 'COMUM', name: 'PRODUTO COMUM', kind: 'standard', unitPrice: 15 })
  const vehicle = await post('/vehicles', { name: 'MOTO ITINERÁRIO', plate: 'ITI1A23', type: 'motorcycle', unitId: unit.id })
  const mobile = await playwright.request.newContext({ ...options, extraHTTPHeaders: { 'X-Test-Client-IP': '10.109.0.3' } })
  try {
    const mobileHeaders = { 'X-CSRF-TOKEN': (await (await mobile.get('/api/v1/auth/csrf')).json()).token }
    const login = await mobile.post('/api/v1/auth/company-login?useCookies=false', { headers: mobileHeaders, data: { phoneNumber: '41998880902', password } })
    expect(login.ok(), await login.text()).toBe(true)
    const bearer = { Authorization: `Bearer ${(await login.json()).accessToken}` }
    const driverPost = async (path: string, data: unknown) => { const r = await mobile.post(root + path, { headers: bearer, data }); expect(r.ok(), await r.text()).toBe(true); return r.json() }
    const shift = await driverPost('/shifts', { operationId: randomUUID(), unitId: unit.id, vehicleId: vehicle.id })
    await post('/inventory/movements', { operationId: randomUUID(), unitId: unit.id, productId: product.id, kind: 'entry', fullQuantity: 20, emptyQuantity: 0, reason: 'INICIAL', expectedVersion: 0 })
    await post(`/shifts/${shift.id}/cargo`, { operationId: randomUUID(), productId: product.id, kind: 'load', fullQuantity: 2, emptyQuantity: 0, reason: 'CARGA', expectedCargoVersion: 0, expectedStockVersion: 1 })
    const orders: any[] = []
    for (let i = 0; i < 3; i++) {
      const addressDetails = { postalCode: '01001000', street: 'RUA FICTÍCIA', number: String(10 + i), neighborhood: 'CENTRO', city: 'CURITIBA', state: 'PR' }
      const customer = await post('/customers', { name: `CLIENTE ${String.fromCharCode(65 + i)}`, phoneNumber: `4199888091${i}`, addresses: [{ label: 'CASA', addressDetails, isPrimary: true, location: { latitude: -25.41 - i * .001, longitude: -49.31 + i * .001, provider: 'manual', confirmedAddress: addressDetails } }] })
      const items = [{ productId: product.id, mode: 'exchange', quantity: 1, deferredContainerQuantity: 0, expectedProductVersion: product.version }]
      if (i === 2) items.push({ productId: commonProduct.id, mode: 'unit', quantity: 1, deferredContainerQuantity: 0, expectedProductVersion: commonProduct.version })
      const order = await post('/orders', { operationId: randomUUID(), details: { unitId: unit.id, customerId: customer.id, customerAddressId: customer.addresses[0].id, source: 'phone', paymentTiming: 'on_delivery', paymentMethod: 'pix', items } })
      let assigned = await post(`/orders/${order.id}/assign`, { operationId: randomUUID(), shiftId: shift.id, expectedVersion: order.version })
      if (i === 0) {
        // The first stop is deliberately the second trip of its order. These numbers have different meanings.
        const withdrawn = await post(`/orders/${order.id}/unassign`, { operationId: randomUUID(), expectedVersion: assigned.version, dispatchId: assigned.dispatches[0].id, reason: 'REPLANEJAMENTO DE TESTE' })
        assigned = await post(`/orders/${order.id}/assign`, { operationId: randomUUID(), shiftId: shift.id, expectedVersion: withdrawn.version })
      }
      orders.push(assigned)
    }
    await page.goto(`/empresa/${tenant}/mapa`)
    await page.getByRole('button', { name: 'Itinerário', exact: true }).click()
    const panel = page.getByRole('region', { name: 'Itinerário do entregador', exact: true })
    const showItinerary = panel.getByRole('button', { name: 'Exibir Itinerário', exact: true })
    const unavailable = panel.locator('.itinerary-unavailable')
    await expect(showItinerary).toBeDisabled()
    await expect(unavailable).toContainText('Selecione um entregador para exibir o itinerário.')
    const driverSelector = panel.getByLabel('Entregador do itinerário', { exact: true })
    await driverSelector.selectOption(shift.id)
    const rows = panel.locator('.itinerary-stops > li')
    await expect(rows).toHaveCount(3); await expect(rows.nth(0)).toContainText('CLIENTE A')
    await expect(rows.nth(0).locator('.itinerary-number')).toHaveText('1')
    await expect(rows.nth(0).locator('.itinerary-stop-position')).toContainText('Parada')
    await expect(rows.nth(0)).toContainText('Viagem 2 do pedido · Atribuído')
    await expect(panel.locator('.itinerary-pending-card')).toHaveCount(0)
    await expect(showItinerary).toBeDisabled()
    await expect(unavailable.locator('strong')).toHaveText('Itinerário Indisponível')
    await expect(unavailable.locator('p')).toHaveText('Sem comunicação com o aplicativo do entregador.')
    await expect(showItinerary).toHaveAttribute('aria-describedby', await unavailable.getAttribute('id') ?? '')
    await expect(unavailable).toBeInViewport()
    await expect(showItinerary).toBeInViewport()
    await page.setViewportSize({ width: 1440, height: 850 })
    const selectorTop = (await driverSelector.boundingBox())!.y
    await rows.nth(2).scrollIntoViewIfNeeded()
    expect(await panel.locator('.itinerary-panel-content').evaluate(el => el.scrollTop)).toBeGreaterThan(0)
    await expect(driverSelector).toBeInViewport()
    expect((await driverSelector.boundingBox())!.y).toBeCloseTo(selectorTop, 1)
    await expect(unavailable).toBeInViewport()
    await expect(showItinerary).toBeInViewport()
    await mkdir(resolve('../../work/qa'), { recursive: true })
    await page.screenshot({ path: resolve('../../work/qa/itinerario-aviso-gps.png'), fullPage: true })
    await page.setViewportSize({ width: 1440, height: 1000 })
    await page.getByRole('button', { name: /^Entregadores/ }).click()
    const pending = page.getByRole('region', { name: 'Pendência de carga de ENTREGADOR ITINERÁRIO', exact: true })
    const cargo = page.getByRole('region', { name: 'Carga de ENTREGADOR ITINERÁRIO', exact: true })
    await expect(pending.locator('details')).not.toHaveAttribute('open')
    await pending.locator('summary').click()
    await expect(pending.locator('li')).toHaveCount(2)
    await expect(pending.locator('li').filter({ hasText: 'PRODUTO FICTÍCIO' })).toContainText('1 cheio · 0 vazios')
    await expect(pending.locator('li').filter({ hasText: 'PRODUTO COMUM' })).toContainText('1 unidade')
    await page.screenshot({ path: resolve('../../work/qa/entregador-pendencias-desktop.png'), fullPage: true })
    await page.getByRole('button', { name: 'Carga de ENTREGADOR ITINERÁRIO', exact: true }).click()
    const cargoDialog = page.getByRole('dialog')
    await expect(cargoDialog.getByRole('heading', { name: 'Carga do Entregador', exact: true })).toBeVisible()
    await expect(cargoDialog).toContainText('MOTO ITINERÁRIO · ITI1A23')
    await cargoDialog.getByRole('button', { name: 'Movimentar Carga', exact: true }).click()
    await cargoDialog.getByRole('combobox', { name: 'Produto', exact: true }).selectOption(product.id)
    await cargoDialog.getByLabel('Cheios (unidades)', { exact: true }).fill('1')
    await cargoDialog.getByLabel('Motivo', { exact: true }).fill('REPOSIÇÃO PELO MAPA')
    await cargoDialog.getByRole('button', { name: 'Registrar Transferência', exact: true }).click()
    await expect(cargoDialog).toContainText('Transferência registrada. Estoque da filial e carga atualizados.')
    // The shared cargo dialog refreshes the map even while it is open.
    await expect(pending.locator('li')).toHaveCount(1)
    await expect(pending).toContainText('PRODUTO COMUM')
    await expect(cargo).toContainText('3 cheios · 0 vazios')
    await cargoDialog.getByRole('button', { name: 'Cancelar', exact: true }).click()
    await expect(cargoDialog).toHaveCount(0)
    await page.getByRole('button', { name: 'Itinerário', exact: true }).click()
    await driverSelector.selectOption(shift.id)
    await expect(rows).toHaveCount(3)
    expect((await mobile.put(root + `/shifts/${shift.id}/position`, { headers: bearer, data: { latitude: -25.4, longitude: -49.3, accuracy: 5, capturedAt: new Date().toISOString(), isMocked: true } })).ok()).toBe(true)
    await expect(showItinerary).toBeEnabled()
    await expect(unavailable).toHaveCount(0)
    await panel.getByRole('button', { name: 'Descer parada 1', exact: true }).click()
    await panel.getByRole('button', { name: 'Salvar Ordem', exact: true }).click()
    await expect(panel.getByRole('button', { name: 'Salvar Ordem', exact: true })).toHaveCount(0)
    await expect(rows.nth(0)).toContainText('CLIENTE B')
    await expect(rows.nth(0).locator('.itinerary-number')).toHaveText('1')
    await expect(rows.nth(1).locator('.itinerary-number')).toHaveText('2')
    await expect(rows.nth(1)).toContainText('CLIENTE A')
    await expect(rows.nth(1)).toContainText('Viagem 2 do pedido · Atribuído')
    await expect(panel.locator('.itinerary-stop-actions .lucide-eye')).toHaveCount(3)
    await rows.nth(0).getByRole('button', { name: `Detalhes do pedido #${String(orders[1].number).padStart(6, '0')}`, exact: true }).click()
    const details = page.getByRole('dialog')
    await expect(details).toContainText('CLIENTE B')
    await details.getByRole('button', { name: 'Cancelar', exact: true }).click()
    await expect(details).toHaveCount(0)
    await expect(rows.nth(0)).toContainText('CLIENTE B')
    await panel.getByRole('button', { name: 'Exibir Itinerário', exact: true }).click()
    await expect(panel).toContainText('3 paradas')
    await expect(page.locator('.itinerary-pin-number')).toHaveCount(3)
    await mkdir(resolve('../../work/qa'), { recursive: true })
    await page.screenshot({ path: resolve('../../work/qa/itinerario-central-desktop.png'), fullPage: true })
    const path = root + `/shifts/${shift.id}/itinerary`
    let plan = await (await mobile.get(path, { headers: bearer })).json()
    const reverse = plan.stops.map((s: { dispatchId: string }) => s.dispatchId).reverse()
    expect((await mobile.put(path, { headers: bearer, data: { expectedVersion: plan.version, dispatchIds: reverse } })).ok()).toBe(true)
    await expect(rows.nth(0)).toContainText('CLIENTE C') // Server event updates the central without manual refresh.
    await panel.getByRole('button', { name: 'Descer parada 1', exact: true }).click()
    plan = await (await mobile.get(path, { headers: bearer })).json()
    expect((await mobile.put(path, { headers: bearer, data: { expectedVersion: plan.version, dispatchIds: orders.map(o => o.dispatches.find((d: { status: string }) => d.status === 'assigned').id) } })).ok()).toBe(true)
    await expect(panel).toContainText('Há uma atualização da operação.')
    await expect(panel.getByRole('button', { name: 'Salvar Ordem', exact: true })).toBeDisabled()
    await panel.getByRole('button', { name: 'Descartar e Atualizar', exact: true }).click()
    await expect(rows.nth(0)).toContainText('CLIENTE A')
    await page.setViewportSize({ width: 390, height: 844 })
    await expect(page.locator('#app-sidebar')).not.toBeVisible()
    await panel.scrollIntoViewIfNeeded()
    await expect(panel.getByRole('button', { name: 'Exibir Itinerário', exact: true })).toBeVisible()
    await expect(rows.nth(0)).toBeInViewport()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await page.screenshot({ path: resolve('../../work/qa/itinerario-central-mobile.png'), fullPage: true })
    await page.getByRole('button', { name: /^Entregadores/ }).click()
    await pending.locator('summary').click()
    await pending.scrollIntoViewIfNeeded()
    await expect(pending).toBeInViewport()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await page.screenshot({ path: resolve('../../work/qa/entregador-pendencias-mobile.png'), fullPage: true })
    await page.getByRole('button', { name: 'Itinerário', exact: true }).click()
    await driverSelector.selectOption(shift.id)
    const trip = orders[0].dispatches.find((d: { status: string }) => d.status === 'assigned'), delivery = `/orders/${orders[0].id}/dispatches/${trip.id}`
    const started = await driverPost(delivery + '/start', { operationId: randomUUID(), expectedVersion: trip.version, occurredAt: new Date().toISOString() })
    await driverPost(delivery + '/complete', { operationId: randomUUID(), expectedVersion: started.version, occurredAt: new Date().toISOString(), items: [{ orderItemId: trip.items[0].id, deliveredQuantity: 1, collectedQuantity: 1 }], paidAmount: 120, paymentMethod: 'pix' })
    await expect(rows).toHaveCount(2); await expect(rows.nth(0)).toContainText('CLIENTE B')
    await post(`/orders/${orders[1].id}/unassign`, { operationId: randomUUID(), expectedVersion: orders[1].version, dispatchId: orders[1].dispatches[0].id, reason: 'OUTRO ENTREGADOR' })
    await expect(rows).toHaveCount(1); await expect(rows.nth(0)).toContainText('CLIENTE C')
    await expect(panel.locator('.itinerary-pending-card')).toHaveCount(0)
    await page.getByRole('button', { name: /^Entregadores/ }).click()
    await pending.locator('summary').click()
    await expect(pending.locator('li')).toHaveCount(1)
    await expect(pending).toContainText('PRODUTO COMUM')
  } finally { await mobile.dispose() }
})
