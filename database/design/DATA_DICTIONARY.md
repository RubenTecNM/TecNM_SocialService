# Diccionario de Datos — TecNM SSPP

> **Fuente canónica del esquema:** [database/design/schema.sql](./schema.sql)  
> **Motor:** PostgreSQL 19 (35 tablas activas y 3 vistas SQL, normalización 3FN)  
> **Documentación académica relacionada:** [docs/academic/IFF-1026_Topicos_Base_de_Datos.md](../../docs/academic/IFF-1026_Topicos_Base_de_Datos.md)

---

## 0. Bloque Estándar de Auditoría y Borrado Lógico (6 columnas)

Las **27 tablas de negocio y catálogos** marcadas con *(+ 6 columnas estándar de auditoría)* incorporan las siguientes columnas gestionadas automáticamente por `AuditInterceptor`:

| Columna | Tipo PostgreSQL | Nulabilidad / Default | Descripción |
| :--- | :--- | :--- | :--- |
| `created_by` | `bigint` | `NULL` | ID del usuario que creó el registro (`REFERENCES users(id)` explícita en `social_service_follow_up_reviews`). |
| `updated_by` | `bigint` | `NULL` | ID del último usuario que modificó el registro. |
| `deleted_by` | `bigint` | `NULL` | ID del usuario que ejecutó el borrado lógico (*soft delete*). |
| `created_at` | `timestamptz` | `NOT NULL DEFAULT CURRENT_TIMESTAMP` | Fecha y hora UTC de creación. |
| `updated_at` | `timestamptz` | `NOT NULL DEFAULT CURRENT_TIMESTAMP` | Fecha y hora UTC de última actualización. |
| `deleted_at` | `timestamptz` | `NULL` | Fecha y hora UTC de borrado lógico (`NULL` = registro activo; indexada en todas las tablas). |

---

## 1. Capa 1 — Núcleo Compartido (13 tablas)

### 1. `roles` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador único del rol. |
| `name` | `varchar(50)` | `NOT NULL` | `UK` parcial (`uq_roles__name`) | Nombre técnico del rol RBAC (`default`, `student`, `social_service_officer`, `internship_coordinator`, `department_head`, `admin`). |
| `description` | `text` | `NULL` | — | Descripción funcional del perfil de acceso. |

### 2. `users` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador interno del usuario en SSPP. |
| `external_id` | `uuid` | `NULL` | `UK` parcial (`uq_users__external_id`) | Identificador federado de `TecNM_LoginControl` (sin FK física entre BDs). |
| `username` | `varchar(254)` | `NOT NULL` | `UK`, `UK CI` (`lower(username)`) | Nombre de usuario institucional. |
| `email` | `varchar(254)` | `NOT NULL` | `UK`, `UK CI` (`lower(email)`) | Correo institucional principal (llave lógica). |
| `google_email` | `varchar(254)` | `NULL` | `UK CI` parcial | Correo federado de Google Workspace. |
| `microsoft_email` | `varchar(254)` | `NULL` | `UK CI` parcial | Correo federado de Microsoft 365. |
| `password_hash` | `varchar(512)` | `NULL` | Redactado en `audit_logs` | Hash de contraseña (solo entorno local/desarrollo; `NULL` en SSO). |
| `session_version` | `integer` | `NOT NULL DEFAULT 0` | — | Contador para invalidación inmediata de sesiones/JWT. |
| `first_name` | `varchar(100)` | `NOT NULL` | — | Nombre(s) del usuario. |
| `first_surname` | `varchar(70)` | `NOT NULL` | — | Primer apellido. |
| `second_surname` | `varchar(70)` | `NULL` | — | Segundo apellido. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Indica si la cuenta puede autenticarse. |

### 3. `user_roles` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de la asignación. |
| `user_id` | `bigint` | `NOT NULL` | `FK → users(id)` (`ON DELETE CASCADE`), `UK (user_id, role_id)` | Usuario asignado. |
| `role_id` | `bigint` | `NOT NULL` | `FK → roles(id)` (`ON DELETE RESTRICT`) | Rol asignado al usuario. |

### 4. `careers` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de la carrera. |
| `code` | `varchar(16)` | `NOT NULL` | `UK` parcial (`uq_careers__code`) | Clave corta oficial (ej. `INF`, `IND`, `MEC`). |
| `name` | `varchar(150)` | `NOT NULL` | — | Nombre oficial del programa educativo. |
| `total_credits` | `integer` | `NOT NULL DEFAULT 260` | `CHECK (> 0)` | Créditos totales del plan de estudios. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Vigencia en catálogo. |

### 5. `academic_periods` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del periodo lectivo. |
| `code` | `varchar(32)` | `NOT NULL` | `UK` parcial (`uq_academic_periods__code`) | Clave única del periodo (ej. `AD25`, `FJ26`). |
| `name` | `varchar(100)` | `NOT NULL` | — | Nombre descriptivo del semestre. |
| `school_year` | `varchar(16)` | `NOT NULL` | `CHECK (~ '^[0-9]{4}-[0-9]{4}$')` | Ciclo escolar para reportes 911 (ej. `2025-2026`). |
| `start_date` | `date` | `NOT NULL` | `CHECK (start_date <= end_date)` | Fecha de inicio del periodo. |
| `end_date` | `date` | `NOT NULL` | — | Fecha de término del periodo. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Indica periodo activo vigente. |

### 6. `student_import_batches` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del lote de importación. |
| `period_id` | `bigint` | `NOT NULL` | `FK → academic_periods(id)` | Periodo al que corresponde el padrón importado. |
| `file_name` | `varchar(255)` | `NOT NULL` | — | Nombre original del archivo Excel. |
| `file_url` | `text` | `NOT NULL` | — | Ruta de almacenamiento del archivo origen. |
| `created_accounts` | `integer` | `NOT NULL DEFAULT 0` | — | Cuentas de usuario creadas en el lote. |
| `existing_accounts` | `integer` | `NOT NULL DEFAULT 0` | — | Cuentas existentes reutilizadas. |
| `total_records` | `integer` | `NOT NULL DEFAULT 0` | `CHECK (>= 0)` | Total de filas leídas. |
| `imported_records` | `integer` | `NOT NULL DEFAULT 0` | `CHECK (>= 0)` | Registros importados exitosamente. |
| `failed_records` | `integer` | `NOT NULL DEFAULT 0` | `CHECK (>= 0)` | Registros con error de validación. |
| `status` | `varchar(32)` | `NOT NULL DEFAULT 'pending'` | `CHECK (pending, processing, completed, failed)` | Estado del procesamiento del lote. |
| `notes` | `text` | `NULL` | — | Observaciones o resumen de incidencias. |

### 7. `students` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador interno del estudiante. |
| `user_id` | `bigint` | `NULL` | `FK → users(id)` (`ON DELETE SET NULL`), `UK` parcial | Cuenta de usuario vinculada (1:1). |
| `career_id` | `bigint` | `NOT NULL` | `FK → careers(id)` | Carrera del estudiante. |
| `import_batch_id` | `bigint` | `NULL` | `FK → student_import_batches(id)` (`ON DELETE SET NULL`) | Lote de importación de origen. |
| `control_number` | `varchar(32)` | `NOT NULL` | `UK`, `UK CI`, `CHECK (= upper(btrim(...)))` | Número de control institucional (llave foránea lógica primaria). |
| `curp` | `varchar(18)` | `NULL` | `UK CI` parcial | CURP del estudiante (llave foránea lógica secundaria). |
| `first_surname` | `varchar(70)` | `NOT NULL` | — | Primer apellido. |
| `second_surname` | `varchar(70)` | `NULL` | — | Segundo apellido. |
| `first_name` | `varchar(100)` | `NOT NULL` | — | Nombre(s). |
| `gender` | `char(1)` | `NULL` | `CHECK ('M', 'F')` | Género para estadísticas SEP/TecNM 911. |
| `shift` | `varchar(16)` | `NOT NULL DEFAULT 'morning'` | `CHECK (morning, afternoon, night)` | Turno escolar. |
| `has_disability` | `boolean` | `NOT NULL DEFAULT false` | — | Indicador de discapacidad (inclusión / 911). |
| `disability_description` | `varchar(150)` | `NULL` | — | Detalle opcional de discapacidad. |
| `institutional_email` | `varchar(255)` | `NULL` | — | Correo institucional `@monclova.tecnm.mx`. |
| `personal_email` | `varchar(255)` | `NULL` | — | Correo alterno de contacto. |
| `phone_number` | `varchar(20)` | `NULL` | — | Teléfono de contacto. |
| `current_semester` | `integer` | `NOT NULL DEFAULT 1` | `CHECK (1..15)` | Semestre actual cursado. |
| `completed_credits` | `integer` | `NOT NULL DEFAULT 0` | `CHECK (>= 0)` | Créditos acumulados. |
| `curriculum_progress_percentage` | `numeric(5,2)` | `NOT NULL DEFAULT 0.00` | `CHECK (0.00..100.00)` | Porcentaje de avance reticular ($\ge 70\%$ para SS). |
| `is_enrolled` | `boolean` | `NOT NULL DEFAULT true` | — | Estatus de inscripción vigente. |
| `is_social_service_eligible` | `boolean` | `NOT NULL DEFAULT false` | — | Marca si cumple requisitos de elegibilidad para SS. |
| `registration_source` | `varchar(32)` | `NOT NULL DEFAULT 'staff_manual'` | `CHECK (excel_import, staff_manual, login_control, self_registered)` | Origen del alta del expediente. |
| `has_valid_imss` | `boolean` | `NOT NULL DEFAULT false` | — | Vigencia validada de seguro facultativo IMSS. |
| `imss_validity_file_url` | `text` | `NULL` | — | Ruta de constancia IMSS vigente. |
| `imss_validated_at` | `timestamptz` | `NULL` | — | Fecha/hora de validación IMSS. |
| `imss_validated_by` | `bigint` | `NULL` | `FK → users(id)` (`ON DELETE SET NULL`) | Usuario que validó la vigencia IMSS. |
| `social_service_eligible_period_id` | `bigint` | `NULL` | `FK → academic_periods(id)` | Periodo en que adquirió elegibilidad para SS. |
| `social_service_eligible_period_updated_at` | `timestamptz` | `NULL` | — | Fecha de actualización del periodo de elegibilidad. |
| `social_service_eligible_period_updated_by` | `bigint` | `NULL` | `FK → users(id)` | Usuario que actualizó el periodo de elegibilidad. |

### 8. `companies` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de la empresa o dependencia. |
| `rfc` | `varchar(13)` | `NULL` | Índice CI (`idx_companies__rfc_ci`) | RFC (llave foránea lógica). |
| `name` | `varchar(200)` | `NOT NULL` | — | Razón social o nombre oficial de la dependencia. |
| `commercial_name` | `varchar(200)` | `NULL` | — | Nombre comercial. |
| `company_type` | `varchar(16)` | `NOT NULL` | `CHECK (public, micro, small, medium, large, social)` + coherencia con `sector`/`company_size` | Clasificación consolidada para vinculación y 911.10. |
| `sector` | `varchar(50)` | `NOT NULL DEFAULT 'private'` | `CHECK (public, private, social, educational)` | Sector económico/institucional. |
| `company_size` | `varchar(32)` | `NOT NULL DEFAULT 'not_applicable'` | `CHECK (micro, small, medium, large, not_applicable)` | Tamaño de empresa. |
| `is_tecnm_internal` | `boolean` | `NOT NULL DEFAULT false` | — | Indica si es departamento interno del TecNM. |
| `address` | `text` | `NULL` | — | Domicilio físico. |
| `city` | `varchar(100)` | `NOT NULL DEFAULT 'Monclova'` | — | Ciudad. |
| `state` | `varchar(100)` | `NOT NULL DEFAULT 'Coahuila'` | — | Estado. |
| `postal_code` | `varchar(10)` | `NULL` | — | Código postal. |
| `phone_number` | `varchar(30)` | `NULL` | — | Teléfono institucional. |
| `email` | `varchar(255)` | `NULL` | — | Correo de contacto. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Vigencia en catálogo. |

### 9. `company_supervisors` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del responsable externo. |
| `company_id` | `bigint` | `NOT NULL` | `FK → companies(id)` | Empresa o dependencia a la que pertenece. |
| `full_name` | `varchar(180)` | `NOT NULL` | — | Nombre completo del tutor o titular. |
| `position` | `varchar(150)` | `NOT NULL` | — | Cargo o puesto. |
| `department` | `varchar(150)` | `NULL` | — | Área o departamento. |
| `email` | `varchar(255)` | `NULL` | — | Correo de contacto. |
| `phone_number` | `varchar(30)` | `NULL` | — | Teléfono. |
| `is_signatory` | `boolean` | `NOT NULL DEFAULT true` | — | Facultado para firmar cartas y evaluaciones. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Vigencia del contacto. |

### 10. `agreements` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del convenio. |
| `company_id` | `bigint` | `NOT NULL` | `FK → companies(id)` | Empresa firmante. |
| `agreement_number` | `varchar(64)` | `NOT NULL` | `UK` parcial (`uq_agreements__agreement_number`) | Folio oficial del convenio (llave lógica). |
| `agreement_type` | `varchar(32)` | `NOT NULL DEFAULT 'general_framework'` | `CHECK (general_framework, social_service, internship, dual_education, collaboration)` | Tipo de convenio. |
| `description` | `text` | `NULL` | — | Alcance del convenio. |
| `signed_date` | `date` | `NOT NULL` | `CHECK (expiration_date >= signed_date)` | Fecha de firma. |
| `expiration_date` | `date` | `NOT NULL` | — | Fecha de vencimiento. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Vigencia operativa. |
| `document_url` | `text` | `NULL` | — | Ruta al PDF digitalizado del convenio. |

### 11. `institutional_authorities` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de la autoridad. |
| `role_key` | `varchar(64)` | `NOT NULL` | `UK` parcial activa (`uq_institutional_authorities_active_role`) | Clave funcional del cargo firmante. |
| `title` | `varchar(32)` | `NULL` | — | Grado o título profesional (ej. `M.C.`, `ING.`). |
| `full_name` | `varchar(180)` | `NOT NULL` | — | Nombre completo del directivo. |
| `position` | `varchar(180)` | `NOT NULL` | — | Denominación oficial del puesto. |
| `email` | `varchar(255)` | `NULL` | Índice CI (`idx_institutional_authorities__email_ci`) | Correo institucional (llave lógica). |
| `phone_number` | `varchar(30)` | `NULL` | — | Teléfono de oficina. |
| `signature_initials` | `varchar(16)` | `NULL` | — | Siglas de firma para oficios. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Indica titular vigente del cargo. |

### 12. `document_series` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de la serie de folios. |
| `document_type` | `varchar(64)` | `NOT NULL` | `CHECK` (5 tipos de oficio), `UK (document_type, current_year)` | Tipo de documento oficial foliado. |
| `prefix` | `varchar(20)` | `NOT NULL` | — | Prefijo del oficio (ej. `DGTV-SS-`). |
| `current_year` | `integer` | `NOT NULL` | `CHECK (>= 2020)` | Año fiscal de la secuencia. |
| `current_sequence` | `integer` | `NOT NULL DEFAULT 0` | `CHECK (>= 0)` | Consecutivo actual emitido. |
| `format_pattern` | `varchar(100)` | `NOT NULL DEFAULT '{PREFIX}{SEQ:4}/{DD}/{MM}/{YYYY}'` | — | Plantilla de formateo del folio. |
| `description` | `varchar(255)` | `NULL` | — | Descripción administrativa. |

### 13. `expedient_documents` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del documento del expediente. |
| `student_id` | `bigint` | `NOT NULL` | `FK → students(id)` | Estudiante titular del expediente. |
| `tramite_type` | `varchar(32)` | `NOT NULL` | `CHECK (social_service, internship, general)` | Tipo de trámite asociado. |
| `tramite_id` | `bigint` | `NULL` | `UK` parcial vigente (`uq_expedient_documents__current` con `NULLS NOT DISTINCT`) | ID del trámite (`social_services.id` o `internships.id`). |
| `document_code` | `varchar(64)` | `NOT NULL` | — | Código normativo del documento (ej. `imss_validity`, `acceptance_letter`). |
| `document_date` | `date` | `NULL` | — | Fecha declarada del documento. |
| `origin` | `varchar(16)` | `NOT NULL DEFAULT 'uploaded'` | — | Origen (`uploaded` o generado por sistema). |
| `content_sha256` | `varchar(64)` | `NULL` | — | Hash SHA-256 de integridad del archivo. |
| `template_version` | `varchar(100)` | `NULL` | — | Versión de plantilla con la que se emitió. |
| `original_file_name` | `varchar(255)` | `NOT NULL` | — | Nombre original del archivo. |
| `storage_path` | `text` | `NOT NULL` | — | Ruta relativa en `tecnm_storage_data`. |
| `file_mime_type` | `varchar(100)` | `NOT NULL DEFAULT 'application/pdf'` | — | Tipo MIME validado. |
| `file_size_bytes` | `bigint` | `NOT NULL` | `CHECK (> 0)` | Tamaño en bytes. |
| `status` | `varchar(32)` | `NOT NULL DEFAULT 'pending'` | `CHECK (pending, approved, rejected, superseded)` | Estado de revisión documental. |
| `rejection_reason` | `text` | `NULL` | — | Motivo de rechazo si aplica. |
| `reviewed_by` | `bigint` | `NULL` | `FK → users(id)` (`ON DELETE SET NULL`) | Revisor de Vinculación. |
| `reviewed_at` | `timestamptz` | `NULL` | — | Fecha/hora de revisión. |

---

## 2. Capa 2 — Dominio de Servicio Social (9 tablas)

### 14. `activity_types` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del tipo de actividad. |
| `code` | `varchar(32)` | `NOT NULL` | `UK` parcial (`uq_activity_types__code`) | Código estándar (ej. `ACT-TI`, `ACT-CAL`). |
| `name` | `varchar(150)` | `NOT NULL` | — | Nombre de la actividad. |
| `applies_to` | `varchar(20)` | `NOT NULL DEFAULT 'both'` | `CHECK (social_service, internship, both)` | Ámbito de aplicación. |
| `description` | `text` | `NULL` | — | Descripción detallada. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Vigencia en catálogo. |

### 15. `social_service_programs` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del programa. |
| `code` | `varchar(32)` | `NOT NULL` | `UK` parcial (`uq_ss_programs__code`) | Clave oficial del programa. |
| `name` | `varchar(200)` | `NOT NULL` | — | Nombre del programa de Servicio Social. |
| `category` | `varchar(64)` | `NOT NULL` | `CHECK` (9 categorías normativas TecNM) | Categoría oficial TecNM. |
| `is_internal` | `boolean` | `NOT NULL DEFAULT true` | — | Indica si el programa es interno del Instituto. |
| `description` | `text` | `NULL` | — | Objetivo del programa. |
| `is_active` | `boolean` | `NOT NULL DEFAULT true` | — | Vigencia en catálogo. |

### 16. `social_services` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del trámite de Servicio Social. |
| `document_workflow_version` | `integer` | `NOT NULL DEFAULT 1` | — | Versión del flujo documental aplicado. |
| `admission_imss_document_id` | `bigint` | `NULL` | `FK → expedient_documents(id)` | Constancia IMSS congelada al admitir el trámite. |
| `student_id` | `bigint` | `NOT NULL` | `FK → students(id)`, `UK` parcial abierto (`uq_social_services__student_open`) | Estudiante prestador. |
| `period_id` | `bigint` | `NOT NULL` | `FK → academic_periods(id)` | Periodo académico de inicio. |
| `program_id` | `bigint` | `NOT NULL` | `FK → social_service_programs(id)` | Programa asignado. |
| `activity_type_id` | `bigint` | `NULL` | `FK → activity_types(id)` | Tipo de actividad principal. |
| `agreement_id` | `bigint` | `NULL` | `FK → agreements(id)` (`ON DELETE SET NULL`) | Convenio vigente que respalda la asignación. |
| `company_id` | `bigint` | `NOT NULL` | `FK → companies(id)` | Dependencia receptora. |
| `supervisor_id` | `bigint` | `NOT NULL` | `FK → company_supervisors(id)` | Responsable directo del programa. |
| `semester_enrolled` | `integer` | `NOT NULL` | `CHECK (1..15)` | Semestre al iniciar el trámite. |
| `modality` | `varchar(20)` | `NOT NULL DEFAULT 'external'` | `CHECK (internal, external)` | Modalidad interna o externa. |
| `start_date` / `end_date` | `date` | `NOT NULL` | `CHECK (end_date >= start_date)` | Fechas programadas de prestación. |
| `required_hours` | `integer` | `NOT NULL DEFAULT 480` | `CHECK (>= 480)` | Horas reglamentarias requeridas. |
| `accumulated_hours` | `integer` | `NOT NULL DEFAULT 0` | `CHECK (>= 0)` | Horas acumuladas aprobadas. |
| `status` | `varchar(32)` | `NOT NULL DEFAULT 'requested'` | `CHECK` (8 estados de ciclo de vida) | Estado actual del trámite. |
| `presentation_letter_folio` / `presentation_letter_date` | `varchar(64)` / `date` | `NULL` | — | Folio y fecha de carta de presentación. |
| `acceptance_letter_date` / `termination_letter_date` | `date` | `NULL` | — | Fechas de cartas de aceptación y terminación. |
| `original_termination_letter_received` | `boolean` | `NOT NULL DEFAULT false` | — | Control físico de entrega de carta de terminación original. |
| `release_certificate_folio` / `released_at` | `varchar(64)` / `timestamptz` | `NULL` | — | Folio y timestamp de constancia de liberación. |
| `final_grade_level` / `final_score` | `varchar(32)` / `numeric(5,2)` | `NULL` | `CHECK` (escala TecNM / `0..100`) | Nivel de desempeño y calificación final. |
| `school_services_act_sent` / `_sent_at` / `_folio` | `boolean` / `timestamptz` / `varchar(64)` | `DEFAULT false` / `NULL` | — | Control de acta enviada a Servicios Escolares. |
| `beneficiaries_count` / `has_inclusion_activities` / `target_community` | `integer` / `boolean` / `varchar(200)` | `DEFAULT 0` / `false` / `NULL` | `CHECK (beneficiaries_count >= 0)` | Métricas de impacto social y comunidad atendida. |
| `observations` / `cancellation_reason` | `text` | `NULL` | — | Notas operativas o motivo de cancelación. |

### 17. `social_service_applications` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del Anexo XVIII. |
| `social_service_id` | `bigint` | `NOT NULL` | `FK → social_services(id)`, `UK` parcial (1:1) | Trámite de Servicio Social asociado. |
| `student_address` / `student_phone` | `text` / `varchar(20)` | `NOT NULL` | — | Domicilio y teléfono declarados en solicitud. |
| `period_type` | `varchar(20)` | `NOT NULL` | `CHECK (august_january, february_july)` | Bloque semestral del periodo. |
| `current_semester` | `integer` | `NOT NULL` | `CHECK (1..15)` | Semestre declarado en la solicitud. |
| `dependency_name` / `dependency_head_name` / `dependency_head_position` | `varchar(200/180/150)` | `NOT NULL` | — | Datos de la dependencia y titular capturados en el formato. |
| `activities_outline` | `text` | `NOT NULL` | — | Plan de actividades propuesto. |
| `is_accepted_by_office` | `boolean` | `NULL` | — | Dictamen de la oficina de Servicio Social. |
| `rejection_reason` / `office_observations` | `text` | `NULL` | — | Motivo de rechazo u observaciones. |
| `reviewed_by` / `reviewed_at` | `bigint` / `timestamptz` | `NULL` | — | Usuario y fecha del dictamen. |

### 18. `social_service_commitments` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del Anexo XX. |
| `social_service_id` | `bigint` | `NOT NULL` | `FK → social_services(id)`, `UK` parcial (1:1) | Trámite de Servicio Social asociado. |
| `student_control_number` | `varchar(32)` | `NOT NULL` | — | Número de control plasmado en la carta compromiso. |
| `student_address` / `student_phone` / `dependency_address` | `text` / `varchar(20)` / `text` | `NOT NULL` | — | Domicilios y teléfono de contacto. |
| `commitment_date` | `date` | `NOT NULL` | — | Fecha de suscripción. |
| `city` | `varchar(100)` | `NOT NULL DEFAULT 'Monclova'` | — | Ciudad de emisión. |
| `is_signed_by_student` / `signed_at` | `boolean` / `timestamptz` | `NOT NULL DEFAULT false` / `NULL` | — | Confirmación y timestamp de firma del estudiante. |

### 19. `social_service_bi_monthly_reports` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del reporte bimestral (Anexo XXII). |
| `social_service_id` | `bigint` | `NOT NULL` | `FK → social_services(id)`, `UK (social_service_id, report_number)` | Trámite asociado. |
| `report_number` | `integer` | `NOT NULL` | `CHECK (1, 2, 3)` | Número de entrega bimestral. |
| `period_start_date` / `period_end_date` | `date` | `NOT NULL` | `CHECK (period_end_date >= period_start_date)` | Rango de fechas reportado. |
| `activities_summary` | `text` | `NOT NULL` | — | Resumen de actividades ejecutadas. |
| `reported_hours` / `accumulated_hours` | `integer` | `NOT NULL` | `CHECK (> 0)` / `CHECK (>= reported_hours)` | Horas del bimestre y acumuladas. |
| `evaluator_supervisor_id` | `bigint` | `NULL` | `FK → company_supervisors(id)` (`ON DELETE SET NULL`) | Supervisor evaluador. |
| `status` | `varchar(32)` | `NOT NULL DEFAULT 'submitted'` | `CHECK (submitted, approved, rejected)` | Estado del reporte. |
| `office_observations` / `approved_by` / `approved_at` | `text` / `bigint` / `timestamptz` | `NULL` | — | Revisión y aprobación por oficina. |

### 20. `social_service_evaluations` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de evaluación (Anexos XXIII y XXIV). |
| `social_service_id` | `bigint` | `NOT NULL` | `FK → social_services(id)`, `UK (social_service_id, evaluator_type, bimonthly_period)` | Trámite evaluado. |
| `evaluator_type` | `varchar(20)` | `NOT NULL` | `CHECK (external_supervisor, student_self)` | Rol que evalúa (supervisor o autoevaluación). |
| `bimonthly_period` | `varchar(20)` | `NOT NULL DEFAULT 'final'` | `CHECK ('1', '2', '3', 'final')` | Bimestre o cierre evaluado. |
| `criterion_1` .. `criterion_7` | `varchar(16)` | `NOT NULL` | `CHECK` (escala cualitativa TecNM de 5 niveles) | Calificación en los 7 criterios normativos. |
| `evaluator_supervisor_id` | `bigint` | `NULL` | `FK → company_supervisors(id)` (`ON DELETE SET NULL`) | Supervisor que suscribe el Anexo XXIII. |
| `observations` | `text` | `NULL` | — | Comentarios cualitativos. |

### 21. `social_service_activity_assessments` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del Anexo XXV. |
| `social_service_id` | `bigint` | `NOT NULL` | `FK → social_services(id)`, `UK` parcial (1:1) | Trámite asociado. |
| `question_1` .. `question_8` | `varchar(16)` | `NOT NULL` | `CHECK` (escala cualitativa TecNM de 5 niveles) | Respuestas a los 8 reactivos de evaluación de actividades. |
| `observations` | `text` | `NULL` | — | Retroalimentación del prestador. |

### 22. `social_service_follow_up_reviews` *(+ 6 columnas estándar de auditoría con FK explícita a `users`)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de la revisión de seguimiento. |
| `social_service_id` | `bigint` | `NOT NULL` | `FK → social_services(id)`, `UK (social_service_id, period_id)` | Trámite revisado. |
| `period_id` | `bigint` | `NOT NULL` | `FK → academic_periods(id)` | Periodo de corte del seguimiento. |
| `assessment` | `varchar(20)` | `NOT NULL` | `CHECK (consistent, low_progress)` | Dictamen de constancia de avance. |
| `notes` | `varchar(1000)` | `NULL` | — | Observaciones del encargado. |

---

## 3. Capa 3 — Dominio de Prácticas Profesionales (2 tablas)

### 23. `internships` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del trámite de Prácticas Profesionales. |
| `document_workflow_version` | `integer` | `NOT NULL DEFAULT 1` | — | Versión del flujo documental aplicado. |
| `admission_imss_document_id` | `bigint` | `NULL` | `FK → expedient_documents(id)` | Constancia IMSS congelada al admitir el trámite. |
| `evaluation_format_start_date` / `evaluation_format_end_date` | `date` | `NULL` | — | Fechas del periodo de evaluación en formato oficial. |
| `student_id` | `bigint` | `NOT NULL` | `FK → students(id)`, `UK` parcial abierto (`uq_internships__student_open`) | Estudiante practicante. |
| `period_id` | `bigint` | `NOT NULL` | `FK → academic_periods(id)` | Periodo académico. |
| `company_id` / `supervisor_id` | `bigint` | `NULL` | `FK → companies(id)`, `FK → company_supervisors(id)` | Empresa receptora y tutor asignado. |
| `agreement_id` / `activity_type_id` | `bigint` | `NULL` | `FK → agreements(id)` (`ON DELETE SET NULL`), `FK → activity_types(id)` | Convenio y tipo de actividad. |
| `semester_enrolled` | `integer` | `NOT NULL` | `CHECK (1..15)` | Semestre al iniciar el trámite. |
| `start_date` / `end_date` | `date` | `NULL` | `CHECK (end_date >= start_date)` | Fechas programadas de prácticas. |
| `schedule_description` | `varchar(150)` | `NULL` | — | Horario convenido en empresa. |
| `required_hours` / `completed_hours` | `integer` | `NOT NULL DEFAULT 200` / `0` | `CHECK (200..480)` / `CHECK (>= 0)` | Horas requeridas y cumplidas. |
| `status` | `varchar(32)` | `NOT NULL DEFAULT 'requested'` | `CHECK` (8 estados de ciclo de vida) | Estado actual del trámite. |
| `credits_awarded` | `integer` | `NOT NULL DEFAULT 2` | `CHECK (= 2)` | Créditos complementarios otorgados. |
| `presentation_letter_folio` / `presentation_letter_date` | `varchar(64)` / `date` | `NULL` | — | Folio y fecha de carta de presentación. |
| `acceptance_letter_date` / `termination_letter_date` | `date` | `NULL` | — | Fechas de cartas de aceptación y terminación. |
| `original_termination_letter_received` | `boolean` | `NOT NULL DEFAULT false` | — | Control físico de entrega de carta de terminación original. |
| `release_certificate_folio` / `release_date` / `released_at` | `varchar(64)` / `date` / `timestamptz` | `NULL` | — | Folio, fecha oficial y timestamp de liberación. |
| `is_expedient_complete` | `boolean` | `NOT NULL DEFAULT false` | — | Bandera de expediente completo verificado. |
| `school_services_act_sent` / `_sent_at` / `_folio` | `boolean` / `timestamptz` / `varchar(64)` | `DEFAULT false` / `NULL` | — | Control de acta enviada a Servicios Escolares. |
| `observations` / `cancellation_reason` | `text` | `NULL` | — | Notas operativas o motivo de cancelación. |

### 24. `internship_evaluations` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del Anexo XVII. |
| `internship_id` | `bigint` | `NOT NULL` | `FK → internships(id)`, `UK` parcial (1:1) | Práctica evaluada. |
| `activity_name` | `varchar(100)` | `NOT NULL DEFAULT 'PRODUCTIVIDAD LABORAL'` | — | Actividad complementaria evaluada. |
| `evaluation_start_date` / `evaluation_end_date` | `date` | `NOT NULL` | `CHECK (evaluation_end_date >= evaluation_start_date)` | Rango de fechas de evaluación. |
| `criterion_1` .. `criterion_7` | `integer` | `NOT NULL` | `CHECK (0..4)` | Puntajes numéricos en los 7 criterios. |
| `numerical_average` | `numeric(3,2)` | `NOT NULL` | `CHECK (0.00..4.00)` | Promedio final numérico. |
| `performance_level` | `varchar(32)` | `NOT NULL` | `CHECK` (escala TecNM de 5 niveles) | Nivel de desempeño equivalente. |
| `is_competency_achieved` | `boolean` | `NOT NULL` | — | Dictamen de acreditación de competencia. |
| `evaluator_supervisor_id` | `bigint` | `NULL` | `FK → company_supervisors(id)` (`ON DELETE SET NULL`) | Supervisor evaluador. |
| `evaluator_signature_date` | `date` | `NOT NULL` | — | Fecha de firma del evaluador. |
| `observations` | `text` | `NULL` | — | Observaciones de desempeño. |

---

## 4. Capa 4 — Gestión Documental y Branding de Plantillas PDF (6 tablas)

### 25. `document_templates`
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `key` | `varchar(80)` | `NOT NULL` | `PK` (natural) | Clave única de la plantilla (ej. `ss_presentation_letter`). |
| `area` | `varchar(20)` | `NOT NULL` | `CHECK (social_service, internship)` | Área a la que pertenece el formato. |
| `mode` | `varchar(12)` | `NOT NULL` | `CHECK (prefill, static)` | Modo de generación (relleno dinámico o estático). |
| `active_version_id` | `bigint` | `NULL` | `FK (key, active_version_id) → document_template_versions(template_key, id)` | Versión publicada actualmente vigente. |

### 26. `document_template_versions`
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK`, `UK (template_key, id)` | Identificador de versión. |
| `template_key` | `varchar(80)` | `NOT NULL` | `FK → document_templates(key)`, `UK` parcial borrador (`published_at IS NULL`) | Plantilla padre. |
| `source_version_id` | `bigint` | `NULL` | `FK (template_key, source_version_id) → document_template_versions` | Versión base de la que se clonó. |
| `authority_compatibility_for_id` | `bigint` | `NULL` | `FK` compuesta + `UK` parcial | Enlace de compatibilidad automática ante cambio de autoridades. |
| `pdf` | `bytea` | `NOT NULL` | `CHECK (1..5242880 bytes)`, redactado en `audit_logs` | Binario PDF base (máx. 5 MiB). |
| `sha256` | `varchar(64)` | `NOT NULL` | — | Huella criptográfica del PDF base. |
| `layout` | `jsonb` | `NOT NULL` | — | Definición de campos, fuentes y coordenadas de estampado. |
| `layout_schema_version` | `integer` | `NOT NULL DEFAULT 1` | — | Versión del esquema JSON de layout. |
| `created_at` / `created_by` | `timestamptz` / `bigint` | `NOT NULL` / `NULL` | `FK → users(id)` | Auditoría de creación. |
| `updated_at` / `updated_by` | `timestamptz` / `bigint` | `NOT NULL` / `NULL` | `FK → users(id)` | Auditoría de última edición. |
| `published_at` | `timestamptz` | `NULL` | — | Fecha de publicación (`NULL` = borrador editable). |

### 27. `document_template_assignments`
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de asignación congelada. |
| `template_key` / `version_id` | `varchar(80)` / `bigint` | `NOT NULL` | `FK (template_key, version_id) → document_template_versions` | Plantilla y versión fijadas al expediente. |
| `social_service_id` | `bigint` | `NULL` | `FK → social_services(id)`, `UK (social_service_id, template_key)` | Trámite SS asociado (excluyente con `internship_id`). |
| `internship_id` | `bigint` | `NULL` | `FK → internships(id)`, `UK (internship_id, template_key)`, `CHECK` XOR | Trámite PP asociado (excluyente con `social_service_id`). |

### 28. `document_template_activations`
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del evento de activación. |
| `template_key` | `varchar(80)` | `NOT NULL` | `FK` compuesta | Plantilla afectada. |
| `previous_version_id` / `version_id` | `bigint` | `NULL` / `NOT NULL` | `FK` compuestas → `document_template_versions` | Versión anterior y nueva versión activada. |
| `action` | `varchar(12)` | `NOT NULL` | `CHECK (import, publish, restore)` | Tipo de operación de ciclo de vida. |
| `actor_id` | `bigint` | `NULL` | `FK → users(id)` | Usuario que ejecutó la acción. |
| `reason` | `varchar(1000)` | `NOT NULL` | — | Justificación obligatoria del cambio. |
| `created_at` | `timestamptz` | `NOT NULL` | — | Fecha y hora UTC de la activación. |

### 29. `document_logos`
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del logotipo institucional. |
| `name` | `varchar(100)` | `NOT NULL` | — | Nombre descriptivo del activo gráfico. |
| `png` | `bytea` | `NOT NULL` | `CHECK (1..2097152 bytes)`, redactado en `audit_logs` | Imagen PNG (máx. 2 MiB). |
| `width` / `height` | `integer` | `NOT NULL` | `CHECK (1..4096)` | Dimensiones en píxeles. |
| `sha256` | `char(64)` | `NOT NULL` | — | Huella SHA-256 del binario PNG. |
| `created_at` / `created_by` | `timestamptz` / `bigint` | `NOT NULL` / `NULL` | `FK → users(id)` | Fecha y autor de carga. |

### 30. `document_template_logos`
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de colocación de logo. |
| `version_id` | `bigint` | `NOT NULL` | `FK → document_template_versions(id)` (`ON DELETE CASCADE`), `UK (version_id, slot)` | Versión de plantilla donde se estampa. |
| `slot` | `integer` | `NOT NULL` | — | Ranura de encabezado/pie asignada. |
| `logo_id` | `bigint` | `NOT NULL` | `FK → document_logos(id)` | Logotipo referenciado. |
| `x` / `y` / `width` / `height` | `double precision` | `NOT NULL` | — | Coordenadas y dimensiones en puntos PDF. |

---

## 5. Capa 5 — Trazabilidad, Calidad ISO 9001, Transacciones Distribuidas, Auditoría y Migraciones (5 tablas)

### 31. `tramite_status_logs` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador de la transición. |
| `tramite_type` | `varchar(32)` | `NOT NULL` | `CHECK (social_service, internship, residency)` | Tipo de trámite. |
| `tramite_id` | `bigint` | `NOT NULL` | Índice `(tramite_type, tramite_id)` | ID del trámite afectado. |
| `previous_status` / `new_status` | `varchar(32)` | `NULL` / `NOT NULL` | — | Estado previo y estado resultante. |
| `reason` | `text` | `NULL` | — | Justificación del cambio de estado. |
| `changed_by` | `bigint` | `NOT NULL` | `FK → users(id)` | Usuario que ejecutó la transición. |
| `student_control_number` | `varchar(32)` | `NULL` | Índice CI | Copia autocontenida de la llave lógica del alumno. |
| `actor_email` | `varchar(254)` | `NULL` | Índice CI | Copia autocontenida del correo institucional del actor. |

### 32. `non_conformances` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del Producto No Conforme (PNC). |
| `tramite_type` / `tramite_id` | `varchar(32)` / `bigint` | `NOT NULL` | `CHECK (social_service, internship, residency)` | Trámite donde ocurrió la no conformidad. |
| `student_id` | `bigint` | `NOT NULL` | `FK → students(id)` | Estudiante involucrado. |
| `period_id` | `bigint` | `NOT NULL` | `FK → academic_periods(id)` | Periodo académico del registro. |
| `incident_code` | `varchar(64)` | `NOT NULL` | `UK` parcial (`uq_non_conformances__incident_code`) | Folio único de incidencia ISO 9001. |
| `category` | `varchar(32)` | `NOT NULL` | `CHECK` (6 categorías PNC) | Clasificación de la no conformidad. |
| `description` | `text` | `NOT NULL` | — | Descripción detallada del hallazgo. |
| `status` | `varchar(32)` | `NOT NULL DEFAULT 'open'` | `CHECK (open, under_review, resolved, cancelled)` | Estado del tratamiento PNC. |
| `action_plan` | `text` | `NULL` | — | Plan de acción correctiva. |
| `resolved_at` / `resolved_by` | `timestamptz` / `bigint` | `NULL` | `FK → users(id)` (`ON DELETE SET NULL`) | Fecha y responsable del cierre. |

### 33. `distributed_transaction_logs` *(+ 6 columnas estándar de auditoría)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK` | Identificador del registro transaccional. |
| `correlation_id` | `varchar(64)` | `NOT NULL` | Índice parcial | Identificador de correlación distribuida (`X-Correlation-Id`). |
| `idempotency_key` | `varchar(128)` | `NOT NULL` | `UK (source_system, idempotency_key)` parcial | Clave de idempotencia del cliente integrador. |
| `source_system` | `varchar(64)` | `NOT NULL` | — | Sistema externo origen (ej. `SIE`, `ESCOLARES`). |
| `operation_type` | `varchar(64)` | `NOT NULL` | — | Operación conciliada (ej. `school_services_act_ack`). |
| `subject_identifier_type` | `varchar(32)` | `NOT NULL` | `CHECK (control_number, curp, institutional_email, company_rfc, agreement_number)` | Tipo de llave foránea lógica resuelta. |
| `subject_identifier` | `varchar(64)` | `NOT NULL` | Índice CI | Valor normalizado del identificador institucional. |
| `actor_email` | `varchar(254)` | `NULL` | Índice CI | Correo del actor externo que originó la operación. |
| `tramite_type` / `tramite_id` | `varchar(32)` / `bigint` | `NULL` | `CHECK (social_service, internship)` | Trámite local afectado. |
| `external_reference` | `varchar(128)` | `NULL` | — | Folio o identificador en la base de datos externa. |
| `status` | `varchar(32)` | `NOT NULL DEFAULT 'applied'` | `CHECK (pending, applied, compensated, failed)` | Estado de la transacción distribuida. |
| `payload_hash` | `varchar(64)` | `NOT NULL` | — | SHA-256 del payload canónico para detectar conflictos `409`. |
| `result_summary` | `text` | `NULL` | — | Resumen serializado del resultado aplicado. |

### 34. `audit_logs` *(inmutable / append-only)*
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `id` | `bigint` | `NOT NULL IDENTITY` | `PK`, protegida por `trg_audit_logs_immutable` | Identificador secuencial del evento de auditoría. |
| `occurred_at` | `timestamptz` | `NOT NULL DEFAULT CURRENT_TIMESTAMP` | Índice DESC | Fecha y hora UTC exacta en el motor PostgreSQL. |
| `table_name` | `varchar(128)` | `NOT NULL` | Índice `(table_name, record_pk, occurred_at DESC)` | Nombre físico de la tabla auditada. |
| `operation` | `varchar(16)` | `NOT NULL` | `CHECK (INSERT, UPDATE, SOFT_DELETE, DELETE)` | Operación DML detectada. |
| `record_id` / `record_pk` | `bigint` / `text` | `NULL` / `NOT NULL` | — | PK numérica (si aplica) y PK textual del registro afectado. |
| `actor_user_id` / `actor_username` / `actor_email` | `bigint` / `varchar(254)` / `varchar(254)` | `NULL` | Índice `actor_user_id` | Identidad del usuario de aplicación propagada por `AuditSessionInterceptor`. |
| `db_user` | `varchar(128)` | `NOT NULL DEFAULT session_user` | — | Rol de PostgreSQL que ejecutó la sentencia. |
| `client_addr` | `inet` | `NULL DEFAULT inet_client_addr()` | — | Dirección IP cliente vista por PostgreSQL. |
| `application_name` | `varchar(128)` | `NULL` | — | Nombre de aplicación de la conexión. |
| `transaction_id` | `bigint` | `NOT NULL DEFAULT pg_current_xact_id()::text::bigint` | — | ID de transacción interna de PostgreSQL. |
| `request_id` | `varchar(64)` | `NULL` | — | Correlación HTTP (`X-Correlation-Id` / `TraceIdentifier`). |
| `old_values` / `new_values` | `jsonb` | `NULL` | Sanitizados (`password_hash`, `pdf`, `png`) | Snapshot o diferencia exacta de valores previos y nuevos. |
| `changed_fields` | `text[]` | `NULL` | — | Lista ordenada de columnas modificadas en `UPDATE`/`SOFT_DELETE`. |

### 35. `schema_migrations`
| Columna | Tipo | Nulabilidad / Default | Restricciones | Descripción |
| :--- | :--- | :--- | :--- | :--- |
| `filename` | `varchar(255)` | `NOT NULL` | `PK` (natural) | Nombre del archivo SQL de migración aplicado. |
| `checksum_sha256` | `char(64)` | `NOT NULL` | — | Hash SHA-256 para detectar alteraciones no autorizadas. |
| `applied_at` | `timestamptz` | `NOT NULL DEFAULT CURRENT_TIMESTAMP` | — | Fecha y hora UTC de aplicación. |
| `applied_by` | `varchar(128)` | `NOT NULL DEFAULT session_user` | — | Usuario de base de datos que aplicó la migración. |

---

## 6. Vistas SQL (3 vistas)

| Vista | Columnas expuestas | Fuente y Propósito |
| :--- | :--- | :--- |
| `vw_linkage_company_metrics` | `tramite_type`, `period_id`, `company_id`, `company_name`, `company_type`, `projects`, `assigned_students`, `active_students` | Une `social_services` e `internships` activos con `companies` y `students` para métricas de vinculación por empresa y periodo. |
| `vw_linkage_company_type_metrics` | `tramite_type`, `period_id`, `company_type`, `projects`, `assigned_students`, `active_students` | Agrega `vw_linkage_company_metrics` por `company_type` para indicadores ejecutivos y reportes 911.10. |
| `vw_student_social_service_follow_up` | `student_id`, `social_service_id`, `eligible_period_id`, `eligible_period_code`, `tracking_period_id`, `tracking_period_code`, `elapsed_semesters`, `approved_documents_count`, `last_approved_at`, `status`, `progress_assessment`, `notes`, `reviewed_at` | Combina `students`, `academic_periods`, `social_services`, `expedient_documents` y `social_service_follow_up_reviews` mediante `LEFT JOIN LATERAL` para seguimiento semestral de avisos y cumplimiento de Servicio Social. |
