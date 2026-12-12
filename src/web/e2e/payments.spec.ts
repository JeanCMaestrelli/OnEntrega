import { test, expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'

test('pendências financeiras e recipientes ficam visíveis e são baixados separadamente', async ({ page, playwright }) => {
  test.setTimeout(120_000)
  const origin = process.env.E2E_BASE_URL ?? 'https://localhost:7243'
  const password = 'Test-Only-Strong-Password-2026!'
  const phone = '41998880701', driverPhone = '41998880702'
  const platform = await playwright.request.newContext({ baseURL: origin, ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.105.0.1' } })
  let company: string
  try {
    const h = { 'X-CSRF-TOKEN': (await (await platform.get('/api/v1/auth/csrf')).json()).token }
    expect((await platform.post('/api/v1/auth/login?useCookies=true', { headers: h, data: { email: 'platform@test.invalid', password } })).ok()).toBe(true)
    h['X-CSRF-TOKEN'] = (await (await platform.get('/api/v1/auth/csrf')).json()).token
    const registration = await platform.post('/api/v1/platform/users', { headers: h, data: { name: 'DONO RECEBIMENTOS', phoneNumber: phone, password } })
    expect(registration.ok(), await registration.text()).toBe(true)
    const owner = await registration.json()
    const created = await platform.post('/api/v1/platform/tenants', { headers: h, data: { name: 'RECEBIMENTOS WEB', legalName: 'RECEBIMENTOS WEB LTDA', ownerUserId: owner.id, unitName: 'BASE RECEBIMENTOS', unitAddress: 'RUA TESTE, 10' } })
    expect(created.status(), await created.text()).toBe(201); company = (await created.json()).id
  } finally { await platform.dispose() }
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': '10.105.0.2' })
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
  await post('/members/register', { name: 'ENTREGADOR FIADO', phoneNumber: driverPhone, password, roleId: roles.find((r: { name: string }) => r.name === 'Entregador').id, allUnits: false, unitIds: [unit.id] })
  const moto = await post('/vehicles', { name: 'MOTO RECEBIMENTOS', plate: 'REC6A01', type: 'motorcycle', unitId: unit.id })
  const product = await post('/products', { code: 'GAS13', name: 'GAS 13KG', exchangePrice: 120 })
  const customer = await post('/customers', { name: 'CLIENTE FIADO', phoneNumber: '41990001601', allowPayLater: true, allowContainerReturnLater: true,
    addresses: [{ label: 'CASA', isPrimary: true, addressDetails: { postalCode: '80000000', street: 'RUA TESTE', number: '10', neighborhood: 'CENTRO', city: 'CURITIBA', state: 'PR' } }] })
  const order = await post('/orders', { operationId: randomUUID(), details: { unitId: unit.id, customerId: customer.id, customerAddressId: customer.addresses[0].id, source: 'phone', paymentTiming: 'on_delivery', paymentMethod: 'pix', items: [{ productId: product.id, mode: 'exchange', quantity: 2, deferredContainerQuantity: 0, expectedProductVersion: product.version }] } })
  const driver = await playwright.request.newContext({ baseURL: origin, ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.105.0.3' } })
  try {
    const dh = { 'X-CSRF-TOKEN': (await (await driver.get('/api/v1/auth/csrf')).json()).token }
    expect((await driver.post('/api/v1/auth/company-login?useCookies=true', { headers: dh, data: { phoneNumber: driverPhone, password } })).ok()).toBe(true)
    dh['X-CSRF-TOKEN'] = (await (await driver.get('/api/v1/auth/csrf')).json()).token
    const driverPost = async (path: string, data: unknown) => { const r = await driver.post(base + path, { headers: dh, data }); expect(r.ok(), await r.text()).toBe(true); return r.json() }
    const shift = await driverPost('/shifts', { operationId: randomUUID(), unitId: unit.id, vehicleId: moto.id })
    await post('/inventory/movements', { operationId: randomUUID(), unitId: unit.id, productId: product.id, kind: 'entry', fullQuantity: 2, emptyQuantity: 0, reason: 'INICIAL', expectedVersion: 0 })
    await post(`/shifts/${shift.id}/cargo`, { operationId: randomUUID(), productId: product.id, kind: 'load', fullQuantity: 2, emptyQuantity: 0, reason: 'CARGA INICIAL', expectedCargoVersion: 0, expectedStockVersion: 1 })
    const assigned = await post(`/orders/${order.id}/assign`, { operationId: randomUUID(), shiftId: shift.id, expectedVersion: 1 })
    const trip = assigned.dispatches[0]
    await driverPost(`/orders/${order.id}/dispatches/${trip.id}/start`, { operationId: randomUUID(), expectedVersion: 1, occurredAt: new Date().toISOString() })
    await driverPost(`/orders/${order.id}/dispatches/${trip.id}/complete`, { operationId: randomUUID(), expectedVersion: 2, occurredAt: new Date().toISOString(), items: [{ orderItemId: trip.items[0].id, deliveredQuantity: 2, collectedQuantity: 0 }], paidAmount: 0, paymentMethod: 'unspecified' })
  } finally { await driver.dispose() }

  await page.goto(`/empresa/${company}/pedidos`)
  await page.getByRole('button', { name: /Pagamentos Pendentes/ }).click()
  const row = page.getByRole('row').filter({ hasText: 'CLIENTE FIADO' })
  await expect(row).toContainText('Entregue')
  await expect(row.getByRole('button', { name: /Pagamento Pendente/ })).toHaveAccessibleName(/240,00/)
  await expect(row.getByRole('button', { name: /Pagamento Pendente/ })).toHaveText('')
  await expect(row.getByRole('button', { name: /Pagamento Pendente/ })).toHaveAttribute('title', /240,00/)
  await expect(row.getByRole('button', { name: /Recipientes a Devolver/ })).toHaveAccessibleName(/2 recipientes/)
  await expect(row.getByRole('button', { name: /Recipientes a Devolver/ })).toHaveText('')
  await mkdir(resolve('../../work/qa'), { recursive: true })
  await page.screenshot({ path: resolve('../../work/qa/pending-orders-desktop.png'), fullPage: true, animations: 'disabled' })
  await row.getByRole('button', { name: /Pagamento Pendente/ }).click()
  const dialog = page.getByRole('dialog', { name: 'Pagamentos do Cliente', exact: true })
  await expect(dialog).toBeVisible()
  await dialog.getByRole('button', { name: 'Receber pagamento do pedido #000001', exact: true }).click()
  const form = page.getByRole('dialog', { name: 'Registrar Recebimento', exact: true })
  await form.getByLabel('Valor recebido (R$)', { exact: true }).fill('100,00')
  await form.getByLabel('Observação do recebimento', { exact: true }).fill('PAGAMENTO PARCIAL NA CENTRAL')
  await page.keyboard.press('Escape')
  await expect(form).toBeVisible()
  await page.mouse.click(4, 4)
  await expect(form).toBeVisible()
  await page.setViewportSize({ width: 390, height: 844 })
  await expect(form.getByRole('button', { name: 'Confirmar recebimento', exact: true })).toBeInViewport()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.screenshot({ path: resolve('../../work/qa/pending-payment-mobile.png'), fullPage: true, animations: 'disabled' })
  // Lose the first reply after it commits: retry must reuse its operation UUID.
  let lost = false
  await page.route(`**${base}/orders/${order.id}/payments`, async route => {
    if (!lost) { lost = true; await route.fetch(); await route.abort() } else await route.continue()
  })
  await form.getByRole('button', { name: 'Confirmar recebimento', exact: true }).click()
  await expect(form.getByLabel('Valor recebido (R$)', { exact: true })).toBeDisabled()
  await form.getByRole('button', { name: 'Tentar novamente', exact: true }).click()
  await expect(dialog.getByText('Recebimento registrado. O saldo do cliente foi atualizado.', { exact: true })).toBeVisible()
  await expect(dialog.getByRole('row').filter({ hasText: '#000001' })).toContainText('140,00')
  await dialog.getByRole('button', { name: 'Cancelar', exact: true }).click()
  await expect(row.getByRole('button', { name: /Pagamento Pendente/ })).toHaveAccessibleName(/140,00/)

  await page.setViewportSize({ width: 1440, height: 1000 })
  await page.goto(`/empresa/${company}/clientes`)
  await page.getByRole('combobox', { name: 'Filtrar clientes por pendência' }).selectOption('payment')
  const customerRow = page.getByRole('row').filter({ hasText: 'CLIENTE FIADO' })
  await expect(customerRow.getByRole('button', { name: 'Pagamento pendente de CLIENTE FIADO', exact: true })).toContainText('140,00')
  await customerRow.getByRole('button', { name: 'Pagamentos de CLIENTE FIADO', exact: true }).click()
  await dialog.getByRole('button', { name: 'Receber pagamento do pedido #000001', exact: true }).click()
  await form.getByLabel('Observação do recebimento', { exact: true }).fill('QUITACAO DO SALDO')
  await form.getByRole('button', { name: 'Confirmar recebimento', exact: true }).click()
  await expect(dialog.getByText('Nenhum pedido com pagamento pendente nesta filial.', { exact: true })).toBeVisible()
  await dialog.getByRole('button', { name: 'Recebimentos na Central', exact: true }).click()
  await expect(dialog.getByRole('row').filter({ hasText: 'PAGAMENTO PARCIAL NA CENTRAL' })).toHaveCount(1)
  await expect(dialog.getByRole('row').filter({ hasText: 'QUITACAO DO SALDO' })).toHaveCount(1)
  await dialog.getByRole('button', { name: 'Cancelar', exact: true }).click()
  await expect(customerRow).toHaveCount(0)

  await page.goto(`/empresa/${company}/pedidos`)
  await page.getByRole('button', { name: /Recipientes a Devolver/ }).click()
  await row.getByRole('button', { name: /Recipientes a Devolver/ }).click()
  const containers = page.getByRole('dialog', { name: 'Extrato de Recipientes', exact: true })
  await expect(containers.getByText('Exibindo somente os recipientes deste pedido.', { exact: false })).toBeVisible()
  await containers.getByRole('button', { name: /Receber recipientes de GAS 13KG/ }).click()
  const returns = page.getByRole('dialog', { name: 'Receber Recipientes', exact: true })
  await returns.getByLabel('Motivo / Observação', { exact: true }).fill('RECIPIENTES RECEBIDOS NA CENTRAL')
  await returns.getByRole('button', { name: 'Confirmar devolução', exact: true }).click()
  await expect(containers.getByText('Devolução registrada e vazios recebidos no estoque da filial.', { exact: true })).toBeVisible()
  await containers.getByRole('button', { name: 'Cancelar', exact: true }).click()
  await expect(row).toHaveCount(0)
  await page.getByRole('combobox', { name: 'Filtrar pedidos por pendência' }).selectOption('all')
  await expect(row.getByRole('img', { name: 'Pagamento e recipientes em dia', exact: true })).toBeVisible()
  await expect(row).toContainText('Entregue')
  await row.getByRole('button', { name: 'Detalhes do pedido #000001', exact: true }).click()
  const details = page.getByRole('dialog', { name: 'Pedido #000001', exact: true })
  await expect(details.getByText('Pagamento e recipientes em dia', { exact: true })).toBeVisible()
  await details.getByRole('button', { name: 'Consultar recebimentos', exact: true }).click()
  await expect(dialog).toBeVisible()
  await dialog.getByRole('button', { name: 'Cancelar', exact: true }).click()
  await expect(details).toBeVisible()
})
