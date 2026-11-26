# Arquitectura — Service Template

Este repositorio demuestra `Spaces → Work → Grounding → Hosting` en .NET 10, con `RegressionTests`.

| Proyecto | Responsabilidad |
|---|---|
| Spaces | Definiciones en `Definitions/`: `Item`, `ItemId`, `ItemName`, cada espacio en su archivo |
| Work | `Feature.Get(Request)` basado en `Eff`, interfaz `Algebra` propia en cada Feature y runtime compuesto; contratos `Point*` de `VSlices.Work.DataAccess` |
| Grounding | Adaptadores de datos (memoria para pruebas rápidas, EF Core SQL Server para integración) |
| Hosting | Exposición HTTP interna protegida por cookie e identidad Serviu reconocible, selección de adaptadores y composición; keyring SSO compartido no provisto |
| RegressionTests | Evidencia de validación y funcionamiento en memoria y SQL Server real |

`Item`, `ItemId` y `ItemName` son records semánticos con constructores privados y `DiscreteSpace<SELF>` (SM008). Sus `Transform` ofrecen construcción validada mediante `Fin<T>`. `Item` además implementa `Evolvable<Item, Item.State>`: `Update` propone otro estado, `Evolve` lo acepta o rechaza, y la instancia inicial permanece intacta. El identificador de `State` no tiene setter, para impedir cambiarlo mediante `with`.

Referencia concreta: [VSlices Framework — Todo evolvable](https://github.com/vslices/framework/blob/master/examples/SampleWorkflow/SampleWorkflow.Spaces/Todo.cs) y [contrato Evolvable](https://github.com/vslices/framework/blob/master/src/VSlices.Spaces/Traits/Evolvable.cs). `Item.State` tiene constructor privado y se materializa exclusivamente desde `Item` mediante `UnsafeAccessor`, siguiendo el ejemplo de Todo. `Evolve(old, @new)` verifica la transición, incluido el rechazo a cambiar el identificador.

Cada Feature depende de su interfaz pública anidada `Algebra`, formada solo por los `HasPoint*` que consume (FM011). El runtime concreto `ItemAlgebra` implementa esas cuatro interfaces y contiene `PointReader<Item, ItemId>`, `PointWriter<Item>` y `PointRemover<Item, ItemId>` del paquete `VSlices.Work.DataAccess`. No requieren `HasItemsDatabase`, `ServiceFeature` ni roles/claims. Cada Response posee constructor privado y `NewResponse` mediante `UnsafeAccessor`. Hosting construye el álgebra desde el adaptador de Grounding.

El CRUD `Item` es didáctico: su GET HTTP ejemplifica la operación Read, pero **no prescribe** que Services expongan consultas de negocio. En Serviu, la lectura representacional de los productos pertenece a Queries de producto.

## Laws de integridad de Spaces

La prueba `SpacesModelingLawsTests` ejecuta `SpaceModelingLaws.InspectDefinitions` de VSlices Framework sobre `Templates.Spaces.Definitions`. La propiedad de las reglas implementadas en la versión instalada, sus diagnósticos y las razones arquitectónicas permanecen en Framework: [modelado de Spaces](https://github.com/vslices/framework/blob/master/docs/spaces/modeling.md). Un resultado incorrecto indica el tipo, la regla y su sección documental. Antes de desarrollar Spaces, seguir [la entrada de la Skill](../../.agents/skills/vslices-spaces-development/SKILL.md) y sus referencias canónicas en Framework. Esta inspección estructural no reemplaza pruebas de comportamiento de `Transform` ni de `Evolve(old, @new)`.

## Feature Modeling Laws

`FeatureModelingLawsTests` inspecciona los cuatro Features del módulo Work, incluida la Law FM011 sobre propiedad y minimalidad nominal de las interfaces Algebra. Sus Responses son públicas, pero solo el Feature propietario puede construirlas mediante un `NewResponse` privado. Los Responses modelan el resultado exitoso (`Item` en Create/Update), mientras que las operaciones rechazadas usan `Eff<RT, Response>.Fail(Error)` y producen `Fin<Response>` en fallo. Una duplicación de ID no constituye un éxito ni un `Option.None`; la lectura de presencia obligatoria de `ReadItem` conserva su contrato separado. La validación estructural no demuestra éxito de ejecución ni persistencia.

## Pipeline

1. `fast` compila y prueba Spaces y almacenamiento de memoria.
2. `integrated` depende de `fast`, crea SQL Server mediante Testcontainers y ejecuta CRUD EF Core.
3. Ningún job despliega automáticamente ni sustituye la autenticación interservicio.

## Authentication privado

Los paquetes `Authentication.Work` y `Authentication.Hosting` (`0.1.0-preview.1`) viven en el feed privado de `atom-dev-serviu`, mientras VSlices permanece en NuGet.org en `0.6.0-preview.2`. `Authentication.Hosting` aporta transitivamente `Authentication.Grounding` y `Authentication.Spaces`.

El Hosting registra `AddServiuCookieAuthentication`, reconoce `ServiuIdentity` mediante la transformación propietaria y protege el grupo `/internal/items` con una política de sesión reconocida. `/healthz` es anónimo.

**No confundir** instalación de paquetes (PAT de GitHub, exclusivamente NuGet), sesión humana (cookie SSO expedida por Accounts), keyring/certificados compartidos de Data Protection y autorización a recursos. Esta plantilla no materializa por sí sola los últimos dos y no es un servicio productivo. Consultar [onboarding](../development/private-authentication-onboarding.md).

## Persistencia

`ItemsDbContext` usa el esquema `Templates`, tabla `Items`. El test integrado solo aplica `EnsureCreatedAsync` a una base desechable. En servicios reales se requieren migraciones controladas; el host no aplica cambios silenciosamente.

## Referencias

- [VSlices Framework](https://github.com/vslices/framework)
- [VSlices Suite](https://github.com/vslices/vslices-suite)
- [VSlices Tooling](https://github.com/vslices/tooling)
- [Serviu: arquitectura de solución](https://github.com/the-alive-lab/vslices/blob/main/products/framework/service-product-nexus.md)
