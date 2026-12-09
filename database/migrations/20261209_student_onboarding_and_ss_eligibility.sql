-- ============================================================================
-- Migración: Desacoplamiento de aptitud Servicio Social y origen de registro
-- Archivo: database/migrations/20261209_student_onboarding_and_ss_eligibility.sql
-- Motor: PostgreSQL 16+
-- Idempotente y transaccional.
-- ============================================================================

BEGIN;

ALTER TABLE students
    ADD COLUMN IF NOT EXISTS is_social_service_eligible boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS registration_source varchar(32) NOT NULL DEFAULT 'staff_manual';

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'ck_students__registration_source'
    ) THEN
        ALTER TABLE students
            ADD CONSTRAINT ck_students__registration_source
            CHECK (registration_source IN ('excel_import', 'staff_manual', 'login_control'));
    END IF;
END $$;

-- Backfill de expedientes previos a esta migración (todos eran candidatos oficiales SS)
UPDATE students
SET is_social_service_eligible = true
WHERE deleted_at IS NULL
  AND is_social_service_eligible = false
  AND registration_source <> 'login_control';

UPDATE students
SET registration_source = 'excel_import'
WHERE deleted_at IS NULL
  AND import_batch_id IS NOT NULL
  AND registration_source = 'staff_manual';

CREATE INDEX IF NOT EXISTS idx_students__is_social_service_eligible
    ON students (is_social_service_eligible)
    WHERE deleted_at IS NULL;

CREATE INDEX IF NOT EXISTS idx_students__registration_source
    ON students (registration_source)
    WHERE deleted_at IS NULL;

-- Actualizar vista de seguimiento semestral SS para excluir alumnos no aptos sin trámite SS
CREATE OR REPLACE VIEW vw_student_social_service_follow_up AS
SELECT s.id AS student_id, t.id AS social_service_id, e.id AS eligible_period_id, e.code AS eligible_period_code,
 p.id AS tracking_period_id, p.code AS tracking_period_code,
 CASE WHEN e.id IS NOT NULL AND p.id IS NOT NULL AND e.start_date <= p.start_date THEN
 (SELECT count(*)::int FROM academic_periods a WHERE a.deleted_at IS NULL AND a.start_date > e.start_date AND a.start_date <= p.start_date) END AS elapsed_semesters,
 d.approved_documents_count, d.last_approved_at,
 CASE WHEN t.status='released' THEN 'released' WHEN t.status='non_compliant' THEN 'non_compliant'
 WHEN d.approved_documents_count > 0 THEN 'in_progress'
 WHEN e.id IS NULL OR p.id IS NULL OR e.start_date > p.start_date THEN 'pending_setup'
 WHEN (SELECT count(*) FROM academic_periods a WHERE a.deleted_at IS NULL AND a.start_date > e.start_date AND a.start_date <= p.start_date) >= 3 THEN 'non_compliant'
 WHEN (SELECT count(*) FROM academic_periods a WHERE a.deleted_at IS NULL AND a.start_date > e.start_date AND a.start_date <= p.start_date) = 2 THEN 'third_notice'
 WHEN (SELECT count(*) FROM academic_periods a WHERE a.deleted_at IS NULL AND a.start_date > e.start_date AND a.start_date <= p.start_date) = 1 THEN 'second_notice'
 ELSE 'first_notice' END::text AS status,
 r.assessment AS progress_assessment, r.notes, r.updated_at AS reviewed_at
FROM students s
LEFT JOIN academic_periods e ON e.id=s.social_service_eligible_period_id AND e.deleted_at IS NULL
LEFT JOIN LATERAL (SELECT * FROM academic_periods WHERE is_active AND deleted_at IS NULL ORDER BY start_date DESC,id DESC LIMIT 1) p ON true
LEFT JOIN LATERAL (SELECT * FROM social_services WHERE student_id=s.id AND deleted_at IS NULL AND status<>'cancelled'
 ORDER BY (status='released') DESC,(status<>'non_compliant') DESC,created_at DESC,id DESC LIMIT 1) t ON true
LEFT JOIN LATERAL (SELECT count(*)::int AS approved_documents_count,max(reviewed_at) AS last_approved_at FROM expedient_documents
 WHERE student_id=s.id AND tramite_type='social_service' AND tramite_id=t.id AND origin='uploaded' AND status='approved' AND deleted_at IS NULL) d ON true
LEFT JOIN social_service_follow_up_reviews r ON r.social_service_id=t.id AND r.period_id=p.id AND r.deleted_at IS NULL
WHERE s.deleted_at IS NULL
  AND (s.is_social_service_eligible = true OR t.id IS NOT NULL);

COMMIT;
