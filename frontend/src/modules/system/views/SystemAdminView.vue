<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { problemMessage } from '../../../shared/api/problemDetails'
import {
  UiAlert,
  UiBadge,
  UiBasePage,
  UiButton,
  UiCard,
  UiDialog,
  UiMetric,
  UiPageHeader,
} from '../../../shared/components'
import { onRealtimeEvent, setSystemAlertCodes } from '../../../shared/composables/useRealtime'
import {
  checkStorageIntegrity,
  clearSystemCache,
  deleteBackupFile,
  downloadBackupFile,
  getBackupJobStatus,
  getBackupRuns,
  getBackupsOverview,
  getSystemHealth,
  getSystemMaintenance,
  getSystemResources,
  purgeBackups,
  revokeOtherSessions,
  startBackup,
  verifyBackup,
} from '../api/systemApi'
import SystemDateFilter, { type DateFilterValue } from '../components/SystemDateFilter.vue'
import SystemTablePagination from '../components/SystemTablePagination.vue'
import type {
  BackupArtifactItem,
  BackupRunItem,
  BackupScope,
  BackupsOverview,
  BackupVerificationResult,
  PurgeBackupsResult,
  ResourceGauge,
  StorageIntegrityReport,
  SystemHealth,
  SystemMaintenance,
  SystemResources,
} from '../types/system'

type ActiveTab = 'backups' | 'health' | 'maintenance'

const activeTab = ref<ActiveTab>('backups')
const feedback = ref<{ tone: 'success' | 'danger' | 'info' | 'warning'; text: string } | null>(null)

// --- Respaldos (Archivos) ---
const backups = ref<BackupsOverview | null>(null)
const backupsLoading = ref(false)
const backupsError = ref('')
const kindFilter = ref<'all' | 'logical' | 'storage'>('all')
const sourceFilter = ref<'all' | 'ui' | 'cli'>('all')
const artifactSearch = ref('')
const artifactDate = ref<DateFilterValue>({ preset: 'all', from: '', to: '' })
const artifactPage = ref(1)
const artifactPageSize = ref(10)

// --- Historial de Ejecuciones (Paginado en servidor) ---
const runsItems = ref<BackupRunItem[]>([])
const runsLoading = ref(false)
const runsTotalCount = ref(0)
const runsPage = ref(1)
const runsPageSize = ref(10)
const runsScope = ref('')
const runsStatus = ref('')
const runsSearch = ref('')
const runsDate = ref<DateFilterValue>({ preset: 'all', from: '', to: '' })
let runsDebounce: ReturnType<typeof setTimeout> | null = null

const createDialogOpen = ref(false)
const createScope = ref<BackupScope>('full')
const createNotes = ref('')
const createForce = ref(false)
const createSubmitting = ref(false)

const verifyingKey = ref<string | null>(null)
const verificationResult = ref<BackupVerificationResult | null>(null)
const verifyDialogOpen = ref(false)

const downloadingKey = ref<string | null>(null)

const drArtifact = ref<BackupArtifactItem | null>(null)
const drDialogOpen = ref(false)
const drCopied = ref(false)

const deleteTarget = ref<BackupArtifactItem | null>(null)
const deleteDialogOpen = ref(false)
const deleteSubmitting = ref(false)

const purgeDialogOpen = ref(false)
const purgeDays = ref(28)
const purgePreview = ref<PurgeBackupsResult | null>(null)
const purgeLoading = ref(false)

let pollTimer: ReturnType<typeof setInterval> | null = null

// --- Salud y Recursos de Hardware ---
const health = ref<SystemHealth | null>(null)
const healthLoading = ref(false)
const healthError = ref('')
const resources = ref<SystemResources | null>(null)
const resourcesLoading = ref(false)
const clearCacheLoading = ref(false)

// --- Mantenimiento (Tablas paginadas y filtrables) ---
const maintenance = ref<SystemMaintenance | null>(null)
const maintenanceLoading = ref(false)
const maintenanceError = ref('')
const integrityReport = ref<StorageIntegrityReport | null>(null)
const integrityLoading = ref(false)
const revokeDialogOpen = ref(false)
const revokeSubmitting = ref(false)

const locksSearch = ref('')
const locksPage = ref(1)
const locksPageSize = ref(5)

const tablesSearch = ref('')
const tablesPage = ref(1)
const tablesPageSize = ref(10)

const migrationsSearch = ref('')
const migrationsDate = ref<DateFilterValue>({ preset: 'all', from: '', to: '' })
const migrationsPage = ref(1)
const migrationsPageSize = ref(10)

function toUtcRangeIso(filter: DateFilterValue): { from?: string; to?: string } {
  const res: { from?: string; to?: string } = {}
  if (filter.from) {
    res.from = new Date(`${filter.from}T00:00:00`).toISOString()
  }
  if (filter.to) {
    res.to = new Date(`${filter.to}T23:59:59.999`).toISOString()
  }
  return res
}

function matchesDateFilter(iso: string, filter: DateFilterValue): boolean {
  if (filter.preset === 'all' || (!filter.from && !filter.to)) return true
  const ts = new Date(iso).getTime()
  if (Number.isNaN(ts)) return true
  if (filter.from) {
    const start = new Date(`${filter.from}T00:00:00`).getTime()
    if (ts < start) return false
  }
  if (filter.to) {
    const end = new Date(`${filter.to}T23:59:59.999`).getTime()
    if (ts > end) return false
  }
  return true
}

const filteredArtifacts = computed(() => {
  if (!backups.value) return []
  const q = artifactSearch.value.trim().toLowerCase()
  return backups.value.artifacts.filter((item) => {
    if (kindFilter.value !== 'all' && item.kind !== kindFilter.value) return false
    if (sourceFilter.value !== 'all' && item.source !== sourceFilter.value) return false
    if (!matchesDateFilter(item.createdAtUtc, artifactDate.value)) return false
    if (q) {
      const hay = `${item.fileName} ${item.notes || ''} ${item.triggeredByUsername || ''}`.toLowerCase()
      if (!hay.includes(q)) return false
    }
    return true
  })
})

const pagedArtifacts = computed(() => {
  const start = (artifactPage.value - 1) * artifactPageSize.value
  return filteredArtifacts.value.slice(start, start + artifactPageSize.value)
})

const filteredLocks = computed(() => {
  const list = maintenance.value?.activeReviewLocks ?? []
  const q = locksSearch.value.trim().toLowerCase()
  if (!q) return list
  return list.filter((l) =>
    `${l.documentId} ${l.tramiteType} ${l.reviewerName}`.toLowerCase().includes(q),
  )
})

const pagedLocks = computed(() => {
  const start = (locksPage.value - 1) * locksPageSize.value
  return filteredLocks.value.slice(start, start + locksPageSize.value)
})

const filteredTables = computed(() => {
  const list = maintenance.value?.topTables ?? []
  const q = tablesSearch.value.trim().toLowerCase()
  if (!q) return list
  return list.filter((t) => t.tableName.toLowerCase().includes(q))
})

const pagedTables = computed(() => {
  const start = (tablesPage.value - 1) * tablesPageSize.value
  return filteredTables.value.slice(start, start + tablesPageSize.value)
})

const filteredMigrations = computed(() => {
  const list = maintenance.value?.migrations ?? []
  const q = migrationsSearch.value.trim().toLowerCase()
  return list.filter((m) => {
    if (!matchesDateFilter(m.appliedAt, migrationsDate.value)) return false
    if (q && !`${m.filename} ${m.appliedBy}`.toLowerCase().includes(q)) return false
    return true
  })
})

const pagedMigrations = computed(() => {
  const start = (migrationsPage.value - 1) * migrationsPageSize.value
  return filteredMigrations.value.slice(start, start + migrationsPageSize.value)
})

const latestLogical = computed(() =>
  backups.value?.artifacts.find((a) => a.kind === 'logical') ?? null,
)
const latestStorage = computed(() =>
  backups.value?.artifacts.find((a) => a.kind === 'storage') ?? null,
)

const drCommands = computed(() => {
  if (!drArtifact.value) return { dryRun: '', execute: '' }
  const isLogical = drArtifact.value.kind === 'logical'
  const basePath = `/var/backups/tecnm-sspp/${drArtifact.value.kind}/${drArtifact.value.fileName}`
  if (isLogical) {
    return {
      dryRun: `./scripts/backup/restore-db.sh --backup-path ${basePath} --dry-run`,
      execute: `./scripts/backup/restore-db.sh --backup-path ${basePath} --confirm-destructive`,
    }
  }
  return {
    dryRun: `tar -tzf ${basePath} | head -n 30`,
    execute: `./scripts/backup/restore-db.sh --backup-path /var/backups/tecnm-sspp/logical/<archivo>.dump --storage-backup-path ${basePath} --confirm-destructive`,
  }
})

function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || Number.isNaN(bytes)) return '—'
  if (bytes < 1024) return `${bytes} B`
  const units = ['KB', 'MB', 'GB', 'TB']
  let value = bytes / 1024
  let idx = 0
  while (value >= 1024 && idx < units.length - 1) {
    value /= 1024
    idx++
  }
  return `${value.toFixed(value >= 100 ? 0 : 1)} ${units[idx]}`
}

function formatGaugeValues(g: ResourceGauge): string {
  if (g.unit === 'bytes') {
    const cur = formatBytes(g.currentValue)
    return g.limitValue ? `${cur} / ${formatBytes(g.limitValue)}` : cur
  }
  if (g.unit === 'percent') {
    return g.usagePercent !== null ? `${g.usagePercent.toFixed(1)}%` : 'Calculando…'
  }
  return g.limitValue ? `${Math.round(g.currentValue)} / ${Math.round(g.limitValue)}` : `${Math.round(g.currentValue)}`
}

function gaugeTone(status: ResourceGauge['status']): 'success' | 'warning' | 'danger' | 'info' {
  if (status === 'critical') return 'danger'
  if (status === 'warning') return 'warning'
  if (status === 'ok') return 'success'
  return 'info'
}

function formatDate(iso: string | null | undefined): string {
  if (!iso) return '—'
  return new Date(iso).toLocaleString('es-MX', {
    dateStyle: 'medium',
    timeStyle: 'short',
  })
}

function formatDuration(ms: number | null | undefined): string {
  if (ms === null || ms === undefined) return '—'
  if (ms < 1000) return `${ms} ms`
  const seconds = ms / 1000
  if (seconds < 60) return `${seconds.toFixed(1)} s`
  const mins = Math.floor(seconds / 60)
  const rem = Math.round(seconds % 60)
  return `${mins}m ${rem}s`
}

function stageLabel(stage: string): string {
  const map: Record<string, string> = {
    idle: 'Inactivo',
    starting: 'Iniciando trabajo…',
    dumping_database: 'Exportando PostgreSQL (pg_dump)…',
    verifying_database_dump: 'Verificando estructura (pg_restore --list)…',
    archiving_storage: 'Comprimiendo expedientes (/app/storage)…',
    finalizing: 'Finalizando y registrando checksums…',
  }
  return map[stage] ?? stage
}

function scopeLabel(scope: string): string {
  if (scope === 'database') return 'Base de datos'
  if (scope === 'storage') return 'Expedientes'
  if (scope === 'full') return 'Completo (BD + Storage)'
  return scope
}

function stopPolling() {
  if (pollTimer) {
    clearInterval(pollTimer)
    pollTimer = null
  }
}

function startPolling() {
  if (pollTimer) return
  pollTimer = setInterval(async () => {
    try {
      const status = await getBackupJobStatus()
      if (backups.value) {
        backups.value = { ...backups.value, jobStatus: status }
      }
      if (!status.isRunning) {
        stopPolling()
        await Promise.all([loadBackups(), loadRuns()])
        if (status.lastOutcome === 'completed') {
          feedback.value = { tone: 'success', text: 'Respaldo completado y verificado correctamente.' }
        } else if (status.lastOutcome === 'failed') {
          feedback.value = {
            tone: 'danger',
            text: status.lastError || 'El respaldo finalizó con errores.',
          }
        }
      }
    } catch {
      stopPolling()
    }
  }, 2500)
}

async function loadBackups() {
  backupsLoading.value = true
  backupsError.value = ''
  try {
    const data = await getBackupsOverview()
    backups.value = data
    purgeDays.value = data.tools.defaultRetentionDays
    if (data.jobStatus.isRunning) {
      startPolling()
    }
  } catch (err) {
    backupsError.value = problemMessage(err, 'No se pudo cargar el catálogo de respaldos.')
  } finally {
    backupsLoading.value = false
  }
}

async function loadRuns() {
  runsLoading.value = true
  try {
    const range = toUtcRangeIso(runsDate.value)
    const data = await getBackupRuns({
      page: runsPage.value,
      pageSize: runsPageSize.value,
      scope: runsScope.value || undefined,
      status: runsStatus.value || undefined,
      search: runsSearch.value || undefined,
      from: range.from,
      to: range.to,
    })
    runsItems.value = data.items
    runsTotalCount.value = data.totalItems
  } catch {
    runsItems.value = []
    runsTotalCount.value = 0
  } finally {
    runsLoading.value = false
  }
}

async function loadResources(forceRefresh = false) {
  resourcesLoading.value = true
  try {
    const snap = await getSystemResources(forceRefresh)
    resources.value = snap
    const alertMap: Record<string, 'warning' | 'critical'> = {}
    for (const alert of snap.activeAlerts) {
      alertMap[alert.code] = alert.severity
    }
    setSystemAlertCodes(alertMap)
  } catch {
    // Error manejado junto a health
  } finally {
    resourcesLoading.value = false
  }
}

async function loadHealth(forceRefresh = false) {
  healthLoading.value = true
  healthError.value = ''
  try {
    const [h] = await Promise.all([getSystemHealth(), loadResources(forceRefresh)])
    health.value = h
  } catch (err) {
    healthError.value = problemMessage(err, 'No se pudo consultar la salud del sistema.')
  } finally {
    healthLoading.value = false
  }
}

async function loadMaintenance() {
  maintenanceLoading.value = true
  maintenanceError.value = ''
  try {
    maintenance.value = await getSystemMaintenance()
  } catch (err) {
    maintenanceError.value = problemMessage(err, 'No se pudo cargar la información de mantenimiento.')
  } finally {
    maintenanceLoading.value = false
  }
}

async function refreshActiveTab() {
  feedback.value = null
  if (activeTab.value === 'backups') {
    await Promise.all([loadBackups(), loadRuns(), loadResources(true)])
  } else if (activeTab.value === 'health') {
    await loadHealth(true)
  } else {
    await loadMaintenance()
  }
}

function resetArtifactFilters() {
  kindFilter.value = 'all'
  sourceFilter.value = 'all'
  artifactSearch.value = ''
  artifactDate.value = { preset: 'all', from: '', to: '' }
  artifactPage.value = 1
}

function resetRunsFilters() {
  runsScope.value = ''
  runsStatus.value = ''
  runsSearch.value = ''
  runsDate.value = { preset: 'all', from: '', to: '' }
  runsPage.value = 1
  void loadRuns()
}

function openCreateDialog() {
  createScope.value = backups.value?.tools.pgDumpAvailable ? 'full' : 'storage'
  createNotes.value = ''
  createForce.value = false
  createDialogOpen.value = true
}

async function handleCreateBackup() {
  createSubmitting.value = true
  feedback.value = null
  try {
    const status = await startBackup(createScope.value, createNotes.value, createForce.value)
    if (backups.value) {
      backups.value = { ...backups.value, jobStatus: status }
    }
    createDialogOpen.value = false
    feedback.value = { tone: 'info', text: 'Respaldo iniciado en segundo plano.' }
    startPolling()
    void loadRuns()
  } catch (err) {
    feedback.value = { tone: 'danger', text: problemMessage(err, 'No se pudo iniciar el respaldo.') }
  } finally {
    createSubmitting.value = false
  }
}

async function handleVerify(item: BackupArtifactItem) {
  const key = `${item.kind}:${item.fileName}`
  verifyingKey.value = key
  feedback.value = null
  try {
    verificationResult.value = await verifyBackup(item.kind, item.fileName)
    verifyDialogOpen.value = true
  } catch (err) {
    feedback.value = { tone: 'danger', text: problemMessage(err, 'No se pudo verificar el respaldo.') }
  } finally {
    verifyingKey.value = null
  }
}

async function handleDownload(item: BackupArtifactItem) {
  const key = `${item.kind}:${item.fileName}`
  downloadingKey.value = key
  feedback.value = null
  try {
    await downloadBackupFile(item.kind, item.fileName)
  } catch (err) {
    feedback.value = { tone: 'danger', text: problemMessage(err, 'No se pudo descargar el archivo.') }
  } finally {
    downloadingKey.value = null
  }
}

function openDrDialog(item: BackupArtifactItem) {
  drArtifact.value = item
  drCopied.value = false
  drDialogOpen.value = true
}

async function copyDrCommand(text: string) {
  try {
    await navigator.clipboard.writeText(text)
    drCopied.value = true
  } catch {
    feedback.value = { tone: 'warning', text: 'Copia manualmente el comando desde el recuadro.' }
  }
}

function openDeleteDialog(item: BackupArtifactItem) {
  deleteTarget.value = item
  deleteDialogOpen.value = true
}

async function confirmDelete() {
  if (!deleteTarget.value) return
  deleteSubmitting.value = true
  feedback.value = null
  try {
    await deleteBackupFile(deleteTarget.value.kind, deleteTarget.value.fileName)
    deleteDialogOpen.value = false
    feedback.value = { tone: 'success', text: `Respaldo eliminado: ${deleteTarget.value.fileName}` }
    deleteTarget.value = null
    await loadBackups()
  } catch (err) {
    feedback.value = { tone: 'danger', text: problemMessage(err, 'No se pudo eliminar el respaldo.') }
  } finally {
    deleteSubmitting.value = false
  }
}

async function openPurgeDialog() {
  purgePreview.value = null
  purgeDialogOpen.value = true
  await runPurgePreview()
}

async function runPurgePreview() {
  purgeLoading.value = true
  try {
    purgePreview.value = await purgeBackups(purgeDays.value, true)
  } catch (err) {
    feedback.value = { tone: 'danger', text: problemMessage(err, 'No se pudo calcular la purga.') }
  } finally {
    purgeLoading.value = false
  }
}

async function confirmPurge() {
  purgeLoading.value = true
  feedback.value = null
  try {
    const result = await purgeBackups(purgeDays.value, false)
    purgeDialogOpen.value = false
    feedback.value = {
      tone: 'success',
      text: `Purga aplicada: ${result.affectedFilesCount} archivo(s) eliminados (${formatBytes(result.freedBytes)} liberados).`,
    }
    await Promise.all([loadBackups(), loadResources(true)])
  } catch (err) {
    feedback.value = { tone: 'danger', text: problemMessage(err, 'No se pudo ejecutar la purga.') }
  } finally {
    purgeLoading.value = false
  }
}

async function handleClearCache() {
  clearCacheLoading.value = true
  feedback.value = null
  try {
    const res = await clearSystemCache()
    feedback.value = {
      tone: 'success',
      text: `Caché compactada y GC ejecutado: ${formatBytes(res.workingSetBeforeBytes)} → ${formatBytes(res.workingSetAfterBytes)} (${formatBytes(res.freedBytes)} liberados).`,
    }
    await loadResources(true)
  } catch (err) {
    feedback.value = { tone: 'danger', text: problemMessage(err, 'No se pudo liberar la caché.') }
  } finally {
    clearCacheLoading.value = false
  }
}

async function runStorageIntegrityCheck() {
  integrityLoading.value = true
  feedback.value = null
  try {
    integrityReport.value = await checkStorageIntegrity()
  } catch (err) {
    feedback.value = {
      tone: 'danger',
      text: problemMessage(err, 'No se pudo ejecutar el diagnóstico de integridad.'),
    }
  } finally {
    integrityLoading.value = false
  }
}

async function confirmRevokeSessions() {
  revokeSubmitting.value = true
  feedback.value = null
  try {
    const result = await revokeOtherSessions()
    revokeDialogOpen.value = false
    feedback.value = {
      tone: 'success',
      text: `Sesiones revocadas para ${result.affectedUsersCount} usuario(s). Tu sesión actual permanece activa.`,
    }
  } catch (err) {
    feedback.value = {
      tone: 'danger',
      text: problemMessage(err, 'No se pudieron revocar las sesiones.'),
    }
  } finally {
    revokeSubmitting.value = false
  }
}

// Reset de página al cambiar filtros locales
watch([kindFilter, sourceFilter, artifactSearch, artifactDate], () => {
  artifactPage.value = 1
}, { deep: true })

watch(locksSearch, () => { locksPage.value = 1 })
watch(tablesSearch, () => { tablesPage.value = 1 })
watch([migrationsSearch, migrationsDate], () => { migrationsPage.value = 1 }, { deep: true })

// Recarga en servidor para historial de ejecuciones
watch([runsPage, runsPageSize], () => { void loadRuns() })
watch([runsScope, runsStatus, runsDate], () => {
  runsPage.value = 1
  void loadRuns()
}, { deep: true })
watch(runsSearch, () => {
  if (runsDebounce) clearTimeout(runsDebounce)
  runsDebounce = setTimeout(() => {
    runsPage.value = 1
    void loadRuns()
  }, 280)
})

watch(activeTab, (tab) => {
  if (tab === 'health' && !health.value) void loadHealth()
  if (tab === 'maintenance' && !maintenance.value) void loadMaintenance()
})

onRealtimeEvent((event) => {
  if (event.eventType === 'system.resource_alert') {
    void loadResources(true)
  }
})

onMounted(() => {
  void Promise.all([loadBackups(), loadRuns(), loadResources()])
})

onBeforeUnmount(() => {
  stopPolling()
  if (runsDebounce) clearTimeout(runsDebounce)
})
</script>

<template>
  <UiBasePage :fluid="true">
    <div class="system-page">
      <UiPageHeader
        title="Sistema y Respaldos"
        description="Gestión de respaldos PostgreSQL y expedientes, monitoreo de límites de hardware, alertas y mantenimiento seguro."
      >
        <div class="header-actions">
          <UiButton variant="secondary" size="sm" @click="refreshActiveTab">
            Actualizar
          </UiButton>
          <UiButton
            variant="primary"
            size="sm"
            :disabled="backups?.jobStatus.isRunning"
            @click="openCreateDialog"
          >
            Generar respaldo
          </UiButton>
        </div>
      </UiPageHeader>

      <!-- Banner global de alertas de hardware si hay recursos cerca del límite -->
      <UiAlert
        v-if="resources && resources.activeAlerts.length > 0"
        :tone="resources.activeAlerts.some((a) => a.severity === 'critical') ? 'danger' : 'warning'"
        :title="`${resources.activeAlerts.length} alerta(s) activa(s) de recursos de hardware`"
      >
        <div class="global-alert-row">
          <span>
            {{ resources.activeAlerts.map((a) => `${a.resource}: ${a.usagePercent.toFixed(1)}%`).join(' · ') }}
          </span>
          <UiButton
            v-if="activeTab !== 'health'"
            variant="secondary"
            size="sm"
            @click="activeTab = 'health'"
          >
            Ver plan de contingencia
          </UiButton>
        </div>
      </UiAlert>

      <div class="tabs-bar" role="tablist" aria-label="Secciones de administración del sistema">
        <button
          type="button"
          role="tab"
          class="tab-btn"
          :class="{ active: activeTab === 'backups' }"
          :aria-selected="activeTab === 'backups'"
          @click="activeTab = 'backups'"
        >
          Respaldos y Retención
        </button>
        <button
          type="button"
          role="tab"
          class="tab-btn"
          :class="{ active: activeTab === 'health' }"
          :aria-selected="activeTab === 'health'"
          @click="activeTab = 'health'"
        >
          Salud y Recursos
          <UiBadge
            v-if="resources && resources.activeAlerts.length > 0"
            :tone="resources.activeAlerts.some((a) => a.severity === 'critical') ? 'danger' : 'warning'"
          >
            {{ resources.activeAlerts.length }}
          </UiBadge>
        </button>
        <button
          type="button"
          role="tab"
          class="tab-btn"
          :class="{ active: activeTab === 'maintenance' }"
          :aria-selected="activeTab === 'maintenance'"
          @click="activeTab = 'maintenance'"
        >
          Mantenimiento y Diagnóstico
        </button>
      </div>

      <UiAlert v-if="feedback" :tone="feedback.tone">
        {{ feedback.text }}
      </UiAlert>

      <!-- ================= PESTAÑA 1: RESPALDOS ================= -->
      <section v-if="activeTab === 'backups'" class="tab-panel" aria-label="Respaldos y Retención">
        <UiAlert v-if="backupsError" tone="danger">{{ backupsError }}</UiAlert>

        <UiAlert v-if="backups?.jobStatus.isRunning" tone="info" title="Respaldo en ejecución">
          {{ stageLabel(backups.jobStatus.stage) }} — Alcance:
          <strong>{{ scopeLabel(backups.jobStatus.scope || '') }}</strong> · Iniciado por
          <strong>{{ backups.jobStatus.triggeredByUsername || 'admin' }}</strong>
          ({{ formatDate(backups.jobStatus.startedAt) }}).
        </UiAlert>

        <UiAlert
          v-else-if="backups && !backups.tools.pgDumpAvailable"
          tone="warning"
          title="pg_dump no detectado en este entorno"
        >
          Solo se podrán generar respaldos de expedientes (storage) hasta instalar
          <code>pg_dump</code> o definir <code>Backups:PgBinPath</code>.
        </UiAlert>

        <div v-if="backups" class="kpi-grid">
          <UiCard>
            <UiMetric
              label="Último respaldo BD"
              :value="latestLogical ? formatBytes(latestLogical.sizeBytes) : 'Sin respaldos'"
              :description="latestLogical ? formatDate(latestLogical.createdAtUtc) : 'Ejecuta un respaldo lógico'"
            />
          </UiCard>
          <UiCard>
            <UiMetric
              label="Último respaldo Storage"
              :value="latestStorage ? formatBytes(latestStorage.sizeBytes) : 'Sin respaldos'"
              :description="latestStorage ? formatDate(latestStorage.createdAtUtc) : 'Archivos PDF de expedientes'"
            />
          </UiCard>
          <UiCard>
            <UiMetric
              label="Total en disco"
              :value="formatBytes(backups.totalLogicalSizeBytes + backups.totalStorageSizeBytes)"
              :description="`${backups.artifacts.length} archivo(s) disponibles`"
            />
          </UiCard>
          <UiCard>
            <UiMetric
              label="Retención configurada"
              :value="`${backups.tools.defaultRetentionDays} días`"
              :description="backups.tools.pgRestoreAvailable ? 'pg_dump y pg_restore listos' : 'Verificación parcial'"
            />
          </UiCard>
        </div>

        <UiCard>
          <div class="section-toolbar">
            <div>
              <h2 class="section-title">Archivos de respaldo disponibles</h2>
              <p class="section-subtitle">
                Directorio activo: <code>{{ backups?.tools.backupsRootPath || '—' }}</code>
              </p>
            </div>
            <UiButton variant="secondary" size="sm" @click="openPurgeDialog">
              Purgar antiguos
            </UiButton>
          </div>

          <div class="filters-bar">
            <input
              v-model="artifactSearch"
              type="search"
              class="control-input filter-search"
              placeholder="Buscar archivo, nota o usuario…"
              aria-label="Buscar respaldo"
            />
            <select v-model="kindFilter" class="control-select" aria-label="Filtrar por tipo">
              <option value="all">Todos los tipos</option>
              <option value="logical">Base de datos (.dump)</option>
              <option value="storage">Expedientes (.tar.gz)</option>
            </select>
            <select v-model="sourceFilter" class="control-select" aria-label="Filtrar por origen">
              <option value="all">Todos los orígenes</option>
              <option value="ui">Generados en UI</option>
              <option value="cli">Generados por CLI / Cron</option>
            </select>
            <SystemDateFilter v-model="artifactDate" label="Fecha de respaldo" />
            <UiButton variant="secondary" size="sm" @click="resetArtifactFilters">
              Limpiar
            </UiButton>
          </div>

          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Archivo</th>
                  <th>Tipo</th>
                  <th>Origen</th>
                  <th>Tamaño</th>
                  <th>Fecha (local)</th>
                  <th>SHA-256</th>
                  <th class="col-actions">Acciones</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="backupsLoading && !backups">
                  <td colspan="7" class="empty-cell">Cargando respaldos…</td>
                </tr>
                <tr v-else-if="pagedArtifacts.length === 0">
                  <td colspan="7" class="empty-cell">
                    No hay archivos de respaldo que coincidan con el filtro actual.
                  </td>
                </tr>
                <tr v-for="item in pagedArtifacts" :key="`${item.kind}:${item.fileName}`">
                  <td>
                    <div class="file-name">{{ item.fileName }}</div>
                    <div v-if="item.notes" class="file-note">{{ item.notes }}</div>
                  </td>
                  <td>
                    <UiBadge :tone="item.kind === 'logical' ? 'info' : 'purple'">
                      {{ item.kind === 'logical' ? 'PostgreSQL' : 'Storage PDF' }}
                    </UiBadge>
                  </td>
                  <td>
                    <UiBadge :tone="item.source === 'ui' ? 'success' : 'warning'">
                      {{ item.source === 'ui' ? item.triggeredByUsername || 'UI' : 'CLI / Cron' }}
                    </UiBadge>
                  </td>
                  <td>{{ formatBytes(item.sizeBytes) }}</td>
                  <td>{{ formatDate(item.createdAtUtc) }}</td>
                  <td>
                    <code v-if="item.sha256" class="hash-short" :title="item.sha256">
                      {{ item.sha256.slice(0, 12) }}…
                    </code>
                    <span v-else class="muted">Sin .sha256</span>
                  </td>
                  <td class="col-actions">
                    <div class="row-actions">
                      <UiButton
                        variant="secondary"
                        size="sm"
                        :loading="verifyingKey === `${item.kind}:${item.fileName}`"
                        @click="handleVerify(item)"
                      >
                        Verificar
                      </UiButton>
                      <UiButton
                        variant="secondary"
                        size="sm"
                        :loading="downloadingKey === `${item.kind}:${item.fileName}`"
                        @click="handleDownload(item)"
                      >
                        Descargar
                      </UiButton>
                      <UiButton variant="secondary" size="sm" @click="openDrDialog(item)">
                        Restaurar (CLI)
                      </UiButton>
                      <UiButton variant="danger" size="sm" @click="openDeleteDialog(item)">
                        Eliminar
                      </UiButton>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <SystemTablePagination
            v-model:page="artifactPage"
            v-model:page-size="artifactPageSize"
            :total-items="filteredArtifacts.length"
          />
        </UiCard>

        <UiCard>
          <div class="section-toolbar">
            <div>
              <h2 class="section-title">Historial de ejecuciones desde la interfaz</h2>
              <p class="section-subtitle">
                Trazabilidad paginada desde <code>system_backup_runs</code> y auditada en <code>audit_logs</code>.
              </p>
            </div>
          </div>

          <div class="filters-bar">
            <input
              v-model="runsSearch"
              type="search"
              class="control-input filter-search"
              placeholder="Buscar usuario, archivo o nota…"
              aria-label="Buscar ejecución"
            />
            <select v-model="runsScope" class="control-select" aria-label="Filtrar por alcance">
              <option value="">Todos los alcances</option>
              <option value="full">Completo</option>
              <option value="database">Base de datos</option>
              <option value="storage">Expedientes</option>
            </select>
            <select v-model="runsStatus" class="control-select" aria-label="Filtrar por estado">
              <option value="">Todos los estados</option>
              <option value="completed">Completado</option>
              <option value="running">En ejecución</option>
              <option value="failed">Fallido</option>
            </select>
            <SystemDateFilter v-model="runsDate" label="Fecha de ejecución" />
            <UiButton variant="secondary" size="sm" @click="resetRunsFilters">
              Limpiar
            </UiButton>
          </div>

          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>#</th>
                  <th>Alcance</th>
                  <th>Estado</th>
                  <th>Iniciado</th>
                  <th>Duración</th>
                  <th>Administrador</th>
                  <th>Notas / Resultado</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="runsLoading && runsItems.length === 0">
                  <td colspan="7" class="empty-cell">Cargando historial…</td>
                </tr>
                <tr v-else-if="runsItems.length === 0">
                  <td colspan="7" class="empty-cell">No hay ejecuciones registradas para este filtro.</td>
                </tr>
                <tr v-for="run in runsItems" :key="run.id">
                  <td>#{{ run.id }}</td>
                  <td>{{ scopeLabel(run.scope) }}</td>
                  <td>
                    <UiBadge
                      :tone="
                        run.status === 'completed'
                          ? 'success'
                          : run.status === 'running'
                            ? 'info'
                            : 'danger'
                      "
                    >
                      {{ run.status }}
                    </UiBadge>
                  </td>
                  <td>{{ formatDate(run.startedAt) }}</td>
                  <td>{{ formatDuration(run.durationMs) }}</td>
                  <td>{{ run.triggeredByUsername || '—' }}</td>
                  <td>
                    <span v-if="run.errorMessage" class="error-inline">{{ run.errorMessage }}</span>
                    <span v-else>{{ run.notes || '—' }}</span>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <SystemTablePagination
            v-model:page="runsPage"
            v-model:page-size="runsPageSize"
            :total-items="runsTotalCount"
          />
        </UiCard>
      </section>

      <!-- ================= PESTAÑA 2: SALUD Y RECURSOS ================= -->
      <section v-else-if="activeTab === 'health'" class="tab-panel" aria-label="Salud y Recursos">
        <UiAlert v-if="healthError" tone="danger">{{ healthError }}</UiAlert>

        <!-- Monitor de Hardware y Límites de Contenedores -->
        <UiCard v-if="resources">
          <div class="section-toolbar">
            <div>
              <h2 class="section-title">Recursos de Hardware y Límites de Contenedores</h2>
              <p class="section-subtitle">
                Fuente: <strong>{{ resources.sourceMode }}</strong> · Última muestra:
                {{ formatDate(resources.sampledAtUtc) }}
              </p>
            </div>
            <div class="toolbar-controls">
              <UiBadge :tone="resources.activeAlerts.length === 0 ? 'success' : 'danger'">
                {{ resources.activeAlerts.length === 0 ? 'Dentro de límites' : `${resources.activeAlerts.length} alerta(s)` }}
              </UiBadge>
              <UiButton variant="secondary" size="sm" :loading="resourcesLoading" @click="loadResources(true)">
                Muestrear ahora
              </UiButton>
            </div>
          </div>

          <div class="gauges-grid">
            <div v-for="g in resources.gauges" :key="g.code" class="gauge-card">
              <div class="gauge-head">
                <span class="gauge-label">{{ g.label }}</span>
                <UiBadge :tone="gaugeTone(g.status)">
                  {{ g.usagePercent !== null ? `${g.usagePercent.toFixed(1)}%` : 'N/A' }}
                </UiBadge>
              </div>
              <div class="gauge-bar-track" role="progressbar" :aria-valuenow="g.usagePercent ?? 0" aria-valuemin="0" aria-valuemax="100">
                <div
                  class="gauge-bar-fill"
                  :class="`fill--${g.status}`"
                  :style="{ width: `${Math.min(100, Math.max(0, g.usagePercent ?? 0))}%` }"
                />
              </div>
              <div class="gauge-meta">
                <strong>{{ formatGaugeValues(g) }}</strong>
                <span class="muted">Warn {{ g.warningThresholdPercent }}% · Crit {{ g.criticalThresholdPercent }}%</span>
              </div>
              <div class="gauge-detail">{{ g.detail }}</div>
            </div>
          </div>

          <!-- Contenedores adicionales desde Prometheus si está activo -->
          <div v-if="resources.externalContainers.length > 0" class="ext-containers">
            <h3 class="sub-heading">Contenedores detectados vía Prometheus</h3>
            <div class="ext-grid">
              <div v-for="c in resources.externalContainers" :key="c.containerName" class="ext-pill">
                <code>{{ c.containerName }}</code>
                <span>{{ formatBytes(c.memoryUsageBytes) }} / {{ formatBytes(c.memoryLimitBytes) }}</span>
                <UiBadge :tone="c.status === 'critical' ? 'danger' : c.status === 'warning' ? 'warning' : 'success'">
                  {{ c.memoryPercent !== null ? `${c.memoryPercent.toFixed(1)}%` : '—' }}
                </UiBadge>
              </div>
            </div>
          </div>
        </UiCard>

        <!-- Plan de Contingencia y Mitigación -->
        <UiCard v-if="resources">
          <div class="section-toolbar">
            <div>
              <h2 class="section-title">Plan de Contingencia ante Saturación de Límites</h2>
              <p class="section-subtitle">
                Auto-protección activa: compacta caché/GC automáticamente si RAM &ge; 85% (cada 10 min) y bloquea respaldos pesados si RAM &ge; 90%, PIDs &ge; 85% o disco libre &lt; 500 MB.
              </p>
            </div>
            <div class="toolbar-controls">
              <UiButton variant="secondary" size="sm" :loading="clearCacheLoading" @click="handleClearCache">
                Liberar caché / GC
              </UiButton>
              <UiButton variant="secondary" size="sm" @click="activeTab = 'backups'; openPurgeDialog()">
                Purgar respaldos
              </UiButton>
              <UiButton variant="danger" size="sm" @click="revokeDialogOpen = true">
                Cerrar sesiones
              </UiButton>
            </div>
          </div>

          <UiAlert v-if="resources.backupGuardBlocked" tone="danger" title="Auto-protección anti-OOM activada">
            {{ resources.backupGuardReason }}
          </UiAlert>

          <div v-if="resources.activeAlerts.length > 0" class="alerts-list">
            <div v-for="alert in resources.activeAlerts" :key="alert.code" class="alert-plan-item">
              <div class="alert-plan-head">
                <strong>{{ alert.title }}</strong>
                <UiBadge :tone="alert.severity === 'critical' ? 'danger' : 'warning'">
                  {{ alert.severity === 'critical' ? 'Crítico' : 'Preventivo' }} ({{ alert.usagePercent.toFixed(1) }}%)
                </UiBadge>
              </div>
              <p class="muted">{{ alert.message }}</p>
              <ul class="action-steps">
                <li v-for="step in alert.recommendedActions" :key="step">{{ step }}</li>
              </ul>
            </div>
          </div>

          <details class="contingency-guide">
            <summary>Ver procedimiento de escalamiento de hardware en 1 paso (sspp-ctl.sh)</summary>
            <ol class="guide-steps">
              <li>Ejecuta <code>bash scripts/sspp-ctl.sh</code> en el servidor y selecciona la <strong>opción 17 (Ajustar límites de hardware)</strong>.</li>
              <li>Elige un perfil preconfigurado (<em>Estándar</em>, <em>Cierre de periodo 768M/1.5vCPU</em> o <em>Alto tráfico 1G/2.0vCPU</em>) o valores personalizados; el script actualiza <code>.env</code> y aplica <code>docker compose up -d</code> automáticamente sin perder datos.</li>
              <li>Verifica los nuevos límites pulsando <em>Muestrear ahora</em> arriba o con la <strong>opción 8</strong> del menú.</li>
            </ol>
          </details>
        </UiCard>

        <p v-if="healthLoading && !health" class="muted">Consultando estado de infraestructura…</p>

        <div v-if="health" class="health-grid">
          <UiCard>
            <div class="card-head">
              <h2 class="section-title">PostgreSQL Primario</h2>
              <UiBadge :tone="health.database.connected ? 'success' : 'danger'">
                {{ health.database.connected ? 'Conectado' : 'Sin conexión' }}
              </UiBadge>
            </div>
            <dl class="kv-list">
              <div><dt>Base de datos</dt><dd>{{ health.database.databaseName || '—' }}</dd></div>
              <div><dt>Versión</dt><dd>{{ health.database.version || '—' }}</dd></div>
              <div><dt>Tamaño actual</dt><dd>{{ formatBytes(health.database.databaseSizeBytes) }}</dd></div>
              <div>
                <dt>Conexiones</dt>
                <dd>{{ health.database.activeConnections ?? '—' }} / {{ health.database.maxConnections ?? '—' }}</dd>
              </div>
              <div><dt>Servidor activo desde</dt><dd>{{ formatDate(health.database.serverStartedAtUtc) }}</dd></div>
            </dl>
            <p v-if="health.database.error" class="error-inline">{{ health.database.error }}</p>
          </UiCard>

          <UiCard>
            <div class="card-head">
              <h2 class="section-title">Réplica de Solo Lectura</h2>
              <UiBadge :tone="health.replica.isHealthy ? 'success' : 'warning'">
                {{ health.replica.isHealthy ? 'Operativa' : 'En fallback' }}
              </UiBadge>
            </div>
            <dl class="kv-list">
              <div><dt>Modo</dt><dd>{{ health.replica.modeLabel }}</dd></div>
              <div><dt>Réplica dedicada</dt><dd>{{ health.replica.usesDedicatedReplica ? 'Sí' : 'No (instancia única)' }}</dd></div>
              <div><dt>Último lag medido</dt><dd>{{ health.replica.lastLagSeconds }} s</dd></div>
            </dl>
          </UiCard>

          <UiCard>
            <div class="card-head">
              <h2 class="section-title">Almacenamiento Documental</h2>
              <UiBadge :tone="health.documentsStorage.exists ? 'success' : 'warning'">
                {{ health.documentsStorage.exists ? 'Disponible' : 'No creado' }}
              </UiBadge>
            </div>
            <dl class="kv-list">
              <div><dt>Ruta</dt><dd><code>{{ health.documentsStorage.path }}</code></dd></div>
              <div><dt>Archivos</dt><dd>{{ health.documentsStorage.fileCount }}</dd></div>
              <div><dt>Espacio ocupado</dt><dd>{{ formatBytes(health.documentsStorage.totalBytes) }}</dd></div>
              <div>
                <dt>Espacio libre en disco</dt>
                <dd>
                  {{ formatBytes(health.documentsStorage.driveFreeBytes) }}
                  <span v-if="health.documentsStorage.driveTotalBytes" class="muted">
                    / {{ formatBytes(health.documentsStorage.driveTotalBytes) }}
                  </span>
                </dd>
              </div>
            </dl>
          </UiCard>

          <UiCard>
            <div class="card-head">
              <h2 class="section-title">Repositorio de Respaldos</h2>
              <UiBadge :tone="health.backupsStorage.exists ? 'success' : 'info'">
                {{ health.backupsStorage.exists ? 'Disponible' : 'Sin respaldos' }}
              </UiBadge>
            </div>
            <dl class="kv-list">
              <div><dt>Ruta</dt><dd><code>{{ health.backupsStorage.path }}</code></dd></div>
              <div><dt>Archivos totales</dt><dd>{{ health.backupsStorage.fileCount }}</dd></div>
              <div><dt>Espacio ocupado</dt><dd>{{ formatBytes(health.backupsStorage.totalBytes) }}</dd></div>
              <div><dt>Libre en volumen</dt><dd>{{ formatBytes(health.backupsStorage.driveFreeBytes) }}</dd></div>
            </dl>
          </UiCard>

          <UiCard>
            <div class="card-head">
              <h2 class="section-title">Integraciones y Servicios</h2>
              <UiBadge tone="info">Solo estado</UiBadge>
            </div>
            <dl class="kv-list">
              <div>
                <dt>TecNM LoginControl (SSO)</dt>
                <dd>{{ health.integrations.loginControlConfigured ? `Activo (${health.integrations.loginControlTlsMode})` : 'Deshabilitado (Auth local)' }}</dd>
              </div>
              <div>
                <dt>API Integración (X-Api-Key)</dt>
                <dd>{{ health.integrations.integrationApiEnabled ? `${health.integrations.enabledIntegrationClients} cliente(s)` : 'Deshabilitada' }}</dd>
              </div>
              <div><dt>OpenAPI Público</dt><dd>{{ health.integrations.publicOpenApiExposed ? 'Expuesto' : 'Oculto' }}</dd></div>
              <div><dt>Consulta Códigos Postales</dt><dd>{{ health.integrations.postalCodeLookupEnabled ? 'Activa' : 'Deshabilitada' }}</dd></div>
            </dl>
          </UiCard>

          <UiCard>
            <div class="card-head">
              <h2 class="section-title">Runtime y Herramientas</h2>
              <UiBadge :tone="health.runtime.pgDumpAvailable && health.runtime.requiredPdfFontsOk ? 'success' : 'warning'">
                {{ health.runtime.environmentName }}
              </UiBadge>
            </div>
            <dl class="kv-list">
              <div><dt>.NET Runtime</dt><dd>{{ health.runtime.dotNetVersion }}</dd></div>
              <div><dt>Memoria del proceso</dt><dd>{{ formatBytes(health.runtime.workingSetBytes) }}</dd></div>
              <div><dt>Proceso activo desde</dt><dd>{{ formatDate(health.runtime.processStartedAtUtc) }}</dd></div>
              <div><dt>pg_dump / pg_restore</dt><dd>{{ health.runtime.pgDumpAvailable ? 'Disponibles' : 'No detectados' }}</dd></div>
              <div>
                <dt>Fuentes PDF oficiales</dt>
                <dd>{{ health.runtime.requiredPdfFontsOk ? health.runtime.pdfFontsDetail : `Error: ${health.runtime.pdfFontsDetail}` }}</dd>
              </div>
            </dl>
          </UiCard>
        </div>
      </section>

      <!-- ================= PESTAÑA 3: MANTENIMIENTO ================= -->
      <section v-else class="tab-panel" aria-label="Mantenimiento y Diagnóstico">
        <UiAlert v-if="maintenanceError" tone="danger">{{ maintenanceError }}</UiAlert>
        <p v-if="maintenanceLoading && !maintenance" class="muted">Cargando diagnóstico de mantenimiento…</p>

        <div class="maintenance-grid">
          <UiCard>
            <div class="card-head">
              <div>
                <h2 class="section-title">Integridad de expedientes en disco</h2>
                <p class="section-subtitle">
                  Compara registros activos en <code>expedient_documents</code> contra archivos en <code>/app/storage</code>.
                </p>
              </div>
              <UiButton
                variant="secondary"
                size="sm"
                :loading="integrityLoading"
                @click="runStorageIntegrityCheck"
              >
                Ejecutar diagnóstico
              </UiButton>
            </div>

            <div v-if="integrityReport" class="integrity-box">
              <div class="integrity-stats">
                <span>Documentos en BD: <strong>{{ integrityReport.totalActiveDatabaseDocuments }}</strong></span>
                <span>Archivos en disco: <strong>{{ integrityReport.totalDiskFiles }}</strong></span>
                <span>
                  Faltantes:
                  <UiBadge :tone="integrityReport.missingFilesCount === 0 ? 'success' : 'danger'">
                    {{ integrityReport.missingFilesCount }}
                  </UiBadge>
                </span>
                <span>
                  Huérfanos:
                  <UiBadge :tone="integrityReport.orphanFilesCount === 0 ? 'success' : 'warning'">
                    {{ integrityReport.orphanFilesCount }}
                  </UiBadge>
                </span>
              </div>

              <div v-if="integrityReport.missingFilePaths.length > 0" class="path-list">
                <strong>Rutas faltantes en disco (máx. 100):</strong>
                <ul>
                  <li v-for="p in integrityReport.missingFilePaths" :key="p"><code>{{ p }}</code></li>
                </ul>
              </div>
              <div v-if="integrityReport.orphanFilePaths.length > 0" class="path-list">
                <strong>Archivos huérfanos en disco (máx. 100):</strong>
                <ul>
                  <li v-for="p in integrityReport.orphanFilePaths" :key="p"><code>{{ p }}</code></li>
                </ul>
              </div>
            </div>
            <p v-else class="muted">Aún no se ha ejecutado el diagnóstico en esta sesión.</p>
          </UiCard>

          <UiCard>
            <div class="card-head">
              <div>
                <h2 class="section-title">Control de sesiones (Ventana de mantenimiento)</h2>
                <p class="section-subtitle">
                  Invalida los JWT activos de todos los usuarios excepto tu sesión actual incrementando <code>session_version</code>.
                </p>
              </div>
              <UiButton variant="danger" size="sm" @click="revokeDialogOpen = true">
                Cerrar sesiones activas
              </UiButton>
            </div>
            <p class="muted">
              Úsalo antes de aplicar migraciones críticas o restauraciones programadas para forzar reautenticación limpia.
            </p>
          </UiCard>
        </div>

        <UiCard v-if="maintenance">
          <div class="section-toolbar">
            <div>
              <h2 class="section-title">Revisores activos en tiempo real (SignalR)</h2>
              <p class="section-subtitle">Documentos con bloqueo de revisión abierto actualmente.</p>
            </div>
            <div class="toolbar-controls">
              <input
                v-model="locksSearch"
                type="search"
                class="control-input"
                placeholder="Filtrar revisor o trámite…"
                aria-label="Filtrar revisores activos"
              />
              <UiBadge tone="info">{{ filteredLocks.length }} activo(s)</UiBadge>
            </div>
          </div>
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Documento ID</th>
                  <th>Trámite</th>
                  <th>Revisor</th>
                  <th>Desde</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="pagedLocks.length === 0">
                  <td colspan="4" class="empty-cell">No hay revisiones documentales abiertas que coincidan.</td>
                </tr>
                <tr v-for="l in pagedLocks" :key="l.documentId">
                  <td>#{{ l.documentId }}</td>
                  <td>{{ l.tramiteType }}</td>
                  <td>{{ l.reviewerName }}</td>
                  <td>{{ formatDate(l.startedAt) }}</td>
                </tr>
              </tbody>
            </table>
          </div>
          <SystemTablePagination
            v-model:page="locksPage"
            v-model:page-size="locksPageSize"
            :total-items="filteredLocks.length"
          />
        </UiCard>

        <div v-if="maintenance" class="maintenance-grid">
          <UiCard>
            <div class="section-toolbar">
              <h2 class="section-title">Tablas en PostgreSQL (por tamaño)</h2>
              <input
                v-model="tablesSearch"
                type="search"
                class="control-input"
                placeholder="Buscar tabla…"
                aria-label="Buscar tabla PostgreSQL"
              />
            </div>
            <div class="table-wrap">
              <table class="data-table">
                <thead>
                  <tr>
                    <th>Tabla</th>
                    <th>Filas aprox.</th>
                    <th>Tamaño total</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-if="pagedTables.length === 0">
                    <td colspan="3" class="empty-cell">Sin tablas coincidentes.</td>
                  </tr>
                  <tr v-for="t in pagedTables" :key="t.tableName">
                    <td><code>{{ t.tableName }}</code></td>
                    <td>{{ t.estimatedRows.toLocaleString('es-MX') }}</td>
                    <td>{{ formatBytes(t.totalBytes) }}</td>
                  </tr>
                </tbody>
              </table>
            </div>
            <SystemTablePagination
              v-model:page="tablesPage"
              v-model:page-size="tablesPageSize"
              :total-items="filteredTables.length"
            />
          </UiCard>

          <UiCard>
            <div class="section-toolbar">
              <h2 class="section-title">Migraciones SQL aplicadas</h2>
            </div>
            <p v-if="!maintenance.schemaMigrationsTableExists" class="muted">
              La tabla <code>schema_migrations</code> no existe aún en esta base de datos.
            </p>
            <template v-else>
              <div class="filters-bar">
                <input
                  v-model="migrationsSearch"
                  type="search"
                  class="control-input filter-search"
                  placeholder="Buscar archivo o usuario…"
                  aria-label="Buscar migración"
                />
                <SystemDateFilter v-model="migrationsDate" label="Fecha de migración" />
              </div>
              <div class="table-wrap">
                <table class="data-table">
                  <thead>
                    <tr>
                      <th>Archivo</th>
                      <th>Aplicada</th>
                      <th>Por</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-if="pagedMigrations.length === 0">
                      <td colspan="3" class="empty-cell">Sin migraciones que coincidan con el filtro.</td>
                    </tr>
                    <tr v-for="m in pagedMigrations" :key="m.filename">
                      <td><code>{{ m.filename }}</code></td>
                      <td>{{ formatDate(m.appliedAt) }}</td>
                      <td>{{ m.appliedBy }}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
              <SystemTablePagination
                v-model:page="migrationsPage"
                v-model:page-size="migrationsPageSize"
                :total-items="filteredMigrations.length"
              />
            </template>
          </UiCard>
        </div>
      </section>
    </div>

    <!-- ================= MODALES ================= -->
    <UiDialog v-model="createDialogOpen" title="Generar nuevo respaldo" size="md">
      <form class="dialog-form" @submit.prevent="handleCreateBackup">
        <UiAlert v-if="resources?.backupGuardBlocked" tone="warning" title="Recursos cerca del límite">
          {{ resources.backupGuardReason }}
        </UiAlert>

        <label class="form-field">
          <span>Alcance del respaldo</span>
          <select v-model="createScope" class="control-select">
            <option value="full" :disabled="!backups?.tools.pgDumpAvailable">
              Completo (PostgreSQL + Expedientes PDF)
            </option>
            <option value="database" :disabled="!backups?.tools.pgDumpAvailable">
              Solo Base de Datos (pg_dump -Fc -Z 6)
            </option>
            <option value="storage">
              Solo Expedientes Documentales (.tar.gz)
            </option>
          </select>
        </label>

        <label class="form-field">
          <span>Nota / motivo (opcional)</span>
          <input
            v-model="createNotes"
            type="text"
            maxlength="500"
            class="control-input"
            placeholder="Ej. Respaldo previo a cierre de periodo Ene-Jun 2026"
          />
        </label>

        <label v-if="resources?.backupGuardBlocked" class="force-check">
          <input v-model="createForce" type="checkbox" />
          <span>Forzar respaldo ignorando el bloqueo preventivo de recursos</span>
        </label>

        <div class="dialog-actions">
          <UiButton variant="secondary" @click="createDialogOpen = false">Cancelar</UiButton>
          <UiButton
            type="submit"
            variant="primary"
            :disabled="resources?.backupGuardBlocked && !createForce"
            :loading="createSubmitting"
          >
            Iniciar respaldo
          </UiButton>
        </div>
      </form>
    </UiDialog>

    <UiDialog v-model="verifyDialogOpen" title="Resultado de verificación de integridad" size="md">
      <div v-if="verificationResult" class="dialog-body">
        <UiAlert :tone="verificationResult.isValid ? 'success' : 'danger'">
          {{
            verificationResult.isValid
              ? 'El archivo de respaldo superó las verificaciones de integridad.'
              : verificationResult.errorMessage || 'Se detectaron problemas en el respaldo.'
          }}
        </UiAlert>
        <dl class="kv-list">
          <div><dt>Archivo</dt><dd><code>{{ verificationResult.fileName }}</code></dd></div>
          <div>
            <dt>Checksum SHA-256</dt>
            <dd>
              <code class="hash-full">{{ verificationResult.computedSha256 }}</code>
            </dd>
          </div>
          <div>
            <dt>Coincide con .sha256</dt>
            <dd>
              {{
                verificationResult.checksumMatches === null
                  ? 'Sin archivo .sha256 de referencia'
                  : verificationResult.checksumMatches
                    ? 'Sí, idéntico'
                    : 'No coincide'
              }}
            </dd>
          </div>
          <div v-if="verificationResult.kind === 'logical'">
            <dt>pg_restore --list</dt>
            <dd>
              {{
                verificationResult.pgRestoreListValid === null
                  ? 'pg_restore no disponible'
                  : verificationResult.pgRestoreListValid
                    ? `Válido (${verificationResult.tocEntriesCount} entradas en TOC)`
                    : 'Inválido'
              }}
            </dd>
          </div>
        </dl>
        <div class="dialog-actions">
          <UiButton variant="primary" @click="verifyDialogOpen = false">Cerrar</UiButton>
        </div>
      </div>
    </UiDialog>

    <UiDialog v-model="drDialogOpen" title="Procedimiento de restauración (CLI)" size="lg">
      <div v-if="drArtifact" class="dialog-body">
        <UiAlert tone="warning" title="Restauración controlada desde servidor">
          Para evitar corrupción por escrituras en caliente, la restauración detiene
          <code>tecnm_backend</code> desde el servidor institucional y ejecuta el runbook oficial
          (<code>docs/operations/DISASTER_RECOVERY.md</code>).
        </UiAlert>

        <div class="cmd-block">
          <div class="cmd-head">
            <strong>1. Ensayo sin modificar datos (--dry-run)</strong>
            <UiButton variant="secondary" size="sm" @click="copyDrCommand(drCommands.dryRun)">
              Copiar
            </UiButton>
          </div>
          <pre><code>{{ drCommands.dryRun }}</code></pre>
        </div>

        <div class="cmd-block">
          <div class="cmd-head">
            <strong>2. Restauración confirmada</strong>
            <UiButton variant="secondary" size="sm" @click="copyDrCommand(drCommands.execute)">
              Copiar
            </UiButton>
          </div>
          <pre><code>{{ drCommands.execute }}</code></pre>
        </div>

        <p v-if="drCopied" class="muted">Comando copiado al portapapeles.</p>

        <div class="dialog-actions">
          <UiButton variant="primary" @click="drDialogOpen = false">Entendido</UiButton>
        </div>
      </div>
    </UiDialog>

    <UiDialog v-model="deleteDialogOpen" title="Eliminar respaldo" size="sm">
      <div v-if="deleteTarget" class="dialog-body">
        <p>
          ¿Eliminar permanentemente <code>{{ deleteTarget.fileName }}</code> ({{ formatBytes(deleteTarget.sizeBytes) }})
          y su archivo <code>.sha256</code>? Esta acción no se puede deshacer.
        </p>
        <div class="dialog-actions">
          <UiButton variant="secondary" @click="deleteDialogOpen = false">Cancelar</UiButton>
          <UiButton variant="danger" :loading="deleteSubmitting" @click="confirmDelete">
            Eliminar respaldo
          </UiButton>
        </div>
      </div>
    </UiDialog>

    <UiDialog v-model="purgeDialogOpen" title="Purgar respaldos antiguos por retención" size="md">
      <div class="dialog-body">
        <div class="purge-row">
          <label class="form-field">
            <span>Conservar respaldos de los últimos (días)</span>
            <input
              v-model.number="purgeDays"
              type="number"
              min="1"
              max="3650"
              class="control-input"
            />
          </label>
          <UiButton variant="secondary" :loading="purgeLoading" @click="runPurgePreview">
            Previsualizar
          </UiButton>
        </div>

        <div v-if="purgePreview">
          <UiAlert :tone="purgePreview.affectedFilesCount > 0 ? 'warning' : 'info'">
            Se eliminarán <strong>{{ purgePreview.affectedFilesCount }}</strong> archivo(s)
            anteriores a {{ formatDate(purgePreview.cutoffUtc) }}
            ({{ formatBytes(purgePreview.freedBytes) }} por liberar).
          </UiAlert>
        </div>

        <div class="dialog-actions">
          <UiButton variant="secondary" @click="purgeDialogOpen = false">Cancelar</UiButton>
          <UiButton
            variant="danger"
            :disabled="!purgePreview || purgePreview.affectedFilesCount === 0"
            :loading="purgeLoading"
            @click="confirmPurge"
          >
            Confirmar purga
          </UiButton>
        </div>
      </div>
    </UiDialog>

    <UiDialog v-model="revokeDialogOpen" title="Confirmar cierre global de sesiones" size="sm">
      <div class="dialog-body">
        <UiAlert tone="warning">
          Todos los usuarios activos deberán volver a iniciar sesión. Tu sesión de administrador actual se conservará.
        </UiAlert>
        <div class="dialog-actions">
          <UiButton variant="secondary" @click="revokeDialogOpen = false">Cancelar</UiButton>
          <UiButton variant="danger" :loading="revokeSubmitting" @click="confirmRevokeSessions">
            Cerrar todas las sesiones
          </UiButton>
        </div>
      </div>
    </UiDialog>
  </UiBasePage>
</template>

<style scoped>
.system-page {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.header-actions {
  display: flex;
  gap: 8px;
  align-items: center;
  flex-wrap: wrap;
}

.global-alert-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.tabs-bar {
  display: flex;
  gap: 4px;
  border-bottom: 1px solid var(--color-border);
  overflow-x: auto;
}

.tab-btn {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 10px 16px;
  border: none;
  border-bottom: 2px solid transparent;
  background: transparent;
  color: var(--color-text-muted);
  font-size: 0.92rem;
  font-weight: 600;
  cursor: pointer;
  white-space: nowrap;
}

.tab-btn:hover {
  color: var(--color-text-primary);
}

.tab-btn.active {
  color: var(--color-accent);
  border-bottom-color: var(--color-accent);
}

.tab-panel {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.kpi-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(210px, 1fr));
  gap: 12px;
}

.gauges-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(230px, 1fr));
  gap: 12px;
}

.gauge-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px;
  border: 1px solid var(--color-border-light);
  border-radius: 10px;
  background: var(--color-surface);
}

.gauge-head,
.gauge-meta {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  font-size: 0.85rem;
}

.gauge-label {
  font-weight: 700;
  color: var(--color-text-primary);
}

.gauge-bar-track {
  height: 8px;
  border-radius: 999px;
  background: var(--color-gray-100, rgba(148, 163, 184, 0.25));
  overflow: hidden;
}

.gauge-bar-fill {
  height: 100%;
  border-radius: 999px;
  transition: width 220ms ease;
}

.fill--ok {
  background: var(--color-success, #15803d);
}

.fill--warning {
  background: var(--color-warning, #d97706);
}

.fill--critical {
  background: var(--color-danger, #dc2626);
}

.fill--unknown {
  background: var(--color-text-muted);
}

.gauge-detail {
  font-size: 0.78rem;
  color: var(--color-text-muted);
}

.ext-containers {
  margin-top: 14px;
  padding-top: 12px;
  border-top: 1px solid var(--color-border-light);
}

.sub-heading {
  margin: 0 0 8px;
  font-size: 0.9rem;
  font-weight: 700;
}

.ext-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.ext-pill {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  padding: 6px 10px;
  border: 1px solid var(--color-border);
  border-radius: 8px;
  font-size: 0.84rem;
}

.alerts-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
  margin-bottom: 12px;
}

.alert-plan-item {
  padding: 12px;
  border-radius: 8px;
  border: 1px solid var(--color-border);
  background: var(--color-surface);
}

.alert-plan-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  margin-bottom: 4px;
}

.action-steps,
.guide-steps {
  margin: 6px 0 0;
  padding-left: 20px;
  font-size: 0.86rem;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.contingency-guide {
  margin-top: 8px;
  padding-top: 8px;
  border-top: 1px solid var(--color-border-light);
  font-size: 0.88rem;
}

.contingency-guide summary {
  cursor: pointer;
  font-weight: 600;
  color: var(--color-accent);
}

.health-grid,
.maintenance-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(320px, 1fr));
  gap: 14px;
}

.section-toolbar,
.card-head {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 12px;
}

.section-title {
  margin: 0;
  font-size: 1.02rem;
  font-weight: 700;
  color: var(--color-text-primary);
}

.section-subtitle {
  margin: 4px 0 0;
  font-size: 0.85rem;
  color: var(--color-text-muted);
}

.toolbar-controls,
.filters-bar {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  align-items: center;
}

.filters-bar {
  margin-bottom: 12px;
}

.filter-search {
  min-width: 210px;
  flex: 1 1 220px;
}

.control-select,
.control-input {
  min-height: 36px;
  padding: 6px 10px;
  border: 1px solid var(--color-border);
  border-radius: 8px;
  background: var(--color-surface);
  color: var(--color-text-primary);
  font-size: 0.88rem;
}

.table-wrap {
  width: 100%;
  overflow-x: auto;
}

.data-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.88rem;
}

.data-table th,
.data-table td {
  padding: 10px 12px;
  border-bottom: 1px solid var(--color-border-light);
  text-align: left;
  vertical-align: middle;
}

.data-table th {
  font-weight: 600;
  color: var(--color-text-muted);
  white-space: nowrap;
}

.col-actions {
  text-align: right;
  white-space: nowrap;
}

.row-actions {
  display: inline-flex;
  gap: 6px;
  flex-wrap: wrap;
  justify-content: flex-end;
}

.file-name {
  font-weight: 600;
  word-break: break-all;
}

.file-note {
  font-size: 0.8rem;
  color: var(--color-text-muted);
  margin-top: 2px;
}

.hash-short,
.hash-full {
  font-size: 0.8rem;
  word-break: break-all;
}

.empty-cell {
  text-align: center;
  color: var(--color-text-muted);
  padding: 24px 12px;
}

.muted {
  color: var(--color-text-muted);
  font-size: 0.88rem;
}

.error-inline {
  color: var(--color-danger, #b91c1c);
  font-size: 0.85rem;
}

.kv-list {
  display: grid;
  gap: 8px;
  margin: 0;
}

.kv-list > div {
  display: flex;
  justify-content: space-between;
  gap: 12px;
  padding-bottom: 6px;
  border-bottom: 1px solid var(--color-border-light);
}

.kv-list dt {
  color: var(--color-text-muted);
  font-size: 0.86rem;
}

.kv-list dd {
  margin: 0;
  font-weight: 600;
  font-size: 0.88rem;
  text-align: right;
  word-break: break-word;
}

.integrity-box {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.integrity-stats {
  display: flex;
  gap: 16px;
  flex-wrap: wrap;
  align-items: center;
  font-size: 0.9rem;
}

.path-list ul {
  margin: 6px 0 0;
  padding-left: 18px;
  max-height: 180px;
  overflow-y: auto;
  font-size: 0.82rem;
}

.dialog-form,
.dialog-body {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.form-field {
  display: flex;
  flex-direction: column;
  gap: 6px;
  font-size: 0.88rem;
  font-weight: 600;
}

.force-check {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 0.86rem;
  color: var(--color-danger, #b91c1c);
}

.dialog-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  margin-top: 6px;
}

.cmd-block pre {
  margin: 6px 0 0;
  padding: 10px 12px;
  border-radius: 8px;
  border: 1px solid var(--color-border);
  background: var(--color-surface-muted, var(--color-gray-100));
  overflow-x: auto;
  font-size: 0.82rem;
}

.cmd-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
}

.purge-row {
  display: flex;
  gap: 10px;
  align-items: flex-end;
}

.purge-row .form-field {
  flex: 1;
}
</style>
