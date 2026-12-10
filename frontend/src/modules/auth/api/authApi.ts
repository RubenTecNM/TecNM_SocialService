import { http } from '../../../shared/api/http'
import type {
  FallbackStudentAccessRequest,
  OnboardingStatusResponse,
  SyncStudentAccessResponse,
  UserResponse,
} from '../types/auth'

export async function me(): Promise<UserResponse> {
  const { data } = await http.get<UserResponse>('/auth/me')
  return data
}

export async function getOnboardingStatus(): Promise<OnboardingStatusResponse> {
  const { data } = await http.get<OnboardingStatusResponse>('/auth/onboarding-status')
  return data
}

export async function syncStudentAccess(): Promise<SyncStudentAccessResponse> {
  const { data } = await http.post<SyncStudentAccessResponse>('/auth/sync-student-access')
  return data
}

export async function submitFallbackStudentAccess(
  payload: FallbackStudentAccessRequest,
): Promise<SyncStudentAccessResponse> {
  const { data } = await http.post<SyncStudentAccessResponse>('/auth/fallback-student-access', payload)
  return data
}

export async function logout(): Promise<void> {
  await http.post('/auth/logout')
}
