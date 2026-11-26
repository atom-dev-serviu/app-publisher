# Agent instructions — template-service

Lee primero [README.md](README.md), [desarrollo idiomático con VSlices](docs/development/idiomatic-vslices.md), su [extensión para Serviu](docs/development/idiomatic-serviu.md) y [docs/architecture/README.md](docs/architecture/README.md). Las decisiones de Serviu **extienden** el modelo general; no redefinen los contratos del Framework.

## Contrato de trabajo
- Esta plantilla demuestra una arquitectura **de servicio**; no contiene Views, BFF ni Queries de producto.
- Preserva la dirección de dependencias: Spaces independiente; Work depende de Spaces; Grounding depende de Work; Hosting compone Grounding.
- Cada Feature reside en un archivo propio, declara una interfaz pública anidada `Algebra` con las capacidades mínimas requeridas y utiliza `Feature<F, F.Algebra, Request, Response>` con `Eff<F.Algebra, Response> Get(Request)` y Response de construcción privada mediante `NewResponse`, sin `ServiceFeature`, `ProductFeature`, claims o roles; los adaptadores concretos no deben definir invariantes semánticas.
- No convertir el CRUD ilustrativo en una regla universal para todos los servicios.
- Antes de introducir APIs VSlices, contrastar versión instalada, implementación y tests con las fuentes propietarias.
- **Al desarrollar o revisar Spaces**, cargar primero la entrada local [vslices-spaces-development](.agents/skills/vslices-spaces-development/SKILL.md); esta exige consultar la [Skill canónica](https://github.com/vslices/framework/blob/master/.agents/skills/vslices-spaces-development/SKILL.md) y sus referencias aplicables en Framework. La entrada local no reemplaza la guía propietaria ni modifica la autoridad de la versión instalada. Si el agente no descubre Skills automáticamente, abrir el archivo local expresamente; si no se puede consultar el upstream, declararlo y no presumir que la Skill se cargó.
- Al crear o migrar Features, consultar las Skills propietarias de Framework [vslices-feature-development](https://github.com/vslices/framework/blob/v0.6.0-preview.2/.agents/skills/vslices-feature-development/SKILL.md) y [language-ext-development](https://github.com/vslices/framework/blob/v0.6.0-preview.2/.agents/skills/language-ext-development/SKILL.md) con sus referencias aplicables, priorizando los contratos ejecutables de la versión instalada ante ejemplos antiguos.
- Al crear o modificar Features, ejecutar `FeatureModelingLawsTests` (FM001–FM011, con FM007 retirada y FM011 exigiendo álgebra propia). Las Laws no verifican ejecución, autorización ni persistencia.
- Los Responses representan éxito semántico: no empaquetar `Either<Error, Option<A>>` para duplicar el estado de fallo de `Eff`. Rechazos esperados de Create/Update pertenecen a `Eff<RT, Response>.Fail(Error)` (o al `Prelude.Fail(Error)` inferido). Usar `Option.None` solo cuando sea un resultado exitoso con significado propio; no restablecer excepciones de negocio por conveniencia.
- La plantilla apunta a `VSlices.Spaces`, `VSlices.Work` y `VSlices.Work.DataAccess` en `0.6.0-preview.2`. `Point*` y `HasPoint*` pertenecen al paquete `VSlices.Work.DataAccess` y al namespace `VSlices.Work.Algebra`. Verificar publicación, restore/build/test y Laws FM011/SM008 antes de declarar compatibilidad.
- Al crear o extender definiciones dentro de `Templates.Spaces.Definitions`, implementar `DiscreteSpace<SELF>` (SM008), revisar su igualdad semántica, seguir la Skill canónica y ejecutar `SpacesModelingLawsTests`; los diagnósticos implementados por la versión instalada apuntan a [la justificación canónica](https://github.com/vslices/framework/blob/master/docs/spaces/modeling.md). No duplicar las Laws en el consumidor.
- El Hosting de ejemplo registra un lector de cookie Serviu y exige identidad reconocible en rutas `/internal/*`, pero **no** configura el keyring SSO compartido ni políticas de autorización de negocio; no declarar seguridad productiva ni equivalencia con bearer interservicio.
- Al consumir `Authentication.Work`/`Authentication.Hosting` privados, leer primero [onboarding](docs/development/private-authentication-onboarding.md). PAT classic por desarrollador (`read:packages`), fuentes NuGet versionadas sin credenciales y `GITHUB_TOKEN` para CI solamente si cada paquete concede acceso de Actions al repositorio. Nunca registrar credenciales en Git, logs, build args, variables de imagen ni documentación.
- Rechazar nuevos despliegues públicos sin autenticación/autorización efectiva. Claims de Feature no sustituyen controles de transporte.
- No agregar flujos de negocio ni contratos del orquestador de Refrendación: esas decisiones se resuelven en sus propietarios.
- Verificar `dotnet restore`, `dotnet build`, `dotnet test` y registrar resultados reales; no declarar pruebas aprobadas sin ejecución.
- Trabajar en ramas y PRs; registrar migraciones de paquetes y cambios de arquitectura con evidencia.
- Para actualizar un servicio existente o preparar un nuevo tag de esta plantilla, consultar [UPGRADING.md](UPGRADING.md): separar migración incremental de reemplazo destructivo, conservar personalizaciones y verificar las Laws contra la versión NuGet instalada.

## Fuentes de autoridad
- Semántica Framework: https://github.com/vslices/framework
- Suite: https://github.com/vslices/vslices-suite
- Tooling/VSIR: https://github.com/vslices/tooling y https://github.com/vslices/intermediate-representation
- Aplicación de solución Serviu: https://github.com/the-alive-lab/vslices/blob/main/products/framework/service-product-nexus.md
- Comportamiento ejecutable de referencia: https://github.com/atom-dev-serviu/ticket-service

Un repositorio de ejemplo no se convierte automáticamente en autoridad conceptual.

## Verificación progresiva (infer / test / verify)

Leer [los tres niveles de verificación](docs/development/verification-tiers.md). En `infer/<feature>` basta compilar; antes de avanzar a `test/<feature>` introducir o extender pruebas rápidas de `Transform/Evolve`, equivalencia, selección cerrada, Features con algebras falsas, invariantes de adaptadores en memoria, concurrencia local y HTTP in-process. No sustituir estas pruebas por solo Modeling Laws ni dejar todos los negativos para E2E. En `verify/<feature>` ejecutar además Testcontainers/SQL real, rollback, integridad y publicación. Una PR hacia `main` debe pasar siempre las tres etapas, cualquiera sea la rama fuente. Proteger `main` con un check requerido en GitHub; la política CI por sí sola no constituye una barrera contra administradores con permisos de bypass.
