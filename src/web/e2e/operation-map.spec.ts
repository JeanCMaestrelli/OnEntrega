import { test, expect, type WebSocketRoute } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'

for (const realtime of [true, false]) test(`Operational map ${realtime ? 'streams positions and recovers after a socket outage' : 'retains ten-second polling when SignalR is unavailable'}`, async ({ page, playwright }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  let blockLive = !realtime
  const liveSockets: WebSocketRoute[] = [], phone = realtime ? '41998880501' : '41998880511'
  await page.route('**/operation-map/live**', route => blockLive
    ? route.fulfill({ status: 503, json: { title: 'Unavailable' } }) : route.continue())
  await page.routeWebSocket('**/operation-map/live?*', socket => {
    if (blockLive) { void socket.close(); return }
    liveSockets.push(socket, socket.connectToServer())
  })
  const password = 'Test-Only-Strong-Password-2026!'
  const platform = await playwright.request.newContext({ baseURL: process.env.E2E_BASE_URL ?? 'https://localhost:7243', ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.95.0.1' } })
  let tenant: string
  try {
    const headers = { 'X-CSRF-TOKEN': (await (await platform.get('/api/v1/auth/csrf')).json()).token }
    expect((await platform.post('/api/v1/auth/login?useCookies=true', { headers, data: { email: 'platform@test.invalid', password } })).ok()).toBe(true)
    headers['X-CSRF-TOKEN'] = (await (await platform.get('/api/v1/auth/csrf')).json()).token
    const user = await platform.post('/api/v1/platform/users', { headers, data: { name: 'RESPONSAVEL MAPA', phoneNumber: phone, password } })
    expect(user.ok()).toBe(true)
    const company = await platform.post('/api/v1/platform/tenants', { headers, data: { name: 'EMPRESA MAPA', legalName: 'EMPRESA MAPA LTDA', ownerUserId: (await user.json()).id, unitName: 'BASE CENTRAL', unitAddress: 'RUA TESTE, 10' } })
    expect(company.ok()).toBe(true); tenant = (await company.json()).id
  } finally { await platform.dispose() }
  // Keep external tile availability independent from the operation and UI contract under test.
  await page.route('https://tiles.openfreemap.org/styles/liberty', route => route.fulfill({ json: { version: 8, sources: {}, layers: [{ id: 'background', type: 'background', paint: { 'background-color': '#e9f0ed' } }] } }))
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': '10.95.0.2' })
  await page.goto('/entrar'); await page.getByLabel('Celular', { exact: true }).fill(phone); await page.getByLabel('Senha', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Entrar na central' }).click()
  await expect(page.getByRole('heading', { name: 'Visão Geral', exact: true })).toBeVisible()
  const root = `/api/v1/tenants/${tenant}`
  const headers = { 'X-CSRF-TOKEN': (await (await page.request.get('/api/v1/auth/csrf')).json()).token }
  const post = async (path: string, data: unknown) => { const r = await page.request.post(root + path, { headers, data }); expect(r.ok(), await r.text()).toBe(true); return r.json() }
  const unit = (await (await page.request.get(root + '/units')).json())[0]
  const product = await post('/products', { code: 'MAP20', name: 'AGUA 20L', exchangePrice: 12 })
  const customer = await post('/customers', { name: 'CLIENTE MAPA', phoneNumber: '41998880502', addresses: [{ label: 'CASA', isPrimary: true, addressDetails: { postalCode: '80000000', street: 'RUA TESTE', number: '10', neighborhood: 'CENTRO', city: 'CURITIBA', state: 'PR' } }] })
  const order = await post('/orders', { operationId: randomUUID(), details: { unitId: unit.id, customerId: customer.id, customerAddressId: customer.addresses[0].id, source: 'whatsapp', paymentTiming: 'on_delivery', paymentMethod: 'pix', items: [{ productId: product.id, mode: 'exchange', quantity: 1, deferredContainerQuantity: 0, expectedProductVersion: product.version }] } })
  const vehicle = await post('/vehicles', { name: 'MOTO MAPA', plate: 'MAP4A23', type: 'motorcycle', unitId: unit.id })
  const shift = await post('/shifts', { operationId: randomUUID(), unitId: unit.id, vehicleId: vehicle.id })
  await post(`/orders/${order.id}/assign`, { operationId: randomUUID(), shiftId: shift.id, expectedVersion: order.version })
  await post('/inventory/movements', { operationId: randomUUID(), unitId: unit.id, productId: product.id, kind: 'entry', fullQuantity: 5, emptyQuantity: 2, reason: 'INICIAL', expectedVersion: 0 })
  await post(`/shifts/${shift.id}/cargo`, { operationId: randomUUID(), productId: product.id, kind: 'load', fullQuantity: 3, emptyQuantity: 1, reason: 'CARGA MAPA', expectedCargoVersion: 0, expectedStockVersion: 1 })
  expect((await page.request.put(root + `/shifts/${shift.id}/position`, { headers, data: { latitude: -25.428, longitude: -49.273, accuracy: 12, capturedAt: new Date().toISOString(), isMocked: true } })).ok()).toBe(true)
  const errors: string[] = []; page.on('pageerror', e => errors.push(e.message))
  await page.clock.install()
  await page.getByRole('link', { name: 'Mapa da Operação', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Mapa da Operação', exact: true })).toBeVisible()
  if (realtime) await expect(page.locator('.map-update')).toContainText('Em tempo real')
  else await expect(page.locator('.map-update')).toContainText('10s')
  await expect(page.getByText('Destino ainda não marcado', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Marcar Destino', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('button', { name: 'Confirmar Destino', exact: true })).toBeDisabled()
  await dialog.locator('.maplibregl-canvas').click({ position: { x: 280, y: 160 } })
  await expect(dialog.getByText(/Ponto selecionado:/)).toBeVisible()
  await page.keyboard.press('Escape'); await expect(dialog).toBeVisible()
  await dialog.getByRole('button', { name: 'Confirmar Destino', exact: true }).click()
  await expect(dialog).toHaveCount(0)
  await expect(page.locator('.operation-pin.destination')).toHaveCount(1)
  await expect(page.locator('.operation-pin.driver')).toHaveCount(1)
  await expect(page.locator('.operation-pin.driver .lucide-motorbike')).toHaveCount(1)
  await page.getByRole('button', { name: /^Entregadores/ }).click()
  const cargo = page.locator('.map-driver-cargo:not(.map-driver-pending)')
  await cargo.locator('summary').click()
  await expect(cargo).toContainText('AGUA 20L')
  await expect(cargo).toContainText('3 cheios · 1 vazio')
  await expect(cargo.getByText('3 cheios · 1 vazio', { exact: true })).toBeVisible()
  await expect(cargo).toContainText('Reservados: 1 cheio · 0 vazios')
  await post(`/shifts/${shift.id}/cargo`, { operationId: randomUUID(), productId: product.id, kind: 'return', fullQuantity: 1, emptyQuantity: 0, reason: 'RETORNO MAPA', expectedCargoVersion: 1, expectedStockVersion: 2 })
  await page.getByRole('button', { name: 'Atualizar', exact: true }).click()
  await expect(cargo).toContainText('2 cheios · 1 vazio')
  await page.locator('.map-list-card .map-item-select').click()
  const selectedCard = page.locator('.map-list-card.selected'), driverMarker = page.locator('.operation-pin.driver')
  await expect(driverMarker).toHaveClass(/selected/)
  await expect(selectedCard.getByText('Turno Aberto', { exact: true })).toHaveCount(0)
  await expect(selectedCard.getByText(/Precisão informada:|Leitura:/)).toHaveCount(0)
  await expect(selectedCard.getByRole('button', { name: /CLIENTE MAPA/ })).toBeVisible()
  // Check visible marker movement instead of relying on the removed GPS detail rows.
  const markerPosition = async () => driverMarker.evaluate(el => {
    const box = el.getBoundingClientRect()
    return { x: Math.round(box.x * 10) / 10, y: Math.round(box.y * 10) / 10 }
  })
  let currentPosition = await markerPosition()
  if (realtime) {
    let snapshots = 0
    page.on('request', request => { if (new URL(request.url()).pathname === root + '/operation-map') snapshots++ })
    const before = snapshots
    expect((await page.request.put(root + `/shifts/${shift.id}/position`, { headers, data: {
      latitude: -25.429, longitude: -49.274, accuracy: 7, capturedAt: new Date().toISOString(), isMocked: true,
    } })).ok()).toBe(true)
    await expect.poll(markerPosition).not.toEqual(currentPosition)
    currentPosition = await markerPosition()
    expect(snapshots).toBe(before) // The event applies directly, without requesting a new snapshot.
    // A slow snapshot started before a live fix must not overwrite that newer position.
    let release!: () => void, captured!: () => void
    const released = new Promise<void>(resolve => release = resolve), held = new Promise<void>(resolve => captured = resolve)
    const snapshotUrl = '**' + root + '/operation-map?*'
    await page.route(snapshotUrl, async route => {
      const response = await route.fetch()
      captured(); await released; await route.fulfill({ response })
    })
    await page.getByRole('button', { name: 'Atualizar', exact: true }).click()
    await held
    expect((await page.request.put(root + `/shifts/${shift.id}/position`, { headers, data: {
      latitude: -25.4295, longitude: -49.2745, accuracy: 8, capturedAt: new Date().toISOString(), isMocked: true,
    } })).ok()).toBe(true)
    await expect.poll(markerPosition).not.toEqual(currentPosition)
    currentPosition = await markerPosition()
    release()
    await expect(page.getByRole('button', { name: 'Atualizar', exact: true })).toBeEnabled()
    await expect.poll(markerPosition).toEqual(currentPosition)
    await page.unroute(snapshotUrl)
    blockLive = true
    await Promise.all(liveSockets.map(socket => socket.close({ code: 1012, reason: 'Test outage' })))
    await expect(page.locator('.map-update')).toContainText('10s')
  }
  expect((await page.request.put(root + `/vehicles/${vehicle.id}`, { headers, data: {
    name: vehicle.name, plate: vehicle.plate, type: 'pickup', unitId: unit.id, isActive: true, expectedVersion: vehicle.version,
  } })).ok()).toBe(true)
  // A changed vehicle reaches the marker through the ten-second poll, without manual refresh.
  await page.clock.fastForward(10_000)
  await expect(page.locator('.operation-pin.driver .lucide-pickup-truck')).toHaveCount(1)
  await expect(page.locator('.operation-pin.driver')).toHaveAttribute('aria-label', /Caminhonete/)
  await expect(page.getByText('Localização simulada', { exact: true })).toBeVisible()
  if (realtime) {
    expect((await page.request.put(root + `/shifts/${shift.id}/position`, { headers, data: {
      latitude: -25.430, longitude: -49.275, accuracy: 6, capturedAt: new Date().toISOString(), isMocked: true,
    } })).ok()).toBe(true)
    await expect.poll(markerPosition).toEqual(currentPosition)
    blockLive = false
    await page.clock.fastForward(10_000)
    await expect(page.locator('.map-update')).toContainText('Em tempo real')
    await expect.poll(markerPosition).not.toEqual(currentPosition)
  }
  await mkdir(resolve('../../work/qa'), { recursive: true })
  await page.screenshot({ path: resolve(`../../work/qa/mapa-cargas-${realtime ? 'signalr' : 'contingencia'}.png`), fullPage: true })
  await page.route('**/api/v1/tenants/*/operation-map*', route => route.fulfill({ status: 503, json: { title: 'Unavailable' } }))
  await page.getByRole('button', { name: 'Atualizar', exact: true }).click()
  await expect(page.getByRole('alert')).toBeVisible()
  await expect(page.locator('.operation-pin.driver')).toHaveCount(1)
  await expect(cargo).toContainText('2 cheios · 1 vazio')
  await expect(cargo).toContainText('Reservados: 1 cheio · 0 vazios')
  await mkdir(resolve('../../work/qa'), { recursive: true })
  await page.screenshot({ path: resolve('../../work/qa/mapa-operacao-desktop.png'), fullPage: true })
  await page.setViewportSize({ width: 390, height: 844 })
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await expect(cargo).toContainText('2 cheios · 1 vazio')
  await page.screenshot({ path: resolve('../../work/qa/mapa-operacao-mobile.png'), fullPage: true })
  expect(errors).toEqual([])
})
