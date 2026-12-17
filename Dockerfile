FROM mcr.microsoft.com/dotnet/sdk:10.0
WORKDIR /work
COPY api/api.csproj api/
COPY tests/tests.csproj tests/
RUN dotnet restore tests
COPY api api
COPY tests tests
COPY Portfolio.slnx .
RUN dotnet build tests --no-restore
ENV ASPNETCORE_URLS=http://+:8080
CMD ["dotnet","api/bin/Debug/net10.0/api.dll"]
