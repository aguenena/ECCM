# eccm-web image. Build context = this folder (ASP). Built in Azure by release.ps1 (az acr build), no local Docker needed.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Eccm.Web/ Eccm.Web/
RUN dotnet publish Eccm.Web/Eccm.Web.csproj -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
# Azure Container Apps ends TLS and forwards X-Forwarded-*: needed so the Microsoft sign-in redirect uses https
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "Eccm.Web.dll"]
