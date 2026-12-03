#!/usr/bin/env bash
set -euo pipefail
if [[ "${GITHUB_ACTIONS:-}" != true || "${RUNNER_OS:-}" != Linux ]]; then
  echo "Only disposable Linux CI runners are supported." >&2
  exit 1
fi
password="Aa1!$(openssl rand -hex 18)"
echo "::add-mask::$password"
container="publisher-sql-${GITHUB_RUN_ID}-${GITHUB_RUN_ATTEMPT}"
trap 'docker rm -f "$container" >/dev/null 2>&1 || true' EXIT
docker run -d --name "$container" -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=$password" -p 127.0.0.1:14333:1433 mcr.microsoft.com/mssql/server:2022-latest >/dev/null
ready=false
for attempt in $(seq 1 60); do
  if docker exec -e "SQLCMDPASSWORD=$password" "$container" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -Q 'SELECT 1' >/dev/null 2>&1; then
    ready=true
    break
  fi
  sleep 2
done
if [[ "$ready" != true ]]; then echo "Disposable SQL Server did not become ready." >&2; exit 1; fi
export APP_PUBLISHER_TEST_SQL=true
export APP_PUBLISHER_TEST_SQL_CONNECTION="Server=127.0.0.1,14333;Database=master;User ID=sa;Password=$password;Encrypt=True;TrustServerCertificate=True;Pooling=False"
dotnet run --project tests/Publisher.RegressionTests -c Release --no-build
