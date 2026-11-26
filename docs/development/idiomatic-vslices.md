# Desarrollo idiomático con VSlices — guía para agentes

Esta guía reúne **prácticas reutilizables de VSlices**, contrastadas con los contratos y las realizaciones actuales del Framework. No establece normas propias de un cliente ni convierte cada ejemplo en una obligación universal. La [extensión de Serviu](idiomatic-serviu.md) incorpora las decisiones particulares de esa solución. Antes de extrapolar, comprobar la versión instalada, el contrato propietario y las pruebas. Si implementación y documentación divergen, **no inventar un contrato**: registrar la discrepancia y resolverla con evidencia.

## Por dónde empezar

1. Leer el contrato del [Framework](https://github.com/vslices/framework/blob/master/docs/feature-model.md), las [Laws](https://github.com/vslices/framework/blob/master/docs/work/feature-modeling.md) y la implementación disponible. En este repositorio, `src/Templates.Work/Items/Features/` aporta ejemplos, no autoridad general.
2. Identificar quién es dueño de cada significado y efecto: **Spaces** define valores y transformaciones; **Work** define operaciones; **Grounding** realiza capacidades. La composición y exposición de esas capacidades pertenecen a los límites de la aplicación; aquí se realizan en Hosting.
3. Formular la necesidad como un caso real y reconocer sus invariantes antes de agregar interfaces, wrappers o traits.
4. Implementar el mecanismo mínimo compatible con el significado modelado. Ejecutar Laws y pruebas de comportamiento; las primeras no reemplazan a las segundas.

## Feature: contrato y semántica

Cada operación de Work implementa `Feature<F, ALG, REQ, RES>` con `static Eff<ALG, RES> Get(REQ request)`. `Request` y `Response` son tipos públicos **anidados** y propios de la Feature. Request admite construcción pública; Response tiene constructores privados y un `NewResponse` privado con `UnsafeAccessor`. Ver las reglas [FM001–FM011](https://github.com/vslices/framework/blob/master/docs/work/feature-modeling.md) (FM007 retirada; FM011 requiere `Algebra` propia).

Un `Response` representa un **resultado exitoso** de la operación, no un contenedor de errores. `Eff<ALG, Response>` ya es fallible y se observa como `Fin<Response>` al ejecutar. No crear `Response(Either<Error, Option<A>>)` para duplicar fallo y ausencia. Un `Option<A>` sí corresponde cuando *no encontrar* algo es **un resultado exitoso con significado propio**. Un rechazo como un identificador ya existente falla en el canal de `Eff` cuando representa una operación rechazada, no un resultado exitoso. Reservar excepciones .NET para condiciones excepcionales y respetar el contrato real de `PointReader.Read`.

## Composición idiomática de Eff

Una realización idiomática posible utiliza la operación nativa `runtime<ALG>()`, LINQ y las sobrecargas de composición de LanguageExt. No envolver cada `IO<A>` en `LiftIO` cuando la sintaxis ya permite componerlo. Ejemplo real simplificado de `ReadItem`:

```csharp
public static Eff<Algebra, Response> Get(Request request) =>
    from alg in runtime<Algebra>()
    from item in alg.Reader.Read(request.Id)
    select NewResponse(item);
```

Y `UpdateItem`:

```csharp
public static Eff<Algebra, Response> Get(Request request) =>
    from alg in runtime<Algebra>()
    from current in alg.Reader.Read(request.Id)
    from evolved in liftEff(() =>
        current.Update(state => state with { Name = request.Name }))
    from _ in alg.Writer.Write(evolved)
    select NewResponse(evolved);
```

La **primera fuente LINQ y las sobrecargas de `SelectMany`** determinan la composición; no atribuir la conversión únicamente al tipo de retorno del método. Las variantes `K<Eff, A>` y `K<IO, A>` presentan limitaciones de ergonomía conocidas: no suponer que todas las sobrecargas de los tipos concretos funcionan para los tipos `K`, ni agregar conversiones a ciegas. Examinar firmas reales y verificar por compilación.

La construcción validada y el rechazo de duplicados pueden ser pasos de la computación. Los ejemplos concretos del servicio se documentan en la [extensión de Serviu](idiomatic-serviu.md); revisar su implementación actual antes de copiarla.

## Algebras de capacidad, no repositorios imaginarios

`VSlices.Work.DataAccess` distribuye `PointReader<POINT, ID>`, `PointWriter<POINT>` y `PointRemover<POINT, ID>` (namespace `VSlices.Work.Algebra`). Una Feature declara una interfaz `Algebra` anidada usando solo `HasPoint*` pertinentes; el runtime de módulo la implementa y aporta los contratos concretos. Esto cumple FM011 sin atribuir a cada Feature permisos que no pidió. Son capacidades ejecutables; sus nombres **no garantizan** transacciones, tracking, atomicidad, durabilidad, enumeración ni autorización.

`PointReader.ReadOrDefault` devuelve `OptionT<IO, POINT>`: el resultado `None` expresa ausencia; `.Run().As()` expone `IO<Option<POINT>>` cuando sea necesario. `Read` exige presencia y su implementación predeterminada falla excepcionalmente ante ausencia. No sustituir una semántica por la otra sin una decisión explícita. Ver [Point Algebras](https://github.com/vslices/framework/blob/master/docs/point-algebras.md).

## Antipatrones observados

| Evitar | Preferir | Por qué |
| --- | --- | --- |
| `Fin<Either<Error, Option<A>>>` para un resultado simple | `Eff<ALG, Response>` con éxito nominal y fallo de efecto | No duplicar canales de error |
| `None` para rechazar un ID duplicado | Fallo explícito del efecto | La duplicación no es éxito ni ausencia válida |
| `LiftIO` alrededor de cada operación en un LINQ que ya las compone | `runtime<ALG>()` + operadores LINQ nativos | Menos ceremonia accidental |
| `Repository` o `UnitOfWork` inferidos de `PointReader/Writer` | Solo capacidades observadas | No fabricar garantías |
| CRUD ilustrativo tratado como modelo universal | Definir Features desde el problema y sus invariantes | El ejemplo no es mandato de diseño |
| Laws estructurales tratados como pruebas E2E | Laws **y** pruebas ejecutables | La forma no prueba el comportamiento |

## Cómo validar una modificación

Compilar con la versión efectiva de los paquetes VSlices, ejecutar las Laws aplicables y las pruebas de comportamiento de la operación. Las instrucciones concretas de solución y los filtros de Testcontainers pertenecen a la [extensión de Serviu](idiomatic-serviu.md). No declarar conformidad si la compilación o las pruebas no se ejecutaron; anotar explícitamente qué quedó sin comprobar.

## Fuentes y procedencia

- [Framework: Feature Model](https://github.com/vslices/framework/blob/master/docs/feature-model.md)
- [Framework: Feature Modeling Laws](https://github.com/vslices/framework/blob/master/docs/work/feature-modeling.md)
- [Framework: Point Algebras](https://github.com/vslices/framework/blob/master/docs/point-algebras.md)
- [Framework: Spaces Modeling](https://github.com/vslices/framework/blob/master/docs/spaces/modeling.md)
- [Skill de desarrollo de Spaces (entrada local)](../../.agents/skills/vslices-spaces-development/SKILL.md): consultar su fuente canónica y referencias cuando se creen o modifiquen Spaces; no copiar la Skill ni sustituir los contratos instalados.

Esta guía debe evolucionar desde correcciones **observadas**, preservando el razonamiento y el ejemplo que las motivó. No incorporar convenciones no verificadas solo porque parezcan estilísticamente coherentes.
