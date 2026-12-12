<script setup lang="ts">
import { computed } from 'vue'
import { UiButton } from '../../../shared/components'

const props = withDefaults(
  defineProps<{
    page: number
    pageSize: number
    totalItems: number
    pageSizes?: number[]
  }>(),
  {
    pageSizes: () => [5, 10, 25, 50],
  },
)

const emit = defineEmits<{
  (e: 'update:page', value: number): void
  (e: 'update:pageSize', value: number): void
}>()

const totalPages = computed(() => Math.max(1, Math.ceil(props.totalItems / props.pageSize)))
const startItem = computed(() => (props.totalItems === 0 ? 0 : (props.page - 1) * props.pageSize + 1))
const endItem = computed(() => Math.min(props.totalItems, props.page * props.pageSize))

function onPageSizeChange(event: Event) {
  const next = Number((event.target as HTMLSelectElement).value)
  emit('update:pageSize', next)
  emit('update:page', 1)
}
</script>

<template>
  <div class="sys-pagination">
    <span class="sys-pagination__info">
      Mostrando {{ startItem }}–{{ endItem }} de {{ totalItems }}
    </span>
    <div class="sys-pagination__controls">
      <label class="sys-pagination__size">
        <span>Filas:</span>
        <select :value="pageSize" class="sys-select" aria-label="Filas por página" @change="onPageSizeChange">
          <option v-for="size in pageSizes" :key="size" :value="size">{{ size }}</option>
        </select>
      </label>
      <UiButton
        variant="secondary"
        size="sm"
        :disabled="page <= 1"
        @click="emit('update:page', page - 1)"
      >
        Anterior
      </UiButton>
      <span class="sys-pagination__page">Página {{ page }} / {{ totalPages }}</span>
      <UiButton
        variant="secondary"
        size="sm"
        :disabled="page >= totalPages"
        @click="emit('update:page', page + 1)"
      >
        Siguiente
      </UiButton>
    </div>
  </div>
</template>

<style scoped>
.sys-pagination {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  margin-top: 12px;
  padding-top: 10px;
  border-top: 1px solid var(--color-border-light);
  font-size: 0.84rem;
  color: var(--color-text-muted);
}

.sys-pagination__controls {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.sys-pagination__size {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.sys-select {
  min-height: 32px;
  padding: 4px 8px;
  border: 1px solid var(--color-border);
  border-radius: 6px;
  background: var(--color-surface);
  color: var(--color-text-primary);
  font-size: 0.84rem;
}

.sys-pagination__page {
  font-weight: 600;
  color: var(--color-text-primary);
}
</style>
