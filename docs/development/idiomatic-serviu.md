# Desarrollo idiomático para Serviu — extensión de VSlices

Esta guía **extiende**, no reemplaza, [desarrollo idiomático con VSlices](idiomatic-vslices.md). La base describe contratos y decisiones reutilizables del Framework; aquí se documenta cómo se aplican en la solución Serviu y en esta plantilla de servicio. Cuando una decisión pertenezca a un producto, servicio o equipo específico, verificarla con su propietario: **no convertir el ejemplo en norma organizacional sin evidencia**.

## Orden de lectura y autoridad

1. Leer primero la [guía general de VSlices](idiomatic-vslices.md) y los contratos de Framework correspondientes a la versión instalada.
2. Leer [AGENTS.md](../../AGENTS.md) y la [arquitectura de esta plantilla](../architecture/README.md).
3. Consultar las decisiones de [arquitectura de solución Serviu](https://github.com/the-alive-lab/vslices/blob/main/products/framework/service-product-nexus.md) y el repositorio propietario del servicio afectado.
4. Si la especialización contradice una Law o un contrato de Framework, **registrar la tensión**. No atribuir a Serviu autoridad para cambiar el Framework ni reinterpretar silenciosamente sus contratos.

## Especialización de las responsabilidades

Esta plantilla materializa `Spaces → Work → Grounding → Hosting`, con pruebas de regresión:

| Capa | Aplicación en la plantilla de Serviu |
| --- | --- |
| `Templates.Spaces` | `Item`, `ItemId`, `ItemName`, construcción validada, igualdad `DiscreteSpace` y evolución |
| `Templates.Work` | Operaciones nominales Create/Read/Update/Delete y álgebra `ItemAlgebra` |
| `Templates.Grounding` | Adaptadores alternativos en memoria y EF Core SQL Server |
| `Templates.Hosting` | Composición del runtime y exposición HTTP **de demostración** |
| `Templates.RegressionTests` | Laws de modelado y pruebas rápidas e integradas |

**El CRUD `Item` es didáctico, no representa el modelo de todos los servicios Serviu.** En la solución actual, las consultas representacionales de productos corresponden a Queries de producto; no trasladarlas al Service solamente porque esta plantilla incluya un `ReadItem`.

La separación Views/BFF/Queries de producto no debe aparecer en este repositorio como si perteneciera a un servicio.

## Adaptación de Features

Las cuatro Features de `src/Templates.Work/Items/Features/` muestran los contratos de Framework en un servicio concreto. En esta realización:
- El `Response` de Create/Read/Update contiene un `Item` exitoso; Delete expone `ItemId`.
- El duplicado en Create no significa `None`: se rechaza por el canal de fallo de `Eff`, con código `item_already_exists`.
- `runtime<Algebra>()` dentro de cada Feature da acceso solo a sus capacidades propias (`Reader`, `Writer` o `Remover`) en LINQ; el `ItemAlgebra` concreto las compone en Hosting. Los contratos de acceso viven en `VSlices.Work.DataAccess` (namespace `VSlices.Work.Algebra`); `UpdateItem` usa `liftEff` para convertir el resultado validado de evolución.
- `ReadItem` utiliza lectura de presencia obligatoria. No cambiar a `ReadOrDefault` por comodidad: cambia el significado.

**Esto documenta la realización disponible, no certifica que todos sus casos estén verificados en CI.** La fuente para el estado actual de las pruebas es su ejecución efectiva.

## Persistencia, seguridad y despliegue

El adaptador de memoria es volátil y adecuado para demostración/pruebas rápidas. La realización SQL Server utiliza EF Core y en pruebas de integración una base efímera mediante Testcontainers. El host **no aplica migraciones ni crea bases productivas automáticamente**.

El Hosting de ejemplo ahora exige cookie Serviu e identidad semántica `ServiuIdentity` reconocible en sus rutas `/internal/*`. **No** comparte ni aprovisiona el keyring/certificado SSO de Account Service, ni decide autorización por recurso o aceptación de bearer interservicio. Sin esa configuración y revisión, no exponerlo como servicio productivo. El PAT classic descrito en el [onboarding NuGet](private-authentication-onboarding.md) **solo descarga paquetes**, no autentica al usuario.

El workflow de despliegue de referencia a Railway es manual y tiene sus propias precondiciones; no convierte un nuevo servicio en desplegable automáticamente.

## Validación en esta solución

Desde la raíz del repositorio:

```bash
dotnet restore Templates.sln
dotnet build Templates.sln -c Release --no-restore
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release --no-build -- --filter-not-trait "Category=SqlServer"
```

Con Docker y SQL Server/Testcontainers disponibles:

```bash
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release -- --filter-trait "Category=SqlServer"
```

`FeatureModelingLawsTests` y `SpacesModelingLawsTests` comprueban restricciones estructurales; no reemplazan pruebas de ejecución ni validan por sí solas persistencia, seguridad o comportamiento E2E.

## Cómo extender esta extensión

Una nueva regla de Serviu debe señalar: caso o necesidad real, responsabilidad propietaria, decisión, mecanismo mínimo y evidencia verificable. Si es reutilizable fuera de Serviu, proponerla en la guía de VSlices **solo después** de contrastarla con el Framework. Evitar duplicar ambos documentos: desde aquí enlazar la base y añadir únicamente el contexto, las restricciones y las decisiones propias de Serviu.
