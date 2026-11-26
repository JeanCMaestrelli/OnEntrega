import type { ObjectDirective } from 'vue'

type TextField = HTMLInputElement | HTMLTextAreaElement
function normalize(input: TextField) {
  if (input instanceof HTMLInputElement && input.type !== 'text') return
  const previous = input.value
  const upper = previous.toLocaleUpperCase('pt-BR')
  if (previous === upper) return
  const start = input.selectionStart, end = input.selectionEnd
  input.value = upper
  if (document.activeElement === input && start !== null && end !== null)
    input.setSelectionRange(previous.slice(0, start).toLocaleUpperCase('pt-BR').length, previous.slice(0, end).toLocaleUpperCase('pt-BR').length)
}
const listeners = new WeakMap<TextField, EventListener>()
export const uppercase: ObjectDirective<TextField> = {
  mounted(input) {
    const listener: EventListener = event => { if (!(event instanceof InputEvent) || !event.isComposing) normalize(input) }
    input.addEventListener('input', listener, true)
    listeners.set(input, listener)
    const previous = input.value
    normalize(input)
    if (previous !== input.value) input.dispatchEvent(new Event('input', { bubbles: true }))
  },
  updated(input) {
    const previous = input.value
    normalize(input)
    if (previous !== input.value) input.dispatchEvent(new Event('input', { bubbles: true }))
  },
  unmounted(input) {
    const listener = listeners.get(input)
    if (listener) input.removeEventListener('input', listener, true)
    listeners.delete(input)
  },
}
