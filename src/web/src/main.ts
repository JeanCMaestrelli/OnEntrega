import { createApp } from 'vue'
import { uppercase } from './directives/uppercase'
import App from './App.vue'
import { router } from './router'
import { clearSession } from './session'
import '@fontsource/manrope/latin-400.css'
import '@fontsource/manrope/latin-500.css'
import '@fontsource/manrope/latin-600.css'
import '@fontsource/manrope/latin-700.css'
import '@fontsource/manrope/latin-800.css'
import './style.css'
import './workspace.css'
import './dialogs.css'

window.addEventListener('session-expired', () => {
  const entry = router.currentRoute.value.path.startsWith('/adm') ? '/adm' : '/entrar'
  clearSession()
  if (router.currentRoute.value.path !== entry) void router.replace(`${entry}?expired=1`)
})
createApp(App).directive('uppercase', uppercase).use(router).mount('#app')
