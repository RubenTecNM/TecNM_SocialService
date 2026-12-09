<script setup lang="ts">
import { problemMessage } from '../../../shared/api/problemDetails'
import { watch as watchValidation } from 'vue'
import { useFormValidation } from '../../../shared/composables/useFormValidation'
import { useRealtimeRefresh } from '../../../shared/composables/useRealtime'
import { validateFields, optionalEmail } from '../../../shared/utils/validationRules'
import UiFormErrors from '../../../shared/components/UiFormErrors.vue'
import DocumentViewerModal from '../../expedients/components/DocumentViewerModal.vue'

import { computed, onMounted, reactive, ref } from 'vue'
import { UiAlert, UiBadge, UiBasePage, UiButton, UiCard, UiField } from '../../../shared/components'
import {
  getMyEligibility,
  getMyImssBlob,
  getMyStudentProfile,
  updateMyContact,
  uploadMyImssFile,
} from '../api/studentsApi'
import type { StudentDetail, StudentEligibility, StudentShift } from '../types/students'

const imssPreviewOpen = ref(false)
const profile = ref<StudentDetail | null>(null)
const eligibility = ref<StudentEligibility | null>(null)
const isLoading = ref(true)
const isSavingContact = ref(false)
const isUploadingImss = ref(false)
const errorMessage = ref('')
const successMessage = ref('')
const selectedImssFile = ref<File | null>(null)

const contactForm = reactive<{
  phoneNumber: string
  institutionalEmail: string
  currentSemester: number
  shift: StudentShift
  gender: '' | 'M' | 'F'
  hasDisability: boolean
  disabilityDescription: string
  curp: string
}>({
  phoneNumber: '',
  institutionalEmail: '',
  currentSemester: 6,
  shift: 'morning',
  gender: '',
  hasDisability: false,
  disabilityDescription: '',
  curp: '',
})

const fullName = computed(() => {
  if (!profile.value) return ''
  return [
    profile.value.firstName,
    profile.value.firstSurname,
    profile.value.secondSurname,
  ]
    .filter(Boolean)
    .join(' ')
})

async function loadProfile(): Promise<void> {
  isLoading.value = true
  errorMessage.value = ''
  try {
    const [data, elig] = await Promise.all([
      getMyStudentProfile(),
      getMyEligibility().catch(() => null),
    ])
    profile.value = data
    eligibility.value = elig
    contactForm.phoneNumber = data.phoneNumber || ''
    contactForm.institutionalEmail = data.institutionalEmail || ''
    contactForm.currentSemester = data.currentSemester
    contactForm.shift = data.shift
    contactForm.gender = data.gender ?? ''
    contactForm.hasDisability = data.hasDisability
    contactForm.disabilityDescription = data.disabilityDescription || ''
    contactForm.curp = data.curp || ''
  } catch (err: any) {
    errorMessage.value =
      problemMessage(err, 'No se pudo cargar la información del expediente del alumno.')
  } finally {
    isLoading.value = false
  }
}

async function handleSaveContact(): Promise<void> {
  if (isSavingContact.value || !contactValidation.validate()) return

  isSavingContact.value = true
  errorMessage.value = ''
  successMessage.value = ''
  try {
    const updated = await updateMyContact({
      phoneNumber: contactForm.phoneNumber.trim() || null,
      institutionalEmail: contactForm.institutionalEmail.trim() || null,
      currentSemester: contactForm.currentSemester,
      shift: contactForm.shift,
      gender: contactForm.gender || null,
      hasDisability: contactForm.hasDisability,
      disabilityDescription: contactForm.hasDisability
        ? contactForm.disabilityDescription.trim() || null
        : null,
      curp: contactForm.curp.trim().toUpperCase() || '',
    })
    profile.value = updated
    successMessage.value = 'Datos de contacto y turno actualizados exitosamente.'
  } catch (err: any) {
    contactValidation.apply(err, 'No se pudo guardar el formulario.')
    errorMessage.value = problemMessage(err, 'Error al actualizar los datos de contacto.')
  } finally {
    isSavingContact.value = false
  }
}

function handleFileChange(event: Event): void {
  const input = event.target as HTMLInputElement
  selectedImssFile.value = input.files?.[0] ?? null
}

async function handleUploadImss(): Promise<void> {
  if (!selectedImssFile.value || isUploadingImss.value) return
  isUploadingImss.value = true
  errorMessage.value = ''
  successMessage.value = ''
  try {
    const updated = await uploadMyImssFile(selectedImssFile.value)
    profile.value = updated
    selectedImssFile.value = null
    imssPreviewOpen.value = false
    eligibility.value = await getMyEligibility().catch(() => null)
    successMessage.value =
      'Constancia IMSS cargada. Vinculación debe revisarla y aprobarla.'
  } catch (err: any) {
    errorMessage.value =
      problemMessage(err, 'Error al subir la Constancia de Vigencia del IMSS.')
  } finally {
    isUploadingImss.value = false
  }
}

async function handleViewMyImss(): Promise<void> {
  try {
    const blob = await getMyImssBlob()
    const url = window.URL.createObjectURL(blob)
    window.open(url, '_blank')
  } catch {
    errorMessage.value = 'Aún no hay un archivo PDF de vigencia IMSS disponible para visualizar.'
  }
}

onMounted(() => {
  void loadProfile()
})

useRealtimeRefresh(
  (evt) =>
    evt.tramiteType === 'general' ||
    evt.documentCode === 'IMSS' ||
    evt.eventType === 'tramite.updated',
  async () => {
    if (isSavingContact.value || isUploadingImss.value) return
    const [data, elig] = await Promise.all([
      getMyStudentProfile().catch(() => null),
      getMyEligibility().catch(() => null),
    ])
    if (data) profile.value = data
    if (elig) eligibility.value = elig
  },
)
const contactValidation = useFormValidation(() => {
  const errors = validateFields(contactForm, {
    phoneNumber: { max: 20 },
    institutionalEmail: optionalEmail,
    currentSemester: { required: true, integer: true, min: 1, maxNumber: 15 },
    shift: { required: true, choices: ['morning', 'afternoon', 'night'] },
    disabilityDescription: { max: 150 },
  })
  if (contactForm.hasDisability && !contactForm.disabilityDescription.trim()) {
    errors.disabilityDescription = ['Especifica el tipo de discapacidad.']
  }
  return errors
})
</script>

<template>
  <UiBasePage :fluid="true" class="student-profile-page">
    <header class="exec-header">
      <div class="exec-header__left">
        <div class="exec-eyebrow">
          <span class="exec-badge">EXPEDIENTE DEL ALUMNO</span>
          <span class="exec-period">· Datos escolares, contacto y vigencia IMSS</span>
        </div>
        <h1 class="exec-title">Mi Perfil y Vigencia de Derechos IMSS</h1>
      </div>
    </header>

    <UiAlert v-if="errorMessage && !(contactValidation.hasErrors.value)" tone="danger" class="compact-alert">
      {{ errorMessage }}
    </UiAlert>
    <UiAlert v-if="successMessage" tone="success" class="compact-alert">
      {{ successMessage }}
    </UiAlert>

    <div v-if="isLoading" class="loading-box">Cargando expediente...</div>

    <div v-else-if="profile" class="profile-sections">
      <!-- Tarjeta 1: Datos Académicos y Elegibilidad -->
      <UiCard title="Datos Académicos y Elegibilidad">
        <div class="academic-grid">
          <div class="info-cell">
            <strong class="info-label">No. Control</strong>
            <span class="info-value info-value--strong">{{ profile.controlNumber }}</span>
          </div>
          <div class="info-cell">
            <strong class="info-label">Nombre Completo</strong>
            <span class="info-value info-value--semibold">{{ fullName }}</span>
          </div>
          <div class="info-cell">
            <strong class="info-label">CURP</strong>
            <span class="info-value">{{ profile.curp || 'No registrado' }}</span>
          </div>
          <div class="info-cell">
            <strong class="info-label">Carrera</strong>
            <span class="info-value">{{ profile.careerName }}</span>
          </div>
          <div class="info-cell">
            <strong class="info-label">Semestre / Créditos</strong>
            <span class="info-value">{{ profile.currentSemester }}° Semestre ({{ profile.completedCredits }} créditos)</span>
          </div>
          <div class="info-cell">
            <strong class="info-label">Avance de Créditos</strong>
            <span class="info-value info-value--accent">
              {{ profile.curriculumProgressPercentage }}%
            </span>
          </div>
        </div>

        <div v-if="eligibility" class="eligibility-row">
          <div class="eligibility-item">
            <span class="eligibility-label">Servicio Social:</span>
            <UiBadge :tone="eligibility.socialService.eligible ? 'success' : 'warning'">
              {{ eligibility.socialService.eligible ? 'Elegible' : 'Pendiente requisito' }}
            </UiBadge>
          </div>
          <div class="eligibility-item">
            <span class="eligibility-label">Prácticas Profesionales:</span>
            <UiBadge :tone="eligibility.internship.eligible ? 'success' : 'warning'">
              {{ eligibility.internship.eligible ? 'Elegible' : 'Pendiente requisito' }}
            </UiBadge>
          </div>
        </div>
      </UiCard>

      <!-- Tarjeta 2: Constancia de Vigencia de Derechos del IMSS -->
      <UiCard title="Constancia de Vigencia de Derechos del IMSS (PDF)">
        <div class="imss-header-row">
          <div>
            <p class="imss-copy">
              Adjunta tu Constancia de Vigencia de Derechos del IMSS en formato PDF. Este documento
              también se puede adjuntar directamente al solicitar tu apertura de Servicio Social o
              Carta de Presentación de Prácticas.
            </p>
            <div class="imss-status-row">
              <UiBadge :tone="profile.hasValidImss ? 'success' : 'warning'">
                {{ profile.hasValidImss ? 'Vigencia IMSS aprobada' : profile.imssStatus === 'pending' ? 'Pendiente de revisión' : profile.imssStatus === 'rejected' ? 'Rechazado: consulta observaciones' : profile.imssStatus === 'approved' ? 'Constancia aprobada' : profile.hasImssFile ? 'Archivo histórico: requiere nueva carga' : 'Sin constancia IMSS' }}
              </UiBadge>
              <span v-if="profile.imssValidatedAt" class="imss-updated">
                Actualizado: {{ new Date(profile.imssValidatedAt).toLocaleDateString() }}
              </span>
            </div>
          </div>

          <UiButton v-if="profile.hasImssFile" variant="secondary" size="sm" @click="handleViewMyImss">
            Ver / Descargar Mi Constancia IMSS
          </UiButton>
        </div>

        <div class="imss-dropzone">
          <input type="file" accept="application/pdf" class="imss-file-input" @change="handleFileChange" />
          <UiButton
            variant="primary"
            size="sm"
            class="imss-upload-btn"
            :disabled="!selectedImssFile || isUploadingImss"
            @click="imssPreviewOpen = true"
          >
            {{ isUploadingImss ? 'Subiendo PDF...' : 'Subir Constancia IMSS (PDF)' }}
          </UiButton>
        </div>
        <UiAlert v-if="profile.imssRejectionReason" tone="danger">{{ profile.imssRejectionReason }}</UiAlert>
      </UiCard>

      <!-- Tarjeta 3: Datos de Contacto y Turno (usados en prellenado de formatos) -->
      <UiCard title="Datos de Contacto y Turno (Para Prellenado Automático de Formatos)">
        <div class="contact-grid">
          <UiFormErrors :validation="contactValidation" />
          <UiField label="Teléfono de Contacto" hint="Se usa en Anexo XVIII, XX y Solicitud PP" v-bind="contactValidation.field('phoneNumber', 'Teléfono de Contacto')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="contactForm.phoneNumber" type="text" placeholder="Ej. 8661458920" />
          </UiField>

          <UiField v-model="contactForm.institutionalEmail" label="Correo Institucional (@monclova.tecnm.mx)" type="email" readonly hint="Administración gestiona el correo de acceso."  v-bind="contactValidation.field('institutionalEmail', 'Correo Institucional (@monclova.tecnm.mx)')" />

          <UiField label="Sexo" hint="Requerido para reportes SEP 911" v-bind="contactValidation.field('gender', 'Sexo')" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" v-model="contactForm.gender">
              <option value="">Seleccionar...</option>
              <option value="M">Masculino (M)</option>
              <option value="F">Femenino (F)</option>
            </select>
          </UiField>

          <UiField label="CURP (Opcional)" v-bind="contactValidation.field('curp', 'CURP')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="contactForm.curp" type="text" maxlength="18" placeholder="18 caracteres (opcional)" />
          </UiField>

          <UiField label="Semestre Actual" v-bind="contactValidation.field('currentSemester', 'Semestre Actual')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model.number="contactForm.currentSemester" type="number" min="1" max="15" />
          </UiField>

          <UiField label="Turno" v-bind="contactValidation.field('shift', 'Turno')" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" v-model="contactForm.shift">
              <option value="morning">Matutino</option>
              <option value="afternoon">Vespertino</option>
              <option value="night">Nocturno</option>
            </select>
          </UiField>

          <UiField label="¿Tienes alguna discapacidad?" hint="Indicador estadístico SEP 911" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" :value="contactForm.hasDisability ? 'true' : 'false'" @change="contactForm.hasDisability = ($event.target as HTMLSelectElement).value === 'true'">
              <option value="false">No</option>
              <option value="true">Sí</option>
            </select>
          </UiField>

          <UiField v-if="contactForm.hasDisability" label="Tipo de discapacidad *" v-bind="contactValidation.field('disabilityDescription', 'Tipo de discapacidad *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="contactForm.disabilityDescription" type="text" maxlength="150" placeholder="Ej. Motriz, visual, auditiva..." />
          </UiField>
        </div>

        <div class="contact-save-row">
          <UiButton variant="primary" size="sm" :disabled="isSavingContact" @click="handleSaveContact">
            {{ isSavingContact ? 'Guardando...' : 'Guardar Datos de Contacto' }}
          </UiButton>
        </div>
      </UiCard>
    </div>
  </UiBasePage>
  <DocumentViewerModal v-model="imssPreviewOpen" title="Verifica tu constancia IMSS" :blob="selectedImssFile" confirm-upload :busy="isUploadingImss" :error="errorMessage" @confirm="handleUploadImss" />
</template>

<style scoped>
.student-profile-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  max-height: 100%;
  min-height: 0;
  overflow: hidden;
  padding: 2px 2px 0 !important;
}

.exec-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 0.75rem;
  margin-bottom: 0.65rem;
  flex-shrink: 0;
}

.exec-eyebrow {
  display: flex;
  align-items: center;
  gap: 0.45rem;
  margin-bottom: 0.14rem;
  flex-wrap: wrap;
}

.exec-badge {
  font-size: 0.64rem;
  font-weight: 800;
  letter-spacing: 0.06em;
  padding: 0.12rem 0.48rem;
  border-radius: 5px;
  background: var(--color-accent-light);
  color: var(--color-accent);
  border: 1px solid color-mix(in srgb, var(--color-accent) 40%, transparent);
}

.exec-period {
  font-size: 0.72rem;
  font-weight: 600;
  color: var(--color-text-secondary);
}

.exec-title {
  font-size: 1.18rem;
  font-weight: 800;
  margin: 0;
  color: var(--color-text-primary);
}

.compact-alert {
  margin-bottom: 0.6rem;
  flex-shrink: 0;
}

.loading-box {
  padding: 2rem;
  text-align: center;
  color: var(--color-text-secondary);
}

.profile-sections {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 0.85rem;
  padding-right: 2px;
}

.academic-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: 0.85rem;
}

.info-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.info-label {
  font-size: 0.74rem;
  font-weight: 700;
  color: var(--color-text-secondary);
}

.info-value {
  font-size: 0.9rem;
  color: var(--color-text-primary);
}

.info-value--strong {
  font-size: 0.98rem;
  font-weight: 700;
}

.info-value--semibold {
  font-size: 0.96rem;
  font-weight: 600;
}

.info-value--accent {
  font-weight: 700;
  color: var(--color-info-text, var(--color-info));
}

.eligibility-row {
  margin-top: 0.9rem;
  padding-top: 0.75rem;
  border-top: 1px solid var(--color-border-light);
  display: flex;
  flex-wrap: wrap;
  gap: 1rem;
}

.eligibility-item {
  display: flex;
  align-items: center;
  gap: 0.45rem;
}

.eligibility-label {
  font-size: 0.82rem;
  font-weight: 600;
  color: var(--color-text-primary);
}

.imss-header-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 0.85rem;
  margin-bottom: 0.75rem;
}

.imss-copy {
  font-size: 0.84rem;
  color: var(--color-text-secondary);
  margin: 0 0 0.45rem;
}

.imss-status-row {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  flex-wrap: wrap;
}

.imss-updated {
  font-size: 0.76rem;
  color: var(--color-text-muted);
}

.imss-dropzone {
  display: flex;
  align-items: center;
  gap: 0.85rem;
  flex-wrap: wrap;
  padding: 0.75rem 0.9rem;
  background: var(--surface-toolbar);
  border: 1px dashed var(--color-border-medium);
  border-radius: 8px;
}

.contact-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(210px, 1fr));
  gap: 0.85rem;
}

.contact-save-row {
  margin-top: 0.85rem;
  display: flex;
  justify-content: flex-end;
}

@media (max-width: 900px) {
  .student-profile-page {
    height: auto !important;
    max-height: none !important;
    overflow: visible !important;
    padding: 4px 0 12px !important;
  }

  .profile-sections {
    overflow: visible;
  }
}

@media (max-width: 640px) {
  .imss-dropzone {
    flex-direction: column;
    align-items: stretch;
    padding: 0.75rem;
    gap: 0.65rem;
  }

  .imss-file-input {
    max-width: 100%;
    font-size: 0.85rem;
  }

  .imss-upload-btn,
  .contact-save-row :deep(.btn) {
    width: 100%;
  }
}
</style>
