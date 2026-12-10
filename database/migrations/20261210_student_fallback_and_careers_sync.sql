-- ============================================================================
-- Migración: Respaldo local de onboarding (self_registered) y empate de
--            catálogo de carreras con TecNM_LoginControl (7 carreras)
-- Archivo: database/migrations/20261210_student_fallback_and_careers_sync.sql
-- Motor: PostgreSQL 16+
-- Idempotente y transaccional.
-- ============================================================================

BEGIN;

-- 1. Ampliar ck_students__registration_source para permitir 'self_registered'
ALTER TABLE students
    DROP CONSTRAINT IF EXISTS ck_students__registration_source;

ALTER TABLE students
    ADD CONSTRAINT ck_students__registration_source
    CHECK (registration_source IN ('excel_import', 'staff_manual', 'login_control', 'self_registered'));

-- 2. Empatar catálogo oficial de carreras con TecNM_LoginControl (7 carreras)
INSERT INTO careers (code, name, total_credits, is_active)
VALUES
    ('INF', 'Ingeniería Informática', 260, true),
    ('IND', 'Ingeniería Industrial', 260, true),
    ('ELE', 'Ingeniería Electrónica', 260, true),
    ('GE',  'Ingeniería en Gestión Empresarial', 260, true),
    ('ER',  'Ingeniería en Energías Sustentables', 260, true),
    ('MCT', 'Ingeniería Mecatrónica', 260, true),
    ('MEC', 'Ingeniería Mecánica', 260, true)
ON CONFLICT (code) WHERE deleted_at IS NULL DO UPDATE SET
    name = EXCLUDED.name,
    is_active = true,
    updated_at = CURRENT_TIMESTAMP;

SELECT setval(pg_get_serial_sequence('careers', 'id'), COALESCE((SELECT MAX(id) FROM careers), 1));

COMMIT;
