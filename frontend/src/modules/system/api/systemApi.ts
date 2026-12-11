import { http } from '../../../shared/api/http'
import type {
  BackupJobStatus,
  BackupKind,
  BackupScope,
  BackupsOverview,
  BackupVerificationResult,
  PurgeBackupsResult,
  RevokeSessionsResult,
  StorageIntegrityReport,
  SystemHealth,
  SystemMaintenance,
} from '../types/system'

export async function getBackupsOverview(): Promise<BackupsOverview> {
  return (await http.get<BackupsOverview>('/system/backups')).data
}

export async function getBackupJobStatus(): Promise<BackupJobStatus> {
  return (await http.get<BackupJobStatus>('/system/backups/status')).data
}

export async function startBackup(scope: BackupScope, notes?: string): Promise<BackupJobStatus> {
  return (await http.post<BackupJobStatus>('/system/backups', { scope, notes: notes?.trim() || null })).data
}

export async function verifyBackup(kind: BackupKind, fileName: string): Promise<BackupVerificationResult> {
  return (
    await http.post<BackupVerificationResult>(
      `/system/backups/${encodeURIComponent(kind)}/${encodeURIComponent(fileName)}/verify`,
    )
  ).data
}

export async function downloadBackupFile(kind: BackupKind, fileName: string): Promise<void> {
  const response = await http.get<Blob>(
    `/system/backups/${encodeURIComponent(kind)}/${encodeURIComponent(fileName)}/download`,
    { responseType: 'blob' },
  )
  const url = URL.createObjectURL(response.data)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  document.body.appendChild(link)
  link.click()
  link.remove()
  URL.revokeObjectURL(url)
}

export async function deleteBackupFile(kind: BackupKind, fileName: string): Promise<void> {
  await http.delete(`/system/backups/${encodeURIComponent(kind)}/${encodeURIComponent(fileName)}`)
}

export async function purgeBackups(retentionDays: number, dryRun: boolean): Promise<PurgeBackupsResult> {
  return (await http.post<PurgeBackupsResult>('/system/backups/purge', { retentionDays, dryRun })).data
}

export async function getSystemHealth(): Promise<SystemHealth> {
  return (await http.get<SystemHealth>('/system/health')).data
}

export async function getSystemMaintenance(): Promise<SystemMaintenance> {
  return (await http.get<SystemMaintenance>('/system/maintenance')).data
}

export async function checkStorageIntegrity(): Promise<StorageIntegrityReport> {
  return (await http.post<StorageIntegrityReport>('/system/maintenance/storage-integrity')).data
}

export async function revokeOtherSessions(): Promise<RevokeSessionsResult> {
  return (await http.post<RevokeSessionsResult>('/system/maintenance/revoke-sessions')).data
}
