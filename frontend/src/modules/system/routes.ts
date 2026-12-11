import type { RouteRecordRaw } from 'vue-router'

export const systemRoutes: RouteRecordRaw[] = [
  {
    path: 'system',
    name: 'system-admin',
    component: () => import('./views/SystemAdminView.vue'),
    meta: {
      requiresAuth: true,
      roles: ['admin'],
      title: 'Sistema y Respaldos',
    },
  },
]
