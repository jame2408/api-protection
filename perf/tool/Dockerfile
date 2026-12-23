# 建置脈絡是 repo 根目錄（搭配 Dockerfile.dockerignore）。版本與 backend/Dockerfile 一致。
FROM mcr.microsoft.com/dotnet/sdk:10.0.201 AS publish
WORKDIR /src
COPY global.json ./
COPY backend/ backend/
COPY samples/request-signing/csharp/Client/SignatureProfile.cs samples/request-signing/csharp/Client/
COPY perf/tool/ perf/tool/
RUN dotnet publish perf/tool/PerfTool.csproj -c Release -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra
WORKDIR /app
COPY --from=publish /out ./
ENV DOTNET_EnableDiagnostics=0 PGGSSENCMODE=disable
USER $APP_UID
ENTRYPOINT ["dotnet", "PerfTool.dll"]
