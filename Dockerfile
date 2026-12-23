# compila dentro do Docker: a mesma receita serve para PC e Raspberry Pi
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Dominio/Dominio.csproj Dominio/
COPY Infraestrutura/Infraestrutura.csproj Infraestrutura/
COPY Servico/Servico.csproj Servico/
RUN dotnet restore Servico/Servico.csproj
COPY Dominio/ Dominio/
COPY Infraestrutura/ Infraestrutura/
COPY Servico/ Servico/
RUN dotnet publish Servico/Servico.csproj -c Release -o /publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends wireless-tools iputils-ping \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /publish .

ENV WIFANA_DB_PATH=/data/wifana.db
ENV ASPNETCORE_URLS=http://+:8080

ENTRYPOINT ["dotnet", "Servico.dll"]
