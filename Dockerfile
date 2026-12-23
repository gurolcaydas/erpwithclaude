FROM node:22-alpine AS web
WORKDIR /repo/web
COPY web/package*.json ./
RUN npm ci
COPY web .
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server
WORKDIR /repo
COPY src src
COPY --from=web /repo/src/Erp.Api/wwwroot src/Erp.Api/wwwroot
RUN dotnet publish src/Erp.Api -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=server /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Erp.Api.dll"]
