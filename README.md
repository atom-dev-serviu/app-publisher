# SERVIU Publisher

Nueva realización VSlices/C# de la herramienta de publicación coordinada. Estado: bootstrap CLI; no realiza despliegues.

## Fuentes vigentes

- [Levantamiento de Alcance](docs/behavior-matrix-review.md)
- [Decisión tecnológica](docs/decisions/001-powershell-to-vslices-csharp.md)
- [Corte 01 — Landing](docs/scope/cut-01-landing-initial-installation.md)
- [Continuidad con PowerShell](docs/history/README.md)

## Ejecutar el bootstrap

```powershell
dotnet run --project src/Serviu.Publisher.Cli -c Release -- --help
dotnet run --project src/Serviu.Publisher.Cli -c Release -- scope
dotnet publish src/Serviu.Publisher.Cli -c Release -r win-x64 --self-contained true -o artifacts/publisher
.\artifacts\publisher\serviu-publisher.exe scope
```

Requiere SDK .NET 10 para construir. El proyecto CLI no consume aún APIs VSlices ni paquetes privados; no implementa planificación, autenticación ni publicación. Los comandos desconocidos devuelven código 2 sin efectos. No confundir el ejemplo HTTP de la plantilla con el producto Publisher. La solución y CI heredadas aún requieren adaptación al nuevo tipo de aplicación.

## Referencia histórica de la plantilla de servicio

El texto siguiente conserva las instrucciones del template; no define el alcance ni los requisitos del Publisher.

# VSlices Service Template

Plantilla inicial para servicios de Serviu con .NET 10 y VSlices. La verificación efectiva del commit debe consultarse en GitHub Actions.

## Proyectos
- `Templates.Spaces`: valores y transformaciones; adopta VSlices `0.6.0-preview.2` y ejecuta las Laws de la versión VSlices instalada; para nuevos modelos, consultar la Skill `vslices-spaces-development`.
- `Templates.Work`: módulo `Items/` con `ItemAlgebra` y cuatro Features en `Items/Features/`; `Eff<Algebra, Response> Get(Request)` y cada Feature con interfaz `Algebra` propia (FM011); `ItemAlgebra` compone el runtime con `PointReader`/`PointWriter`/`PointRemover` del paquete `VSlices.Work.DataAccess`.
- `Templates.Grounding`: adaptadores alternativos **en memoria** y **EF Core SQL Server**.
- `Templates.Hosting`: HTTP de demostración y runtime, ahora con cookie Serviu reconocible y autorización de sesión para rutas `/internal/*`. No emite cookies y no reemplaza una política de autorización de negocio.
- `Templates.RegressionTests`: **xUnit v3 4.0.2**, runner Microsoft Testing Platform, pruebas rápidas y SQL Server/Testcontainers.

La prueba `FeatureModelingLawsTests` comprueba los contratos nominales FM001–FM011 (FM007 retirada) en las cuatro Features de `Item`. Los Responses representan únicamente éxito; el rechazo de operaciones (como un ID duplicado en `CreateItem`) utiliza el canal de fallo de `Eff`, observado como `Fin<Response>`. `ReadItem` conserva la semántica de presencia obligatoria del Framework.

La prueba `SpacesModelingLawsTests` ejecuta las Laws disponibles en la versión instalada de Framework sobre cada definición de `Templates.Spaces.Definitions` y remite al [documento de modelado de Spaces](https://github.com/vslices/framework/blob/master/docs/spaces/modeling.md) si detecta una infracción. Además, las regresiones de `Item` prueban la validez de transiciones `Evolve(old, @new)`, incluida la preservación de identidad, y la igualdad semántica exigida por SM008.

## Paquetes privados de Authentication — onboarding obligatorio

Además de los paquetes públicos VSlices `0.6.0-preview.2`, esta plantilla consume **`Authentication.Work` y `Authentication.Hosting` en `0.1.0-preview.1`**, con `Authentication.Spaces` y `Authentication.Grounding` transitivos. Se descargan del feed privado `https://nuget.pkg.github.com/atom-dev-serviu/index.json`.

**Antes del primer `dotnet restore`, cada desarrollador debe crear su propio PAT GitHub (classic) con `read:packages`**, tener acceso de lectura a los paquetes y configurar las credenciales temporalmente en su shell. El `NuGet.Config` del repo contiene fuentes y source mapping, **sin secretos**. Sigue [Onboarding de Authentication (PAT classic, PowerShell, Bash y CI)](docs/development/private-authentication-onboarding.md). No compartas tu token ni lo incluyas en `NuGet.Config`.

En GitHub Actions, la plantilla usa `GITHUB_TOKEN` con `packages: read` **después de que cada paquete privado conceda acceso al repositorio en Manage Actions access**. Es una configuración externa que debe verificarse antes del siguiente release.

## Verificación local

```bash
dotnet restore Templates.sln
dotnet build Templates.sln -c Release
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release --no-build -- --filter-not-trait "Category=SqlServer"
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release --no-build -- --filter-trait "Category=SqlServer"
```

La última prueba requiere Docker. La CI ahora tiene tres niveles condicionados por rama: `infer/*` compila, `test/*` compila y ejecuta tests rápidos, `verify/*` y las PR hacia `main` añaden integración con SQL Server/Testcontainers y publicación de Hosting. Consulta [política de verificación progresiva](docs/development/verification-tiers.md). La ruta de PR hacia `main` siempre exige el nivel máximo. Se utiliza el runner ejecutable de xUnit v3 con Microsoft Testing Platform, no filtros VSTest de xUnit v2.

## Storage

Sin `ConnectionStrings__Database`, Hosting utiliza un repositorio de memoria volátil solo para demostración. Si se proporciona `ConnectionStrings__Database`, Hosting utiliza EF Core SQL Server.

**Importante:** el host no crea ni migra bases automáticamente. El esquema de las pruebas de integración se genera con `EnsureCreatedAsync` **exclusivamente contra SQL Server efímero de Testcontainers**. En proyectos reales, crear migraciones EF versionadas, estrategia de despliegue y supervisión antes de aplicar cambios de esquema.

## Contenedor

```bash
docker buildx build \
  --secret id=serviu_nuget_credentials,env=NuGetPackageSourceCredentials_serviu_private \
  --load -t serviu-service-template .
docker run --rm -p 8080:8080 serviu-service-template
```

El HTTP exige cookie Serviu e identidad reconocible para `/internal/items` (sin sesión → 401; principal no admitido → 403); `/healthz` permanece disponible sin cookie. **El template no configura el keyring SSO compartido ni autorización por recurso**, de modo que no valida interoperabilidad con Accounts ni es productivo por defecto. El PAT NuGet solo sirve para descargar paquetes y no autentica al usuario ante la aplicación.


## Despliegue manual de referencia en Railway

[`railway-staging-manual-deploy.yml`](.github/workflows/railway-staging-manual-deploy.yml) replica el procedimiento manual de `ticket-service` e `identity-service`: se invoca desde `main`, exige el SHA exacto de `main`, una confirmación explícita y utiliza el environment protegido `qa-internal` y el secret `SERVIU_QA_RAILWAY_TOKEN`.

Como no existe un Railway Service asignado al template, el workflow recibe temporalmente **`service_id`** como entrada (UUID del servicio de destino). Un *Service ID* identifica el servicio existente; no es un *Deployment ID*, que identifica una ejecución concreta. El proyecto `serviu-deploy` y el ambiente `staging` son los mismos de los servicios de referencia. El workflow no crea recursos en Railway, no despliega automáticamente al hacer push y no requiere submódulos privados.

**Advertencia operativa:** este workflow detiene el despliegue remoto hasta que exista un mecanismo seguro y validado para proporcionar las credenciales del feed privado durante el build remoto. `railway up` no reenvía el secreto BuildKit del Dockerfile. No incrustes un PAT en argumentos/capas de Docker ni intentes desplegar sin keyring SSO compartido y autorización de negocio.


## Entrega de archivos para Serviu (Windows)

[`serviu-windows-release.yml`](.github/workflows/serviu-windows-release.yml) se ejecuta **cuando se publica un GitHub Release** con un tag como `v0.1.0` o `v0.1.0-preview.1`. No publica automáticamente cada push ni instala el servicio en Serviu. El tag debe apuntar a un commit incluido en el historial de `main`.

El flujo verifica las regresiones rápidas y SQL Server/Testcontainers, y empaqueta `Templates.Hosting` con el equivalente no interactivo del perfil Visual Studio `FolderProfile.pubxml` suministrado para este template:

```bash
dotnet publish src/Templates.Hosting/Templates.Hosting.csproj \
  -c Release -f net10.0 -r win-x64 --self-contained true \
  -p:PublishReadyToRun=false -o artifacts/serviu/win-x64
```

Se entrega un `Templates.Hosting-<tag>-win-x64-self-contained.zip` y su `.sha256` tanto en **Assets del GitHub Release** como en **GitHub Actions Artifacts** (retención de 90 días). El ZIP contiene los archivos publicados en su raíz. No incluye scripts de instalación ni realiza despliegues automáticos en IIS. Las propiedades del perfil que corresponden a interacción de Visual Studio (abrir sitio al publicar) o limpieza de un destino existente no aplican a este empaquetado aislado. Para publicar no se necesitan credenciales de servidores Serviu.

**Antes de instalar:** configurar IIS o el hosting correspondiente, keyring/certificados compartidos con Account Service, cookie/SSO, políticas de acceso a los recursos, cadenas de conexión y estrategia de migración. La validación de una sesión de cookie no equivale a autorización suficiente para exponer un servicio real.

## Documentación

- [Instrucciones para agentes](AGENTS.md)
- [Skill local de descubrimiento para Spaces](.agents/skills/vslices-spaces-development/SKILL.md) (remite a la Skill propietaria de Framework)
- [Arquitectura](docs/architecture/README.md)
- [Guía de actualización para servicios existentes y nuevas versiones de la plantilla](UPGRADING.md)
- [Onboarding de paquetes privados Authentication con PAT classic](docs/development/private-authentication-onboarding.md)
- [Migración a VSlices 0.6.0-preview.2 e informe de modelado](docs/development/vslices-0.6.0-preview.2-migration.md)
- [xUnit v3 + Microsoft Testing Platform](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform)
- [VSlices Framework](https://github.com/vslices/framework)
- [Arquitectura Servicio, Producto y Composition](https://github.com/the-alive-lab/vslices/blob/main/products/framework/service-product-nexus.md)

No se agregan `RESPONSIBILITIES.md`, submódulos ni dependencias ajenas al ejemplo.

## Actualizar un servicio existente

**No uses `switch-template-version.py --apply` para migrar un servicio ya personalizado.** El script reemplaza el árbol versionado y puede eliminar código propio. Para actualizar los paquetes, los contratos FM011/SM008 y las pruebas, sigue la [guía de actualización incremental](UPGRADING.md) y registra las verificaciones reales del servicio.

La siguiente versión **de esta plantilla** incorporará VSlices `0.6.0-preview.2` y Authentication privado `0.1.0-preview.1`; el número del tag de la plantilla es independiente del de NuGet y se define al publicar el GitHub Release.

## Crear un servicio desde la plantilla

Después de usar **Use this template** en GitHub, estos scripts deben ejecutarse desde la raíz del repositorio generado (requieren Python 3 y Git).

**Renombrar** el texto literal `Template` (incluidos nombres de proyectos y rutas):

```bash
python3 scripts/rename-template.py Folder          # vista previa
python3 scripts/rename-template.py Folder --apply  # aplica y crea commit
```

Ejemplo: `Templates.Work` pasa a `Folders.Work`. El reemplazo distingue mayúsculas; `template` no se cambia. No se modifican archivos binarios, ignorados ni el directorio `scripts/`.

**Seleccionar otra versión publicada** después de crear el repositorio:

```bash
python3 scripts/switch-template-version.py v0.1.0          # vista previa del diff
python3 scripts/switch-template-version.py v0.1.0 --apply  # REEMPLAZO DESTRUCTIVO y commit automático
python3 scripts/rename-template.py Folder --apply         # renombrar DESPUÉS de elegir la versión
```

**PELIGRO: NO ES UNA ACTUALIZACIÓN INCREMENTAL.** El segundo script reemplaza **todo el contenido versionado** por el árbol del tag especificado de `atom-dev-serviu/template-service`: elimina cambios del servicio (código, workflows, documentación, configuraciones y el renombrado previo) que no existan en el tag. No conserva personalizaciones. Exige árbol limpio, permite previsualizar, protege el repositorio fuente, crea una rama local `backup/before-template-switch-...` antes de modificar y crea un commit con el SHA fuente y la referencia al respaldo. No hace push automáticamente. Conserva `.git` y archivos ignorados. Los tags deben existir y ser accesibles con credenciales Git; comprobar su SHA antes de aplicar.

**Si se selecciona un tag antiguo, el propio script puede desaparecer después del reemplazo.** Guardar la referencia al commit de respaldo si se necesita deshacer. Recomendación: elegir versión **antes** de ejecutar el renombrado y cualquier desarrollo propio.

Las versiones de la plantilla son independientes de la versión de los paquetes VSlices. El botón **Use this template** copia la rama predeterminada, no permite seleccionar tags; el script anterior habilita esa selección de forma explícita.
