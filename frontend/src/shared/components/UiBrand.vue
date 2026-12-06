<script setup lang="ts">
import { RouterLink } from 'vue-router'
import tecnmLogo from '../assets/tecnm-isologo.svg'
import type { BrandOptions } from './navigation'

withDefaults(defineProps<BrandOptions>(), {
  title: 'TecNM',
  subtitle: 'Campus Monclova',
  showTitle: true,
  showLogo: true,
  logo: tecnmLogo,
})
</script>

<template>
  <RouterLink v-if="showTitle || showLogo" class="brand" to="/" :aria-label="title">
    <img v-if="showLogo" class="brand-logo" :src="logo" alt="" width="40" height="58">
    <span v-if="showTitle">{{ title }}<small v-if="subtitle">{{ subtitle }}</small></span>
  </RouterLink>
</template>

<style scoped>
.brand { min-width: 0; }
.brand span { overflow-wrap: anywhere; }
.brand-logo { display: block; flex-shrink: 0; width: auto; height: 44px; object-fit: contain; }
:global([data-theme="dark"]) .brand-logo { filter: brightness(0) invert(1); }
</style>
