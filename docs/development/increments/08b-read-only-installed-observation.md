# Corte 02 — Incremento 08B: observación instalada de solo lectura

**Fecha:** 2026-12-03
**Rama:** `infer/cut-02-differential-publication`
**Contrato:** observación real + decisión diferencial. **No** preparar, reinstalar, actualizar, reiniciar ni migrar.

## Problema

El journal de Corte 01 registra intención y resultado histórico, pero no prueba la existencia, integridad ni salud **actuales** de una instalación. Para conservar aplicaciones entre Compositions sin reinstalarlas, hay que comparar tres fuentes distintas:

1. **Objetivo:** Composition, topología, participantes, gitlinks y tags verificados contra Git.
2. **Historial:** intentos de publicación en journal protegido, reconstruidos desde sus snapshots.
3. **Mundo actual:** bindings de IIS, árbol de archivos instalados, presencia de configuración y respuesta HTTP de salud.

El resultado es un `DifferentialPublicationCandidate`, **no** una autorización para operar.

## Realización

- `InstalledApplicationInspector` (Grounding) recorre únicamente destinos explícitamente autorizados con una instalación exitosa reconocible por `InstallationIdentity`. No adopta carpetas ocupadas sin historia.
- Inspecciona los archivos esperados y recalcula SHA-256 y tamaño de los binarios/configuración no administrada por el operador. Rechaza vínculos y observa la presencia de elementos adicionales sin abrir archivos no reconocidos.
- Para `appsettings.*.json` del manifiesto observa únicamente presencia y tamaño del archivo del ambiente. **No lee, registra ni compara los valores efectivos**.
- Solicita la salud en la ruta de la Composition verificada respecto de la URL configurada; HTTP GET único, respuesta 200 estricta, sin cookies, proxy, redirecciones ni cuerpo de respuesta. Fallos de conexión/timeout dan `Healthy=false`.
- `PlanDifferentialPublication` (Work) compone inspección de fuente, bindings, lectura completa de journal, observación IIS y observación instalada antes de invocar el modelo puro.
- `DifferentialPlanningAlgebra` vincula las capacidades; Hosting agrega el comando `plan-diff PROFILE TAG ENV [--github-token-stdin]`, estrictamente de lectura.

Uso en un host Windows/IIS **preparado y explícitamente configurado por el operador**:

```powershell
app-publisher plan-diff cuenta-management v0.1 Staging
```

El ejemplo utiliza un nombre/tag ilustrativos; no certifica que exista ese perfil, publicación o versión en SERVIU. Una decisión `Block` se informa y el proceso termina con código distinto de cero. `--apply` y `--absolve-iis-status` no están disponibles.

## Pruebas y garantías por evidencia

- Resultado deseado de la primera simulación: 4 × `Conserve` + 1 × `Install`.
- Sobre archivos **reales temporales** en Windows: los hash coinciden; un binario modificado bloquea; un archivo ajeno bloquea; la ausencia del `appsettings.Staging.json` bloquea; una edición de valores del operador no cambia el digest administrado.
- Prueba HTTP mediante servidor local efímero: un 200 pasa, un 302 no puede pasar por redirección.
- Prueba de Work: fuente verificable + journal + IIS + observación se reúnen antes de decidir; no se conceden capacidades de escritura.
- La prueba de archivos usa IIS **sintético**. No se afirma aún observación completa de cinco aplicaciones desplegadas en un IIS real ni compatibilidad con producción.

## Seguridad, incertidumbre y pendientes

- Todos los accesos son lecturas puntuales y sujetas a concurrencia. Entre `plan-diff` y una futura ejecución pueden cambiar archivos, procesos, configuración o tags. **Una ejecución futura requiere nueva revalidación inmediata**, admisión/journal y control de exclusión.
- Un HTTP 200 demuestra la respuesta observada en esa URL, no por sí solo que todos los contratos de negocio, SQL o la navegación Landing → Account Management estén satisfechos. Las migraciones y configuraciones efectivas son responsabilidad del operador.
- Directorios no registrados, evidencias alteradas, vínculos o fallos de acceso nunca se convierten en `Conserve`. Un error de inspección puede abortar el plan en lugar de producir decisiones parciales.
- La **preparación selectiva** se realizó en el [incremento 08C](08c-selective-differential-preparation.md) mediante `prepare-diff`, con nueva adquisición de fuente y reobservación posterior al build; esto **no** significa instalación, ni capacidad de actualizar o migrar realmente.
- Permanecen pendientes ejecución diferencial, recuperación, journal de intentos diferenciales, garantías de exclusión y certificación de navegación Landing → Account Management.

Verificación automatizada: consultar el estado vigente del [PR #2](https://github.com/atom-dev-serviu/app-publisher/pull/2) y sus Actions; no se infiere éxito por la mera existencia del código.
