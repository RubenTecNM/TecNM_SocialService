export type UserRole =
  | 'default'
  | 'student'
  | 'social_service_officer'
  | 'internship_coordinator'
  | 'department_head'
  | 'admin'

export interface UserResponse {
  id: number
  username: string
  email: string
  name: string
  roles: UserRole[]
}

export type OnboardingStatusCode =
  | 'staff_pending_role'
  | 'student_profile_incomplete'
  | 'student_semester_below_minimum'
  | 'student_career_unmapped'
  | 'student_enrollment_conflict'
  | 'ready_to_activate'
  | 'login_control_unavailable'

export interface OnboardingStatusResponse {
  status: OnboardingStatusCode
  enrollmentNumber: string | null
  career: string | null
  semester: number | null
  minInternshipSemester: number
  loginControlPortalUrl: string | null
  canUseLocalFallback: boolean
}

export interface FallbackStudentAccessRequest {
  careerId: number
  currentSemester: number
}

export interface SyncStudentAccessResponse {
  activated: boolean
  onboarding: OnboardingStatusResponse
  user: UserResponse | null
}
