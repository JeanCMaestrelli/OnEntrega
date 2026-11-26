import { test, expect } from '@playwright/test'

test('host da central aplica a política de segurança sem bloquear o login e impede script inline', async ({ page }) => {
  const violations: string[] = []
  page.on('console', message => {
    if (message.type() === 'error' && /Content Security Policy/i.test(message.text())) violations.push(message.text())
  })
  const response = await page.goto('/entrar')
  expect(response?.headers()['x-content-type-options']).toBe('nosniff')
  expect(response?.headers()['x-frame-options']).toBe('DENY')
  expect(response?.headers()['content-security-policy']).toContain("frame-ancestors 'none'")
  await expect(page.getByRole('heading', { name: 'Bom ter você por aqui.' })).toBeVisible()
  await page.evaluate(() => document.fonts.ready)
  expect(violations).toEqual([])

  const blocked = await page.evaluate(() => new Promise<{ directive: string; uri: string }>(resolve => {
    document.addEventListener('securitypolicyviolation', event => {
      resolve({ directive: event.effectiveDirective, uri: event.blockedURI })
    }, { once: true })
    const script = document.createElement('script')
    script.textContent = "document.documentElement.dataset.inlineExecution = 'executed'"
    document.head.append(script)
  }))
  expect(blocked.directive).toBe('script-src-elem')
  expect(blocked.uri).toBe('inline')
  expect(await page.evaluate(() => document.documentElement.dataset.inlineExecution)).toBeUndefined()

  const denied = await page.request.get('/api/v1/platform/users')
  expect(denied.status()).toBe(401)
  expect(denied.headers()['cache-control']).toBe('no-store')
})
