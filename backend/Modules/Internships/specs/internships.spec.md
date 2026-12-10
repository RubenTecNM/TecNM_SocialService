> Autorización vigente: [Acceso por proceso](../../../../docs/specs/process-access.spec.md). Sus reglas prevalecen sobre permisos anteriores incompatibles.

> Aplicar primero [Flujo documental v2](../../../../docs/specs/document-workflow-v2.spec.md). Este archivo conserva contexto previo compatible.

# Internships backend

Contrato compartido: [spec raíz de prácticas profesionales](../../../../docs/specs/internships.spec.md).

## Responsabilidades
- `InternshipsController`: Solicitud de Carta de Presentación automatizando el Forms oficial (confirmación de datos personales/escolares + subida de Vigencia IMSS, sin exigir empresa inicial), emisión de Carta de Presentación PDF oficial (`pp-presentation-letter`) con folio (`PP_CP{SEQ:4}/{DD}/{MM}/{YYYY}`) y registro posterior del Oficio de Aceptación (`CA`).
- `InternshipEvaluationsController`: Formulario Anexo XVII (7 criterios 0–4, actividad `PRODUCTIVIDAD LABORAL`) para que el alumno llene e imprima su formato listo para firma y sello de la empresa.
- `InternshipReleaseController`: Avance documental (20% por hito: `CP`, `CA`, `EV`, `CT`, `CC`) y acreditación con asignación atómica de folio (`PPC...`).
