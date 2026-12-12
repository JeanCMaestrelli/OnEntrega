import { test, expect } from '@playwright/test'
import { randomUUID } from 'node:crypto'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'
import type { Customer, CustomerPage, Order } from '../src/types'

test('Customer address location is reviewed, saved once and inherited without a new lookup', async ({ page, playwright }) => {
  const password = 'Test-Only-Strong-Password-2026!'
  const platform = await playwright.request.newContext({ baseURL: process.env.E2E_BASE_URL ?? 'https://localhost:7243', ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Test-Client-IP': '10.96.0.1' } })
  let tenant: string
  try {
    const headers = { 'X-CSRF-TOKEN': (await (await platform.get('/api/v1/auth/csrf')).json()).token }
    expect((await platform.post('/api/v1/auth/login?useCookies=true', { headers, data: { email: 'platform@test.invalid', password } })).ok()).toBe(true)
    headers['X-CSRF-TOKEN'] = (await (await platform.get('/api/v1/auth/csrf')).json()).token
    const user = await platform.post('/api/v1/platform/users', { headers, data: { name: 'RESPONSAVEL ENDERECOS', phoneNumber: '41998880601', password } })
    expect(user.ok()).toBe(true)
    const company = await platform.post('/api/v1/platform/tenants', { headers, data: { name: 'EMPRESA ENDERECOS', legalName: 'EMPRESA ENDERECOS LTDA', ownerUserId: (await user.json()).id, unitName: 'BASE CENTRAL', unitAddress: 'RUA TESTE, 10' } })
    expect(company.ok()).toBe(true); tenant = (await company.json()).id
  } finally { await platform.dispose() }
  const root = `/api/v1/tenants/${tenant}`
  await page.route('https://viacep.com.br/ws/*/json/', route => route.fulfill({ json: { cep: '01001-000', logradouro: 'Praça da Sé', bairro: 'Sé', localidade: 'São Paulo', uf: 'SP' } }))
  await page.route('https://tiles.openfreemap.org/styles/liberty', route => route.fulfill({ json: { version: 8, sources: {}, layers: [{ id: 'background', type: 'background', paint: { 'background-color': '#e9f0ed' } }] } }))
  await page.route(`**${root}/customers/address-location/config`, route => route.fulfill({ json: { geocodingAvailable: true } }))
  let searches = 0, fail = false, noMatch = false
  await page.route(`**${root}/customers/address-location/search`, async route => {
    searches++
    expect(route.request().postDataJSON().street).toBe('PRAÇA DA SÉ')
    await route.fulfill(fail ? { status: 503, json: { title: 'Busca temporariamente indisponível.' } }
      : { json: noMatch ? [] : [{ latitude: -23.5504, longitude: -46.6339, address: 'Praça da Sé, São Paulo', precision: 'building', postalCode: '01001-000' }] })
  })
  const errors: string[] = []; page.on('pageerror', error => errors.push(error.message))
  await page.setExtraHTTPHeaders({ 'X-Test-Client-IP': '10.96.0.2' })
  await page.goto('/entrar'); await page.getByLabel('Celular', { exact: true }).fill('41998880601'); await page.getByLabel('Senha', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Entrar na central' }).click()
  await page.getByRole('link', { name: 'Clientes', exact: true }).click()
  await page.getByRole('button', { name: 'Novo cliente', exact: true }).click()
  const form = page.getByRole('dialog', { name: 'Novo Cliente', exact: true })
  await form.getByLabel('Nome do cliente', { exact: true }).fill('CLIENTE LOCALIZADO WEB')
  await form.getByLabel('Telefone', { exact: true }).fill('41998880602')
  const address = form.getByRole('group', { name: 'Endereço 1', exact: true })
  await expect(address.getByRole('button', { name: 'Buscar localização do endereço 1' })).toBeDisabled()
  await address.getByLabel('CEP', { exact: true }).fill('01001000')
  await address.getByLabel('Número', { exact: true }).fill('10')
  await expect(address.getByLabel('Rua', { exact: true })).toHaveValue('PRAÇA DA SÉ')
  await address.getByRole('button', { name: 'Buscar localização do endereço 1' }).click()
  const picker = page.getByRole('dialog', { name: 'Localização do Endereço', exact: true })
  await expect(picker.getByRole('button', { name: 'Confirmar Localização', exact: true })).toBeDisabled()
  await picker.getByRole('button', { name: 'Buscar Endereço', exact: true }).click()
  await expect(picker.getByText('CEP 01001-000 · Imóvel encontrado — confira o ponto', { exact: true })).toBeVisible()
  noMatch = true
  await picker.getByRole('button', { name: 'Buscar Endereço', exact: true }).click()
  await expect(picker.getByText('Não encontramos um resultado compatível com o CEP informado. Confira o endereço ou marque o ponto manualmente.', { exact: true })).toBeVisible()
  await expect(picker.getByRole('button', { name: 'Confirmar Localização', exact: true })).toBeDisabled()
  await expect(picker.locator('.operation-pin.destination')).toHaveCount(0)
  noMatch = false
  await picker.getByRole('button', { name: 'Buscar Endereço', exact: true }).click()
  await picker.locator('.maplibregl-canvas').click({ position: { x: 230, y: 150 } })
  await page.keyboard.press('Escape'); await expect(picker).toBeVisible()
  await mkdir(resolve('../../work/qa'), { recursive: true })
  await page.screenshot({ path: resolve('../../work/qa/customer-location-desktop.png'), fullPage: true })
  await page.setViewportSize({ width: 390, height: 844 })
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await expect(picker.getByRole('button', { name: 'Confirmar Localização', exact: true })).toBeInViewport()
  await page.screenshot({ path: resolve('../../work/qa/customer-location-mobile.png'), fullPage: true })
  await picker.getByRole('button', { name: 'Confirmar Localização', exact: true }).click()
  await expect(picker).toHaveCount(0)
  await expect(address.getByText('Localização Confirmada', { exact: true })).toBeVisible()
  await form.getByRole('button', { name: 'Cadastrar cliente', exact: true }).click()
  await expect(form).toHaveCount(0)
  const list: CustomerPage = await (await page.request.get(root + '/customers?search=LOCALIZADO')).json()
  const c: Customer = await (await page.request.get(root + '/customers/' + list.items[0]!.id)).json()
  expect(c.addresses[0]!.location!.provider).toBe('manual')
  const headers = { 'X-CSRF-TOKEN': (await (await page.request.get('/api/v1/auth/csrf')).json()).token }
  const post = async (path: string, data: unknown) => { const r = await page.request.post(root + path, { headers, data }); expect(r.ok(), await r.text()).toBe(true); return r.json() }
  const unit = (await (await page.request.get(root + '/units')).json())[0]
  const product = await post('/products', { code: 'LOCAL20', name: 'AGUA 20L', exchangePrice: 12 })
  const createOrder = async (): Promise<Order> => post('/orders', { operationId: randomUUID(), details: { unitId: unit.id, customerId: c.id, customerAddressId: c.addresses[0]!.id, source: 'whatsapp', paymentTiming: 'on_delivery', paymentMethod: 'pix', items: [{ productId: product.id, mode: 'exchange', quantity: 1, deferredContainerQuantity: 0, expectedProductVersion: product.version }] } })
  const order = await createOrder()
  expect(order.destination!.latitude).toBe(c.addresses[0]!.location!.latitude)
  expect(order.destination!.longitude).toBe(c.addresses[0]!.location!.longitude); expect(searches).toBe(3)
  await page.setViewportSize({ width: 1440, height: 1000 })
  await page.getByRole('button', { name: 'Editar cliente CLIENTE LOCALIZADO WEB', exact: true }).click()
  const edit = page.getByRole('dialog', { name: 'Editar Cliente', exact: true })
  await expect(edit.getByText('Localização Confirmada', { exact: true })).toBeVisible()
  await edit.getByLabel('Número', { exact: true }).fill('99')
  await expect(edit.getByText('Localização Pendente', { exact: true })).toBeVisible()
  await edit.getByRole('button', { name: 'Buscar localização do endereço 1' }).click()
  fail = true
  await picker.getByRole('button', { name: 'Buscar Endereço', exact: true }).click()
  await expect(picker.getByRole('alert')).toContainText('A busca de endereços está indisponível.')
  await picker.getByRole('button', { name: 'Cancelar', exact: true }).click()
  await edit.getByRole('button', { name: 'Salvar alterações', exact: true }).click()
  await expect(edit).toHaveCount(0)
  const pending: Customer = await (await page.request.get(root + '/customers/' + c.id)).json()
  expect(pending.addresses[0]!.location).toBeNull()
  expect((await createOrder()).destination).toBeNull()
  const original: Order = await (await page.request.get(root + '/orders/' + order.id)).json()
  expect(original.destination).toEqual(order.destination); expect(original.address.addressDetails.number).toBe('10')
  expect(errors).toEqual([])
})
