<script setup lang="ts">
import { problemMessage } from '../../../shared/api/problemDetails'
import { watch as watchValidation } from 'vue'
import { useFormValidation } from '../../../shared/composables/useFormValidation'
import { useRealtimeRefresh } from '../../../shared/composables/useRealtime'
import { validateFields, optionalEmail, dateOrder } from '../../../shared/utils/validationRules'
import UiFormErrors from '../../../shared/components/UiFormErrors.vue'
import DocumentViewerModal from '../../expedients/components/DocumentViewerModal.vue'

import { socialDocumentLabel } from '../../../shared/utils/socialServiceDocuments'
import ExpedientChecklist from '../../expedients/components/ExpedientChecklist.vue'
import { http } from '../../../shared/api/http'
import { onMounted, reactive, ref } from 'vue'
import {
  UiAlert,
  UiBadge,
  UiBasePage,
  UiButton,
  UiCard,
  UiDialog,
  UiField,
} from '../../../shared/components'
import { openPrintableDocument } from '../../../shared/utils/printDocument'
import {
  getActivityTypeOptions,
  getCompanyOptions,
  getPeriodOptions,
  getProgramOptions,
  getSupervisorOptions,
} from '../../catalogs/api/careersApi'
import type { OptionItem } from '../../catalogs/types/careers'
import { getMyDocuments } from '../../expedients/api/expedientsApi'
import type { ExpedientDocument } from '../../expedients/types/expedients'
import { getMyStudentProfile } from '../../students/api/studentsApi'
import type { StudentDetail } from '../../students/types/students'
import {
  getMySocialService,
  getSocialServicePrintData,
  submitSocialService,
  submitBimonthlyReport,
  updateSocialService,
  upsertCommitment,
} from '../api/socialServiceApi'
import type { CreateSocialServicePayload, SocialServiceDetail } from '../types/socialService'

const imssPreviewOpen = ref(false)
const service = ref<SocialServiceDetail | null>(null)
const studentProfile = ref<StudentDetail | null>(null)
const uploadedDocs = ref<ExpedientDocument[]>([])

const isLoading = ref(true)
const isSubmitting = ref(false)
const errorMessage = ref('')
const successMessage = ref('')

// Catálogos para el Asistente de Apertura Anexo XVIII
const periodOptions = ref<OptionItem[]>([])
const programOptions = ref<OptionItem[]>([])
const activityTypeOptions = ref<OptionItem[]>([])
const companyOptions = ref<OptionItem[]>([])
const supervisorOptions = ref<OptionItem[]>([])
const imssFileForApplication = ref<File | null>(null)

const openForm = reactive<CreateSocialServicePayload>({
  periodId: 0,
  programId: 0,
  activityTypeId: 0,
  companyId: 0,
  supervisorId: 0,
  modality: 'internal',
  startDate: '2026-02-16',
  endDate: '2026-08-16',
  targetCommunity: 'Comunidad Estudiantil y Regional',
  application: {
    studentAddress: '',
    studentPhone: '',
    periodType: 'february_july',
    dependencyName: '',
    dependencyHeadName: '',
    dependencyHeadPosition: '',
    activitiesOutline: '',
  },
})

// Modal Corrección de Solicitud (cuando fue observada en estado requested)
const isEditApplicationModalOpen = ref(false)
const editAppForm = reactive({
  startDate: '',
  endDate: '',
  studentAddress: '',
  studentPhone: '',
  activitiesOutline: '',
})

function openEditApplicationModal(): void {
  if (!service.value) return
  editAppForm.startDate = service.value.startDate
  editAppForm.endDate = service.value.endDate
  editAppForm.studentAddress = service.value.application?.studentAddress || ''
  editAppForm.studentPhone = service.value.application?.studentPhone || studentProfile.value?.phoneNumber || ''
  editAppForm.activitiesOutline = service.value.application?.activitiesOutline || ''
  editApplicationValidation.reset()
  isEditApplicationModalOpen.value = true
}

async function handleSaveEditedApplication(): Promise<void> {
  if (!service.value || isSubmitting.value || !editApplicationValidation.validate()) return
  isSubmitting.value = true
  errorMessage.value = ''
  try {
    service.value = await updateSocialService(service.value.id, {
      periodId: service.value.period.id,
      programId: service.value.program.id,
      activityTypeId: service.value.activityType?.id ?? 0,
      companyId: service.value.company.id,
      supervisorId: service.value.supervisor.id,
      agreementId: service.value.agreement?.id ?? null,
      modality: service.value.modality,
      startDate: editAppForm.startDate,
      endDate: editAppForm.endDate,
      targetCommunity: service.value.targetCommunity ?? null,
      application: {
        studentAddress: editAppForm.studentAddress,
        studentPhone: editAppForm.studentPhone,
        periodType: (service.value.application?.periodType as 'august_january' | 'february_july') || 'february_july',
        dependencyName: service.value.application?.dependencyName || service.value.company.name,
        dependencyHeadName: service.value.application?.dependencyHeadName || service.value.supervisor.fullName,
        dependencyHeadPosition: service.value.application?.dependencyHeadPosition || service.value.supervisor.position,
        activitiesOutline: editAppForm.activitiesOutline,
      },
    })
    isEditApplicationModalOpen.value = false
    successMessage.value = 'Solicitud corregida y reenviada a Vinculación para dictamen.'
    await loadData()
  } catch (err: any) {
    editApplicationValidation.apply(err, 'No se pudo actualizar tu solicitud.')
    errorMessage.value = problemMessage(err, 'No se pudo actualizar tu solicitud.')
  } finally {
    isSubmitting.value = false
  }
}

// Modal Carta Compromiso (Anexo XX)
const isCommitmentModalOpen = ref(false)
const commitmentForm = reactive({
  studentAddress: '',
  studentPhone: '',
  dependencyAddress: 'Av. Tecnológico No. 4801, Monclova, Coahuila',
  commitmentDate: new Date().toISOString().slice(0, 10),
  city: 'Monclova',
})

// Modal Reporte Bimestral (Anexo XXII)
const isReportModalOpen = ref(false)
const activeReportNumber = ref<number>(1)
const reportForm = reactive({
  periodStartDate: '2026-02-16',
  periodEndDate: '2026-04-16',
  activitiesSummary: '',
  reportedHours: 160,
})

async function loadCatalogsForApplication(): Promise<void> {
  const [periods, programs, activities] = await Promise.all([
    getPeriodOptions().catch(() => []),
    getProgramOptions().catch(() => []),
    getActivityTypeOptions('social_service').catch(() => []),
  ])
  periodOptions.value = periods
  programOptions.value = programs
  activityTypeOptions.value = activities

  const activePeriod = periods.find((p) => Boolean((p as any).metadata?.isActive)) ?? periods[0]
  if (activePeriod) {
    openForm.periodId = activePeriod.id
  }
  if (programs.length > 0) openForm.programId = programs[0].id
  if (activities.length > 0) openForm.activityTypeId = activities[0].id
  await handleModalityChange()
}

async function handleModalityChange(): Promise<void> {
  const isInternal = openForm.modality === 'internal'
  const companies = await getCompanyOptions(isInternal).catch(() => [])
  companyOptions.value = companies
  if (companies.length > 0) {
    openForm.companyId = companies[0].id
    openForm.application.dependencyName = companies[0].label
    await handleCompanyChange()
  } else {
    openForm.companyId = 0
    supervisorOptions.value = []
  }
}

async function handleCompanyChange(): Promise<void> {
  if (!openForm.companyId) return
  const comp = companyOptions.value.find((c) => c.id === openForm.companyId)
  if (comp) openForm.application.dependencyName = comp.label

  const sups = await getSupervisorOptions(openForm.companyId).catch(() => [])
  supervisorOptions.value = sups
  if (sups.length > 0) {
    openForm.supervisorId = sups[0].id
    handleSupervisorChange()
  }
}

function handleSupervisorChange(): void {
  const sup = supervisorOptions.value.find((s) => s.id === openForm.supervisorId)
  if (sup) {
    const parts = sup.label.split('—').map((p) => p.trim())
    openForm.application.dependencyHeadName = parts[0] || sup.label
    openForm.application.dependencyHeadPosition = parts[1] || 'Responsable de Área'
  }
}

async function loadData(): Promise<void> {
  isLoading.value = true
  errorMessage.value = ''
  try {
    const [profile, ss, docs] = await Promise.all([
      getMyStudentProfile().catch(() => null),
      getMySocialService().catch(() => null),
      getMyDocuments({ tramiteType: 'social_service' }).catch(() => []),
    ])
    studentProfile.value = profile
    service.value = ss
    uploadedDocs.value = docs

    if (profile) {
      openForm.application.studentPhone = profile.phoneNumber || ''
    }

    if (!ss) {
      await loadCatalogsForApplication()
    } else {
      commitmentForm.studentAddress =
        ss.commitment?.studentAddress || ss.application?.studentAddress || ''
      commitmentForm.studentPhone =
        ss.commitment?.studentPhone || ss.application?.studentPhone || profile?.phoneNumber || ''
      commitmentForm.commitmentDate = ss.commitment?.commitmentDate || ss.startDate
    }
  } catch (err: any) {
    errorMessage.value = problemMessage(err, 'Error al cargar tu Servicio Social.')
  } finally {
    isLoading.value = false
  }
}

function handleImssFileSelect(event: Event): void {
  const input = event.target as HTMLInputElement
  imssFileForApplication.value = input.files?.[0] ?? null
}

function prepareApplicationSubmission(): void {
  if (isSubmitting.value || !applicationValidation.validate()) return
  if (imssFileForApplication.value) imssPreviewOpen.value = true
  else void handleSubmitApplication()
}
async function handleSubmitApplication(): Promise<void> {
  if (isSubmitting.value) return
  if (!applicationValidation.validate()) { imssPreviewOpen.value = false; return }

  isSubmitting.value = true
  errorMessage.value = ''
  successMessage.value = ''
  try {
    if (!imssFileForApplication.value && !['pending', 'approved'].includes(studentProfile.value?.imssStatus || '')) {
      errorMessage.value = 'Adjunta tu constancia IMSS para enviar la solicitud.'
      return
    }
    const created = await submitSocialService(openForm, imssFileForApplication.value)
    imssPreviewOpen.value = false
    imssFileForApplication.value = null
    service.value = created
    successMessage.value =
      `${socialDocumentLabel('SOL')} generada y enviada a Vinculación.`
    await loadData()
  } catch (err: any) {
    applicationValidation.apply(err, 'No se pudo guardar el formulario.')
    if (applicationValidation.entries.value.length) imssPreviewOpen.value = false
    errorMessage.value =
      problemMessage(err, 'Verifica todos los campos de la solicitud y tu vigencia IMSS.')
  } finally {
    isSubmitting.value = false
  }
}

async function handlePrintFormat(documentKey: string): Promise<void> {
  if (!service.value) return
  errorMessage.value = ''
  try {
    if (documentKey !== 'release_certificate') {
      const response = await http.get(`/social-services/${service.value.id}/pdf/${documentKey}`, { responseType: 'blob' })
      const url = URL.createObjectURL(response.data)
      const link = document.createElement('a'); link.href = url; link.download = `${documentKey}.pdf`; link.click(); URL.revokeObjectURL(url)
      return
    }
    const printData = await getSocialServicePrintData(service.value.id, documentKey)
    openPrintableDocument(printData)
  } catch (err: any) {
    errorMessage.value =
      problemMessage(err, 'El formato aún no está disponible para impresión.')
  }
}

function handleOpenStepModal(modalKey: string): void {
  if (!service.value) return
  if (modalKey === 'commitment') {
    isCommitmentModalOpen.value = true
  } else if (modalKey.startsWith('report_')) {
    const num = Number(modalKey.split('_')[1] || 1)
    activeReportNumber.value = num
    const existing = service.value.reports?.find((r) => r.reportNumber === num)
    reportForm.periodStartDate = existing?.periodStartDate || service.value.startDate
    reportForm.periodEndDate = existing?.periodEndDate || service.value.endDate
    reportForm.activitiesSummary =
      existing?.activitiesSummary || service.value.application?.activitiesOutline || ''
    reportForm.reportedHours = existing?.reportedHours || 160
    isReportModalOpen.value = true
  }
}

async function handleSaveAndPrintCommitment(): Promise<void> {
  if (isSubmitting.value || !commitmentValidation.validate()) return

  if (!service.value) return
  isSubmitting.value = true
  errorMessage.value = ''
  try {
    service.value = await upsertCommitment(service.value.id, commitmentForm)
    isCommitmentModalOpen.value = false
    successMessage.value = `${socialDocumentLabel('CC')}: datos guardados.`
    await handlePrintFormat('commitment')
  } catch (err: any) {
    commitmentValidation.apply(err, 'No se pudo guardar el formulario.')
    errorMessage.value = problemMessage(err, 'Error al guardar la Carta Compromiso.')
  } finally {
    isSubmitting.value = false
  }
}

async function handleSaveAndPrintReport(): Promise<void> {
  if (isSubmitting.value || !reportValidation.validate()) return

  if (!service.value) return
  isSubmitting.value = true
  errorMessage.value = ''
  try {
    await submitBimonthlyReport(service.value.id, activeReportNumber.value, {
      periodStartDate: reportForm.periodStartDate,
      periodEndDate: reportForm.periodEndDate,
      activitiesSummary: reportForm.activitiesSummary,
      reportedHours: reportForm.reportedHours,
      evaluatorSupervisorId: service.value.supervisor?.id ?? null,
    })
    isReportModalOpen.value = false
    successMessage.value = `${socialDocumentLabel(`R${activeReportNumber.value}`)} guardado y listo para imprimir.`
    await handlePrintFormat(`report_${activeReportNumber.value}`)
    await loadData()
  } catch (err: any) {
    reportValidation.apply(err, 'No se pudo guardar el formulario.')
    errorMessage.value = problemMessage(err, 'Error al guardar el Reporte Bimestral.')
  } finally {
    isSubmitting.value = false
  }
}

onMounted(() => {
  void loadData()
})

useRealtimeRefresh(
  (evt) => evt.tramiteType === 'social_service' || evt.tramiteType === 'general',
  async () => {
    if (isSubmitting.value) return
    if (!service.value) {
      const [profile, ss] = await Promise.all([
        getMyStudentProfile().catch(() => null),
        getMySocialService().catch(() => null),
      ])
      if (profile) studentProfile.value = profile
      if (ss) await loadData()
      return
    }
    await loadData()
  },
)
const applicationValidation = useFormValidation(() => {
 const errors = validateFields(openForm, {programId:{required:true,min:1},companyId:{required:true,min:1},supervisorId:{required:true,min:1},startDate:{required:true},endDate:{required:true},'application.studentAddress':{required:true},'application.studentPhone':{required:true,max:20},'application.dependencyName':{required:true,max:200},'application.dependencyHeadName':{required:true,max:180},'application.dependencyHeadPosition':{required:true,max:150},'application.activitiesOutline':{required:true},'application.periodType':{required:true,choices:['february_july','august_january']}})
 return dateOrder(errors, openForm, 'startDate', 'endDate')
})
const reportValidation = useFormValidation(() => dateOrder(validateFields(reportForm, {activitiesSummary:{required:true}}), reportForm,'periodStartDate','periodEndDate'))
const commitmentValidation = useFormValidation(() => validateFields(commitmentForm,{studentAddress:{required:true},studentPhone:{required:true,max:20},dependencyAddress:{required:true}}))
const editApplicationValidation = useFormValidation(() => dateOrder(validateFields(editAppForm, {startDate:{required:true},endDate:{required:true},studentAddress:{required:true},studentPhone:{required:true,max:20},activitiesOutline:{required:true}}), editAppForm, 'startDate', 'endDate'))
watchValidation(isReportModalOpen, () => reportValidation.reset())
watchValidation(isCommitmentModalOpen, () => commitmentValidation.reset())
watchValidation(isEditApplicationModalOpen, () => editApplicationValidation.reset())
</script>

<template>
  <UiBasePage :fluid="true" class="student-tramite-page">
    <header class="exec-header">
      <div class="exec-header__left">
        <div class="exec-eyebrow">
          <span class="exec-badge">PORTAL DEL ALUMNO · SERVICIO SOCIAL</span>
          <span class="exec-period">· Formatos oficiales, carta de aceptación y expediente</span>
        </div>
        <h1 class="exec-title">Mi Servicio Social</h1>
      </div>
    </header>

    <UiAlert v-if="errorMessage && !(applicationValidation.hasErrors.value || reportValidation.hasErrors.value || commitmentValidation.hasErrors.value)" tone="danger" style="margin-bottom: 1rem;">
      {{ errorMessage }}
    </UiAlert>
    <UiAlert v-if="successMessage" tone="success" style="margin-bottom: 1rem;">
      {{ successMessage }}
    </UiAlert>

    <div v-if="isLoading" style="padding: 2rem; text-align: center;">Cargando trámite...</div>

    <!-- ==================================================================== -->
    <!-- CASO 0: ALUMNO SIN HABILITACIÓN EN PADRÓN OFICIAL DE SERVICIO SOCIAL -->
    <!-- ==================================================================== -->
    <div v-else-if="!service && studentProfile && !studentProfile.isSocialServiceEligible" style="display: flex; flex-direction: column; gap: 1.5rem;">
      <UiCard title="Servicio Social aún no habilitado">
        <UiBadge tone="info" style="margin-bottom: 0.75rem;">Pendiente de padrón oficial de Vinculación</UiBadge>
        <p class="intro-copy" style="margin-bottom: 0.75rem;">
          Tu cuenta institucional te permite gestionar <strong>Prácticas Profesionales</strong>, pero todavía no apareces en el padrón oficial de candidatos aptos para <strong>Servicio Social</strong> cargado por la División de Gestión Tecnológica y Vinculación.
        </p>
        <UiAlert tone="info">
          Cuando cumplas los requisitos y Vinculación te registre en el padrón de Servicio Social, esta sección se habilitará automáticamente en tu misma cuenta.
        </UiAlert>
      </UiCard>
    </div>

    <!-- ==================================================================== -->
    <!-- CASO 1: ALUMNO SIN TRÁMITE -> ASISTENTE DE APERTURA (ANEXO XVIII)    -->
    <!-- ==================================================================== -->
    <div v-else-if="!service" style="display: flex; flex-direction: column; gap: 1.5rem;">
      <UiCard :title="socialDocumentLabel('SOL')">
        <p class="intro-copy">
          Llena tus datos y adjunta tu <strong>Constancia de Vigencia de Derechos del IMSS</strong>.
          El sistema registrará tu solicitud oficial <strong>{{ socialDocumentLabel('SOL') }}</strong> y la enviará a Vinculación. Al aprobarse tu solicitud e IMSS, el sistema emitirá automáticamente tu Carta de Presentación lista para descargar.
        </p>

        <div class="form-grid">
          <UiFormErrors :validation="applicationValidation" />
          <UiField label="Modalidad del Servicio Social *" v-bind="applicationValidation.field('modality', 'Modalidad del Servicio Social *')" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" v-model="openForm.modality" @change="handleModalityChange">
              <option value="internal">Local en el TecNM</option>
              <option value="external">Dependencia Externa (Gobierno / Asociación Civil)</option>
            </select>
          </UiField>

          <UiField label="Periodo Escolar *" v-bind="applicationValidation.field('periodId', 'Periodo Escolar *')" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" v-model.number="openForm.periodId">
              <option v-for="p in periodOptions" :key="p.id" :value="p.id">{{ p.label }}</option>
            </select>
          </UiField>

          <UiField label="Programa de Servicio Social *" v-bind="applicationValidation.field('programId', 'Programa de Servicio Social *')" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" v-model.number="openForm.programId">
              <option v-for="prog in programOptions" :key="prog.id" :value="prog.id">
                {{ prog.label }}
              </option>
            </select>
          </UiField>

          <UiField label="Tipo de Actividad *" v-bind="applicationValidation.field('activityTypeId', 'Tipo de Actividad *')" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" v-model.number="openForm.activityTypeId">
              <option v-for="act in activityTypeOptions" :key="act.id" :value="act.id">
                {{ act.label }}
              </option>
            </select>
          </UiField>

          <UiField label="Dependencia / Departamento Receptor *" v-bind="applicationValidation.field('companyId', 'Dependencia / Departamento Receptor *')" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" v-model.number="openForm.companyId" @change="handleCompanyChange">
              <option v-for="c in companyOptions" :key="c.id" :value="c.id">{{ c.label }}</option>
            </select>
          </UiField>

          <UiField label="Titular / Responsable del Área *" v-bind="applicationValidation.field('supervisorId', 'Titular / Responsable del Área *')" v-slot="{ controlAttrs }">
            <select v-bind="controlAttrs" v-model.number="openForm.supervisorId" @change="handleSupervisorChange">
              <option v-for="s in supervisorOptions" :key="s.id" :value="s.id">{{ s.label }}</option>
            </select>
          </UiField>

          <UiField label="Teléfono del Estudiante *" v-bind="applicationValidation.field('application.studentPhone', 'Teléfono del Estudiante *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs"
              v-model="openForm.application.studentPhone"
              type="text"
              placeholder="Ej. 8661458920"
            />
          </UiField>

          <UiField label="Domicilio Completo del Estudiante *" v-bind="applicationValidation.field('application.studentAddress', 'Domicilio Completo del Estudiante *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs"
              v-model="openForm.application.studentAddress"
              type="text"
              placeholder="Calle, Número, Colonia y Ciudad"
            />
          </UiField>

          <UiField label="Fecha de Inicio *" v-bind="applicationValidation.field('startDate', 'Fecha de Inicio *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="openForm.startDate" type="date" />
          </UiField>

          <UiField label="Fecha de Término (Mín. 6 meses) *" v-bind="applicationValidation.field('endDate', 'Fecha de Término (Mín. 6 meses) *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="openForm.endDate" type="date" />
          </UiField>
        </div>

        <div style="margin-top: 1rem;">
          <UiField label="Actividades a Desarrollar en el Programa (Anexo XVIII) *" v-bind="applicationValidation.field('application.activitiesOutline', 'Actividades a Desarrollar en el Programa (Anexo XVIII) *')" v-slot="{ controlAttrs }">
            <textarea v-bind="controlAttrs"
              v-model="openForm.application.activitiesOutline"
              rows="3"
              class="compact-textarea"
              placeholder="Describe brevemente las actividades que realizarás durante tu servicio social..."
            ></textarea>
          </UiField>
        </div>

        <div class="imss-upload-banner">
          <div>
            <strong>Constancia de Vigencia de Derechos del IMSS (PDF)</strong>
            <div class="imss-status-copy">
              Estado actual:
              <UiBadge :tone="studentProfile?.hasValidImss ? 'success' : 'warning'">
                {{
                  studentProfile?.hasValidImss
                    ? 'Constancia aprobada registrada'
                    : studentProfile?.imssStatus === 'pending' ? 'Constancia pendiente de revisión' : 'Adjunta tu constancia IMSS'
                }}
              </UiBadge>
            </div>
          </div>
          <input type="file" accept="application/pdf" @change="handleImssFileSelect" />


          <p v-if="studentProfile?.imssStatus === 'pending'">La constancia se validará junto con tu solicitud.</p>
          <UiAlert v-if="studentProfile?.imssRejectionReason" tone="danger">{{ studentProfile.imssRejectionReason }}</UiAlert>
        </div>

        <div style="margin-top: 1.25rem; display: flex; justify-content: flex-end;">
          <UiButton variant="primary" :disabled="isSubmitting || (!imssFileForApplication && !['pending', 'approved'].includes(studentProfile?.imssStatus || ''))" @click="prepareApplicationSubmission">
            {{
              isSubmitting
                ? 'Generando Solicitud...'
                : 'Enviar Solicitud e IMSS a revisión'
            }}
          </UiButton>
        </div>
      </UiCard>
    </div>

    <!-- ==================================================================== -->
    <!-- CASO 2: ALUMNO CON TRÁMITE EN CURSO O LIBERADO                       -->
    <!-- ==================================================================== -->
    <div v-else style="display: flex; flex-direction: column; gap: 1.5rem;">
      <UiAlert v-if="service.status === 'requested' && service.application?.isAcceptedByOffice === false" tone="danger">
        <div style="display: flex; align-items: center; justify-content: space-between; gap: 0.75rem; flex-wrap: wrap;">
          <span>
            <strong>Solicitud con observaciones:</strong>
            {{ service.application.rejectionReason || 'Revisa los datos capturados y vuelve a enviarla.' }}
          </span>
          <UiButton variant="primary" size="sm" @click="openEditApplicationModal">
            Corregir y reenviar solicitud
          </UiButton>
        </div>
      </UiAlert>
      <UiAlert v-else-if="service.status === 'requested'" tone="info">
        Tu solicitud (Anexo XVIII) y constancia IMSS están en revisión por Vinculación. En cuanto se aprueben, aquí aparecerá tu Carta de Presentación lista para descargar.
      </UiAlert>
      <UiAlert v-else-if="service.status === 'approved' && service.presentationLetterFolio" tone="success">
        Solicitud aprobada. Descarga tu Carta de Presentación (<strong>{{ service.presentationLetterFolio }}</strong>), entrégala en tu dependencia y sube tu Carta de Aceptación (CA) y Carta Compromiso (CC).
      </UiAlert>

      <!-- Resumen y Botones Rápidos de Plantillas -->
      <UiCard title="Resumen de Mi Trámite y Descarga de Cartas Oficiales">
        <div class="summary-grid">
          <div>
            <span class="label">Dependencia Receptora</span>
            <strong>{{ service.company.name }}</strong>
          </div>
          <div>
            <span class="label">Modalidad</span>
            <UiBadge :tone="service.modality === 'internal' ? 'info' : 'purple'">
              {{
                service.modality === 'internal'
                  ? 'Local en el TecNM (Interno)'
                  : 'Dependencia Externa'
              }}
            </UiBadge>
          </div>
          <div>
            <span class="label">Folio {{ socialDocumentLabel('CP') }}</span>
            <strong>{{ service.presentationLetterFolio || 'Pendiente de aprobación de solicitud' }}</strong>
          </div>
          <div>
            <span class="label">Avance por Documentos Validados</span>
            <strong class="metric-info metric-lg">
              {{ service.documentProgressPercentage }}%
            </strong>
          </div>
        </div>

        <div class="templates-toolbar">
          <UiButton variant="secondary" size="sm" @click="handlePrintFormat('application')">
            Imprimir {{ socialDocumentLabel('SOL') }}
          </UiButton>

          <UiButton
            v-if="service.presentationLetterFolio"
            variant="primary"
            size="sm"
            @click="handlePrintFormat('presentation_letter')"
          >
            Descargar {{ socialDocumentLabel('CP') }} ({{ service.presentationLetterFolio }})
          </UiButton>



          <UiButton
            v-if="service.status === 'released'"
            variant="primary"
            size="sm"
            @click="handlePrintFormat('release_certificate')"
          >
            Descargar Constancia de Liberación ({{ service.releaseCertificateFolio }})
          </UiButton>
        </div>
      </UiCard>

      <!-- Paso a Paso de Documentos y Prellenado de Formatos -->
      <ExpedientChecklist :application-accepted="service.application?.isAcceptedByOffice" :requirements="service.documentRequirements" :documents="uploadedDocs.filter(d => d.tramiteId === service!.id)" tramite-type="social_service" :tramite-id="service.id" :can-edit="!['released', 'cancelled', 'non_compliant'].includes(service.status)" @changed="loadData" @edit="handleOpenStepModal($event)" />
    </div>

    <!-- ==================================================================== -->
    <!-- MODAL 1: PRELLENAR CARTA COMPROMISO (ANEXO XX)                       -->
    <!-- ==================================================================== -->
    <UiDialog
      v-model="isCommitmentModalOpen"
      size="lg"
      :title="socialDocumentLabel('CC')"
    >
      <div style="display: flex; flex-direction: column; gap: 0.85rem;">
        <UiFormErrors :validation="commitmentValidation" />
        <UiField label="Domicilio del Estudiante *" v-bind="commitmentValidation.field('studentAddress', 'Domicilio del Estudiante *')" v-slot="{ controlAttrs }">
          <input v-bind="controlAttrs" v-model="commitmentForm.studentAddress" type="text" />
        </UiField>
        <UiField label="Teléfono del Estudiante *" v-bind="commitmentValidation.field('studentPhone', 'Teléfono del Estudiante *')" v-slot="{ controlAttrs }">
          <input v-bind="controlAttrs" v-model="commitmentForm.studentPhone" type="text" />
        </UiField>
        <UiField label="Domicilio de la Dependencia *" v-bind="commitmentValidation.field('dependencyAddress', 'Domicilio de la Dependencia *')" v-slot="{ controlAttrs }">
          <input v-bind="controlAttrs" v-model="commitmentForm.dependencyAddress" type="text" />
        </UiField>
        <UiField label="Fecha de Compromiso *" v-bind="commitmentValidation.field('commitmentDate', 'Fecha de Compromiso *')" v-slot="{ controlAttrs }">
          <input v-bind="controlAttrs" v-model="commitmentForm.commitmentDate" type="date" />
        </UiField>
      </div>
      <template #footer>
        <div style="display: flex; justify-content: flex-end; gap: 0.5rem;">
          <UiButton variant="secondary" @click="isCommitmentModalOpen = false">Cancelar</UiButton>
          <UiButton
            variant="primary"
            :disabled="isSubmitting"
            @click="handleSaveAndPrintCommitment"
          >
            Guardar e imprimir {{ socialDocumentLabel('CC') }}
          </UiButton>
        </div>
      </template>
    </UiDialog>

    <!-- ==================================================================== -->
    <!-- MODAL 2: PRELLENAR REPORTE BIMESTRAL (ANEXO XXII)                    -->
    <!-- ==================================================================== -->
    <UiDialog
      v-model="isReportModalOpen"
      size="lg"
      :title="socialDocumentLabel(`R${activeReportNumber}`)"
    >
      <div style="display: flex; flex-direction: column; gap: 0.85rem;">
        <div class="modal-dates-grid" style="display: grid; grid-template-columns: 1fr 1fr; gap: 0.75rem;">
          <UiFormErrors :validation="reportValidation" />
          <UiField label="Fecha Inicio del Bimestre *" v-bind="reportValidation.field('periodStartDate', 'Fecha Inicio del Bimestre *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="reportForm.periodStartDate" type="date" />
          </UiField>
          <UiField label="Fecha Fin del Bimestre *" v-bind="reportValidation.field('periodEndDate', 'Fecha Fin del Bimestre *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="reportForm.periodEndDate" type="date" />
          </UiField>
        </div>
        <UiField label="Horas Reportadas en el Bimestre (Informativo para impresión) *" v-bind="reportValidation.field('reportedHours', 'Horas Reportadas en el Bimestre (Informativo para impresión) *')" v-slot="{ controlAttrs }">
          <input v-bind="controlAttrs" v-model.number="reportForm.reportedHours" type="number" min="1" max="480" />
        </UiField>
        <UiField label="Resumen de Actividades Realizadas *" v-bind="reportValidation.field('activitiesSummary', 'Resumen de Actividades Realizadas *')" v-slot="{ controlAttrs }">
          <textarea v-bind="controlAttrs"
            v-model="reportForm.activitiesSummary"
            rows="4"
            style="width: 100%; padding: 0.5rem; border: 1px solid #cbd5e1; border-radius: 6px;"
          ></textarea>
        </UiField>
      </div>
      <template #footer>
        <div style="display: flex; justify-content: flex-end; gap: 0.5rem;">
          <UiButton variant="secondary" @click="isReportModalOpen = false">Cancelar</UiButton>
          <UiButton variant="primary" :disabled="isSubmitting" @click="handleSaveAndPrintReport">
            Guardar e Imprimir Formato Lleno
          </UiButton>
        </div>
      </template>
    </UiDialog>

    <!-- ==================================================================== -->
    <!-- MODAL 3: CORREGIR SOLICITUD OBSERVADA                                -->
    <!-- ==================================================================== -->
    <UiDialog
      v-model="isEditApplicationModalOpen"
      size="lg"
      title="Corregir Solicitud de Servicio Social (Anexo XVIII)"
    >
      <div style="display: flex; flex-direction: column; gap: 0.85rem;">
        <UiFormErrors :validation="editApplicationValidation" />
        <div class="modal-dates-grid" style="display: grid; grid-template-columns: 1fr 1fr; gap: 0.75rem;">
          <UiField label="Fecha de Inicio *" v-bind="editApplicationValidation.field('startDate', 'Fecha de Inicio *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="editAppForm.startDate" type="date" />
          </UiField>
          <UiField label="Fecha de Término *" v-bind="editApplicationValidation.field('endDate', 'Fecha de Término *')" v-slot="{ controlAttrs }">
            <input v-bind="controlAttrs" v-model="editAppForm.endDate" type="date" />
          </UiField>
        </div>
        <UiField label="Teléfono del Estudiante *" v-bind="editApplicationValidation.field('studentPhone', 'Teléfono del Estudiante *')" v-slot="{ controlAttrs }">
          <input v-bind="controlAttrs" v-model="editAppForm.studentPhone" type="text" maxlength="20" />
        </UiField>
        <UiField label="Domicilio Completo del Estudiante *" v-bind="editApplicationValidation.field('studentAddress', 'Domicilio Completo del Estudiante *')" v-slot="{ controlAttrs }">
          <input v-bind="controlAttrs" v-model="editAppForm.studentAddress" type="text" />
        </UiField>
        <UiField label="Actividades a Desarrollar *" v-bind="editApplicationValidation.field('activitiesOutline', 'Actividades a Desarrollar *')" v-slot="{ controlAttrs }">
          <textarea v-bind="controlAttrs" v-model="editAppForm.activitiesOutline" rows="4" class="compact-textarea" />
        </UiField>
      </div>
      <template #footer>
        <div style="display: flex; justify-content: flex-end; gap: 0.5rem;">
          <UiButton variant="secondary" :disabled="isSubmitting" @click="isEditApplicationModalOpen = false">Cancelar</UiButton>
          <UiButton variant="primary" :disabled="isSubmitting" :loading="isSubmitting" @click="handleSaveEditedApplication">
            Guardar y reenviar solicitud
          </UiButton>
        </div>
      </template>
    </UiDialog>

  </UiBasePage>
  <DocumentViewerModal v-model="imssPreviewOpen" title="Confirma tu Solicitud y constancia IMSS" :blob="imssFileForApplication" confirm-upload :busy="isSubmitting" :error="errorMessage" @confirm="handleSubmitApplication" />
</template>

<style scoped>
.student-tramite-page {
  padding: 2px 2px 16px !important;
}

.exec-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 0.75rem;
  margin-bottom: 0.75rem;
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

.intro-copy {
  margin: 0 0 1rem;
  color: var(--color-text-secondary);
  font-size: 0.88rem;
}

.imss-status-copy {
  font-size: 0.84rem;
  color: var(--color-text-secondary);
}

.metric-info {
  color: var(--color-info-text, var(--color-info));
}

.metric-lg {
  font-size: 1.15rem;
}

.compact-textarea {
  width: 100%;
  padding: 0.5rem 0.65rem;
  border: 1px solid var(--input-border);
  border-radius: 6px;
  background: var(--input-bg);
  color: var(--color-text-primary);
}

.form-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(230px, 1fr));
  gap: 0.85rem;
}

.imss-upload-banner {
  margin-top: 1.1rem;
  padding: 0.9rem 1rem;
  border-radius: 8px;
  background: var(--color-info-bg);
  border: 1px dashed var(--color-info-border);
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 0.85rem;
}

.summary-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: 1rem;
  align-items: center;
}

.label {
  display: block;
  font-size: 0.78rem;
  color: var(--color-text-secondary);
  margin-bottom: 0.2rem;
}

.templates-toolbar {
  margin-top: 1.1rem;
  padding-top: 0.9rem;
  border-top: 1px solid var(--color-border-light);
  display: flex;
  flex-wrap: wrap;
  gap: 0.6rem;
}

.steps-list {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}

.step-card {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 1rem;
  padding: 0.85rem 1rem;
  border: 1px solid var(--color-border);
  border-radius: 8px;
  background: var(--color-bg-light);
}

.step-info {
  flex: 1;
  min-width: 260px;
}

.step-header {
  display: flex;
  align-items: center;
  gap: 0.6rem;
  flex-wrap: wrap;
}

.step-hint {
  margin: 0.25rem 0 0;
  font-size: 0.82rem;
  color: var(--color-text-secondary);
}

.step-actions {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  flex-wrap: wrap;
}

.upload-label {
  display: inline-flex;
  align-items: center;
  padding: 0.4rem 0.8rem;
  background: var(--color-primary);
  color: var(--color-white);
  border-radius: 6px;
  font-size: 0.82rem;
  font-weight: 600;
  cursor: pointer;
}

.upload-label:hover {
  background: var(--color-primary-hover);
}

@media (max-width: 640px) {
  .form-grid,
  .summary-grid,
  .modal-dates-grid {
    grid-template-columns: 1fr !important;
    gap: 0.75rem;
  }

  .imss-upload-banner {
    padding: 0.85rem;
    flex-direction: column;
    align-items: stretch;
    gap: 0.75rem;
    background: var(--surface-toolbar, #f8fafc);
  }

  .imss-upload-banner input[type='file'] {
    max-width: 100%;
    font-size: 0.84rem;
  }

  .templates-toolbar :deep(.btn) {
    flex: 1 1 100%;
    white-space: normal;
    text-align: center;
  }
}
</style>
