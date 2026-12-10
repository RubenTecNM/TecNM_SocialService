-- Migración idempotente: estandarizar serie de folios de Carta de Presentación de Prácticas Profesionales
-- Formato anterior: EJ26/PR001 -> Nuevo formato: PP_CP0001/DD/MM/YYYY (homologado con SS_CP)
BEGIN;

UPDATE document_series
SET
    prefix = 'PP_CP',
    format_pattern = '{PREFIX}{SEQ:4}/{DD}/{MM}/{YYYY}',
    updated_at = NOW()
WHERE document_type = 'internship_presentation_letter'
  AND (prefix = 'PR' OR format_pattern = 'EJ26/{PREFIX}{SEQ:3}');

COMMIT;
