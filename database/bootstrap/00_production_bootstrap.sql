-- ============================================================================
-- Proyecto: TecNM SSPP (Servicio Social y Prácticas Profesionales)
-- Archivo: database/bootstrap/00_production_bootstrap.sql
-- Motor Objetivo: PostgreSQL 19+
--
-- Propósito:
--   Semilla oficial, mínima e idempotente para PRIMER DESPLIEGUE EN PRODUCCIÓN.
--   - Incluye EXCLUSIVAMENTE catálogos normativos/institucionales confirmados.
--   - NO incluye usuarios demo, contraseñas, alumnos, empresas ni expedientes.
--   - NO precarga autoridades, periodos académicos ni series de folios:
--     se configuran con los datos reales vigentes desde /catalogs por el
--     Jefe de Vinculación (department_head) tras su primer ingreso vía SSO.
--   - Idempotente: usa ON CONFLICT ... DO NOTHING para nunca sobrescribir
--     ediciones realizadas posteriormente desde la interfaz web.
-- ============================================================================

BEGIN;

-- ============================================================================
-- 1. CATÁLOGO OFICIAL DE ROLES INSTITUCIONALES (OBLIGATORIO, id = 1 = default)
-- ============================================================================
INSERT INTO roles (id, name, description)
OVERRIDING SYSTEM VALUE
VALUES
    (1, 'default', 'Predeterminado / Acceso mínimo'),
    (2, 'student', 'Estudiante / Prestador de SS / Practicante'),
    (3, 'social_service_officer', 'Encargado(a) de Servicio Social'),
    (4, 'internship_coordinator', 'Coordinador(a) de Prácticas Profesionales'),
    (5, 'department_head', 'Jefe(a) de División de Gestión Tecnológica y Vinculación'),
    (6, 'admin', 'Administrador del Sistema')
ON CONFLICT (name) WHERE deleted_at IS NULL DO NOTHING;

SELECT setval(pg_get_serial_sequence('roles', 'id'), COALESCE((SELECT MAX(id) FROM roles), 1));

-- ============================================================================
-- 2. CARRERAS OFICIALES CONFIRMADAS (ITSM - Monclova)
-- Fuente: SEGUIMIENTO VINCULACIÓN1.xlsx (Hoja SEMESTRES - CARRERAS)
-- Ampliable desde /catalogs -> Carreras si existen programas adicionales.
-- ============================================================================
INSERT INTO careers (code, name, total_credits, is_active)
VALUES
    ('INF', 'Ingeniería Informática', 260, true),
    ('IND', 'Ingeniería Industrial', 260, true),
    ('MEC', 'Ingeniería Mecánica', 260, true),
    ('MCT', 'Ingeniería Mecatrónica', 260, true),
    ('ELE', 'Ingeniería Electrónica', 260, true),
    ('GE',  'Ingeniería en Gestión Empresarial', 260, true),
    ('ER',  'Ingeniería en Energías Sustentables', 260, true)
ON CONFLICT (code) WHERE deleted_at IS NULL DO NOTHING;

SELECT setval(pg_get_serial_sequence('careers', 'id'), COALESCE((SELECT MAX(id) FROM careers), 1));

-- ============================================================================
-- 3. PROGRAMAS OFICIALES DE SERVICIO SOCIAL (9 Categorías Normativas TecNM)
-- Fuente: Normativa TecNM / SEGUIMIENTO VINCULACIÓN1.xlsx
-- ============================================================================
INSERT INTO social_service_programs (code, name, category, is_internal, description, is_active)
VALUES
    ('SS-DES-COM', 'Desarrollo Comunitario', 'community_development', false,
     'Programas dirigidos al apoyo, diagnóstico y mejora en comunidades y zonas vulnerables.', true),
    ('SS-EDU-ADU', 'Educación para Adultos', 'adult_education', false,
     'Alfabetización y asesoría en educación básica y media superior para personas adultas (ej. INEA).', true),
    ('SS-PRO-CON', 'Programas de Contingencia', 'contingency_programs', false,
     'Acciones de prevención, auxilio y mitigación ante desastres naturales o emergencias sanitarias.', true),
    ('SS-MED-AMB', 'Cuidado al Medio Ambiente y Desarrollo Sustentable', 'environmental_care', true,
     'Proyectos ecológicos, reciclaje, reforestación y uso eficiente de la energía.', true),
    ('SS-APO-SAL', 'Apoyo a la Salud', 'health_support', false,
     'Brigadas asistenciales de salud, campañas de vacunación y difusión preventiva.', true),
    ('SS-DEP-CIV', 'Actividades Deportivas, Cívicas y Culturales', 'civic_sports_cultural', true,
     'Fomento del deporte, instrucción cívica y difusión artística institucional y regional.', true),
    ('SS-GOB-ESP', 'Operación de Programas Especiales Gubernamentales', 'special_government_programs', false,
     'Colaboración con dependencias de los tres órdenes de gobierno en censos o trámites públicos.', true),
    ('SS-PRO-FES', 'Servicio Social Profesionalizante', 'professionalizing_service', false,
     'Aplicación directa del perfil de egreso en el desarrollo tecnológico de organizaciones sociales.', true),
    ('SS-INS-TEC', 'Programas Institucionales TecNM', 'institutional_programs', true,
     'Apoyo a áreas académicas, laboratorios, centros de cómputo y tutorías internas del Instituto.', true)
ON CONFLICT (code) WHERE deleted_at IS NULL DO NOTHING;

SELECT setval(pg_get_serial_sequence('social_service_programs', 'id'), COALESCE((SELECT MAX(id) FROM social_service_programs), 1));

-- ============================================================================
-- 4. CATÁLOGO ESTÁNDAR DE TIPOS DE ACTIVIDAD (SS y PP)
-- Fuente: Migración oficial 20261127_reports_school_year_and_activity_types.sql
-- ============================================================================
INSERT INTO activity_types (code, name, applies_to, description, is_active)
VALUES
    ('ACT-TI',  'Desarrollo de Software, Redes y Soporte TI', 'both',
     'Desarrollo de aplicaciones, soporte técnico, infraestructura de redes y bases de datos.', true),
    ('ACT-ADM', 'Gestión Administrativa, Contable y Documental', 'both',
     'Control documental, gestión financiera, logística administrativa y recursos humanos.', true),
    ('ACT-MTO', 'Mantenimiento Industrial, Eléctrico y Mecánico', 'both',
     'Mantenimiento preventivo y correctivo de equipos, maquinaria e instalaciones.', true),
    ('ACT-CAL', 'Calidad, Seguridad Industrial y Mejora de Procesos', 'both',
     'Aseguramiento de calidad ISO, seguridad e higiene, auditorías y mejora continua.', true),
    ('ACT-PRO', 'Producción, Manufactura y Operación en Planta', 'internship',
     'Supervisión de líneas de producción, manufactura esbelta y control operativo.', true),
    ('ACT-ING', 'Diseño, Automatización, Electrónica e Instrumentación', 'both',
     'Diseño mecánico/electrónico, PLC, control, instrumentación y CAD/CAM.', true),
    ('ACT-ENE', 'Sustentabilidad, Medio Ambiente y Eficiencia Energética', 'both',
     'Diagnósticos energéticos, energías renovables y programas ambientales.', true),
    ('ACT-DOC', 'Apoyo Académico, Laboratorios y Tutorías', 'social_service',
     'Asesorías académicas, apoyo en laboratorios escolares y programas educativos.', true),
    ('ACT-COM', 'Atención Ciudadana, Salud y Desarrollo Comunitario', 'social_service',
     'Brigadas comunitarias, atención ciudadana, alfabetización y apoyo social.', true),
    ('ACT-INV', 'Investigación Aplicada, Innovación y Proyectos Especiales', 'both',
     'Participación en proyectos de investigación, prototipos e innovación tecnológica.', true)
ON CONFLICT (code) WHERE deleted_at IS NULL DO NOTHING;

SELECT setval(pg_get_serial_sequence('activity_types', 'id'), COALESCE((SELECT MAX(id) FROM activity_types), 1));

COMMIT;
