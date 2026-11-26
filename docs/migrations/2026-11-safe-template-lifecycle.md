# Corte de recuperación selectiva — PR #4 (2026-11-17)

## Autoridad y punto de partida

Esta rama parte de `main` de `atom-dev-serviu/template-service`, con VSlices `0.6.0-preview.2` y Authentication privado `0.1.0-preview.1`. El antiguo PR #4 usa VSlices `0.5.0-preview.1`; sus cambios **no** se fusionan ni se copian globalmente.

## Cambios recuperados y adaptados

- `rename-template.py`: renombrado delimitado a rutas, namespaces y referencias técnicas declaradas; evita mutar prosa y literales no relacionados. Registro `template-initialization.json`, vista previa y rama de recuperación.
- `remove-template-example.py`: limpieza tardía y opt-in únicamente del ejemplo `Item`. Rechaza archivos modificados, symlinks, referencias directas desde otros `.cs` y árboles de trabajo sucios. Antes de aplicar crea una rama de recuperación. No pretende detectar referencias dinámicas ni resolver merges.
- `template-example-manifest.json`: huellas Git de **19 artefactos** correspondientes al estado de esta rama; no admite limpieza silenciosa de una plantilla divergente.
- `Program.cs`: marca tres bloques de ejemplo para poder retirarlos sin borrar la configuración genérica de cookie, Data Protection, autorización, `/healthz` y la autenticación Serviu. El script conserva esas superficies; no sustituye todo el archivo.
- `FeatureModelingLawsTests` y `SpacesModelingLawsTests`: se convierten, tras la limpieza, en pruebas estructurales genéricas de los conceptos que permanecen; la infraestructura de autenticación permanece, sin la Feature diagnóstica `ReadAuthenticationContext`.
- Entradas locales para `vslices-feature-development` y `language-ext-development`, sin duplicar sus fuentes propietarias.
- Pruebas de scripts sobre un **consumidor construido a partir de los archivos reales del repositorio**, más un workflow específico que intenta restore, build y regresiones rápidas de un consumidor renombrado y limpiado.

## No trasladado desde PR #4

- Dependencias `0.5.0-preview.1`, shim local `ItemCapabilities.cs` y reordenamientos de Features que `main` ya realiza con `VSlices.Work.DataAccess 0.6.0-preview.2`.
- Hosting antiguo sin autenticación.
- Sustitución completa de `Program.cs` por un host que solo conserva `/healthz`.
- `ItemBody(Option<string>)`: queda fuera de este corte; la semántica HTTP de DTOs obligatorios y opcionales se estudiará con el caso funcional concreto.
- `EntityFrameworkPointIO`: no se traslada a ciegas. En `main` se usa `IDbContextFactory<ItemsDbContext>` y adaptadores que implementan directamente `PointReader`, `PointWriter` y `PointRemover`; en la rama histórica se usa `DbContext` scoped y el componente `EntityFrameworkPointIO`. Una sustitución exige comprobar contratos de `Write` (insert/update), `Remove` (ausencia), consistencia con memoria, transacciones, manejo de excepciones y semántica de concurrencia. La operación crítica de descarte de patitos requerirá una escritura o eliminación **condicional atómica** que no queda demostrada por ninguno de esos ejemplos. Este análisis permanece independiente.

## Instrucciones para consumidores

Desde la raíz de un repositorio generado, con `git` y Python 3, revisar primero:

```bash
python3 scripts/rename-template.py Folder
python3 scripts/rename-template.py Folder --apply
python3 scripts/remove-template-example.py
python3 scripts/remove-template-example.py --apply
```

`--apply` **modifica y crea commits**. Los scripts requieren árbol limpio, generan ramas de recuperación y rechazan intervenciones inseguras. No ejecutar `remove-template-example.py` en un consumidor que haya personalizado el ejemplo, incluido Hosting, sin resolver manualmente los conflictos. `switch-template-version.py` no es un mecanismo de eliminación y continúa siendo un reemplazo destructivo.

Una plantilla que todavía contenga el ejemplo de patitos u otro ejemplo futuro necesita **su propio manifiesto y delimitación de sus archivos**. No reciclar hashes de `Item` para otro escenario.

## Verificaciones

Los tests y build del consumidor deben observarse en GitHub Actions del HEAD de esta rama. La existencia del workflow no certifica que la ejecución haya pasado. La verificación local de un consumidor se compone de renombrar, retirar ejemplo, restaurar, compilar y ejecutar regresiones rápidas; SQL Server/Testcontainers corresponde a la suite normal del servicio, no a la comprobación del mecanismo de retirada.

## Riesgos restantes

La búsqueda estática de referencias no identifica reflexión, archivos no C#, configuración dinámica ni artefactos generados. Las referencias documentales a `Item` requieren revisión manual posterior y los scripts no migran consumidores ya personalizados. El mecanismo de limpieza debe volver a evaluarse al cambiar `Program.cs`, los archivos de ejemplo o la composición de la plantilla.

## Consolidación final del módulo Items

- `Templates.Work/Items/ItemAlgebra.cs` compone las capacidades de las Features en `Templates.Work/Items/Features/`.
- Se eliminó la fachada `Templates.Work/Ports/ItemsDatabase.cs` y su interfaz `IItemsRepository`; Grounding implementa los contratos `Point*` de VSlices directamente.
- El manifiesto de limpieza se actualizó para las nuevas rutas y hashes, y conserva la protección de Authentication.
