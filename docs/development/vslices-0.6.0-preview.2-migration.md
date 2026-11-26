# Migración del template-service a VSlices 0.6.0-preview.2

Fecha: 2026-11-14. Alcance: migración de paquetes, contratos de Work y conformidad de Spaces. **No es un nuevo modelo de dominio** ni autoriza el despliegue del host demostrativo.

## Fuentes y evidencia de versión

- Framework propietario: [VSlices Framework v0.6.0-preview.2](https://github.com/vslices/framework/releases/tag/v0.6.0-preview.2), commit `5431c91d77ce42d46b4d96c539972fa0c1a755d3`.
- [Publicación NuGet](https://github.com/vslices/framework/actions/runs/43594137412): workflow `Publish VSlices NuGet` completado con éxito; el restore propio de esta plantilla sigue siendo una verificación independiente.
- [Feature Modeling Laws](https://github.com/vslices/framework/blob/v0.6.0-preview.2/docs/work/feature-modeling.md): `FM011` requiere interfaz `Algebra` o `Alg` pública y **anidada** en cada Feature, enlazada exactamente a `Feature<SELF,ALG,REQ,RES>`.
- [Point Algebras](https://github.com/vslices/framework/blob/v0.6.0-preview.2/docs/point-algebras.md): `PointReader`, `PointWriter`, `PointRemover` y `HasPoint*` se distribuyen por `VSlices.Work.DataAccess`, conservando el namespace `VSlices.Work.Algebra`.
- [Skill de Spaces](https://github.com/vslices/framework/blob/v0.6.0-preview.2/.agents/skills/vslices-spaces-development/SKILL.md), en particular igualdad `DiscreteSpace`, evolución y el informe de modelado; contrastada con contratos y Laws en el mismo tag. La entrada local `.agents/skills/vslices-spaces-development/SKILL.md` solo dirige a la fuente propietaria.

## Cambio concreto

| Componente | Antes | Después |
| --- | --- | --- |
| `Templates.Spaces` | `VSlices.Spaces 0.4.0-preview.1` | `VSlices.Spaces 0.6.0-preview.2` |
| `Templates.Work` | `VSlices.Work 0.4.0-preview.1` | `VSlices.Work 0.6.0-preview.2` y `VSlices.Work.DataAccess 0.6.0-preview.2` |
| Features | `Feature<F, ItemAlgebra, Request, Response>` | `Feature<F, F.Algebra, Request, Response>`; interfaz propia con `HasPoint*` mínimos |
| `ItemAlgebra` | Ámbito declarado por todas las Features | Composición de runtime que implementa las cuatro interfaces `Feature.Algebra` |
| `Item`, `ItemId`, `ItemName` | Clases con construcción privada, sin declaración nominal `DiscreteSpace<SELF>` | Records semánticos con `DiscreteSpace<SELF>` y construcción privada, conservando `Transform` y `Evolve` |

No se introdujeron nuevas características, rutas HTTP ni comportamientos de negocio; el proyecto continúa siendo un CRUD ilustrativo. `IItemsRepository` y los adaptadores en memoria/SQL Server conservan las operaciones que la plantilla ya exponía. Los `Point*` son **contratos**; no garantizan transacciones, atomicidad, concurrencia controlada ni autorización.

## Informe de modelado de Spaces

| Categoría | Concepto | Hallazgo y evidencia | Consecuencia | Decisión actual / pendiente |
| --- | --- | --- | --- | --- |
| Incoherencia comprobada en la versión anterior | `Item`, `ItemId`, `ItemName` | Las tres clases originales no declaraban `DiscreteSpace<SELF>` y la nueva `SM008` lo exige | `SpacesModelingLawsTests` fallaría al adoptar el contrato 0.6 sin adaptar las definiciones | Se declaró el trait; verificar la Law y las pruebas de igualdad |
| Decisión provisional | Igualdad de `Item` | No existe una especificación de cliente que decida igualdad por solo identificador frente a estado | Usar igualdad exclusivamente por ID podría ocultar diferencias entre estados; igualdad por estado no equivale a identidad de persistencia | Se conserva igualdad de valor por `Item.State` (ID y Name), generada por records; el repositorio sigue consultando por ID |
| Decisión provisional / información no especificada | `ItemId` | La plantilla ya empleaba `Guid` y prohibía `Guid.Empty`; no se acredita como regla general de servicios Serviu | Otros servicios pueden requerir IDs o referencias con semánticas distintas | Se conserva `Guid` y su validación existentes **solo para este ejemplo** |
| Regla existente conservada | `ItemName` | La plantilla ya recortaba espacios y rechazaba nombres vacíos o de más de 120 caracteres | `ItemName` mantiene la misma semántica de transformación | Se conserva sin extenderla a otros conceptos |
| Regla existente conservada | `Item.Evolve` | `State.Id` es `get`-only; `Evolve(old, proposed)` rechaza el cambio de ID, incluidos estados independientes | El ID se preserva aunque la propuesta provenga de otro estado | Se mantiene; probar evolución positiva, rechazo y no mutación del origen |
| Riesgo / límite de verificación | Package restore, build y ejecución | La publicación del paquete upstream no demuestra que esta plantilla restaure/compile o pase sus Laws | La compatibilidad real debe establecerse por build y pruebas de consumidor | Comprobar `fast` y `integrated` en GitHub Actions; **no dar por exitosos tests no ejecutados** |
| Riesgo operativo preexistente | Hosting | El HTTP de demostración no incorpora autenticación ni autorización | No apto para exposición pública ni despliegue productivo por defecto | Sin cambios; los workflows manuales no levantan esta restricción |
| Tensión de fuentes | Nombres internos de Framework | La sección de namespaces de la Skill y `space-organization.md` aún menciona `VSlices.Spaces.Definitions`, mientras los archivos reales del tag publican parte de Finance/Quantities/Temporal en namespaces propios | Los ejemplos de navegación pueden inducir a usar `using` obsoletos | Se priorizaron los contratos/código reales del tag. Esta plantilla usa `Templates.Spaces.Definitions`, independiente de esos namespaces |

**Alcance del informe:** no se incorporaron invariantes de cliente inexistentes. La igualdad por estado de `Item` es una elección examinable para la plantilla, no una regla universal de VSlices ni de Serviu. La conservación de la identidad se verifica en `Evolve` y no se presume por `Equals`.

## Verificación solicitada al repositorio

```bash
dotnet restore Templates.sln
dotnet build Templates.sln -c Release --no-restore
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release --no-build -- --filter-not-trait "Category=SqlServer"
```

Y con Docker + Testcontainers:

```bash
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release -- --filter-trait "Category=SqlServer"
```

Las Laws comprueban estructura; las regresiones prueban ejemplos de transformación, igualdad, evolución y ejecución de Features. Ninguna demuestra por sí sola autorización, atomicidad de operaciones ni comportamiento de un servicio real en producción.

## Informe de modelado de Features

| Categoría | Hallazgo y evidencia | Decisión / límite |
| --- | --- | --- |
| Autoridad | `CreateItem`, `ReadItem`, `UpdateItem` y `DeleteItem` pertenecen al módulo `Templates.Work`. La construcción y evolución de `Item` pertenecen a Spaces, y SQL/memoria a Grounding. | Se conservan las responsabilidades y el CRUD didáctico existente. |
| Contrato | En Framework 0.6, FM011 exige que cada `Feature<F, ALG, Request, Response>` vincule `ALG` a su interfaz `F.Algebra` anidada. | Cada Feature usa `Eff<Algebra, Response>`; `ItemAlgebra` implementa las cuatro interfaces como runtime concreto. |
| Algebra | Create/Update requieren Reader+Writer; Read requiere Reader; Delete requiere Remover. | Se usan los `HasPoint*` de `VSlices.Work.DataAccess` sin añadir capacidades innecesarias a cada Feature. FM011 no comprueba la minimalidad semántica: se revisó por lectura del cuerpo de las operaciones. |
| Validación | `Item.Transform` sigue siendo transformación pura del Space; el duplicado en Create es admisibilidad contextual observada mediante Reader. | Se conserva el fallo de `Eff` para duplicados, no se introduce `ValidatableM` ni `TransformableM` sin presión. |
| Composición | `ReadOrDefault` conserva ausencia opcional; `Read` exige presencia; las escrituras y eliminaciones son `IO` ejecutadas desde `Eff`. | No se infieren garantías de transacción, atomicidad ni continuidad entre lectura y escritura. |
| Alternativas | El ejemplo no modela variantes nominales adicionales; un `Response` es éxito y el rechazo de duplicados falla en `Eff`. | No añadir `Either` o `Option` redundantes. |
| Riesgo / límite de verificación | Las Laws FM001–FM011 son estructurales; las regresiones ejercitan Create/Read/Update/Delete y los adaptadores. | La compatibilidad requiere resultados reales de CI y las pruebas SQL con Docker; no declarar capacidades de un despliegue de Serviu desde este ejemplo. |

**Diferencias entre guías y código:** ciertas referencias de Skills de Framework todavía mencionan `ClockIO`, `DelayIO` o el archivo `Algebra/Temporal.cs`, mientras el tag 0.6 contiene `Clock.cs` y `Delay.cs`. No se usaron esos nombres obsoletos al migrar Work. Se priorizaron los contratos existentes del tag sobre fragmentos descriptivos históricos.
