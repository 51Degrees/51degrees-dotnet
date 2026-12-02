FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
COPY Examples /app
WORKDIR /app/OnPremise/Mixed/GettingStarted-API
ARG CONFIG=Release
RUN dotnet publish -c "$CONFIG" 

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
RUN apt-get update && apt-get install -y --no-install-recommends libatomic1 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY cxx/data/ip-intelligence/51Degrees-EnterpriseIpiV41.ipi .
COPY --from=build /app/OnPremise/Mixed/GettingStarted-API/bin/Release/net10.0/publish .
CMD ["dotnet", "GettingStarted-API.dll"]
EXPOSE 5151
