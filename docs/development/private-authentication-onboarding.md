# Onboarding — paquetes privados de Authentication de Serviu

Esta guía prepara el entorno de **cada desarrollador** que necesite compilar `atom-dev-serviu/template-service` o un servicio derivado que consuma el feed privado. **El token de GitHub es una credencial de descarga NuGet; no es un token SSO, no autentica usuarios del servicio y no configura el keyring.**

## Qué paquetes se consumen

Los cuatro paquetes se publicaron desde [`atom-dev-serviu/auth-dependency`](https://github.com/atom-dev-serviu/auth-dependency) en el [release `v0.1.0-preview.1`](https://github.com/atom-dev-serviu/auth-dependency/releases/tag/v0.1.0-preview.1) (workflow de publicación aprobado). La fuente es:

```text
https://nuget.pkg.github.com/atom-dev-serviu/index.json
```

| Paquete privado | Versión | Responsabilidad |
| --- | --- | --- |
| `Authentication.Spaces` | `0.1.0-preview.1` | Identidad Serviu, referencia de cuenta y grants |
| `Authentication.Work` | `0.1.0-preview.1` | Frontera de distribución hacia el contrato público VSlices Work Authentication |
| `Authentication.Grounding` | `0.1.0-preview.1` | Interpretación de principal y claims Serviu |
| `Authentication.Hosting` | `0.1.0-preview.1` | Registro de cookie, lector de contexto y políticas de Hosting |

En el template, `Templates.Work` referencia `Authentication.Work` y `Templates.Hosting` referencia `Authentication.Hosting`; este último trae transitivamente `Authentication.Grounding` y `Authentication.Spaces`. **No se duplican** las referencias en proyectos que no usan directamente esos contratos. Los paquetes públicos `VSlices.*.Authentication` pertenecen a NuGet.org y permanecen en `0.6.0-preview.2`.

El `NuGet.Config` versionado incluye **solo las URL públicas de las fuentes y una asignación de orígenes**: los cuatro IDs privados se resuelven únicamente en `serviu_private`; otros paquetes, en NuGet.org. **No contiene usuarios, contraseñas ni tokens.** No lo edites para insertar credenciales.

## Paso 1. Verificar acceso individual

1. Inicia sesión en GitHub con **tu propia cuenta** y comprueba que tienes permiso de lectura sobre los paquetes privados de `atom-dev-serviu`. La existencia de un PAT **no concede acceso** si la organización no te lo ha asignado.
2. Entra a [GitHub → Settings → Developer settings → Personal access tokens → Tokens (classic)](https://github.com/settings/tokens) y selecciona **Generate new token (classic)**. No es un *fine-grained token*.
3. Ponle un nombre identificable (por ejemplo, `serviu-nuget-read`), selecciona una expiración breve conforme a la política de tu equipo y habilita **solo `read:packages`** como alcance de paquetes. No marques `write:packages`, `delete:packages` ni otros permisos de más por rutina. Si una política organizacional exige algún permiso adicional, debe justificarse y aprobarse antes.
4. Genera el token, cópialo **una sola vez** a tu gestor de contraseñas y no lo publiques en tickets, mensajes, capturas, logs, commits o archivos del proyecto.
5. Si la organización utiliza SAML SSO y GitHub solicita autorización del PAT, haz **Configure SSO → Authorize** para la organización correspondiente. Un token con `read:packages` no reemplaza la pertenencia ni esa autorización.

Referencia de GitHub: [autenticación NuGet de GitHub Packages](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry) y [permisos de paquetes](https://docs.github.com/en/packages/learn-github-packages/about-permissions-for-github-packages).

## Paso 2. Proporcionar las credenciales solo en la sesión local

NuGet reconoce la variable `NuGetPackageSourceCredentials_serviu_private` con el formato `Username=...;Password=...;ValidAuthenticationTypes=Basic`. El sufijo **`serviu_private`** debe coincidir exactamente con el identificador de fuente de `NuGet.Config`.

### PowerShell (Windows, recomendado para Serviu)

Abre PowerShell **desde la raíz del servicio**, ejecuta lo siguiente y proporciona el PAT mediante el diálogo de entrada oculta. El token queda en una variable de entorno del proceso y sus subprocesos durante esa sesión; no se escribe en `NuGet.Config`.

```powershell
$githubUser = Read-Host "Usuario de GitHub"
$securePat = Read-Host "PAT classic (read:packages)" -AsSecureString
$plainPat = [System.Net.NetworkCredential]::new("", $securePat).Password
$env:NuGetPackageSourceCredentials_serviu_private = "Username=$githubUser;Password=$plainPat;ValidAuthenticationTypes=Basic"
Remove-Variable plainPat, securePat -ErrorAction SilentlyContinue

dotnet restore Templates.sln
dotnet build Templates.sln -c Release --no-restore

# Cuando termines de usar los paquetes privados:
Remove-Item Env:\NuGetPackageSourceCredentials_serviu_private
```

Si renombraste la plantilla, usa el nombre real de tu solución. Eliminar la variable de entorno no borra paquetes previamente descargados de la caché global de NuGet; para revisar permisos reales considera una restauración con caché aislada.

### Bash (Linux/macOS)

```bash
read -r -p "Usuario de GitHub: " gh_user
read -r -s -p "PAT classic (read:packages): " gh_pat
printf '\n'
export NuGetPackageSourceCredentials_serviu_private="Username=$gh_user;Password=$gh_pat;ValidAuthenticationTypes=Basic"
unset gh_pat gh_user

dotnet restore Templates.sln
dotnet build Templates.sln -c Release --no-restore

# Al acabar, elimina la credencial de esta shell:
unset NuGetPackageSourceCredentials_serviu_private
```

**Limitación deliberada:** las variables de entorno contienen el PAT en texto legible mientras el proceso está activo, por lo que deben utilizarse en una sesión controlada. No uses `setx`, no las guardes en perfiles de PowerShell/Bash ni las imprimas. Para instalaciones persistentes consulta un administrador de credenciales compatible con NuGet y políticas de tu equipo. Evita `dotnet nuget add source --password ... --store-password-in-clear-text` como onboarding predeterminado: persistiría el PAT en texto legible y podría exponerlo en el historial de comandos.

### Desarrollo con Docker

El `Dockerfile` requiere un **secreto de BuildKit** para restaurar paquetes privados sin escribir credenciales en capas, argumentos o variables de la imagen. Con la variable del paso anterior activa:

```bash
docker buildx build \
  --secret id=serviu_nuget_credentials,env=NuGetPackageSourceCredentials_serviu_private \
  --load -t serviu-service-template .
```

Si el secreto no existe, el build falla expresamente. El secreto se monta exclusivamente durante `dotnet publish`; no es el token SSO de la aplicación. Requiere una versión de Docker/BuildKit que admita secretos de `RUN --mount` en forma de variable de entorno.

## Paso 3. Validar antes de desarrollar

```bash
dotnet restore Templates.sln
dotnet build Templates.sln -c Release --no-restore
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj \
  -c Release --no-build -- --filter-not-trait "Category=SqlServer"
```

Con Docker y SQL Server/Testcontainers disponibles:

```bash
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj \
  -c Release -- --filter-trait "Category=SqlServer"
```

Además, la nueva `ReadAuthenticationContext` observa el `AuthenticationContext` mediante `AuthenticationContextReader` de Work; sus pruebas distinguen `Unauthenticated`, `Rejected` y fallo técnico sin fabricar identidad. La ruta `/healthz` sigue abierta para diagnóstico; `/internal/items` y `/internal/authentication/context` requieren una cookie autenticada y **una identidad Serviu reconocible**. Se responde con 401/403 ante falta de autenticación o autorización; ninguna ruta emite una cookie.

## GitHub Actions: acceso sin PAT personales

Para CI y el empaquetado Windows, los workflows usan `permissions: packages: read` y la variable `NuGetPackageSourceCredentials_serviu_private` **derivada del `GITHUB_TOKEN` efímero del job**. **Cada uno de los cuatro paquetes debe otorgar a `atom-dev-serviu/template-service` acceso de lectura desde sus ajustes de GitHub Packages → Manage Actions access.** Si la cuenta/organización hereda permisos u otra política de Packages, verificarla en la UI correspondiente; la pertenencia a la misma organización no demuestra el permiso.

Este ajuste de permisos de paquetes **requiere una persona autorizada**: no se crea automáticamente por modificar el YAML del consumidor. El repositorio que se derive del template deberá recibir sus propios permisos sobre los cuatro paquetes. No sustituir la falta de permisos por un PAT personal embebido en CI, ni desactivar la fuente privada.

**Cuidado con forks y PRs externos:** conceder a un repositorio acceso de lectura a paquetes privados exige revisar el modelo de confianza de sus workflows y sus colaboradores. GitHub advierte que el acceso concedido a repositorios públicos puede propagarse hacia sus forks; aplicar controles organizacionales antes de autorizar repositorios consumidores.

## Keyring SSO y despliegue son otro problema

**PAT de GitHub ≠ cookie Serviu ≠ llave de Data Protection.** `Authentication.Hosting` registra el lector y el esquema de cookie SSO, pero Account Service sigue siendo el emisor. El template fija el `ApplicationName` de Data Protection y el nombre/esquema de cookie; **no provee la persistencia del keyring ni sus certificados**. Para reconocer una cookie real de Accounts entre hosts hace falta compartir el keyring autorizado, esquema, nombre, dominios/path y demás parámetros de transporte. Cada servicio debe configurarlos siguiendo la autoridad de Accounts; la configuración local por defecto no demuestra SSO compartido.

La plantilla exige una **identidad Serviu reconocible** para sus endpoints de ejemplo, pero no define políticas de roles ni autorización por recurso para `Item`; por tanto **no es una autorización de negocio suficiente para producción**.

La ruta manual de despliegue remoto en Railway queda detenida explícitamente hasta disponer de un mecanismo seguro y verificado para entregar el secreto NuGet al **build remoto** (el `railway up` actual no lo reenvía). No usar `ARG`, `ENV` permanente ni publicar un `NuGet.Config` con credenciales como solución rápida. El workflow de publicación Windows usa `GITHUB_TOKEN` y necesita que GitHub Packages le conceda el acceso indicado arriba.

## Diagnóstico rápido

| Síntoma | Verificar |
| --- | --- |
| `401 Unauthorized` o `403 Forbidden` durante `dotnet restore` | PAT classic vigente, `read:packages`, autorización SSO si aplica, usuario con acceso al paquete, nombre exacto de la variable |
| `NU1101` / paquete privado no encontrado | Versión `0.1.0-preview.1`, feed `atom-dev-serviu`, fuente `serviu_private` y package source mapping |
| `dotnet restore` funciona localmente, falla en CI | En cada paquete: **Manage Actions access** concedido al repo; permisos `packages: read` del job |
| El contenedor no compila | Secreto BuildKit `serviu_nuget_credentials` suministrado, no disponible por defecto en builds remotos |
| El servicio inicia pero rechaza cookie real | Keyring/certificados Data Protection, esquema, nombre, dominio/path, expiración y procedencia de la cookie; **no** es un error del PAT NuGet |
| El endpoint devuelve 403 con cookie | Verificar que el principal contenga exactamente una identidad autenticada transformable a `ServiuIdentity` y revisar políticas del recurso |

**Revocación:** ante sospecha de exposición, revoca inmediatamente el PAT en GitHub, crea uno nuevo y cierra cualquier sesión que lo haya heredado. No reutilices tokens personales en CI o dispositivos ajenos.

## Fuentes

- [Contrato y publicación de Authentication propietario](https://github.com/atom-dev-serviu/auth-dependency/blob/main/docs/private-authentication-packages.md).
- [GitHub Packages — autenticación NuGet](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry).
- [GitHub Packages — permisos y acceso de Actions](https://docs.github.com/en/packages/learn-github-packages/configuring-a-packages-access-control-and-visibility).
- [Microsoft NuGet — credenciales de fuentes](https://learn.microsoft.com/en-us/nuget/consume-packages/consuming-packages-authenticated-feeds).
- [Microsoft NuGet — mapeo de fuentes](https://learn.microsoft.com/en-us/nuget/consume-packages/package-source-mapping).
