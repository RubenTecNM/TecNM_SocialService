export type BackupScope = 'database' | 'storage' | 'full'
export type BackupKind = 'logical' | 'storage'

export interface BackupJobStatus {
  isRunning: boolean
  runId: number | null
  scope: BackupScope | null
  stage: string
  startedAt: string | null
  triggeredByUsername: string | null
  lastOutcome: string | null
  lastError: string | null
  lastCompletedAt: string | null
}

export interface BackupToolsStatus {
  pgDumpAvailable: boolean
  pgRestoreAvailable: boolean
  pgDumpPath: string | null
  pgRestorePath: string | null
  backupsRootPath: string
  defaultRetentionDays: number
}

export interface BackupArtifactItem {
  kind: BackupKind
  fileName: string
  sizeBytes: number
  createdAtUtc: string
  hasChecksumFile: boolean
  sha256: string | null
  source: 'ui' | 'cli'
  runId: number | null
  triggeredByUsername: string | null
  notes: string | null
}

export interface BackupRunItem {
  id: number
  scope: BackupScope
  status: 'running' | 'completed' | 'failed'
  databaseFileName: string | null
  databaseSizeBytes: number | null
  storageFileName: string | null
  storageSizeBytes: number | null
  notes: string | null
  errorMessage: string | null
  startedAt: string
  completedAt: string | null
  durationMs: number | null
  triggeredByUsername: string | null
}

export interface BackupsOverview {
  jobStatus: BackupJobStatus
  tools: BackupToolsStatus
  totalLogicalSizeBytes: number
  totalStorageSizeBytes: number
  artifacts: BackupArtifactItem[]
  recentRuns: BackupRunItem[]
}

export interface BackupVerificationResult {
  kind: BackupKind
  fileName: string
  isValid: boolean
  hasChecksumFile: boolean
  checksumMatches: boolean | null
  computedSha256: string
  expectedSha256: string | null
  pgRestoreListValid: boolean | null
  tocEntriesCount: number | null
  errorMessage: string | null
  verifiedAtUtc: string
}

export interface PurgeCandidateItem {
  kind: BackupKind
  fileName: string
  sizeBytes: number
  createdAtUtc: string
}

export interface PurgeBackupsResult {
  dryRun: boolean
  retentionDays: number
  cutoffUtc: string
  affectedFilesCount: number
  freedBytes: number
  files: PurgeCandidateItem[]
}

export interface SystemHealth {
  checkedAtUtc: string
  database: {
    connected: boolean
    version: string | null
    databaseName: string | null
    databaseSizeBytes: number | null
    activeConnections: number | null
    maxConnections: number | null
    serverStartedAtUtc: string | null
    error: string | null
  }
  replica: {
    usesDedicatedReplica: boolean
    isHealthy: boolean
    lastLagSeconds: number
    modeLabel: string
  }
  documentsStorage: {
    path: string
    exists: boolean
    fileCount: number
    totalBytes: number
    driveFreeBytes: number | null
    driveTotalBytes: number | null
  }
  backupsStorage: {
    path: string
    exists: boolean
    fileCount: number
    totalBytes: number
    driveFreeBytes: number | null
    driveTotalBytes: number | null
  }
  integrations: {
    loginControlConfigured: boolean
    loginControlTlsMode: string
    integrationApiEnabled: boolean
    enabledIntegrationClients: number
    publicOpenApiExposed: boolean
    postalCodeLookupEnabled: boolean
  }
  runtime: {
    environmentName: string
    dotNetVersion: string
    osDescription: string
    processStartedAtUtc: string
    workingSetBytes: number
    pgDumpAvailable: boolean
    pgRestoreAvailable: boolean
    requiredPdfFontsOk: boolean
    pdfFontsDetail: string | null
  }
}

export interface SystemMaintenance {
  schemaMigrationsTableExists: boolean
  migrations: {
    filename: string
    checksumSha256: string
    appliedAt: string
    appliedBy: string
  }[]
  topTables: {
    tableName: string
    estimatedRows: number
    totalBytes: number
  }[]
  activeReviewLocks: {
    documentId: number
    tramiteType: string
    reviewerUserId: number
    reviewerName: string
    startedAt: string
  }[]
}

export interface StorageIntegrityReport {
  checkedAtUtc: string
  totalActiveDatabaseDocuments: number
  totalDiskFiles: number
  missingFilesCount: number
  orphanFilesCount: number
  missingFilePaths: string[]
  orphanFilePaths: string[]
}

export interface RevokeSessionsResult {
  affectedUsersCount: number
  revokedAtUtc: string
}

export interface ClearCacheResult {
  workingSetBeforeBytes: number
  workingSetAfterBytes: number
  freedBytes: number
  executedAtUtc: string
}

export interface PagedBackupRunsResponse {
  items: BackupRunItem[]
  page: number
  pageSize: number
  totalItems: number
  totalPages: number
}

export interface BackupRunsQuery {
  page?: number
  pageSize?: number
  scope?: string
  status?: string
  search?: string
  from?: string
  to?: string
}

export interface ResourceGauge {
  code: string
  label: string
  unit: 'bytes' | 'percent' | 'count'
  currentValue: number
  limitValue: number | null
  usagePercent: number | null
  warningThresholdPercent: number
  criticalThresholdPercent: number
  status: 'ok' | 'warning' | 'critical' | 'unknown'
  detail: string
}

export interface ResourceAlert {
  code: string
  resource: string
  severity: 'warning' | 'critical'
  usagePercent: number
  title: string
  message: string
  recommendedActions: string[]
  detectedAtUtc: string
}

export interface ExternalContainerMetric {
  containerName: string
  memoryUsageBytes: number | null
  memoryLimitBytes: number | null
  memoryPercent: number | null
  cpuPercent: number | null
  status: 'ok' | 'warning' | 'critical'
}

export interface SystemResources {
  sampledAtUtc: string
  sourceMode: string
  cgroupsDetected: boolean
  prometheusConnected: boolean
  backupGuardBlocked: boolean
  backupGuardReason: string | null
  cpuThrottledPeriods: number
  oomEventsCount: number
  gauges: ResourceGauge[]
  activeAlerts: ResourceAlert[]
  externalContainers: ExternalContainerMetric[]
}
