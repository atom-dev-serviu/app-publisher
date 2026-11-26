# syntax=docker/dockerfile:1.10
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY . .
# The consumer provides a BuildKit secret with NuGet's source-credential syntax.
# Do not use ARG/ENV for the PAT: those can persist in image metadata or history.
RUN --mount=type=secret,id=serviu_nuget_credentials,env=NuGetPackageSourceCredentials_serviu_private,required=true \
    dotnet publish src/Templates.Hosting/Templates.Hosting.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Templates.Hosting.dll"]
