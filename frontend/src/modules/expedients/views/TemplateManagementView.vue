<script setup lang="ts">
import { isAxiosError } from 'axios'
import { computed, onMounted, ref } from 'vue'
import { http } from '../../../shared/api/http'
import { problemFields, problemMessage } from '../../../shared/api/problemDetails'
import {
  UiAlert,
  UiBadge,
  UiBasePage,
  UiButton,
  UiCard,
  UiDialog,
} from '../../../shared/components'
import DocumentViewerModal from '../components/DocumentViewerModal.vue'
import TemplateCanvas from '../components/TemplateCanvas.vue'
import TemplateLogoEditor from '../components/TemplateLogoEditor.vue'
import type {
  LogoPlacement,
  Placement,
  TemplateActivation,
  TemplateSlot,
  TemplateSummary,
  TemplateVersion,
  VersionSummary,
} from '../types/templateManagement'

const base = '/template-management'
const MAX_PDF_BYTES = 5 * 1024 * 1024

const catalog = ref<TemplateSummary[]>([])
const key = ref('')
const areaFilter = ref<'all' | 'social_service' | 'internship' | 'draft'>('all')
const catalogSearch = ref('')

const current = computed(() => catalog.value.find((item) => item.key === key.value))
const route = computed(() => base + '/' + encodeURIComponent(key.value))
const draft = ref<TemplateVersion>()
const history = ref<VersionSummary[]>([])
const activations = ref<TemplateActivation[]>([])
const source = ref<Blob>()
const selected = ref(0)
const page = ref(0)
const field = computed(() => draft.value?.layout.fields[selected.value])

const busy = ref(false)
const dirty = ref(false)
const editingLogos = ref(false)
const cleanBranding = ref(false)
const message = ref('')
const error = ref('')
const fieldErrors = ref<Record<string, string[]>>({})

const previewBlob = ref<Blob | null>(null)
const previewTitle = ref('')
const viewer = ref(false)
const reviewed = ref({ normal: false, long: false })
const reason = ref('')
const restoreId = ref<number>()
const restoreVersionLabel = computed(() => {
  if (!restoreId.value) return ''
  const match = history.value.find((v) => v.id === restoreId.value)
  return String(match?.versionNumber || restoreId.value)
})
const restoreDialogOpen = ref(false)
const historyDialogOpen = ref(false)
const confirmingDiscard = ref(false)

const labels: Record<string, string> = {
  'ss-application': 'Solicitud de Servicio Social',
  'ss-commitment': 'Carta Compromiso',
  'ss-report': 'Reportes bimestrales R1–R3',
  'ss-supervisor-evaluation': 'Evaluación del supervisor',
  'ss-self-evaluation': 'Autoevaluación',
  'ss-termination': 'Carta de Terminación',
  'ss-activity': 'Evaluación de actividades',
  'ss-acceptance-example': 'Ejemplo de Carta de Aceptación',
  'ss-individual-act': 'Acta Individual',
  'ss-presentation-letter': 'Carta de Presentación (Servicio Social)',
  'pp-evaluation': 'Evaluación de Prácticas Profesionales',
  'pp-presentation-letter': 'Carta de Presentación (Prácticas Profesionales)',
  studentFullName: 'Nombre completo',
  studentFirstName: 'Nombre(s)',
  studentFirstSurname: 'Primer apellido',
  studentSecondSurname: 'Segundo apellido',
  studentControlNumber: 'Número de control',
  studentAddress: 'Domicilio del alumno',
  studentPhone: 'Teléfono',
  studentGender: 'Sexo',
  studentSemester: 'Semestre',
  careerName: 'Carrera',
  careerCode: 'Casilla de carrera',
  programCategory: 'Casilla de tipo de programa',
  programName: 'Nombre del programa',
  activitiesOutline: 'Programa de actividades',
  activitiesSummary: 'Resumen de actividades',
  companyName: 'Dependencia',
  dependencyName: 'Dependencia',
  dependencyAddress: 'Domicilio de la dependencia',
  dependencyHeadName: 'Titular de la dependencia',
  dependencyHeadPosition: 'Cargo del titular',
  supervisorFullName: 'Nombre del supervisor',
  supervisorPosition: 'Cargo del supervisor',
  periodCode: 'Periodo',
  modality: 'Modalidad',
  generatedAt: 'Fecha de generación',
  startDate: 'Fecha de inicio',
  endDate: 'Fecha de término',
  periodStartDate: 'Inicio del periodo',
  periodEndDate: 'Término del periodo',
  reportedHours: 'Horas del reporte',
  reportAccumulatedHours: 'Horas acumuladas del reporte',
  accumulatedHours: 'Horas acumuladas',
  reportNumber: 'Número de reporte',
  realizationPeriod: 'Periodo de realización',
  finalMark: 'Marca final',
  issueDate: 'Fecha de expedición',
  commitmentDate: 'Fecha de compromiso',
  city: 'Ciudad',
  evaluationStartDate: 'Inicio de evaluación',
  evaluationEndDate: 'Término de evaluación',
  actBody: 'Cuerpo del acta',
  actDate: 'Fecha del acta',
  outreachAuthority: 'Autoridad de Vinculación',
  directorAuthority: 'Dirección General',
  letterDate: 'Fecha del oficio',
  letterFolio: 'Número de oficio',
  letterSubject: 'Asunto',
  recipientBlock: 'Destinatario',
  letterBody: 'Cuerpo de la carta',
  authorityInitials: 'Iniciales de archivo',
}

const templateMeta: Record<string, { code: string; desc: string }> = {
  'ss-application': {
    code: 'ANEXO XVIII',
    desc: 'Formato de apertura de Servicio Social con datos del prestador y unidad receptora.',
  },
  'ss-commitment': {
    code: 'ANEXO XX',
    desc: 'Carta Compromiso prellenada para descarga y firma autógrafa del estudiante.',
  },
  'ss-report': {
    code: 'ANEXO XXII',
    desc: 'Plantilla compartida para reportes bimestrales acumulativos (R1, R2 y R3).',
  },
  'ss-supervisor-evaluation': {
    code: 'ANEXO XXIII',
    desc: 'Evaluación cualitativa bimestral por parte del supervisor externo.',
  },
  'ss-self-evaluation': {
    code: 'ANEXO XXIV',
    desc: 'Autoevaluación bimestral de desempeño del prestador de Servicio Social.',
  },
  'ss-termination': {
    code: 'ANEXO XIX',
    desc: 'Carta de Terminación con destinatarios institucionales dinámicos.',
  },
  'ss-activity': {
    code: 'ANEXO XXV',
    desc: 'Evaluación final de actividades e impacto social comunitario.',
  },
  'ss-acceptance-example': {
    code: 'EJEMPLO CA',
    desc: 'Guía estática descargable para Carta de Aceptación en hoja membretada.',
  },
  'ss-individual-act': {
    code: 'ACTA OFICIAL',
    desc: 'Acta Individual emitida por Vinculación al liberar el Servicio Social.',
  },
  'ss-presentation-letter': {
    code: 'OFICIO CP',
    desc: 'Carta de Presentación oficial emitida por Vinculación al aprobar el Servicio Social.',
  },
  'pp-evaluation': {
    code: 'ANEXO XVII',
    desc: 'Evaluación de Productividad Laboral para Prácticas Profesionales.',
  },
  'pp-presentation-letter': {
    code: 'OFICIO CP',
    desc: 'Carta de Presentación oficial emitida por Vinculación al aprobar Prácticas Profesionales.',
  },
}

const kpiMetrics = computed(() => {
  const all = catalog.value
  return {
    total: all.length,
    socialService: all.filter((t) => t.area === 'social_service').length,
    internship: all.filter((t) => t.area === 'internship').length,
    drafts: all.filter((t) => t.draftId !== null).length,
  }
})

const filteredCatalog = computed(() => {
  const q = catalogSearch.value.trim().toLowerCase()
  return catalog.value.filter((item) => {
    if (areaFilter.value === 'social_service' && item.area !== 'social_service') return false
    if (areaFilter.value === 'internship' && item.area !== 'internship') return false
    if (areaFilter.value === 'draft' && item.draftId === null) return false
    if (!q) return true
    const title = (labels[item.key] ?? item.key).toLowerCase()
    const code = (templateMeta[item.key]?.code ?? '').toLowerCase()
    return title.includes(q) || code.includes(q) || item.key.toLowerCase().includes(q)
  })
})

const publishedHistory = computed(() => history.value.filter((item) => item.publishedAt))

const placedFieldsCount = computed(() => {
  if (!draft.value) return 0
  return draft.value.layout.fields.filter((f) => f !== null).length
})

const totalSlotsCount = computed(() => draft.value?.slots.length ?? 0)

const allFieldsPlaced = computed(() => {
  if (!draft.value || !current.value) return false
  if (current.value.mode === 'static') return true
  return draft.value.layout.fields.every((f) => f !== null)
})

const hasBrandingZones = computed(() =>
  Boolean(draft.value?.layout.logoZones?.length || draft.value?.layout.authorityFields?.length),
)

function slotLabel(slot: TemplateSlot | undefined): string {
  if (!slot) return ''
  const detail = slot.matchValue ?? slot.format
  return [
    labels[slot.key] ?? slot.key,
    slot.followingKey ? labels[slot.followingKey] : undefined,
    detail,
  ]
    .filter(Boolean)
    .join(' · ')
}

const activeFieldErrors = computed(() => {
  const slot = draft.value?.slots[selected.value]
  return slot
    ? [
        ...(fieldErrors.value[slot.key] ?? []),
        ...(fieldErrors.value[slot.followingKey ?? ''] ?? []),
      ]
    : []
})

const date = (value: string | null): string =>
  value
    ? new Intl.DateTimeFormat('es-MX', { dateStyle: 'short', timeStyle: 'short' }).format(
        new Date(value),
      )
    : 'Borrador'

async function action(work: () => Promise<void>): Promise<void> {
  busy.value = true
  error.value = ''
  message.value = ''
  fieldErrors.value = {}
  try {
    await work()
  } catch (cause) {
    if (isAxiosError(cause) && cause.response?.data instanceof Blob) {
      const response = cause.response
      try {
        response.data = JSON.parse(await response.data.text())
      } catch {
        /* Fallback to generic message */
      }
    }
    fieldErrors.value = problemFields(cause)
    error.value = problemMessage(cause, 'La operación falló. Vuelve a intentar.')
  } finally {
    busy.value = false
  }
}

async function csrf() {
  const response = await http.get<{ token: string }>(base + '/csrf')
  return { headers: { 'X-CSRF-TOKEN': response.data.token } }
}

async function list(): Promise<void> {
  catalog.value = (await http.get<TemplateSummary[]>(base)).data
}

async function selectTemplate(value: string): Promise<void> {
  if (!value) return
  key.value = value
  draft.value = undefined
  source.value = undefined
  restoreId.value = undefined
  restoreDialogOpen.value = false
  historyDialogOpen.value = false
  confirmingDiscard.value = false
  reason.value = ''
  dirty.value = false
  editingLogos.value = false
  reviewed.value = { normal: false, long: false }

  const [versions, events] = await Promise.all([
    http.get<VersionSummary[]>(route.value + '/versions'),
    http.get<TemplateActivation[]>(route.value + '/activations'),
  ])
  history.value = versions.data
  activations.value = events.data

  if (current.value?.draftId) {
    const response = await http.get<TemplateVersion>(
      route.value + '/versions/' + current.value.draftId,
    )
    await loadDraft(response.data)
  }
}

function handleCardSelect(targetKey: string): void {
  if (busy.value) return
  if (dirty.value) {
    error.value =
      'Guarda o deshaz los cambios locales del borrador actual antes de cambiar de plantilla.'
    return
  }
  if (key.value === targetKey) return
  void action(() => selectTemplate(targetKey))
}

async function loadDraft(value: TemplateVersion): Promise<void> {
  const file = await http.get<Blob>(route.value + '/versions/' + value.id + '/file', {
    responseType: 'blob',
    params: { source: true },
  })
  draft.value = value
  source.value = file.data
  selected.value = 0
  page.value = 0
  cleanBranding.value = false
  if (!value.layout.logoZones?.length) editingLogos.value = false
  dirty.value = false
  reviewed.value = { normal: false, long: false }
}

function openFile(blob: Blob, title: string): void {
  previewBlob.value = blob
  previewTitle.value = title
  viewer.value = true
}

async function readVersion(id: number): Promise<void> {
  const response = await http.get<Blob>(route.value + '/versions/' + id + '/file', {
    responseType: 'blob',
  })
  const match = history.value.find((v) => v.id === id)
  const label = match?.versionNumber ?? (current.value?.activeVersionId === id ? current.value.activeVersionNumber : null) ?? id
  openFile(response.data, (labels[key.value] ?? key.value) + ' · versión ' + label)
}

async function createDraft(): Promise<void> {
  const response = await http.post<TemplateVersion>(route.value + '/draft', null, await csrf())
  await list()
  await loadDraft(response.data)
  message.value = 'Borrador creado a partir de la versión activa.'
}

async function replaceFile(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return

  if (!file.name.toLowerCase().endsWith('.pdf') && file.type !== 'application/pdf') {
    error.value = 'Selecciona únicamente un archivo en formato PDF (.pdf).'
    return
  }

  if (file.size > MAX_PDF_BYTES) {
    error.value = 'El archivo supera el límite institucional de 5 MB para plantillas PDF.'
    return
  }

  await action(async () => {
    if (!draft.value) return
    const body = new FormData()
    body.append('file', file)
    const response = await http.put<TemplateVersion>(route.value + '/draft/file', body, {
      ...(await csrf()),
      params: { revision: draft.value.revision, cleanBranding: cleanBranding.value },
    })
    await loadDraft(response.data)
    message.value = 'PDF cargado. Revisa todas las posiciones antes de publicar.'
  })
}

function change(): void {
  dirty.value = true
  reviewed.value = { normal: false, long: false }
}

function selectSlot(i: number): void {
  selected.value = i
  page.value = draft.value?.layout.fields[i]?.page ?? page.value
}

function putPlacement(i: number, value: Placement): void {
  if (!draft.value) return
  draft.value.layout.fields[i] = value
  change()
}

function place(): void {
  const size = draft.value?.layout.pageSizes[page.value]
  if (!size) return
  const slot = draft.value?.slots[selected.value]
  const x = Math.min(36, size.width / 4)
  const y = Math.min(36, size.height / 4)
  const width = Math.min(160, size.width - x)
  const height = Math.min(28, size.height - y)
  putPlacement(selected.value, {
    x,
    y,
    width,
    height,
    page: page.value,
    alignment: slot?.alignment ?? 'left',
    fontSize: null,
    minFontSize: null,
    rows: slot?.rows ? [{ x, width, baseline: y + height * 0.65 }] : null,
  })
}

function addRow(): void {
  if (!field.value) return
  const rows = field.value.rows ?? []
  const start = rows.at(-1)?.baseline ?? field.value.y
  const bottom = field.value.y + field.value.height
  if (bottom - start < 0.02) return
  field.value.rows = [
    ...rows,
    { x: field.value.x, width: field.value.width, baseline: (bottom + start) / 2 },
  ]
  if (field.value.alignment === 'justify') field.value.alignment = 'left'
  change()
}

function removeRow(i: number): void {
  if (!field.value?.rows) return
  const rows = field.value.rows.filter((_, index) => index !== i)
  field.value.rows = rows.length ? rows : null
  change()
}

async function saveLayout(): Promise<void> {
  if (!draft.value) return
  const { revision, layout } = draft.value
  const fontValue = (value: number | null) =>
    value === null || typeof value === 'number' ? value : null
  const fields = layout.fields.map(
    (placement) =>
      placement && {
        ...placement,
        fontSize: fontValue(placement.fontSize),
        minFontSize: fontValue(placement.minFontSize),
      },
  )
  draft.value = (
    await http.put<TemplateVersion>(
      route.value + '/draft/layout',
      {
        revision,
        font: layout.font,
        fontSize: layout.fontSize,
        minFontSize: layout.minFontSize,
        fields,
      },
      await csrf(),
    )
  ).data
  dirty.value = false
  reviewed.value = { normal: false, long: false }
  message.value = 'Configuración guardada.'
}

async function preview(longSample: boolean): Promise<void> {
  if (!draft.value) return
  const result = await http.post<Blob>(route.value + '/draft/preview', null, {
    ...(await csrf()),
    params: { revision: draft.value.revision, longSample },
    responseType: 'blob',
  })
  openFile(result.data, longSample ? 'Muestra larga' : 'Muestra normal')
  reviewed.value[longSample ? 'long' : 'normal'] = true
}

async function saveLogos(logos: LogoPlacement[]): Promise<void> {
  if (!draft.value) return
  const { data } = await http.put<TemplateVersion>(
    route.value + '/draft/logos',
    {
      revision: draft.value.revision,
      logos,
    },
    await csrf(),
  )
  draft.value = data
  dirty.value = false
  reviewed.value = { normal: false, long: false }
  message.value = 'Logotipos guardados.'
}

async function adoptAuthorityBase(): Promise<void> {
  if (!draft.value) return
  const { data } = await http.post<TemplateVersion>(
    route.value + '/draft/adopt-authority-base',
    null,
    {
      ...(await csrf()),
      params: { revision: draft.value.revision },
    },
  )
  await loadDraft(data)
  message.value = 'Base actualizada. Los campos del borrador se conservaron.'
}

function openRestoreDialog(versionId: number): void {
  restoreId.value = versionId
  reason.value = ''
  historyDialogOpen.value = false
  restoreDialogOpen.value = true
}

function closeRestoreDialog(): void {
  restoreDialogOpen.value = false
  restoreId.value = undefined
  reason.value = ''
}

async function activate(id?: number): Promise<void> {
  if (!current.value) return
  await http.post(
    id === undefined ? route.value + '/draft/publish' : route.value + '/versions/' + id + '/restore',
    {
      templateRevision: current.value.revision,
      draftRevision: draft.value?.revision,
      reason: reason.value,
    },
    await csrf(),
  )
  restoreDialogOpen.value = false
  restoreId.value = undefined
  await list()
  await selectTemplate(key.value)
  message.value =
    id === undefined
      ? 'Plantilla publicada para nuevas aperturas.'
      : 'Versión restaurada para nuevas aperturas.'
}

async function discard(): Promise<void> {
  if (!draft.value) return
  await http.delete(route.value + '/draft', {
    ...(await csrf()),
    params: { revision: draft.value.revision },
  })
  confirmingDiscard.value = false
  await list()
  await selectTemplate(key.value)
  message.value = 'Borrador descartado.'
}

async function refreshWorkspace(): Promise<void> {
  await list()
  if (key.value) {
    await selectTemplate(key.value)
  }
}

onMounted(() => action(list))
</script>

<template>
  <UiBasePage :fluid="true" class="fullscreen-page">
    <!-- Encabezado Ejecutivo Compacto -->
    <header class="exec-header">
      <div class="exec-header__left">
        <div class="exec-eyebrow">
          <span class="exec-badge">ESTUDIO DE FORMATOS OFICIALES PDF</span>
          <span class="exec-period">· Versionado SGC ISO 9001:2015 · Plantel 05DIT0001V</span>
        </div>
        <div class="title-row">
          <h1 class="exec-title">Plantillas documentales</h1>
          <div class="header-actions">
            <UiButton
              variant="secondary"
              size="sm"
              :disabled="busy || dirty"
              @click="action(refreshWorkspace)"
            >
              Sincronizar
            </UiButton>
          </div>
        </div>
      </div>

      <div class="exec-kpis" aria-label="Indicadores de plantillas documentales">
        <button
          type="button"
          class="mini-kpi"
          :class="{ 'mini-kpi--active': areaFilter === 'all' }"
          @click="areaFilter = 'all'"
        >
          <span class="mini-kpi__label">Formatos</span>
          <strong class="mini-kpi__value">{{ kpiMetrics.total }}</strong>
        </button>

        <button
          type="button"
          class="mini-kpi mini-kpi--navy"
          :class="{ 'mini-kpi--active': areaFilter === 'social_service' }"
          @click="areaFilter = areaFilter === 'social_service' ? 'all' : 'social_service'"
        >
          <span class="mini-kpi__label">Servicio Social</span>
          <strong class="mini-kpi__value">{{ kpiMetrics.socialService }}</strong>
        </button>

        <button
          type="button"
          class="mini-kpi mini-kpi--emerald"
          :class="{ 'mini-kpi--active': areaFilter === 'internship' }"
          @click="areaFilter = areaFilter === 'internship' ? 'all' : 'internship'"
        >
          <span class="mini-kpi__label">Prácticas Prof.</span>
          <strong class="mini-kpi__value">{{ kpiMetrics.internship }}</strong>
        </button>

        <button
          type="button"
          class="mini-kpi mini-kpi--gold"
          :class="{ 'mini-kpi--active': areaFilter === 'draft' }"
          @click="areaFilter = areaFilter === 'draft' ? 'all' : 'draft'"
        >
          <span class="mini-kpi__label">En Borrador</span>
          <strong class="mini-kpi__value">{{ kpiMetrics.drafts }}</strong>
        </button>
      </div>
    </header>

    <!-- Avisos Compactos -->
    <UiAlert v-if="error" tone="danger" role="alert" class="compact-banner">
      {{ error }}
    </UiAlert>
    <div v-if="message" role="status" class="studio-status-banner">
      <span class="studio-status-dot" aria-hidden="true" />
      <span class="studio-status-text">{{ message }}</span>
      <button type="button" class="status-close-btn" aria-label="Ocultar aviso" @click="message = ''">
        ✕
      </button>
    </div>

    <!-- Área Principal Fija a 100dvh sin scroll exterior -->
    <div class="studio-grid" :aria-busy="busy">
      <!-- Riel Lateral Compacto -->
      <UiCard class="rail-card">
        <div class="rail-card__head">
          <h2 class="rail-card__title">CATÁLOGO DE FORMATOS</h2>
          <span class="rail-card__count">{{ filteredCatalog.length }}</span>
        </div>

        <div class="rail-controls">
          <div class="field-group">
            <label for="institutional-format-select" class="filter-label">
              Formato institucional
            </label>
            <select
              id="institutional-format-select"
              class="compact-select"
              :value="key"
              :disabled="busy || dirty"
              @change="action(() => selectTemplate(($event.target as HTMLSelectElement).value))"
            >
              <option value="" disabled>Selecciona un formato</option>
              <option v-for="item in catalog" :key="item.key" :value="item.key">
                {{ labels[item.key] ?? item.key }}
              </option>
            </select>
          </div>

          <input
            v-if="catalog.length > 3"
            v-model="catalogSearch"
            type="search"
            class="compact-input"
            placeholder="Filtrar por anexo o nombre..."
            aria-label="Filtrar catálogo de plantillas"
          />
        </div>

        <p v-if="!catalog.length && !busy && !error" class="rail-empty">
          El catálogo todavía está vacío.
        </p>

        <div v-else class="template-rail-list">
          <button
            v-for="item in filteredCatalog"
            :key="item.key"
            type="button"
            class="template-rail-item"
            :class="{ 'template-rail-item--active': key === item.key }"
            :disabled="busy"
            @click="handleCardSelect(item.key)"
          >
            <div class="template-rail-item__top">
              <span class="anexo-code-pill">
                {{ templateMeta[item.key]?.code ?? item.key.toUpperCase() }}
              </span>
              <span
                class="area-mini-tag"
                :class="item.area === 'social_service' ? 'area-mini-tag--ss' : 'area-mini-tag--pp'"
              >
                {{ item.area === 'social_service' ? 'SS' : 'PP' }}
              </span>
            </div>
            <strong class="template-rail-item__title">{{ labels[item.key] ?? item.key }}</strong>
            <div class="template-rail-item__meta">
              <span>
                {{
                  item.activeVersionId
                    ? `Activa v${item.activeVersionNumber ?? item.activeVersionId}`
                    : 'Sin publicar'
                }}
              </span>
              <span v-if="item.draftId" class="draft-indicator">· Borrador #{{ item.draftId }}</span>
            </div>
          </button>
        </div>
      </UiCard>

      <!-- Tarjeta Derecha de Trabajo (100% contenida) -->
      <UiCard class="studio-card">
        <!-- Vista Inicial Compacta (cuando aún no se selecciona plantilla) -->
        <template v-if="!current">
          <div class="welcome-strip">
            <div>
              <h2 class="welcome-title">Selecciona un formato para consultar o editar su diseño</h2>
              <p class="welcome-subtitle">
                Flujo seguro en 4 pasos: <strong>1.</strong> Crear borrador · <strong>2.</strong> Ajustar PDF/campos/logos · <strong>3.</strong> Validar muestras · <strong>4.</strong> Publicar con motivo.
              </p>
            </div>
          </div>

          <div class="overview-scroll">
            <div class="overview-cards-grid">
              <button
                v-for="item in filteredCatalog"
                :key="item.key"
                type="button"
                class="overview-format-card"
                :disabled="busy"
                @click="handleCardSelect(item.key)"
              >
                <div class="overview-format-card__top">
                  <span class="anexo-code-pill">
                    {{ templateMeta[item.key]?.code ?? item.key }}
                  </span>
                  <UiBadge :tone="item.draftId ? 'warning' : 'success'">
                    {{
                      item.draftId
                        ? `Borrador #${item.draftId}`
                        : `v${item.activeVersionNumber ?? item.activeVersionId ?? '—'}`
                    }}
                  </UiBadge>
                </div>
                <h3>{{ labels[item.key] ?? item.key }}</h3>
                <p>{{ templateMeta[item.key]?.desc ?? 'Formato oficial PDF.' }}</p>
                <div class="overview-format-card__foot">
                  <span>{{ item.area === 'social_service' ? 'Servicio Social' : 'Prácticas Prof.' }}</span>
                  <span>· {{ item.mode === 'prefill' ? 'Prellenado' : 'Estático' }}</span>
                </div>
              </button>
            </div>
          </div>
        </template>

        <!-- Vista de Formato Seleccionado -->
        <template v-else>
          <!-- Barra Superior Compacta del Formato -->
          <div class="studio-top-bar">
            <div class="studio-top-bar__info">
              <span class="anexo-code-pill">
                {{ templateMeta[current.key]?.code ?? current.key }}
              </span>
              <h2 class="selected-format-title">{{ labels[current.key] ?? current.key }}</h2>
              <UiBadge :tone="current.activeVersionId ? 'success' : 'warning'">
                Versión activa {{ current.activeVersionNumber ?? current.activeVersionId ?? 'Sin publicar' }}
              </UiBadge>
              <template v-if="draft">
                <span class="draft-pill">Borrador #{{ draft.id }} · rev {{ draft.revision }}</span>
                <UiBadge
                  v-if="current.mode === 'prefill'"
                  :tone="allFieldsPlaced ? 'info' : 'warning'"
                >
                  {{ placedFieldsCount }}/{{ totalSlotsCount }} campos
                </UiBadge>
              </template>
              <UiBadge v-if="dirty" tone="warning">Sin guardar</UiBadge>
            </div>

            <div class="studio-top-bar__actions">
              <div v-if="draft?.layout.logoZones?.length" class="segmented-mode-tabs">
                <button
                  type="button"
                  class="mode-tab-btn"
                  :class="{ 'mode-tab-btn--active': !editingLogos }"
                  :aria-pressed="!editingLogos"
                  :disabled="busy || dirty"
                  @click="editingLogos = false"
                >
                  Campos
                </button>
                <button
                  type="button"
                  class="mode-tab-btn"
                  :class="{ 'mode-tab-btn--active': editingLogos }"
                  :aria-pressed="editingLogos"
                  :disabled="busy || dirty"
                  @click="editingLogos = true"
                >
                  Logotipos
                </button>
              </div>

              <UiButton
                v-if="current.activeVersionId"
                variant="secondary"
                size="sm"
                :disabled="busy"
                @click="action(() => readVersion(current!.activeVersionId!))"
              >
                Ver activa
              </UiButton>
              <UiButton
                v-if="!draft"
                variant="primary"
                size="sm"
                :disabled="busy || !!current.draftId"
                @click="action(createDraft)"
              >
                Crear borrador
              </UiButton>
              <UiButton
                v-if="draft"
                variant="secondary"
                size="sm"
                :disabled="busy"
                @click="historyDialogOpen = true"
              >
                Historial ({{ publishedHistory.length }})
              </UiButton>
              <UiButton
                variant="secondary"
                size="sm"
                :disabled="busy || dirty"
                @click="
                  action(async () => {
                    await list()
                    await selectTemplate(key)
                  })
                "
              >
                Actualizar estado
              </UiButton>
              <UiButton
                v-if="draft && dirty"
                variant="secondary"
                size="sm"
                :disabled="busy"
                @click="action(() => selectTemplate(key))"
              >
                Deshacer cambios locales
              </UiButton>
              <UiButton
                v-if="draft"
                variant="danger"
                size="sm"
                :disabled="busy"
                @click="confirmingDiscard = true"
              >
                Descartar borrador
              </UiButton>
            </div>
          </div>

          <!-- Sub-barra Compacta de Operaciones del Borrador (PDF Sustituto + Muestras + Publicación) -->
          <div v-if="draft" class="draft-ops-strip">
            <div class="draft-ops-box">
              <label for="draft-replace-pdf-input" class="ops-label">PDF sustituto</label>
              <input
                id="draft-replace-pdf-input"
                type="file"
                accept="application/pdf,.pdf"
                class="compact-file-input"
                :disabled="busy || dirty"
                @change="replaceFile"
              />
              <label v-if="hasBrandingZones" class="clean-branding-inline">
                <input v-model="cleanBranding" type="checkbox" :disabled="busy || dirty" />
                <span>Conservar zonas de identidad. El PDF sustituto debe traer esas zonas limpias.</span>
              </label>
              <UiButton
                v-if="draft.canAdoptAuthorityBase"
                variant="secondary"
                size="sm"
                :disabled="busy || dirty"
                @click="action(adoptAuthorityBase)"
              >
                Adoptar base limpia
              </UiButton>
            </div>

            <div class="draft-ops-box draft-ops-box--publish">
              <div class="sample-btns">
                <UiButton
                  variant="secondary"
                  size="sm"
                  :disabled="busy || dirty || !allFieldsPlaced"
                  @click="action(() => preview(false))"
                >
                  {{ reviewed.normal ? 'Volver a ver muestra normal' : 'Ver muestra normal' }}
                </UiButton>
                <UiBadge v-if="reviewed.normal" tone="success">OK</UiBadge>
                <UiButton
                  variant="secondary"
                  size="sm"
                  :disabled="busy || dirty || !allFieldsPlaced"
                  @click="action(() => preview(true))"
                >
                  {{ reviewed.long ? 'Volver a ver muestra larga' : 'Ver muestra larga' }}
                </UiButton>
                <UiBadge v-if="reviewed.long" tone="success">OK</UiBadge>
              </div>

              <div v-if="!restoreDialogOpen" class="publish-inline-group">
                <label for="publish-reason-input" class="ops-label">Motivo de publicación</label>
                <input
                  id="publish-reason-input"
                  v-model="reason"
                  class="compact-input publish-reason-input"
                  type="text"
                  maxlength="1000"
                  placeholder="Motivo para auditoría..."
                  :disabled="busy"
                />
                <UiButton
                  variant="primary"
                  size="sm"
                  :disabled="
                    busy ||
                    dirty ||
                    !allFieldsPlaced ||
                    !reviewed.normal ||
                    !reviewed.long ||
                    !reason.trim()
                  "
                  @click="action(() => activate())"
                >
                  Publicar para nuevas aperturas
                </UiButton>
              </div>
            </div>
          </div>

          <!-- Cuerpo Principal del Estudio (flex: 1, scroll solo interno) -->
          <div class="studio-body">
            <!-- Modo Borrador Abierto: Lienzo + Inspector -->
            <template v-if="draft">
              <TemplateLogoEditor
                v-if="source && editingLogos"
                :key="draft.revision"
                :draft="draft"
                :source="source"
                :busy="busy"
                @changed="change"
                @save="(logos) => action(() => saveLogos(logos))"
              />

              <div
                v-else-if="source"
                class="editor"
                :class="{ 'editor--single': current.mode !== 'prefill' }"
              >
                <TemplateCanvas
                  v-model:page="page"
                  :blob="source"
                  :page-sizes="draft.layout.pageSizes"
                  :fields="draft.layout.fields"
                  :selected="selected"
                  @select="selectSlot"
                  @placement="putPlacement"
                />

                <fieldset v-if="current.mode === 'prefill'" class="inspector" :disabled="busy">
                  <legend>Configuración</legend>

                  <!-- Recuadro 1: Tipografía global -->
                  <div class="inspector-box">
                    <span class="inspector-box__tag">TIPOGRAFÍA DE PLANTILLA</span>
                    <div class="field-group">
                      <label for="tpl-font-select">Fuente de plantilla</label>
                      <select
                        id="tpl-font-select"
                        v-model="draft.layout.font"
                        class="compact-select"
                        @change="change"
                      >
                        <option>Arial</option>
                        <option>Century Gothic</option>
                      </select>
                    </div>
                    <div class="numbers">
                      <div class="field-group">
                        <label for="tpl-nominal-size">Tamaño nominal</label>
                        <input
                          id="tpl-nominal-size"
                          v-model.number="draft.layout.fontSize"
                          class="compact-input"
                          type="number"
                          step=".5"
                          @input="change"
                        />
                      </div>
                      <div class="field-group">
                        <label for="tpl-min-size">Tamaño mínimo</label>
                        <input
                          id="tpl-min-size"
                          v-model.number="draft.layout.minFontSize"
                          class="compact-input"
                          type="number"
                          step=".5"
                          @input="change"
                        />
                      </div>
                    </div>
                  </div>

                  <!-- Recuadro 2: Campo activo y coordenadas -->
                  <div class="inspector-box">
                    <span class="inspector-box__tag">GEOMETRÍA DEL CAMPO (PT)</span>
                    <div class="field-group">
                      <label for="tpl-slot-select">Campo</label>
                      <select
                        id="tpl-slot-select"
                        class="compact-select"
                        :value="selected"
                        @change="selectSlot(Number(($event.target as HTMLSelectElement).value))"
                      >
                        <option v-for="(slot, i) in draft.slots" :key="i" :value="i">
                          {{ i + 1 }}. {{ slotLabel(slot) }}{{ draft.layout.fields[i] ? '' : ' · Sin ubicar' }}
                        </option>
                      </select>
                    </div>

                    <p
                      v-for="entry in activeFieldErrors"
                      :key="entry"
                      class="field-validation-msg"
                    >
                      {{ entry }}
                    </p>

                    <div v-if="!field" class="unplaced-callout">
                      <span>Campo aún sin ubicar en el PDF.</span>
                      <UiButton variant="primary" size="sm" @click="place">
                        Ubicar en esta página
                      </UiButton>
                    </div>

                    <template v-else>
                      <div class="numbers">
                        <div class="field-group">
                          <label for="tpl-field-page">Página del campo</label>
                          <select
                            id="tpl-field-page"
                            v-model.number="field.page"
                            class="compact-select"
                            @change="page = field.page; change()"
                          >
                            <option v-for="(_, i) in draft.layout.pageSizes" :key="i" :value="i">
                              {{ i + 1 }}
                            </option>
                          </select>
                        </div>
                        <div class="field-group">
                          <label for="tpl-field-align">Alineación</label>
                          <select
                            id="tpl-field-align"
                            v-model="field.alignment"
                            class="compact-select"
                            @change="change"
                          >
                            <option value="left">Izquierda</option>
                            <option value="center">Centro</option>
                            <option value="right">Derecha</option>
                            <option v-if="!field.rows" value="justify">Justificada</option>
                          </select>
                        </div>
                      </div>

                      <div class="numbers">
                        <div class="field-group">
                          <label for="tpl-field-x">X (pt)</label>
                          <input
                            id="tpl-field-x"
                            v-model.number="field.x"
                            class="compact-input"
                            type="number"
                            step=".1"
                            @input="change"
                          />
                        </div>
                        <div class="field-group">
                          <label for="tpl-field-y">Y (pt)</label>
                          <input
                            id="tpl-field-y"
                            v-model.number="field.y"
                            class="compact-input"
                            type="number"
                            step=".1"
                            @input="change"
                          />
                        </div>
                        <div class="field-group">
                          <label for="tpl-field-w">Ancho (pt)</label>
                          <input
                            id="tpl-field-w"
                            v-model.number="field.width"
                            class="compact-input"
                            type="number"
                            step=".1"
                            @input="change"
                          />
                        </div>
                        <div class="field-group">
                          <label for="tpl-field-h">Alto (pt)</label>
                          <input
                            id="tpl-field-h"
                            v-model.number="field.height"
                            class="compact-input"
                            type="number"
                            step=".1"
                            @input="change"
                          />
                        </div>
                        <div class="field-group">
                          <label for="tpl-field-font">Tamaño del campo</label>
                          <input
                            id="tpl-field-font"
                            v-model.number="field.fontSize"
                            class="compact-input"
                            type="number"
                            step=".5"
                            placeholder="Heredado"
                            @input="change"
                          />
                        </div>
                        <div class="field-group">
                          <label for="tpl-field-minfont">Mínimo del campo</label>
                          <input
                            id="tpl-field-minfont"
                            v-model.number="field.minFontSize"
                            class="compact-input"
                            type="number"
                            step=".5"
                            placeholder="Heredado"
                            @input="change"
                          />
                        </div>
                      </div>

                      <!-- Renglones del campo -->
                      <div class="rows-stack">
                        <fieldset
                          v-for="(row, i) in field.rows"
                          :key="i"
                          class="row-settings"
                        >
                          <legend>Renglón {{ i + 1 }}</legend>
                          <div class="numbers numbers--3">
                            <div class="field-group">
                              <label :for="`row-x-${i}`">X (pt)</label>
                              <input
                                :id="`row-x-${i}`"
                                v-model.number="row.x"
                                class="compact-input"
                                type="number"
                                step=".1"
                                @input="change"
                              />
                            </div>
                            <div class="field-group">
                              <label :for="`row-w-${i}`">Ancho (pt)</label>
                              <input
                                :id="`row-w-${i}`"
                                v-model.number="row.width"
                                class="compact-input"
                                type="number"
                                step=".1"
                                @input="change"
                              />
                            </div>
                            <div class="field-group">
                              <label :for="`row-base-${i}`">Línea base (pt)</label>
                              <input
                                :id="`row-base-${i}`"
                                v-model.number="row.baseline"
                                class="compact-input"
                                type="number"
                                step=".1"
                                @input="change"
                              />
                            </div>
                          </div>
                          <UiButton
                            variant="secondary"
                            size="sm"
                            :disabled="
                              field.rows?.length === 1 && !!draft.slots[selected]?.followingKey
                            "
                            @click="removeRow(i)"
                          >
                            Quitar renglón
                          </UiButton>
                        </fieldset>

                        <UiButton variant="secondary" size="sm" @click="addRow">
                          Añadir renglón
                        </UiButton>
                      </div>
                    </template>
                  </div>

                  <div class="inspector-save-bar">
                    <UiButton
                      variant="primary"
                      size="sm"
                      :disabled="!dirty"
                      @click="action(saveLayout)"
                    >
                      Guardar configuración
                    </UiButton>
                  </div>
                </fieldset>
              </div>
            </template>

            <!-- Modo Consulta (sin borrador abierto): Versiones + Bitácora lado a lado sin scroll exterior -->
            <div v-else class="readonly-split">
              <div class="subpanel">
                <div class="subpanel__head">
                  <h3 class="subpanel__title">HISTORIAL DE VERSIONES PUBLICADAS</h3>
                  <span class="subpanel__meta">{{ publishedHistory.length }} versiones</span>
                </div>

                <div class="subpanel__scroll subpanel__scroll--padded">
                  <p v-if="publishedHistory.length === 0" class="empty-panel-copy">
                    Sin versiones publicadas todavía.
                  </p>
                  <ul v-else class="versions-card-list">
                    <li
                      v-for="version in publishedHistory"
                      :key="version.id"
                      class="version-card"
                      :class="{ 'version-card--active': current.activeVersionId === version.id }"
                    >
                      <div class="version-card__top">
                        <div class="version-card__identity">
                          <strong class="version-card__title">Versión {{ version.versionNumber || version.id }}</strong>
                          <UiBadge :tone="current.activeVersionId === version.id ? 'success' : 'info'">
                            {{ current.activeVersionId === version.id ? 'Activa' : 'Histórica' }}
                          </UiBadge>
                        </div>
                        <div class="version-row-actions">
                          <UiButton
                            variant="secondary"
                            size="sm"
                            :disabled="busy"
                            @click="action(() => readVersion(version.id))"
                          >
                            Ver PDF
                          </UiButton>
                          <UiButton
                            v-if="current.activeVersionId !== version.id"
                            variant="secondary"
                            size="sm"
                            :disabled="busy || dirty"
                            @click="openRestoreDialog(version.id)"
                          >
                            Restaurar
                          </UiButton>
                        </div>
                      </div>

                      <div class="version-card__meta">
                        <span>Publicada: {{ date(version.publishedAt) }}</span>
                        <code class="hash-pill" :title="version.sha256">
                          SHA-256: {{ version.sha256 ? `${version.sha256.slice(0, 10)}…` : 'Verificado' }}
                        </code>
                      </div>
                    </li>
                  </ul>
                </div>
              </div>

              <div class="subpanel">
                <div class="subpanel__head">
                  <h3 class="subpanel__title">EVENTOS DE ACTIVACIÓN Y AUDITORÍA</h3>
                  <span class="subpanel__meta">{{ activations.length }} registros</span>
                </div>

                <div class="subpanel__scroll subpanel__scroll--padded">
                  <div class="start-draft-callout">
                    <div>
                      <strong>¿Necesitas ajustar campos, logotipos o sustituir el PDF?</strong>
                      <p>{{ templateMeta[current.key]?.desc }}</p>
                    </div>
                    <UiButton
                      variant="primary"
                      size="sm"
                      :disabled="busy || !!current.draftId"
                      @click="action(createDraft)"
                    >
                      Crear borrador
                    </UiButton>
                  </div>

                  <ul class="activations-timeline">
                    <li v-for="(event, i) in activations" :key="i" class="activation-item">
                      <UiBadge
                        :tone="
                          event.action === 'publish'
                            ? 'success'
                            : event.action === 'restore'
                              ? 'warning'
                              : 'info'
                        "
                      >
                        {{
                          {
                            import: 'Importación',
                            publish: 'Publicación',
                            restore: 'Restauración',
                          }[event.action]
                        }}
                      </UiBadge>
                      <span class="activation-meta">
                        <strong>v{{ event.versionNumber ?? event.versionId }}</strong> · {{ date(event.createdAt) }}
                        <template v-if="event.actorId"> · Usuario #{{ event.actorId }}</template>
                      </span>
                      <span class="activation-reason">{{ event.reason }}</span>
                    </li>
                  </ul>
                </div>
              </div>
            </div>
          </div>
        </template>
      </UiCard>
    </div>

    <!-- Modal de Historial cuando el Borrador está abierto -->
    <UiDialog
      v-model="historyDialogOpen"
      :title="`Historial · ${current ? (labels[current.key] ?? current.key) : ''}`"
      size="lg"
    >
      <div class="modal-history-stack">
        <div class="versions-modal-wrap">
          <table class="versions-table">
            <thead>
              <tr>
                <th scope="col">VERSIÓN</th>
                <th scope="col">PUBLICACIÓN</th>
                <th scope="col">SHA-256</th>
                <th scope="col">ESTADO</th>
                <th scope="col" class="th-right">ACCIONES</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="version in publishedHistory" :key="version.id">
                <td><strong>Versión {{ version.versionNumber || version.id }}</strong></td>
                <td>{{ date(version.publishedAt) }}</td>
                <td>
                  <code class="hash-pill" :title="version.sha256">
                    {{ version.sha256 ? `${version.sha256.slice(0, 10)}…` : 'Verificado' }}
                  </code>
                </td>
                <td>
                  <UiBadge :tone="current?.activeVersionId === version.id ? 'success' : 'info'">
                    {{ current?.activeVersionId === version.id ? 'Activa' : 'Histórica' }}
                  </UiBadge>
                </td>
                <td class="td-right">
                  <div class="version-row-actions">
                    <UiButton
                      variant="secondary"
                      size="sm"
                      :disabled="busy"
                      @click="action(() => readVersion(version.id))"
                    >
                      Ver PDF
                    </UiButton>
                    <UiButton
                      v-if="current?.activeVersionId !== version.id"
                      variant="secondary"
                      size="sm"
                      :disabled="busy || dirty"
                      @click="openRestoreDialog(version.id)"
                    >
                      Restaurar
                    </UiButton>
                  </div>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
      <template #actions>
        <UiButton variant="secondary" size="sm" @click="historyDialogOpen = false">
          Cerrar
        </UiButton>
      </template>
    </UiDialog>

    <!-- Modal de Confirmación de Descarte -->
    <UiDialog v-model="confirmingDiscard" title="Confirmar descarte de borrador" size="sm">
      <p class="dialog-copy">
        Se eliminará el PDF y el mapa del <strong>Borrador #{{ draft?.id }}</strong>. La versión
        activa publicada se conservará intacta.
      </p>
      <template #actions>
        <UiButton
          variant="secondary"
          size="sm"
          :disabled="busy"
          @click="confirmingDiscard = false"
        >
          Cancelar
        </UiButton>
        <UiButton variant="danger" size="sm" :loading="busy" @click="action(discard)">
          Confirmar descarte
        </UiButton>
      </template>
    </UiDialog>

    <!-- Modal de Restauración Auditada -->
    <UiDialog
      v-model="restoreDialogOpen"
      :title="`Restaurar versión ${restoreVersionLabel}`"
      size="md"
    >
      <div class="restore-dialog-body">
        <p class="dialog-copy">
          La <strong>versión {{ restoreVersionLabel }}</strong> quedará activa para las nuevas aperturas de
          trámites.
        </p>
        <div class="inspector-box">
          <span class="inspector-box__tag">AUDITORÍA SGC</span>
          <div class="field-group">
            <label for="restore-reason-input">
              Motivo para restaurar la versión {{ restoreVersionLabel }}
            </label>
            <input
              id="restore-reason-input"
              v-model="reason"
              class="compact-input"
              type="text"
              maxlength="1000"
              placeholder="Indica el motivo de la restauración..."
              :disabled="busy"
            />
          </div>
        </div>
      </div>
      <template #actions>
        <UiButton variant="secondary" size="sm" :disabled="busy" @click="closeRestoreDialog">
          Cancelar
        </UiButton>
        <UiButton
          variant="primary"
          size="sm"
          :disabled="busy || dirty || !reason.trim()"
          @click="action(() => activate(restoreId))"
        >
          Confirmar restauración
        </UiButton>
      </template>
    </UiDialog>

    <DocumentViewerModal
      v-model="viewer"
      :title="previewTitle"
      :blob="previewBlob"
      @update:model-value="
        (open) => {
          if (!open) previewBlob = null
        }
      "
    />
  </UiBasePage>
</template>

<style scoped>
/* 100dvh sin scroll exterior */
.fullscreen-page {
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
  margin-bottom: 0.5rem;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.exec-header__left {
  flex: 1;
  min-width: 260px;
}

.exec-eyebrow {
  display: flex;
  align-items: center;
  gap: 0.4rem;
  margin-bottom: 0.1rem;
  flex-wrap: wrap;
}

.exec-badge {
  font-size: 0.63rem;
  font-weight: 800;
  letter-spacing: 0.06em;
  padding: 0.12rem 0.46rem;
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

.title-row {
  display: flex;
  align-items: center;
  gap: 0.65rem;
  flex-wrap: wrap;
}

.exec-title {
  font-size: 1.18rem;
  font-weight: 800;
  margin: 0;
  color: var(--color-text-primary);
  letter-spacing: -0.015em;
  line-height: 1.15;
}

.header-actions {
  display: flex;
  align-items: center;
  gap: 0.4rem;
}

.exec-kpis {
  display: flex;
  gap: 0.45rem;
  flex-wrap: wrap;
}

.mini-kpi {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  padding: 0.36rem 0.75rem;
  min-width: 98px;
  border-radius: 8px;
  border: 1px solid var(--color-border-medium);
  background: var(--color-surface-white);
  color: var(--color-text-primary);
  cursor: pointer;
  transition:
    background-color 160ms ease,
    border-color 160ms ease;
}

.mini-kpi:hover {
  background: var(--secondary-hover);
  border-color: color-mix(in srgb, var(--color-accent) 70%, var(--color-border-medium));
}

.mini-kpi__label {
  font-size: 0.63rem;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  color: var(--color-text-secondary);
}

.mini-kpi__value {
  font-size: 1.12rem;
  font-weight: 800;
  line-height: 1.15;
  font-variant-numeric: tabular-nums;
}

.mini-kpi--emerald .mini-kpi__value {
  color: var(--color-success);
}

.mini-kpi--gold .mini-kpi__value {
  color: var(--color-warning);
}

.mini-kpi--navy .mini-kpi__value {
  color: var(--color-info);
}

.mini-kpi--active {
  background: var(--kpi-active-bg);
  border-color: var(--color-accent) !important;
  box-shadow: 0 0 0 1px var(--color-accent) !important;
}

.compact-banner {
  margin-bottom: 0.45rem;
  flex-shrink: 0;
}

.studio-status-banner {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  padding: 0.35rem 0.7rem;
  margin-bottom: 0.45rem;
  border-radius: 7px;
  background: var(--color-success-badge, color-mix(in srgb, var(--color-success) 14%, transparent));
  border: 1px solid var(--color-success-border, color-mix(in srgb, var(--color-success) 38%, transparent));
  color: var(--color-success-text, var(--color-text-primary));
  font-size: 0.76rem;
  font-weight: 600;
  flex-shrink: 0;
}

.studio-status-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: var(--color-success);
  flex-shrink: 0;
}

.studio-status-text {
  flex: 1;
}

.status-close-btn {
  border: 0;
  background: transparent;
  color: inherit;
  font-size: 0.75rem;
  cursor: pointer;
  padding: 0 4px;
}

/* Grid Principal Fijo */
.studio-grid {
  display: grid;
  grid-template-columns: 244px minmax(0, 1fr);
  gap: 0.65rem;
  flex: 1;
  min-height: 0;
  overflow: hidden;
}

.rail-card {
  height: 100%;
  min-height: 0;
  overflow: hidden;
  padding: 10px 12px !important;
  border: 1px solid var(--color-border);
  background: var(--color-surface-white);
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.rail-card__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding-bottom: 0.35rem;
  border-bottom: 1px solid var(--color-border-light);
  flex-shrink: 0;
}

.rail-card__title {
  margin: 0;
  font-size: 0.68rem;
  font-weight: 800;
  letter-spacing: 0.06em;
  color: var(--color-text-primary);
}

.rail-card__count {
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
  font-size: 0.68rem;
  font-weight: 700;
  color: var(--color-text-secondary);
}

.rail-controls {
  display: flex;
  flex-direction: column;
  gap: 0.4rem;
  flex-shrink: 0;
}

.filter-label {
  font-size: 0.69rem;
  font-weight: 600;
  color: var(--color-text-secondary);
}

.compact-select,
.compact-input {
  width: 100%;
  min-width: 0;
  min-height: 30px;
  height: 30px;
  padding: 0 0.5rem;
  border-radius: 6px;
  border: 1px solid var(--input-border);
  background: var(--input-bg);
  color: var(--color-text-primary);
  font-size: 0.76rem;
  box-sizing: border-box;
  outline: none;
}

.compact-select:focus,
.compact-input:focus {
  border-color: var(--color-border-focus);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--color-border-focus) 20%, transparent);
}

.rail-empty {
  margin: 0;
  font-size: 0.76rem;
  color: var(--color-text-secondary);
}

.template-rail-list {
  display: flex;
  flex-direction: column;
  gap: 0.32rem;
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding-right: 2px;
}

.template-rail-item {
  display: flex;
  flex-direction: column;
  gap: 0.14rem;
  width: 100%;
  padding: 0.42rem 0.55rem;
  border-radius: 7px;
  border: 1px solid var(--color-border);
  background: var(--color-bg-light);
  color: var(--color-text-primary);
  text-align: left;
  cursor: pointer;
  transition:
    background-color 140ms ease,
    border-color 140ms ease;
}

.template-rail-item:hover:not(:disabled) {
  background: var(--secondary-hover);
  border-color: var(--color-accent);
}

.template-rail-item--active {
  background: var(--kpi-active-bg);
  border-color: var(--color-accent) !important;
  box-shadow: 0 0 0 1px var(--color-accent);
}

.template-rail-item__top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.3rem;
}

.anexo-code-pill {
  display: inline-block;
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
  font-size: 0.63rem;
  font-weight: 800;
  padding: 0.06rem 0.35rem;
  border-radius: 4px;
  background: var(--color-info-badge);
  color: var(--color-info-text);
  border: 1px solid var(--color-info-border);
  white-space: nowrap;
}

.area-mini-tag {
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
  font-size: 0.61rem;
  font-weight: 800;
  padding: 0.04rem 0.3rem;
  border-radius: 4px;
}

.area-mini-tag--ss {
  background: var(--color-primary-subtle);
  color: var(--color-text-primary);
}

.area-mini-tag--pp {
  background: var(--color-success-badge);
  color: var(--color-success-text);
}

.template-rail-item__title {
  font-size: 0.74rem;
  font-weight: 700;
  line-height: 1.2;
}

.template-rail-item__meta {
  font-size: 0.67rem;
  color: var(--color-text-secondary);
}

.draft-indicator {
  font-weight: 700;
  color: var(--color-warning-text, var(--color-accent));
}

/* Tarjeta Principal del Estudio */
.studio-card {
  height: 100%;
  min-height: 0;
  min-width: 0;
  overflow: hidden;
  padding: 10px 14px !important;
  border: 1px solid var(--color-border);
  background: var(--color-surface-white);
  display: flex;
  flex-direction: column;
  gap: 0.55rem;
}

/* Estado Inicial Compacto */
.welcome-strip {
  padding: 0.55rem 0.75rem;
  border-radius: 8px;
  background: var(--surface-toolbar);
  border: 1px solid var(--color-border);
  flex-shrink: 0;
}

.welcome-title {
  margin: 0 0 0.15rem;
  font-size: 0.9rem;
  font-weight: 800;
  color: var(--color-text-primary);
}

.welcome-subtitle {
  margin: 0;
  font-size: 0.75rem;
  color: var(--color-text-secondary);
}

.overview-scroll {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding-right: 2px;
}

.overview-cards-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(225px, 1fr));
  gap: 0.55rem;
}

.overview-format-card {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
  padding: 0.6rem 0.75rem;
  border-radius: 8px;
  border: 1px solid var(--color-border);
  background: var(--color-bg-light);
  color: var(--color-text-primary);
  text-align: left;
  cursor: pointer;
  transition:
    border-color 140ms ease,
    background-color 140ms ease;
}

.overview-format-card:hover:not(:disabled) {
  background: var(--secondary-hover);
  border-color: var(--color-accent);
}

.overview-format-card__top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.35rem;
}

.overview-format-card h3 {
  margin: 0;
  font-size: 0.8rem;
  font-weight: 700;
}

.overview-format-card p {
  margin: 0;
  font-size: 0.71rem;
  line-height: 1.3;
  color: var(--color-text-secondary);
  flex: 1;
}

.overview-format-card__foot {
  font-size: 0.67rem;
  font-weight: 600;
  color: var(--color-text-secondary);
  padding-top: 0.28rem;
  border-top: 1px solid var(--color-border-light);
}

/* Barra Superior del Formato Seleccionado */
.studio-top-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.6rem;
  flex-wrap: wrap;
  padding-bottom: 0.45rem;
  border-bottom: 1px solid var(--color-border-light);
  flex-shrink: 0;
}

.studio-top-bar__info,
.studio-top-bar__actions {
  display: flex;
  align-items: center;
  gap: 0.4rem;
  flex-wrap: wrap;
}

.selected-format-title {
  margin: 0;
  font-size: 0.92rem;
  font-weight: 800;
  color: var(--color-text-primary);
}

.draft-pill {
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
  font-size: 0.68rem;
  font-weight: 700;
  padding: 0.1rem 0.42rem;
  border-radius: 4px;
  background: var(--color-warning-badge);
  color: var(--color-warning-text);
  border: 1px solid var(--color-warning-border);
}

.segmented-mode-tabs {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  padding: 2px;
  border-radius: 6px;
  background: var(--input-bg);
  border: 1px solid var(--input-border);
}

.mode-tab-btn {
  min-height: 24px;
  padding: 0 0.65rem;
  border-radius: 4px;
  border: 1px solid transparent;
  background: transparent;
  color: var(--color-text-secondary);
  font-size: 0.73rem;
  font-weight: 700;
  cursor: pointer;
}

.mode-tab-btn--active {
  background: var(--color-primary);
  color: var(--color-white);
  border-color: var(--color-accent);
}

.mode-tab-btn:disabled {
  opacity: 0.55;
  cursor: not-allowed;
}

/* Sub-barra Compacta de Operaciones del Borrador */
.draft-ops-strip {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.6rem;
  flex-wrap: wrap;
  padding: 0.45rem 0.65rem;
  border-radius: 8px;
  background: var(--surface-toolbar);
  border: 1px solid var(--color-border);
  flex-shrink: 0;
}

.draft-ops-box {
  display: flex;
  align-items: center;
  gap: 0.45rem;
  flex-wrap: wrap;
  min-width: 0;
}

.draft-ops-box--publish {
  margin-left: auto;
}

.ops-label {
  font-size: 0.71rem;
  font-weight: 700;
  color: var(--color-text-secondary);
  white-space: nowrap;
}

.compact-file-input {
  max-width: 185px;
  font-size: 0.71rem;
  color: var(--color-text-primary);
  padding: 2px 5px;
  border-radius: 5px;
  border: 1px solid var(--input-border);
  background: var(--input-bg);
}

.clean-branding-inline {
  display: inline-flex;
  align-items: center;
  gap: 0.3rem;
  font-size: 0.7rem;
  color: var(--color-text-secondary);
  cursor: pointer;
}

.clean-branding-inline input {
  width: auto;
  margin: 0;
}

.sample-btns,
.publish-inline-group {
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
  flex-wrap: wrap;
}

.publish-reason-input {
  width: 175px;
  min-height: 28px;
  height: 28px;
}

/* Cuerpo Interno sin scroll exterior */
.studio-body {
  flex: 1;
  min-height: 0;
  min-width: 0;
  overflow: hidden;
  display: flex;
  flex-direction: column;
}

.editor {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 295px;
  gap: 0.65rem;
  height: 100%;
  min-height: 0;
  min-width: 0;
}

.editor--single {
  grid-template-columns: minmax(0, 1fr);
}

.inspector {
  display: flex;
  flex-direction: column;
  gap: 0.55rem;
  height: 100%;
  min-height: 0;
  min-width: 0;
  overflow-y: auto;
  margin: 0;
  border: 1px solid var(--color-border);
  border-radius: 8px;
  background: var(--surface-toolbar);
  padding: 0.65rem 0.75rem;
}

.inspector > legend {
  padding: 0 0.35rem;
  font-size: 0.68rem;
  font-weight: 800;
  text-transform: uppercase;
  letter-spacing: 0.05em;
  color: var(--color-text-primary);
}

.inspector-box {
  display: flex;
  flex-direction: column;
  gap: 0.45rem;
  padding: 0.55rem 0.65rem;
  border-radius: 7px;
  border: 1px solid var(--color-border);
  background: var(--color-surface-white);
}

.inspector-box__tag {
  font-size: 0.63rem;
  font-weight: 800;
  letter-spacing: 0.05em;
  color: var(--color-accent);
}

.field-group {
  display: grid;
  gap: 2px;
  min-width: 0;
}

.field-group label {
  font-size: 0.7rem;
  font-weight: 600;
  color: var(--color-text-secondary);
}

.numbers {
  display: grid;
  gap: 0.4rem;
  grid-template-columns: repeat(2, minmax(0, 1fr));
}

.numbers--3 {
  grid-template-columns: repeat(3, minmax(0, 1fr));
}

.field-validation-msg {
  margin: 0;
  font-size: 0.72rem;
  font-weight: 600;
  color: var(--color-danger);
}

.unplaced-callout {
  padding: 0.45rem 0.55rem;
  border-radius: 6px;
  border: 1px dashed var(--color-warning-border);
  background: var(--color-warning-badge);
  font-size: 0.72rem;
  color: var(--color-warning-text);
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.4rem;
  flex-wrap: wrap;
}

.rows-stack {
  display: grid;
  gap: 0.45rem;
}

.row-settings {
  display: grid;
  gap: 0.4rem;
  min-width: 0;
  margin: 0;
  border: 1px solid var(--color-border-light);
  border-radius: 6px;
  background: var(--color-bg-light);
  padding: 0.45rem 0.55rem;
}

.row-settings legend {
  padding: 0 0.3rem;
  font-size: 0.66rem;
  font-weight: 700;
  color: var(--color-text-secondary);
}

.inspector-save-bar {
  margin-top: auto;
  padding-top: 0.35rem;
}

.inspector-save-bar :deep(.btn) {
  width: 100%;
  justify-content: center;
}

/* Vista Sin Borrador (2 paneles internos fijos) */
.readonly-split {
  display: grid;
  grid-template-columns: minmax(0, 1.12fr) minmax(0, 1fr);
  gap: 0.65rem;
  height: 100%;
  min-height: 0;
}

.subpanel {
  height: 100%;
  min-height: 0;
  border: 1px solid var(--color-border);
  border-radius: 8px;
  background: var(--color-bg-light);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.subpanel__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 0.5rem 0.75rem;
  background: var(--surface-toolbar);
  border-bottom: 1px solid var(--color-border);
  flex-shrink: 0;
}

.subpanel__title {
  margin: 0;
  font-size: 0.68rem;
  font-weight: 800;
  letter-spacing: 0.05em;
  color: var(--color-text-primary);
}

.subpanel__meta {
  font-size: 0.68rem;
  font-weight: 700;
  color: var(--color-text-secondary);
}

.subpanel__scroll {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
}

.subpanel__scroll--padded {
  padding: 0.65rem;
  display: flex;
  flex-direction: column;
  gap: 0.55rem;
}

.empty-panel-copy {
  margin: 0;
  padding: 1.25rem;
  text-align: center;
  font-size: 0.78rem;
  color: var(--color-text-secondary);
}

.versions-card-list {
  margin: 0;
  padding: 0;
  list-style: none;
  display: flex;
  flex-direction: column;
  gap: 0.45rem;
}

.version-card {
  display: flex;
  flex-direction: column;
  gap: 0.35rem;
  padding: 0.55rem 0.7rem;
  border-radius: 7px;
  background: var(--color-surface-white);
  border: 1px solid var(--color-border);
}

.version-card--active {
  border-color: var(--color-border-focus);
  box-shadow: inset 3px 0 0 var(--color-border-focus);
}

.version-card__top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.5rem;
  flex-wrap: wrap;
}

.version-card__identity {
  display: inline-flex;
  align-items: center;
  gap: 0.45rem;
}

.version-card__title {
  font-size: 0.8rem;
  font-weight: 700;
  color: var(--color-text-primary);
}

.version-card__meta {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.5rem;
  flex-wrap: wrap;
  font-size: 0.71rem;
  color: var(--color-text-secondary);
}

.start-draft-callout {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.65rem;
  padding: 0.55rem 0.7rem;
  border-radius: 7px;
  background: var(--color-surface-white);
  border: 1px solid var(--color-border);
}

.start-draft-callout strong {
  display: block;
  font-size: 0.76rem;
  color: var(--color-text-primary);
}

.start-draft-callout p {
  margin: 0.15rem 0 0;
  font-size: 0.7rem;
  color: var(--color-text-secondary);
}

/* Tablas de Versiones y Bitácora */
.versions-table {
  width: 100%;
  border-collapse: collapse;
  text-align: left;
}

.versions-table th {
  padding: 6px 10px;
  font-size: 0.65rem;
  font-weight: 700;
  letter-spacing: 0.05em;
  text-transform: uppercase;
  background: var(--surface-table-head);
  color: var(--color-text-secondary);
  border-bottom: 1px solid var(--color-border-medium);
  position: sticky;
  top: 0;
  z-index: 1;
}

.versions-table td {
  padding: 6px 10px;
  font-size: 0.76rem;
  border-bottom: 1px solid var(--color-border-light);
  background: var(--color-surface-white);
  vertical-align: middle;
}

.empty-td {
  text-align: center;
  color: var(--color-text-secondary);
  padding: 1.5rem !important;
}

.th-right,
.td-right {
  text-align: right;
  white-space: nowrap;
}

.version-row-actions {
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
}

.hash-pill {
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
  font-size: 0.69rem;
  padding: 0.08rem 0.36rem;
  border-radius: 4px;
  background: var(--color-bg-light);
  border: 1px solid var(--color-border);
  color: var(--color-text-secondary);
}

.activations-timeline {
  margin: 0;
  padding: 0;
  list-style: none;
  display: flex;
  flex-direction: column;
  gap: 0.38rem;
}

.activation-item {
  display: flex;
  align-items: center;
  gap: 0.45rem;
  flex-wrap: wrap;
  padding: 0.45rem 0.6rem;
  border-radius: 7px;
  background: var(--color-surface-white);
  border: 1px solid var(--color-border-light);
  font-size: 0.73rem;
}

.activation-meta {
  color: var(--color-text-secondary);
}

.activation-meta strong {
  color: var(--color-text-primary);
}

.activation-reason {
  color: var(--color-text-primary);
}

.modal-history-stack {
  display: flex;
  flex-direction: column;
  gap: 0.65rem;
}

.versions-modal-wrap {
  max-height: 52vh;
  overflow-y: auto;
  border: 1px solid var(--color-border);
  border-radius: 8px;
}

.dialog-copy {
  margin: 0;
  font-size: 0.84rem;
  line-height: 1.45;
  color: var(--color-text-primary);
}

.restore-dialog-body {
  display: grid;
  gap: 0.65rem;
}

@media (max-width: 1100px) {
  .readonly-split {
    grid-template-columns: minmax(0, 1fr);
  }
}

@media (max-width: 900px) {
  .fullscreen-page {
    height: auto !important;
    max-height: none !important;
    overflow: visible !important;
    padding: 4px 0 12px !important;
  }

  .studio-grid {
    grid-template-columns: minmax(0, 1fr);
    overflow: visible;
  }

  .rail-card,
  .studio-card,
  .editor,
  .inspector,
  .subpanel {
    height: auto;
    overflow: visible;
  }

  .template-rail-list {
    max-height: 200px;
  }

  .editor {
    grid-template-columns: minmax(0, 1fr);
  }
}

@media (max-width: 640px) {
  .exec-header {
    flex-direction: column;
    align-items: stretch;
  }

  .exec-kpis {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    width: 100%;
  }

  .mini-kpi {
    min-width: 0;
  }

  .compact-select,
  .compact-input {
    min-height: 38px;
    height: 38px;
    font-size: 16px;
  }

  .publish-reason-input {
    width: 100%;
  }
}
</style>
