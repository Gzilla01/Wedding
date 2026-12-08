FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Wedding.Web/Wedding.Web.csproj Wedding.Web/
RUN dotnet restore Wedding.Web/Wedding.Web.csproj
COPY Wedding.Web/ Wedding.Web/
RUN dotnet publish Wedding.Web/Wedding.Web.csproj -c Release --no-restore -o /app \
    && test -s /app/wwwroot/_framework/blazor.web.js

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Wedding.Web.dll"]
