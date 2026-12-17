FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["WebApplication1.csproj", "./"]
RUN dotnet restore "WebApplication1.csproj"

COPY . .
RUN dotnet publish "WebApplication1.csproj" --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

RUN mkdir -p /data/uploads \
    && chown -R "$APP_UID:$APP_UID" /data

ENV ASPNETCORE_HTTP_PORTS=10000
EXPOSE 10000
USER $APP_UID

ENTRYPOINT ["dotnet", "WebApplication1.dll"]
