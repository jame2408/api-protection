# 診斷 sidecar：與受測 API 共用 PID namespace 與 /tmp（診斷 socket），不改 production image。
FROM mcr.microsoft.com/dotnet/sdk:10.0.201
RUN dotnet tool install dotnet-counters --version 9.0.621003 --tool-path /tools \
    && dotnet tool install dotnet-trace --version 9.0.621003 --tool-path /tools
COPY AllocationReport/ /src/AllocationReport/
RUN dotnet publish /src/AllocationReport/AllocationReport.csproj -c Release -o /tools/allocation-report
