<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Eye, EyeOff, ShieldCheck, MapPin, PackageCheck, Truck } from '@lucide/vue'
import { defaultRoute, signIn } from '../session'
import { errorMessage } from '../api'
import { formatPhone } from '../phone'
import Notice from '../components/Notice.vue'
const email = ref(''), password = ref(''), visible = ref(false), busy = ref(false), error = ref('')
const route = useRoute(), router = useRouter()
const isAdmin = computed(() => route.meta.adminLogin === true)
if (route.query.connection) error.value = 'Não foi possível conectar à central. Confira sua conexão e tente novamente.'
async function submit() {
  busy.value = true; error.value = ''
  try { await signIn(email.value.trim(), password.value, isAdmin.value ? 'platform' : 'company'); await router.replace(defaultRoute()) }
  catch (e) { error.value = errorMessage(e) }
  finally { busy.value = false }
}
</script>

<template>
  <div class="login-layout">
    <section class="login-form-side">
      <a href="/" class="brand"><span class="brand-mark"><svg viewBox="0 0 32 32" aria-hidden="true"><path d="M7 8h9l8 8-8 8H7l8-8z" /></svg></span><span>On<span class="brand-light">Entrega</span></span></a>
      <div class="login-form-wrap">
        <span class="eyebrow">{{ isAdmin ? 'ADMINISTRAÇÃO ONENTREGA' : 'CENTRAL DE DISTRIBUIÇÃO' }}</span><h1>{{ isAdmin ? 'Acesso da Plataforma' : 'Bom ter você por aqui.' }}</h1><p class="login-description">{{ isAdmin ? 'Entre com sua conta de administração ou suporte.' : 'Entre para cuidar da sua operação.' }}</p>
        <Notice v-if="route.query.expired && !error" kind="success" message="Sua sessão terminou. Entre novamente para continuar." />
        <Notice v-if="route.query.passwordChanged && !error" kind="success" message="Senha alterada. Entre com sua nova senha." />
        <Notice :message="error" />
        <form class="form" @submit.prevent="submit">
          <label v-if="isAdmin">E-mail<input v-model="email" type="email" autocomplete="username" placeholder="contato@example.invalid" required maxlength="256" :disabled="busy" autofocus /></label>
          <label v-else>Celular<input :value="email" @input="email = formatPhone(($event.target as HTMLInputElement).value)" type="tel" inputmode="tel" autocomplete="username" placeholder="(DD) 99999-9999" pattern="\([1-9][0-9]\) 9[0-9]{4}-[0-9]{4}" required maxlength="15" :disabled="busy" autofocus /></label>
          <label>Senha<span class="password-field"><input v-model="password" :type="visible ? 'text' : 'password'" autocomplete="current-password" placeholder="Sua senha" required :disabled="busy" /><button type="button" class="icon-button" :aria-label="visible ? 'Ocultar senha' : 'Mostrar senha'" @click="visible = !visible"><EyeOff v-if="visible" :size="19" /><Eye v-else :size="19" /></button></span></label>
          <button class="button primary login-submit" :disabled="busy">{{ busy ? 'Entrando…' : isAdmin ? 'Entrar na administração' : 'Entrar na central' }}</button>
        </form>
        <p class="login-help">Precisa de acesso ou esqueceu sua senha?<br />Fale com o responsável pelo seu cadastro.</p>
      </div>
      <footer class="login-footer"><ShieldCheck :size="16" /> Seu acesso é pessoal e protegido.</footer>
    </section>
    <section class="login-story" aria-label="Sobre o OnEntrega">
      <div class="story-tag"><span /> MAIS PERTO DE CADA ENTREGA</div>
      <h2>Sua operação<br />mais ágil e eficiente.</h2><p>Da base até a porta do cliente,<br />cada movimento conta.</p>
      <div class="route-art" aria-hidden="true">
        <svg class="route-line" viewBox="0 0 480 270"><path d="M60 200H170Q205 200 205 165V100Q205 65 240 65H410" /></svg>
        <div class="art-base"><span class="art-icon"><PackageCheck :size="25" /></span><div><strong>Na base</strong><small>Tudo pronto para sair</small></div></div>
        <div class="art-truck"><Truck :size="26" /></div>
        <div class="art-pin"><MapPin :size="26" /></div>
        <span class="art-ring one" /><span class="art-ring two" />
      </div>
      <div class="story-bottom"><span class="story-line" /><span>Gás, água e uma operação mais próxima.</span></div>
    </section>
  </div>
</template>
