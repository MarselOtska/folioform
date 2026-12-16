FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY NotesRag.slnx .
COPY src/ src/
COPY tests/ tests/
RUN dotnet publish src/NotesRag.Worker/NotesRag.Worker.csproj -c Release -o /out --no-self-contained

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "NotesRag.Worker.dll"]
