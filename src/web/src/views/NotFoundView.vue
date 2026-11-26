<script setup lang="ts">
import { MapPin } from '@lucide/vue'
import { defaultRoute } from '../session'
</script>
<template><main class="not-found"><span class="choice-icon"><MapPin :size="30" /></span><span class="eyebrow">PÁGINA NÃO ENCONTRADA</span><h1>Este endereço saiu da rota.</h1><p>Confira o endereço ou volte para sua central.</p><RouterLink :to="defaultRoute()" class="button primary">Voltar para o início</RouterLink></main></template>
