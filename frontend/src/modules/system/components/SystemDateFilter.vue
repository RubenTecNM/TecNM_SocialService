<script setup lang="ts">
export type DatePreset = 'all' | 'week' | 'month' | 'current_month' | 'custom'

export interface DateFilterValue {
  preset: DatePreset
  from: string
  to: string
}

const props = defineProps<{
  modelValue: DateFilterValue
  label?: string
}>()

const emit = defineEmits<{
  (e: 'update:modelValue', value: DateFilterValue): void
}>()

function formatDateInput(d: Date): string {
  const y = d.getFullYear()
  const m = String(d.getMonth() + 1).padStart(2, '0')
  const day = String(d.getDate()).padStart(2, '0')
  return `${y}-${m}-${day}`
}

function onPresetChange(event: Event) {
  const preset = (event.target as HTMLSelectElement).value as DatePreset
  const now = new Date()

  if (preset === 'all') {
    emit('update:modelValue', { preset, from: '', to: '' })
    return
  }

  if (preset === 'week') {
    const start = new Date(now)
    start.setDate(now.getDate() - 7)
    emit('update:modelValue', { preset, from: formatDateInput(start), to: formatDateInput(now) })
    return
  }

  if (preset === 'month') {
    const start = new Date(now)
    start.setDate(now.getDate() - 30)
    emit('update:modelValue', { preset, from: formatDateInput(start), to: formatDateInput(now) })
    return
  }

  if (preset === 'current_month') {
    const start = new Date(now.getFullYear(), now.getMonth(), 1)
    emit('update:modelValue', { preset, from: formatDateInput(start), to: formatDateInput(now) })
    return
  }

  emit('update:modelValue', {
    preset: 'custom',
    from: props.modelValue.from,
    to: props.modelValue.to,
  })
}

function onDateChange(field: 'from' | 'to', event: Event) {
  const val = (event.target as HTMLInputElement).value
  emit('update:modelValue', {
    preset: 'custom',
    from: field === 'from' ? val : props.modelValue.from,
    to: field === 'to' ? val : props.modelValue.to,
  })
}
</script>

<template>
  <div class="date-filter">
    <select
      :value="modelValue.preset"
      class="df-input"
      :aria-label="label || 'Filtrar por fecha'"
      @change="onPresetChange"
    >
      <option value="all">Todas las fechas</option>
      <option value="week">Última semana (7 días)</option>
      <option value="month">Último mes (30 días)</option>
      <option value="current_month">Mes actual</option>
      <option value="custom">Rango personalizado</option>
    </select>

    <template v-if="modelValue.preset === 'custom'">
      <input
        type="date"
        class="df-input"
        :value="modelValue.from"
        aria-label="Fecha desde"
        @input="onDateChange('from', $event)"
      />
      <span class="df-sep">a</span>
      <input
        type="date"
        class="df-input"
        :value="modelValue.to"
        aria-label="Fecha hasta"
        @input="onDateChange('to', $event)"
      />
    </template>
  </div>
</template>

<style scoped>
.date-filter {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.df-input {
  min-height: 36px;
  padding: 6px 10px;
  border: 1px solid var(--color-border);
  border-radius: 8px;
  background: var(--color-surface);
  color: var(--color-text-primary);
  font-size: 0.86rem;
}

.df-sep {
  font-size: 0.82rem;
  color: var(--color-text-muted);
}
</style>
