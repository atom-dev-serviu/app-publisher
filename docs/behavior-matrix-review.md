# Revisión de la matriz de comportamientos

Fecha: 2026-11-26. Estado: revisión de requisitos, no implementación.

Fuente: matriz de 87 escenarios discutida con Hernán y sus respuestas. 74 aprobados, 2 rechazados con correcciones, 7 pendientes con comentarios, 4 sin responder. Una aprobación expresa una expectativa operacional, no evidencia de una garantía ya implementada. Las propuestas nuevas de este documento no se consideran aprobadas. Los identificadores conservan correspondencia con la matriz original.

## 1. Alcance e intención

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| A01 | Aprobado | El tag determina el estado objetivo completo; éxito solo cuando todas las aplicaciones requeridas alcanzan dicho estado. |
| A02 | Aprobado con precisión | No selección arbitraria: se permite desplegar exactamente el subconjunto completo que requiere cambios respecto del estado instalado verificado. Si tres proyectos requieren cambios no se permite desplegar solo dos. Publish.ps1 puede usarse individualmente sin certificar una Composition. |
| A03 | Aprobado | Perfil desconocido: rechazar antes de cambios y mostrar perfiles disponibles. |
| A04 | Aprobado | Perfil, tag y ambiente obligatorios; no defaults de versión ni ambiente. |
| A05 | Aprobado | PlanOnly resuelve tag, aplicaciones, versiones y destinos sin modificar instalaciones activas. |
| A06 | Aprobado | Production requiere plan y autorización explícita; no promover automáticamente desde Staging. |

## 2. Versionado y reproducibilidad

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| V01 | Rechazado; corrección expresa | No publicar v0.2 si ya existe v0.3. Debe considerarse la última versión y comprobar su validez para la publicación. Propuesta revisada: rechazar el tag anterior, informar el vigente, no sustituirlo sin autorización; si el último es inválido, bloquear en vez de retroceder silenciosamente. Selección de tags elegibles y carrera con tags nuevos requieren revisión. |
| V02 | Aprobado | Tag inexistente: rechazar e informar tags disponibles. |
| V03 | Aprobado; realización pendiente | Permitir salto entre versiones solo si compatibilidad y migraciones lo permiten; no recorrer automáticamente tags intermedios. Mecanismo verificable pendiente: [#2](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/2). |
| V04 | Pendiente | Downgrade voluntario: riesgo de EF Core. Hernán prefiere considerar una nueva versión correctiva (p. ej. v0.3.1) antes de permitir bajar a v0.2. No habilitar downgrade automático. |
| V05 | Aprobado | Mismo tag y estado sano, íntegro y verificado: no reconstruir ni reiniciar innecesariamente. |
| V06 | Pendiente | Mismo tag con faltantes, alteraciones o inconsistencias: explicar y decidir política de reparación; no confundir configuración autorizada con alteración. |
| V07 | Aprobado | Tag previamente publicado apunta a otro commit: bloquear y mostrar SHA anterior y actual. |
| V08 | Aprobado | Tags distintos con estado publicable idéntico y verificado: actualizar registro sin redesplegar. |
| V09 | Aprobado con precisión | Staging y Production son servidores diferentes y variantes del mismo perfil; posible archivo de perfiles común. Verificar SHA y revisiones de fuentes al promover; reutilización de artefactos se favorece cuando sea viable, no es requisito de infraestructura compartida. |
| V10 | Aprobado | Registrar/fijar versiones de herramientas y dependencias cuando corresponda; mismo tag no garantiza binarios idénticos. |

## 3. Descubrimiento

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| D01 | Aprobado con precisión | La Composition identifica repositorios y commits fijados; cada commit de aplicación debe coincidir con el resuelto por su propio tag de servicio/producto. No seguir main ni latest de los submódulos. Dónde declarar el tag esperado y resolver varios tags por commit sigue abierto. |
| D02 | Aprobado | Resolver submódulos recursivamente, respetando commits fijados y fuentes autorizadas. |
| D03 | Aprobado con precisión | Rechazar ambigüedad entre AppHosts/generaciones; las estructuras legacy deberían retirarse en sus repositorios propietarios (no realizado). |
| D04 | Rechazado; corrección expresa | No AppHost = Composition inválida para el publicador. Rechazar inmediatamente; no mecanismos alternativos de descubrimiento para compensar incumplimiento estructural. |
| D05 | Aprobado | Descubrir aplicaciones nuevas sin modificar el publicador; bloquear si falta configuración operacional. |
| D06 | Aprobado | Excluir librerías, tests, AppHosts y auxiliares del despliegue independiente. |
| D07 | Aprobado | Resolver Hosting publicable desde definición de la Composition; rechazar ambigüedad e informar candidatos. |
| D08 | Aprobado | Referencia o dependencia no disponible: rechazar e identificarla. |
| D09 | Aprobado | Destinos coincidentes o contenidos entre sí: detectar antes del despliegue. |
| D10 | Aprobado | Composition sin aplicaciones desplegables identificables: rechazar. |

## 4. Servicios compartidos

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| C01 | Aprobado con precisión | Reutilizar instalación exacta, sana, íntegra y correctamente configurada. Servicios muy compartidos (p. ej. identity-service) pueden evolucionar mucho menos que sus consumidores; no sincronizar números de versión por obligación. |
| C02 | Pendiente prioritario | Actualizar un servicio compartido por múltiples Compositions debe ser caso de primera clase; conservar coherencia de versiones sin exigir republicaciones de componentes sin cambios. Bloqueo por defecto original no quedó aprobado como política definitiva. |
| C03 | Pendiente | Precisar compatibilidad con consumidores y distinción entre compatibilidad funcional y coincidencia exacta con el estado objetivo fijado por tags. |
| C04 | Aprobado | Impacto/consumidores desconocidos: bloquear hasta identificarlos. |
| C05 | Aprobado | Versiones incompatibles de un servicio: conflicto explícito, resolver coordinando versiones o instancias independientes autorizadas. |
| C06 | Aprobado | Separar ambientes e instancias; Staging no modifica Production. |
| C07 | Aprobado | Si una Composition deja de usar un servicio compartido, actualizar pertenencia sin desinstalarlo. |
| C08 | Pendiente diferido | Concurrencia sobre servicios compartidos: [#3](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/3). |

Propuesta para revisión (no aprobada): calcular el alcance de las Compositions activas afectadas por cambios de un servicio compartido, usando estados instalados y objetivos explícitos, y admitir un plan coordinado cuando todos los objetivos coincidan en la revisión compartida. Preparar todos los cambios antes de desplegar, actualizar cada instancia física una vez, verificar y registrar el conjunto. Si no hay objetivos coherentes o autorizados, bloquear. Compatibilidad funcional no equivale a satisfacer un tag que fija otra revisión. No se define todavía una interfaz de múltiples perfiles ni un mecanismo formal de compatibilidad.

## 5. Preparación y prevalidación

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| P01 | Sin respuesta | Propuesta: preparar/verificar todos los artefactos requeridos antes de modificar instalaciones. F01 sí está aprobado y exige no desplegar si falla la preparación. |
| P02 | Sin respuesta | Propuesta: fallo Restore cancela despliegue grupal e identifica fuente, aplicación, causa y acciones. |
| P03 | Sin respuesta | Propuesta: fallo Build cancela despliegue grupal con diagnóstico. |
| P04 | Sin respuesta | Propuesta: fallo Publish o artefactos incompletos cancela despliegue grupal. |
| P05 | Aprobado | Detectar SDK, runtime, permisos, configuración y requisitos faltantes antes de desplegar. |
| P06 | Aprobado | Validar espacio para artefactos, temporales y recuperación antes de modificar instalaciones. |
| P07 | Aprobado con precisión | Cada ejecución prepara fuentes desde cero en espacio autocontenido, no reutiliza checkout de trabajo previo; eliminar temporales después del éxito. No confundir limpieza de fuentes con reinstalación destructiva. |
| P08 | Aprobado | Si cambia el estado entre planificación y ejecución, invalidar o recalcular el plan. |
| P09 | Aprobado | Validación mínima acordada y trazable antes de Production; compilación no equivale a certificación funcional. |

## 6. Instalación y despliegue

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| I01 | Aprobado | Primera instalación completa, validando recursos operacionales necesarios. |
| I02 | Aprobado | Preparar la actualización completa; desplegar solo aplicaciones que requieren cambio. |
| I03 | Aprobado | Combinar instalaciones nuevas y actualizaciones en una publicación coordinada. |
| I04 | Aprobado | Instalación manual sin procedencia confiable: incorporación explícita con respaldo y reconocimiento de estado; no sobrescribir automáticamente. |
| I05 | Aprobado | Preservar configuración operacional autorizada y distinguirla de configuración distribuida con el artefacto. |
| I06 | Aprobado | No acumular archivos administrados obsoletos; conjunto de archivos debe corresponder al objetivo. |
| I07 | Aprobado | Gestionar detención/arranque IIS y archivos bloqueados, respetando mantenimiento y minimizando indisponibilidad. |
| I08 | Aprobado | Identificar afectados por Application Pool compartido antes de detenerlo; no interrumpir ajenos sin autorización. |
| I09 | Aprobado | Respetar dependencias operacionales y orden de arranque conocido. |
| I10 | Aprobado con precisión | Las migraciones SQL/EF Core se aplican normalmente durante el arranque de cada aplicación, práctica validada por Atom-Dev. Advertir explícitamente que pueden ocurrir. No incorporar migrador genérico ni reversión SQL automática. Validación habitual: Dev y QA Atom-Dev antes de Staging SERVIU; además QA SERVIU antes de Production. Estrategia de recuperación de datos permanece por resolver. |
| I11 | Aprobado | Aplicación exclusiva retirada del objetivo: informar, no eliminar físicamente sin decisión explícita. |
| I12 | Aprobado | Verificar salud y disponibilidad funcional antes de declarar éxito. |
| I13 | Pendiente diferido | Evitar combinaciones incompatibles durante transición: [#4](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/4). |

## 7. Atomicidad, fallos y recuperación

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| F01 | Aprobado | Si falla la preparación de una aplicación requerida, no desplegar ninguna. |
| F02 | Aprobado | Fallo Deploy: publicación grupal fallida; intentar restaurar todas las aplicaciones modificadas. |
| F03 | Aprobado | Fallo arranque/salud: publicación grupal fallida y recuperación coordinada. |
| F04 | Aprobado | Primera instalación fallida: retirar recursos creados por la ejecución cuando sea seguro; no afectar preexistentes. |
| F05 | Aprobado | Recuperación exitosa no convierte la publicación en exitosa; no registrar tag objetivo como instalado. |
| F06 | Aprobado | Recuperación fallida: incidente crítico, estado inconsistente, conservar evidencia y respaldos, bloquear operaciones incompatibles y orientar recuperación manual. |
| F07 | Aprobado | Interrupción antes de despliegue: conservar instalaciones, reconocer/limpiar temporales abandonados cuando sea seguro. |
| F08 | Aprobado | Interrupción durante despliegue: reconocer operación incompleta mediante evidencia persistente y reconciliar antes de nuevas publicaciones. |
| F09 | Aprobado con precisión | Cancelación antes de desplegar sin cambios; durante despliegue, transición controlada de recuperación. Se requiere mecanismo cancel-safe explícito; no confundir cancelación cooperativa con terminación forzada. |
| F10 | Aprobado; aclaración solicitada | Reintentar solo reevaluando el estado real, sin continuar ciegamente. Propuesta adicional: reintentos automáticos limitados únicamente para fallos transitorios seguros antes de modificar instalaciones; después de cambios, reconciliar primero y requerir decisión explícita. |
| F11 | Aprobado | Bloquear si no hay respaldo válido o no es posible la recuperación necesaria. |
| F12 | Aprobado con precisión | Efectos irreversibles son habituales por migraciones al arrancar. No afirmar atomicidad completa; distinguir recuperación de binarios, funcionamiento y datos. |
| F13 | Aprobado | Registrar estado objetivo activo y conservar respaldos con retención definida. |

F02/F03 deben leerse junto a I10/F12: restaurar binarios no demuestra que la base de datos vuelva al estado anterior ni que la versión antigua sea compatible con el esquema resultante. La política para autorizar arranques con migraciones y decidir recuperación funcional sigue abierta; no resolverla mediante downgrade automático de EF Core.

## 8. Seguridad

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| T01 | Aprobado | Emisión automática autorizada de credenciales temporales, separada de perfiles; GitHub App candidata. |
| T02 | Aprobado | Mínimo privilegio de lectura; no escritura innecesaria. |
| T03 | Aprobado | Credencial inválida/expirada/insuficiente: detener preparación e informar sin secretos ni sustitución por credenciales persistentes personales. |
| T04 | Aprobado | Renovación controlada si autorizada; de lo contrario cancelar sin modificar instalaciones. |
| T05 | Aprobado | Revocar cuando corresponda al terminar el acceso y limpiar referencias de credenciales. |
| T06 | Aprobado | Fallo revocación: informar incidente; si aún no comenzó despliegue, impedirlo hasta confirmar revocación o expiración. |
| T07 | Aprobado | Credenciales NuGet y GitHub independientes según permisos y vigencias. |
| T08 | Aprobado | Fuentes no autorizadas: bloquear antes de Restore/Build. |
| T09 | Aprobado | Redactar secretos en logs/diagnósticos; no persistir tokens, claves ni cadenas sensibles. |
| T10 | Pendiente | Alcance de protección de destinos en servidor propietario SERVIU. Propuesta mínima: proteger frente a errores operacionales, rutas fuera de destinos autorizados, enlaces/junctions y directorios de otras aplicaciones; no asumir que el publicador defiende frente a administradores hostiles del servidor. |

## 9. Operación, registro y diagnóstico

| ID | Estado | Comportamiento / precisión |
|---|---|---|
| O01 | Aprobado | Plan muestra perfil, ambiente, tag/SHA, versiones instaladas/objetivo, acciones y destinos. |
| O02 | Aprobado | Progreso por aplicación/etapa, distinguir preparación, despliegue, verificación y recuperación. |
| O03 | Aprobado | Diagnóstico accionable: etapa, aplicación, causa, impacto y orientación. |
| O04 | Aprobado | Códigos de salida inequívocos y resultado estructurado; recuperación exitosa no equivale a publicación exitosa. |
| O05 | Aprobado | Evidencia verificable de estado instalado, no solo un archivo potencialmente obsoleto. |
| O06 | Aprobado | Auditoría de ejecución, actor, fechas, versiones, cambios, resultados y recuperación sin secretos. |
| O07 | Aprobado | Distinguir fallo de limpieza de fallo de publicación; conservar evidencia de recuperación. |
| O08 | Aprobado | Garantías de estado, trazabilidad y coordinación no dependientes únicamente de la máquina del operador. Realización de concurrencia grupal diferida según C08. |

## Límites del corte

No se implementó ningún comportamiento de esta revisión. Se mantienen los dos scripts como responsabilidades distintas, Release fijo, Staging/Production explícitos y los cinco perfiles acordados. Se preserva el publicador individual existente y sus pruebas. Las pruebas ejecutadas por Hernán en Windows reportaron "Smoke scenarios passed"; no constituyen evidencia de despliegue IIS, recuperación o publicación grupal. Las propuestas revisadas V01, C02/C03, F10 y T10 requieren ratificación donde corresponda. P01–P04 siguen sin respuesta explícita. Los issues #2, #3 y #4 registran trabajo futuro, no resoluciones.
