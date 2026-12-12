import { test, expect } from '@playwright/test'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'

test('map route draws a street itinerary, limits recalculation and clears stale or changed selections', async ({ page }) => {
  test.setTimeout(60_000)
  // Synthetic operation and provider response: this test never sends customer or driver coordinates outside the test host.
  const tenant = process.env.E2E_TENANT_A!, orderId = '40000000-0000-4000-8000-000000000001', shiftId = '40000000-0000-4000-8000-000000000002'
  const otherShift = '40000000-0000-4000-8000-000000000003', unitId = '40000000-0000-4000-8000-000000000004'
  const destination = { latitude: -25.43, longitude: -49.275 }
  let origin = { latitude: -25.425, longitude: -49.281 }, capturedAt = new Date().toISOString(), routeCalls = 0, fail = false
  const errors: string[] = []; page.on('pageerror', e => errors.push(e.message))
  await page.route('https://tiles.openfreemap.org/styles/liberty', route => route.fulfill({ json: { version: 8, sources: {}, layers: [{ id: 'background', type: 'background', paint: { 'background-color': '#e9f0ed' } }] } }))
  await page.route('**/operation-map/live**', route => route.fulfill({ status: 503 }))
  await page.routeWebSocket('**/operation-map/live?*', socket => socket.close())
  await page.route(`**/api/v1/tenants/${tenant}/operation-map?*`, route => route.fulfill({ json: snapshot() }))
  await page.route(`**/api/v1/tenants/${tenant}/operation-map`, route => route.fulfill({ json: snapshot() }))
  function snapshot() { return {
    generatedAt: capturedAt, unitId, units: [{ id: unitId, name: 'BASE DE TESTE' }], canReadDrivers: true, geocodingAvailable: false, routingAvailable: true, totalOrders: 1, totalDrivers: 2,
    orders: [{ id: orderId, number: 123, customerName: 'CLIENTE DE TESTE', address: 'ENDERECO DE TESTE', status: 'pending', version: 1, destinationVersion: 1, destination, trips: [], unassignedQuantity: 1 }],
    drivers: [shiftId, otherShift].map((id, i) => ({ shiftId: id, name: `ENTREGADOR ${i + 1}`, vehicle: `MOTO ${i + 1}`, status: 'open', position: origin, capturedAt, accuracy: 5, isMocked: true, vehicleType: 'motorcycle', cargo: [] })),
  } }
  await page.route(`**/orders/${orderId}/route`, async route => {
    routeCalls++
    expect(Object.keys(route.request().postDataJSON())).toEqual(['shiftId'])
    if (fail) { await route.fulfill({ status: 503, json: { title: 'Serviço de rotas indisponível.' } }); return }
    await route.fulfill({ json: {
      orderId, shiftId: route.request().postDataJSON().shiftId, origin, destination, originCapturedAt: capturedAt, calculatedAt: capturedAt, mode: 'motorcycle', distanceMeters: 1750, durationSeconds: 245,
      coordinates: [[[origin.longitude, origin.latitude], [origin.longitude, destination.latitude], [destination.longitude, destination.latitude]]],
    } })
  })
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': '10.97.0.2' })
  await page.goto('/entrar'); await page.getByLabel('Celular', { exact: true }).fill('41900000001'); await page.getByLabel('Senha', { exact: true }).fill('Test-Only-Strong-Password-2026!')
  await page.getByRole('button', { name: 'Entrar na central' }).click()
  // Other scenarios can legitimately give this user more than one company.
  await expect(page).not.toHaveURL(/\/entrar$/)
  await page.clock.install()
  await page.goto(`/empresa/${tenant}/mapa`)
  const controls = page.getByRole('region', { name: 'Rota até a entrega' })
  await expect(controls).toBeVisible()
  await expect(controls.getByRole('button', { name: 'Exibir Rota', exact: true })).toBeDisabled()
  await controls.getByLabel('Pedido da rota').selectOption(orderId)
  await controls.getByLabel('Entregador da rota').selectOption(shiftId)
  expect(routeCalls).toBe(0)
  await controls.getByRole('button', { name: 'Exibir Rota', exact: true }).click()
  await expect(controls).toContainText('1,8 km · 5 min')
  await expect(controls).toContainText('Estimativa sem trânsito em tempo real')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await page.clock.runFor(800)
  await mkdir(resolve('../../work/qa'), { recursive: true })
  await page.screenshot({ path: resolve('../../work/qa/mapa-rota-desktop.png'), fullPage: true })
  // New fixes are applied without immediately recalculating the provider itinerary.
  origin = { latitude: -25.423, longitude: -49.281 }; capturedAt = new Date(Date.parse(capturedAt) + 1000).toISOString()
  await page.getByRole('button', { name: 'Atualizar', exact: true }).click()
  await page.clock.fastForward(10_000); expect(routeCalls).toBe(1)
  await page.clock.fastForward(25_000)
  await expect.poll(() => routeCalls).toBe(2)
  await expect(controls.getByRole('button', { name: 'Recalcular', exact: true })).toBeEnabled()
  await controls.getByLabel('Entregador da rota').selectOption(otherShift)
  await expect(controls.locator('.map-route-summary')).toHaveCount(0)
  await expect(controls.getByRole('button', { name: 'Exibir Rota', exact: true })).toBeEnabled()
  fail = true
  await controls.getByRole('button', { name: 'Exibir Rota', exact: true }).click()
  await expect(controls).toContainText('O serviço de rotas está indisponível.')
  await expect(page.locator('.operation-pin.driver')).toHaveCount(2)
  fail = false
  await controls.getByRole('button', { name: 'Exibir Rota', exact: true }).click()
  await expect(controls).toContainText('1,8 km')
  await page.setViewportSize({ width: 390, height: 844 })
  await page.clock.runFor(300)
  await expect(page.locator('#app-sidebar')).not.toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.screenshot({ path: resolve('../../work/qa/mapa-rota-mobile.png'), fullPage: true })
  const canvas = page.locator('.operation-map-main .maplibregl-canvas')
  expect((await canvas.boundingBox())!.height).toBeGreaterThanOrEqual(280)
  await canvas.scrollIntoViewIfNeeded()
  await page.screenshot({ path: resolve('../../work/qa/mapa-rota-mobile-percurso.png'), fullPage: true })
  await controls.getByRole('button', { name: 'Limpar rota', exact: true }).click()
  const before = routeCalls
  await page.clock.fastForward(45_000); expect(routeCalls).toBe(before)
  await page.clock.fastForward(50_000)
  await expect(controls).toContainText('Aguardando GPS recente do entregador.')
  await expect(controls.getByRole('button', { name: 'Exibir Rota', exact: true })).toBeDisabled()
  expect(errors).toEqual([])
})
