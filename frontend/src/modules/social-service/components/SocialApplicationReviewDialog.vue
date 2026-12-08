<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue'
import { http } from '../../../shared/api/http'
import { problemMessage } from '../../../shared/api/problemDetails'
import { UiAlert, UiBadge, UiButton, UiDialog, UiField } from '../../../shared/components'
import UiFormErrors from '../../../shared/components/UiFormErrors.vue'
import { useFormValidation } from '../../../shared/composables/useFormValidation'
import { getSocialServiceById, reviewSocialServiceApplication } from '../api/socialServiceApi'
import type { SocialServiceDetail } from '../types/socialService'

const open = defineModel<boolean>({ default: false })
const props = defineProps<{ tramiteId: number | null }>()
const emit = defineEmits<{ reviewed: [detail: SocialServiceDetail] }>()

const detail = ref<SocialServiceDetail | null>(null)
const pdfUrl = ref('')
const loading = ref(false)
const submitting = ref(false)
const error = ref('')
const observations = ref('Cumple con requisitos y vigencia IMSS.')
const decision = ref<'approve' | 'reject'>('approve')

const validation = useFormValidation(() => {
  const errors: Record<string, string[]> = {}
  const trimmed = observations.value.trim()
  if (decision.value === 'reject' && !trimmed) {
    errors.rejectionReason = ['Indica el motivo de observación o rechazo de la solicitud.']
  } else if (trimmed.length > 1000) {
    errors.rejectionReason = ['Las observaciones no pueden exceder 1000 caracteres.']
  }
  return errors
})

let requestSeq = 0

function releasePdf(): void {
  if (pdfUrl.value) URL.revokeObjectURL(pdfUrl.value)
  pdfUrl.value = ''
}

watch(
  [open, () => props.tramiteId],
  async () => {
    const seq = ++requestSeq
    releasePdf()
    validation.reset()
    error.value = ''
    detail.value = null
    if (!open.value || !props.tramiteId) return

    loading.value = true
    try {
      const [loadedDetail, pdfRes] = await Promise.all([
        getSocialServiceById(props.tramiteId),
        http.get(`/social-services/${props.tramiteId}/pdf/application`, { responseType: 'blob' }),
      ])
      if (seq !== requestSeq) return
      detail.value = loadedDetail
      observations.value =
        loadedDetail.application?.officeObservations ||
        loadedDetail.application?.rejectionReason ||
        'Cumple con requisitos y vigencia IMSS.'
      pdfUrl.value = URL.createObjectURL(pdfRes.data)
    } catch (failure) {
      if (seq !== requestSeq) return
      error.value = problemMessage(failure, 'No fue posible cargar la solicitud (Anexo XVIII).')
    } finally {
      if (seq === requestSeq) loading.value = false
    }
  },
  { immediate: true },
)

onBeforeUnmount(() => {
  requestSeq++
  releasePdf()
})

async function submit(isAccepted: boolean): Promise<void> {
  if (!detail.value || detail.value.status !== 'requested' || submitting.value || loading.value) return
  error.value = ''
  decision.value = isAccepted ? 'approve' : 'reject'
  if (!validation.validate()) return

  submitting.value = true
  try {
    const updated = await reviewSocialServiceApplication(detail.value.id, {
      isAccepted,
      rejectionReason: isAccepted ? null : observations.value.trim(),
      officeObservations: observations.value.trim() || null,
    })
    emit('reviewed', updated)
    open.value = false
  } catch (failure: any) {
    validation.apply(failure, 'No se pudo dictaminar la solicitud.')
    error.value = problemMessage(failure, 'No se pudo dictaminar la solicitud.')
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <UiDialog
    v-model="open"
    size="full"
    :title="
      detail
        ? `Dictaminar 1. Solicitud (Anexo XVIII) · ${detail.student.controlNumber} — ${detail.student.fullName}`
        : 'Dictaminar 1. Solicitud (Anexo XVIII)'
    "
  >
    <div class="review-content" :aria-busy="loading || submitting">
      <UiFormErrors :validation="validation" />
      <UiAlert v-if="error && !validation.hasErrors.value" tone="danger" role="alert">
        {{ error }}
      </UiAlert>

      <div v-if="detail" class="review-meta-bar">
        <div class="review-meta-info">
          <strong>{{ detail.company.name }}</strong>
          <span>· {{ detail.startDate }} al {{ detail.endDate }}</span>
          <span v-if="detail.application?.dependencyHeadName">
            · Resp.: {{ detail.application.dependencyHeadName }}
          </span>
        </div>
        <div class="review-meta-badges">
          <UiBadge :tone="detail.student.hasValidImss ? 'success' : 'warning'">
            {{ detail.student.hasValidImss ? 'IMSS VIGENTE aprobado' : 'IMSS pendiente de aprobación' }}
          </UiBadge>
          <a
            v-if="pdfUrl"
            :href="pdfUrl"
            :download="`Solicitud_${detail.student.controlNumber}.pdf`"
            class="btn secondary btn--sm"
          >
            Descargar PDF
          </a>
        </div>
      </div>

      <p v-if="loading" role="status">Cargando solicitud (Anexo XVIII)…</p>
      <iframe v-if="pdfUrl" :src="pdfUrl" title="PDF de Solicitud de Servicio Social" class="review-pdf" />

      <UiAlert v-if="detail && detail.status !== 'requested'" tone="info">
        Esta solicitud ya fue dictaminada.
        <template v-if="detail.presentationLetterFolio">
          Folio Carta de Presentación emitido: <strong>{{ detail.presentationLetterFolio }}</strong>.
        </template>
      </UiAlert>

      <UiField
        v-if="detail?.status === 'requested'"
        v-model="observations"
        as="textarea"
        label="Observaciones de Vinculación (obligatorio al rechazar)"
        placeholder="Describe las observaciones del dictamen o el motivo de rechazo..."
        maxlength="1000"
        v-bind="validation.field('rejectionReason', 'Observaciones de Vinculación')"
        :disabled="submitting"
      />
    </div>

    <template #footer>
      <div class="review-actions">
        <UiButton variant="secondary" :disabled="submitting" @click="open = false">
          Cerrar
        </UiButton>
        <template v-if="detail?.status === 'requested'">
          <UiButton
            variant="danger"
            :disabled="loading || submitting"
            :loading="submitting && decision === 'reject'"
            @click="submit(false)"
          >
            Rechazar con Observaciones
          </UiButton>
          <UiButton
            variant="primary"
            :disabled="loading || submitting"
            :loading="submitting && decision === 'approve'"
            @click="submit(true)"
          >
            Aprobar Solicitud
          </UiButton>
        </template>
      </div>
    </template>
  </UiDialog>
</template>

<style scoped>
.review-content {
  display: grid;
  gap: 0.85rem;
}

.review-meta-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
  flex-wrap: wrap;
  padding: 0.55rem 0.75rem;
  border-radius: 8px;
  border: 1px solid var(--color-border);
  background: var(--surface-toolbar);
  font-size: 0.84rem;
}

.review-meta-info {
  display: flex;
  align-items: center;
  gap: 0.4rem;
  flex-wrap: wrap;
  color: var(--color-text-secondary);
}

.review-meta-info strong {
  color: var(--color-text-primary);
}

.review-meta-badges {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  flex-wrap: wrap;
}

.review-pdf {
  width: 100%;
  height: min(58dvh, 40rem);
  border: 1px solid var(--color-border);
  border-radius: 8px;
}

.review-actions {
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: 0.75rem;
  width: 100%;
}

@media (max-width: 600px) {
  .review-pdf {
    height: min(46dvh, 340px);
  }

  .review-actions {
    flex-direction: column-reverse;
    align-items: stretch;
    gap: 0.5rem;
  }
}
</style>
