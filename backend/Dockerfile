# Teslim imajları: api ve migrate hedefleri. Bağlam backend/ klasörüdür.
FROM mcr.microsoft.com/dotnet/sdk:10.0.404-noble@sha256:8c6edfb26c85153f236d26efebd9ad349aec403583f343f201ee67838b23658d AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY . .
RUN dotnet publish src/PaySync.Api -c Release -o /out/api --nologo -p:UseAppHost=false
# Bundle ASP.NET Core framework'üne bağlıdır (başlangıç projesi Web SDK); migrate hedefi de aspnet imajını kullanır.
RUN dotnet tool restore && dotnet ef migrations bundle --project src/PaySync.Infrastructure --output /out/efbundle

FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble@sha256:8f53668f73aeeaa7a97b2306c11c982889bbb9e2f30f2054e791ebc42658aa1c AS migrate
WORKDIR /app
COPY --from=build /out/efbundle .
USER 1654:1654
ENTRYPOINT ["/app/efbundle"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble@sha256:8f53668f73aeeaa7a97b2306c11c982889bbb9e2f30f2054e791ebc42658aa1c AS api
ENV ASPNETCORE_ENVIRONMENT=Production DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /app
COPY --from=build /out/api .
COPY --chmod=0555 scripts/release-create-admin.sh /app/create-admin.sh
USER 1654:1654
EXPOSE 8080
ENTRYPOINT ["dotnet", "PaySync.Api.dll"]
