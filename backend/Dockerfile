# 建置脈絡是 repo 根目錄：
#   docker build -f backend/Dockerfile .                       # API（預設 target）
#   docker build -f backend/Dockerfile --target migrations .   # migration
# 版本與內容都固定（tag 給人讀，實際以 digest 為準）；SDK 與 global.json 一起調整，runtime 跟著安全性更新調整。
# 同一個 tag 重新發佈不會自動拿到。每週的 security-scan 轉紅，或發佈修正版時，改 tag 並換上多架構的 digest：
#   docker buildx imagetools inspect <image>:<tag>     # 取最上面的 Digest（index），不是單一平台的
# 直接寫在 FROM，不要改成 ARG：Dependabot 不保證讀得到 ARG 裡的 image，讀不到就不會提醒升版。
FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS sdk
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra@sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8 AS runtime

FROM sdk AS restore
WORKDIR /src
COPY global.json ./
COPY .config/ .config/
COPY backend/ backend/
# 套件以版本庫的 packages.lock.json 為準，對不上就停止建置；後面各階段的隱含 restore 也一樣。
ENV RestoreLockedMode=true
RUN dotnet restore backend/src/Host/ApiKeyManagement.Api.csproj

# 原始碼的檔案權限會帶進 image：在 umask 077 的機器上建置，執行期帳號會讀不到自己的檔案，所以下面兩處補上。
FROM restore AS publish
# 預先編譯縮短剛啟動時的 JIT 停頓：新副本一就緒就會分到流量。它需要指定架構，所以不沿用上一階段的 restore。
ARG TARGETARCH
RUN dotnet publish backend/src/Host/ApiKeyManagement.Api.csproj -c Release -a ${TARGETARCH} --self-contained false \
    /p:PublishReadyToRun=true /p:UseAppHost=false -o /out \
    && chmod -R a+rX /out

FROM restore AS bundle
# 建置 bundle 只需要能建出 DbContext，不會連線。
RUN dotnet tool restore \
    && ConnectionStrings__Default="Host=build-only" dotnet ef migrations bundle \
        --project backend/src/Infrastructure --startup-project backend/src/Host \
        --configuration Release --output /out/efbundle \
    && chmod -R a+rX /out

FROM runtime AS migrations
WORKDIR /app
COPY --from=bundle /out/efbundle ./
ENV DOTNET_BUNDLE_EXTRACT_BASE_DIR=/tmp/bundle DOTNET_EnableDiagnostics=0 PGGSSENCMODE=disable
USER $APP_UID
ENTRYPOINT ["./efbundle"]

FROM runtime AS api
WORKDIR /app
COPY --from=publish /out ./
# 唯讀根檔案系統：關掉診斷用的 socket 檔。
# Npgsql 預設先試 GSS 加密，chiseled image 沒有 libgssapi，每條新連線都會印一次載入失敗；要用 Kerberos 時
# 換含該函式庫的 image 並覆寫 PGGSSENCMODE。
ENV DOTNET_EnableDiagnostics=0 PGGSSENCMODE=disable
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ApiKeyManagement.Api.dll"]
