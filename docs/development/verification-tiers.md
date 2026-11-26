# Tres niveles de verificación para desarrollo inferencial

La ejecución determina el nivel por **rama de destino** del Pull Request y por rama en pushes. No acepta que una rama `infer/*` eluda integración enviando directamente un PR a `main`.

| Contexto de ejecución | Nivel | Comprobaciones |
| --- | --- | --- |
| `infer/<feature>` (push o PR dirigido allí) | 1 — build | restore + compilación Release de toda la solución |
| `test/<feature>` (push o PR dirigido allí) | 2 — fast | Nivel 1 + suite rápida (Laws, pruebas semánticas, Features, HTTP in-process y adaptadores en memoria) |
| `verify/<feature>` (push o PR dirigido allí) | 3 — integration | Nivel 2 + Docker/Testcontainers/SQL Server + publicación local de Hosting |
| `main` (push o PR dirigido allí) | 3 — integration | Las mismas verificaciones exhaustivas, con independencia de la rama fuente |
| Rama desconocida en un PR, o despacho manual sin override | 3 — integration | No bajar silenciosamente el nivel ante una convención nueva |

El evento `workflow_dispatch` permite ejecutar explícitamente `build`, `fast` o `integration` para diagnóstico manual; **no** disminuye los requisitos de un PR a `main`. Los jobs de release conservan su verificación completa e independiente.

## Transición de ramas recomendada

```text
infer/feature  --build-->  test/feature  --fast-->  verify/feature
                                             --integrated--> main
```

No es un mecanismo de promoción automática ni establece todavía restricciones de GitHub Branch Protection. **Configurar como required check `Verify service` / `Verify service` (job) en `main`**, y proteger la rama: los nombres no sustituyen las reglas de protección y una workflow manual no certifica una PR por sí sola. Con configuración externa de Branch Protection, la CI de un PR a `main` impone siempre nivel 3.

## Incrementar las garantías de las pruebas rápidas

Una suite rápida debe detectar errores semánticos y de contrato sin necesidad de SQL Server ni servicios remotos. Al implementar cada comportamiento, escribir primero contra **Spaces/Work y puertos**, con pruebas de ambas polaridades:

- **Spaces:** `Transform` acepta los casos válidos y rechaza inválidos; `Evolve` preserva identidad y estado anterior, acepta transiciones válidas y rechaza prohibidas; comprobar igualdad semántica, exhaustividad de `MaintainedSpace.All` y no aceptación de estados representables pero inválidos.
- **Features:** exigir las Modeling Laws y pruebas con álgebra falsa/determinista: éxito, rechazo por permisos, datos ausentes, servicio externo indisponible, validación de versión/estado esperado, efectos omitidos en fallo y ejecución exactamente una vez cuando procede.
- **Adaptadores en memoria:** concurrencia con intentos simultáneos, unicidad, idempotencia dentro del proceso, persistencia coherente de estado e historial, y verificación del port contract. No presentar esto como prueba de transacciones ni de durabilidad SQL.
- **HTTP en proceso:** `WebApplicationFactory` con autenticación controlada, 401/403, contratos de entrada/salida y datos arbitrarios del solicitante no promovidos a hechos confiables. Ninguna red ni DB externa requerida.
- **Integración (nivel 3):** conservar comprobaciones de constraints, rollback, concurrencia multinodo o SQL, replay después de reinicio, migraciones reales y compatibilidad del proveedor. Los tests rápidos anticipan escenarios, pero **no certifican infraestructura**.

Para una nueva funcionalidad: formular *reglas/contraejemplos* antes de modificar implementación; añadir la prueba rápida más próxima a su autoridad semántica; conservar **solo** las propiedades que requieren componentes reales en la suite de integración. Si la implementación revela un vacío en Skill o Law, registrar el caso concreto para revisión; no añadir Laws globales a partir de una única preferencia arquitectónica.

Comandos locales equivalentes:

```bash
dotnet restore Templates.sln
dotnet build Templates.sln -c Release --no-restore
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release --no-build -- --filter-not-trait "Category=SqlServer"
dotnet run --project tests/Templates.RegressionTests/Templates.RegressionTests.csproj -c Release --no-build -- --filter-trait "Category=SqlServer"
```
