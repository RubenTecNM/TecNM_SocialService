<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { UiButton } from '../../../shared/components'
import { clearSessionMarker } from '../../../shared/utils/sessionCookie'
import { logout } from '../api/authApi'
import { clearSession } from '../../../shared/composables/useSession'

const router = useRouter()
const isLoggingOut = ref(false)
const loginControlUrl = (import.meta.env.VITE_LOGIN_CONTROL_URL || '').trim()

async function endSession(): Promise<void> {
  isLoggingOut.value = true

  try {
    await logout()
  } catch {
    // The local session marker must disappear even if the API is unavailable.
  } finally {
    clearSessionMarker()
    clearSession()
    if (loginControlUrl) {
      window.location.assign(loginControlUrl)
    } else {
      await router.replace({ name: 'login' })
      isLoggingOut.value = false
    }
  }
}

</script>

<template>
  <UiButton variant="secondary" :loading="isLoggingOut" @click="endSession">
    {{ isLoggingOut ? 'Cerrando sesión…' : 'Cerrar sesión' }}
  </UiButton>
</template>
