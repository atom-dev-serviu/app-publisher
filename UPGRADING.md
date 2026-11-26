# Guía de actualización — Service Template

Esta guía distingue **actualizar un servicio existente** de **seleccionar una versión de la plantilla para crear uno nuevo**. Las versiones de esta plantilla (`atom-dev-serviu/template-service`) y las versiones de los paquetes NuGet de VSlices tienen ciclos independientes.

> **Destino de la migración documentada:** paquetes `VSlices.Spaces`, `VSlices.Work` y `VSlices.Work.DataAccess` en **`0.6.0-preview.2`**. Es la realización incorporada mediante el [PR #6](https://github.com/atom-dev-serviu/template-service/pull/6). El número del próximo **tag de template-service** se decide al publicar la plantilla: **no es** `0.6.0-preview.2` por obligación.
>
> **Alcance ampliado:** el servicio continúa siendo un CRUD didáctico .NET 10. El siguiente cambio incorpora paquetes privados Authentication y protección básica de cookie + identidad reconocible en rutas internas; **no** aporta keyring SSO compartido, autorización por recurso ni despliegue productivo.

## 1. Elige el camino correcto

| Situación | Procedimiento | Riesgo |
| --- | --- | --- |
| Servicio existente con Features, adaptadores, configuración o código propio | **Migración incremental/manual**, descrita abajo, sobre una rama del servicio | Requiere revisar contratos y semántica de cada servicio |
| Repositorio recién creado con **Use this template**, todavía sin personalizaciones | Adoptar directamente la rama predeterminada o seleccionar un **tag de la plantilla que exista**, **antes de renombrar** | La selección por script reemplaza el árbol completo |
| Servicio ya modificado que se desea regenerar desde otra plantilla | Solo con decisión explícita de reemplazarlo completamente, respaldo comprobado y aceptación de pérdida de personalizaciones | **Destructivo**; no es un mecanismo de actualización |
| Repositorio propietario `atom-dev-serviu/template-service` | Actualizar mediante ramas y PR; publicar tags a partir de `main` | `switch-template-version.py` rechaza ejecutarse sobre su repositorio fuente |

**No uses `scripts/switch-template-version.py --apply` como actualización incremental.** Ese script realiza `git read-tree --reset -u` sobre el snapshot del tag y sustituye los archivos versionados: no reconcilia Features, Spaces, migraciones SQL, documentación, CI ni cambios particulares del consumidor. Aunque exige un árbol limpio, crea una rama de respaldo y ofrece una vista previa, **no conserva personalizaciones del servicio**.

## 2. Migración incremental desde la plantilla anterior

Este recorrido toma como referencia la plantilla que dependía de **`VSlices 0.4.0-preview.1`**, previa al [PR #6](https://github.com/atom-dev-serviu/template-service/pull/6). Si el servicio ya se apartó del ejemplo o utiliza otra versión, examina su código real y aplica solo las diferencias pertinentes. **No es una receta de búsqueda y reemplazo ciega**.

### 2.1. Conserva procedencia y respaldo

Desde la raíz de **tu servicio consumidor**, no de `template-service`:

```bash
git status --short
# Confirma un árbol limpio o conserva primero tus cambios mediante un commit.
git switch -c chore/upgrade-vslices-0.6.0-preview.2
```

Registra el commit inicial, la versión actual de los NuGet y los cambios funcionales locales que deben preservarse. Revisa archivos que no son parte de Framework: conexiones, esquemas, migrations, autenticación, workflows, configuraciones y contratos externos. **No reemplaces el árbol con el del template**.

### 2.2. Actualiza el grafo de NuGet

Usa las siguientes referencias en los proyectos que realmente necesiten cada capacidad:

| Proyecto de ejemplo | Antes | Ahora |
| --- | --- | --- |
| `Templates.Spaces/Templates.Spaces.csproj` | `VSlices.Spaces 0.4.0-preview.1` | `VSlices.Spaces 0.6.0-preview.2` |
| `Templates.Work/Templates.Work.csproj` | `VSlices.Work 0.4.0-preview.1` | `VSlices.Work 0.6.0-preview.2` **y** `VSlices.Work.DataAccess 0.6.0-preview.2` |

Conserva los nombres reales de los proyectos si el servicio ya se renombró (`Tickets.Work`, por ejemplo). Los tres paquetes deben usar una versión coordinada; no mezcles `0.4.0` y `0.6.0` por conveniencia.

```xml
<!-- En el proyecto Spaces -->
<PackageReference Include="VSlices.Spaces" Version="0.6.0-preview.2" />

<!-- En el proyecto Work que consume contratos Point* -->
<PackageReference Include="VSlices.Work" Version="0.6.0-preview.2" />
<PackageReference Include="VSlices.Work.DataAccess" Version="0.6.0-preview.2" />
```

Los átomos `PointReader`, `PointWriter`, `PointRemover` y las interfaces `HasPoint*` ahora vienen del **ensamblado/paquete** `VSlices.Work.DataAccess`, pero mantienen su **namespace** conceptual:

```csharp
using VSlices.Work.Algebra;
```

Actualizar solo el `using` no instala el ensamblado nuevo. Revisa los proyectos consumidores, los puertos existentes (`IItemsRepository`) y los tests. **No agregues** `VSlices.Grounding.DataAccess.EFCore` ni `VSlices.Extensions.EFCore` por rutina: el template conserva sus adaptadores propios de memoria y SQL Server. Incorpora esos paquetes únicamente si el servicio utiliza sus realizaciones o extensiones, contrastando los contratos publicados.

### 2.3. Adapta las Features a FM011

En `0.6.0-preview.2` cada Feature debe poseer una **interfaz pública anidada** `Algebra` (o `Alg`) y declarar ese tipo exacto como parámetro `ALG` de `Feature<SELF,ALG,REQ,RES>`.

El cambio **no** consiste en renombrar `ItemAlgebra`: se separa la **vista de capacidades de la operación** del **runtime concreto del módulo**.

| Feature de ejemplo | Capacidades de su `Algebra` |
| --- | --- |
| `CreateItem` | `HasPointReader<Item, ItemId>`, `HasPointWriter<Item>` |
| `ReadItem` | `HasPointReader<Item, ItemId>` |
| `UpdateItem` | `HasPointReader<Item, ItemId>`, `HasPointWriter<Item>` |
| `DeleteItem` | `HasPointRemover<Item, ItemId>` |

Fragmento representativo (otros miembros de `ReadItem` permanecen en su propio archivo):

```csharp
public sealed class ReadItem :
    Feature<ReadItem, ReadItem.Algebra, ReadItem.Request, ReadItem.Response>
{
    public interface Algebra : HasPointReader<Item, ItemId>;

    // Se conservan Request, Response y NewResponse.
    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from item in alg.Reader.Read(request.Id)
        select NewResponse(item);
}
```

El runtime de módulo debe implementar las interfaces que exigen **sus** Features, además de aportar sus capacidades concretas:

```csharp
public sealed record ItemAlgebra(
    PointReader<Item, ItemId> Reader,
    PointWriter<Item> Writer,
    PointRemover<Item, ItemId> Remover) :
    CreateItem.Algebra,
    ReadItem.Algebra,
    UpdateItem.Algebra,
    DeleteItem.Algebra;
```

Ajusta las firmas de `Get` y `runtime<...>()` a `Eff<Algebra, Response>` / `runtime<Algebra>()`. Hosting puede seguir creando un `ItemAlgebra` concreto y pasándolo a `Run` porque implementa esas interfaces. **No otorgues a una Feature más capacidades de las que usa.** La Law FM011 comprueba la vinculación nominal, pero no demuestra que la lista sea mínima: hay que inspeccionar la operación.

Conserva la semántica previa: `ReadOrDefault` representa lectura opcional, `Read` exige presencia; `Response` representa éxito y los rechazos esperados usan el canal de fallo de `Eff`. Los átomos `Point*` no garantizan transacciones ni atomicidad.

### 2.4. Adapta los Spaces a SM008 sin cambiarles el significado

La nueva **SM008** exige que todo Space concreto implemente nominalmente `DiscreteSpace<SELF>` (directamente o a través de un trait que lo herede). El tipo debe satisfacer la igualdad y los operadores correspondientes.

En el **ejemplo didáctico**, `ItemId`, `ItemName` e `Item` pasaron de clases a `sealed record` con `DiscreteSpace<SELF>`, conservando constructores privados y contratos `Transformable`/`Evolvable`. **No conviertas automáticamente todos los Spaces de un servicio real en records**: primero decide si la igualdad es por identidad, por valor o por otra equivalencia semántica. Si la semántica elegida lo requiere, implementa `Equals`, `GetHashCode` y `==`/`!=` expresamente.

En `Item` de la plantilla se considera el estado completo (ID y Name) para la igualdad del record, mientras que `Item.Evolve(old, proposed)` continúa preservando identidad y `IItemsRepository` sigue buscando por ID. **Igualdad de valores, identidad de almacenamiento y continuidad evolutiva son decisiones distintas.**

Conserva `Transform(Input)`, la construcción privada de estados, las invariantes reconocidas y la aceptación de transiciones permitidas. No introduzcas reglas de dominio nuevas para satisfacer las Laws. Consulta las fuentes propietarias del paquete instalado: [Skill de Spaces](https://github.com/vslices/framework/blob/v0.6.0-preview.2/.agents/skills/vslices-spaces-development/SKILL.md), [igualdad](https://github.com/vslices/framework/blob/v0.6.0-preview.2/.agents/skills/vslices-spaces-development/references/discrete-space.md), [evolución](https://github.com/vslices/framework/blob/v0.6.0-preview.2/.agents/skills/vslices-spaces-development/references/evolvable.md) y [Laws](https://github.com/vslices/framework/blob/v0.6.0-preview.2/docs/spaces/modeling.md).

### 2.5. Contrasta consumidores y documentación

- Actualiza llamadas/implementaciones de Feature y las pruebas que dependan del antiguo `ItemAlgebra` como tipo `ALG`; conserva los contratos y namespaces propios del servicio.
- Revisa `AGENTS.md`, Skills locales, reglas de arquitectura y convenciones de la solución. La entrada local `.agents/skills/vslices-spaces-development/SKILL.md` **remite** a la Skill propietaria de Framework: no copies un snapshot ni inventes una segunda autoridad.
- Si una guía histórica contradice el código o las Laws de `0.6.0-preview.2`, prioriza los contratos del **tag instalado**, registra la diferencia y verifica por compilación.
- No adoptes automáticamente APIs o namespaces de ejemplos de Framework ajenos al servicio; tampoco conviertas el CRUD de ejemplo en una regla universal de los servicios Serviu.

Fuentes de la migración en la plantilla: [PR #6](https://github.com/atom-dev-serviu/template-service/pull/6), [reporte de modelado](docs/development/vslices-0.6.0-preview.2-migration.md), [Skill de Features](https://github.com/vslices/framework/blob/v0.6.0-preview.2/.agents/skills/vslices-feature-development/SKILL.md) y [Point Algebras](https://github.com/vslices/framework/blob/v0.6.0-preview.2/docs/point-algebras.md).

### 2.6. Onboarding de Authentication privado

El nuevo template referencia `Authentication.Work` desde Work y `Authentication.Hosting` desde Hosting en `0.1.0-preview.1`. Las dependencias `Authentication.Spaces` y `Authentication.Grounding` llegan transitivamente. **Los cuatro paquetes son privados** de `atom-dev-serviu/auth-dependency`, mientras VSlices `0.6.0-preview.2` está publicado por separado en NuGet.org.

**Antes de restaurar paquetes, cada persona debe seguir el [onboarding de Authentication](docs/development/private-authentication-onboarding.md):** permisos individuales de lectura, PAT classic `read:packages` y credenciales de NuGet únicamente en su sesión. Mantener `NuGet.Config` sin secretos. En GitHub Actions, un `GITHUB_TOKEN` solo puede leerlos cuando `template-service` (o el servicio derivado) haya recibido acceso desde la configuración de **cada paquete**.

Para adaptar un servicio ya existente, no reemplacen su esquema de autenticación sin analizarlo. Comparar cookie, issuer Accounts, esquema, keyring SSO, políticas de recurso y rutas expuestas. El template propone `ReadAuthenticationContext` como Feature con álgebra propia; Hosting exige una cookie válida con `ServiuIdentity` reconocible, pero **no** define autorización de negocio para `Item`. No confundir el token PAT para descargas NuGet con una credencial del servicio.

Docker local necesita un secreto BuildKit efímero; el ejemplo Railway queda bloqueado hasta tener una vía segura de entrega del secreto al build remoto. El ZIP Windows requiere permisos de GitHub Actions sobre los paquetes privados. Documentar estas diferencias en el plan de migración del servicio consumidor.

## 3. Verifica el servicio actualizado

Para el template **sin renombrar**:

```bash
dotnet restore Templates.sln
dotnet build Templates.sln -c Release --no-restore
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release --no-build -- --filter-not-trait "Category=SqlServer"
```

Con Docker y SQL Server/Testcontainers disponibles:

```bash
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release -- --filter-trait "Category=SqlServer"
```

Usa los nombres reales de la solución y de los tests tras renombrar el servicio. En esta plantilla se usa **xUnit v3 con ejecutable MTP**; no sustituir `dotnet run` por un filtro de VSTest asumido sin comprobar el runner.

**Criterios mínimos de aceptación:** `dotnet restore` y `build` correctos; `FeatureModelingLawsTests` (FM001–FM011, FM007 retirada) y `SpacesModelingLawsTests` (incluida SM008) sin violaciones; pruebas de éxito, duplicado/rechazo, ausencia exigida, evolución y preservación de identidad, igualdad semántica y efectos reales. Verificar por separado los adaptadores SQL con Testcontainers si están disponibles y las pruebas del servicio concreto.

Evidencia del PR que introdujo estos cambios **en la plantilla**, no prueba universal para servicios derivados: [CI de PR #6](https://github.com/atom-dev-serviu/template-service/actions/runs/43596078372) (17 pruebas rápidas + 1 SQL Server, ambas suites aprobadas). **Cada consumidor debe ejecutar su propia validación.**

Al terminar, registra qué versión de VSlices quedó instalada, qué cambios de código se requirieron, qué pruebas se ejecutaron y qué quedó sin comprobar. No afirmar compatibilidad total, seguridad HTTP o despliegue productivo solo porque compilan las Laws.

## 4. Seleccionar una versión para un servicio **nuevo**

Si todavía no desarrollaste ni renombraste el repositorio generado, puedes partir directamente de **Use this template**, que copia la rama predeterminada; después ejecutas `rename-template.py`.

Si necesitas **un tag concreto de la plantilla** en un repositorio **nuevo y desechable**, y el script está presente, primero comprueba que el tag exista y que el árbol esté limpio. Ejecuta una vista previa y evalúa la lista de archivos que se reemplazarán:

```bash
# Sustituir TAG_REAL por un tag SemVer publicado del repositorio template-service.
python3 scripts/switch-template-version.py TAG_REAL
# Solo si se acepta reemplazar TODO el contenido versionado:
python3 scripts/switch-template-version.py TAG_REAL --apply
# Elegir después un nombre específico para el nuevo servicio:
python3 scripts/rename-template.py Folder --apply
```

El script exige el patrón `vMAJOR.MINOR.PATCH` o un SemVer con sufijo, trabaja solo desde la raíz, rechaza árboles sucios y el propio repositorio `template-service`, obtiene el tag desde GitHub, muestra diferencias y crea una rama `backup/before-template-switch-...` antes de aplicar el reemplazo. **No actualiza incrementalmente servicios ya personalizados.** El tag debe existir; `TAG_REAL` es un marcador, no un tag ya publicado.

## 5. Preparar una nueva versión de `template-service`

1. Confirmar que los cambios y esta guía estén fusionados en `main` y que el SHA publicado sea el esperado.
2. Verificar que cada paquete privado de Authentication tenga configurado el acceso GitHub Actions del repositorio; solo después confirmar que los jobs `fast` e `integrated` de `.github/workflows/verify.yml` aprobaron sobre ese SHA.
3. Elegir **el tag propio de la plantilla** `vMAJOR.MINOR.PATCH` o `vMAJOR.MINOR.PATCH-preview.N`; no inferirlo del paquete VSlices `0.6.0-preview.2`.
4. Crear el GitHub Release desde el commit de `main` que incluya esta guía y describir cambios incompatibles, ruta incremental y límites. El workflow `serviu-windows-release.yml` se ejecuta al **publicar el release**, verifica fuente y regresiones y, si aprueba, adjunta un ZIP Windows x64 self-contained y su SHA256. No instala ni despliega el servicio.
5. Antes de considerar el ZIP apto para servidores reales, configurar el keyring SSO compartido/certificados autorizados, esquema y cookies con Accounts, autorización de negocio, base de datos y controles operativos **en el servicio dueño**. El template no trae esas garantías por defecto.

## 6. Recuperación

Para una migración incremental fallida, conserva el commit anterior a la actualización y revierte el commit de migración en tu rama, o restaura desde una referencia de respaldo comprobada. No uses `switch-template-version.py` como mecanismo de rollback: sustituiría todo el árbol por un snapshot de otra versión, no desharía selectivamente los cambios.

---

**Fuentes del contrato:** [Framework v0.6.0-preview.2](https://github.com/vslices/framework/releases/tag/v0.6.0-preview.2), [reporte propietario de la migración](docs/development/vslices-0.6.0-preview.2-migration.md) y [convenciones locales](AGENTS.md).
