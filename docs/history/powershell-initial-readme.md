# SERVIU Publisher

Estado: diseño inicial, 26 de noviembre de 2026. No apto aún para despliegues reales.

## Propósito

Publicar aplicaciones .NET en servidores SERVIU sin generación manual de tokens personales, con selección explícita de versión, ambiente y destino, y diagnóstico accionable.

## Contrato acordado

- Dos scripts independientes: `Publish.ps1` y `Publish-Composition.ps1`.
- Compilación siempre en Release.
- Ambientes ASP.NET Core: Staging (QA) y Production, explícitos y obligatorios.
- Versiones seleccionadas mediante tags Git de la Composition; registrar SHA resuelto y revisiones de dependencias.
- Credenciales temporales separadas de los perfiles, acceso mínimo y revocación al terminar su uso.
- Descubrir aplicaciones desde la Composition original, no duplicar su inventario en el perfil.

## Publicación individual

```powershell
.\Publish.ps1 -ProjectPath .\src\Example.Hosting\Example.Hosting.csproj -DestinationPath D:\Applications\Example -Environment Staging
```

Recibe fuentes locales. Valida proyecto, SDK y destino; ejecuta restore, build Release, publish a staging temporal, deploy y verificación. No conoce perfiles ni tags ni obtiene credenciales GitHub. No modificar el destino si falla la preparación. La estrategia de reemplazo, preservación de configuración y recuperación debe validarse antes de habilitar despliegues reales.

## Publicación grupal

```powershell
.\Publish-Composition.ps1 -Profile account-management -Tag v2.1.0 -Environment Staging
```

Perfiles: landing, ticket-support, account-management, payment-request, endorsment.

Resuelve perfil y tag, obtiene fuentes y dependencias fijadas, descubre aplicaciones publicables, resuelve destinos, valida el conjunto e invoca el publicador individual. La Composition es autoridad sobre pertenencia; el perfil sobre condiciones operacionales; el publicador individual sobre realización.

## Seguridad

No guardar secretos en perfiles, repositorio, argumentos de consola ni logs. La autenticación debe proporcionar credenciales de corta duración, con limpieza y revocación en finally cuando corresponda; la expiración cubre terminaciones abruptas. GitHub App con installation tokens es candidata, no una decisión cerrada. La custodia de la clave persistente y la autenticación NuGet requieren resolución separada. Validar procedencia y protección de tags y dependencias antes de ejecutar código de compilación en servidor. No asumir que un tag es inmutable.

## Diagnóstico

Informar aplicación, ambiente, tag/SHA, etapa, error, orientación, si se modificó el destino y resultado por aplicación. No incluir secretos. Propuesta: modo PlanOnly sin modificación de aplicaciones desplegadas.

## Realización incremental

1. Publicador individual y pruebas sobre destinos desechables.
2. Inspección de las cinco Compositions reales y mecanismo de descubrimiento.
3. Perfiles y orquestación grupal.
4. Autenticación temporal e integración validada en ambiente representativo.

Pendientes: formato de perfiles (JSON candidato), nombres/rutas reales de repositorios y proyectos, destinos por ambiente, IIS y app pools, configuración propia del servidor, recuperación ante fallos, concurrencia, política ante fallo parcial y servicios compartidos, credenciales NuGet y protección de tags. No hay scripts implementados ni despliegues efectuados en este corte.
