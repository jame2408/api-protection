# 版本固定；升版時與 .nvmrc 一起調整。
FROM node:24.24.0-alpine3.25 AS build
WORKDIR /app
COPY package.json package-lock.json ./
# postinstall 需要完整原始碼，先略過，build 時 Nuxt 會自行 prepare。
RUN npm ci --ignore-scripts
COPY . .
RUN npm run build

FROM node:24.24.0-alpine3.25
WORKDIR /app
ENV NODE_ENV=production HOST=0.0.0.0 PORT=3000
# 建置產物自帶相依套件，執行階段不需要 npm。
COPY --from=build /app/.output ./.output
USER 1000:1000
EXPOSE 3000
HEALTHCHECK --interval=30s --timeout=5s CMD wget -qO /dev/null http://127.0.0.1:3000/api/health || exit 1
CMD ["node", ".output/server/index.mjs"]
