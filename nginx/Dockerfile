# syntax=docker/dockerfile:1
# Build context 是 repo 根目錄：
#   docker build -f nginx/Dockerfile -t podcast-nginx .
# compose 寫法：
#   build: { context: ., dockerfile: nginx/Dockerfile }

# ---- 階段 1：build 前端 ----
FROM node:24-alpine AS build
WORKDIR /app
# 先只複製 package*.json 再 npm ci：依賴沒變時這一層會用快取，不用每次重新下載
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

# ---- 階段 2：只把 build 結果放進 nginx，最終 image 不含 Node 與 node_modules ----
FROM nginx:stable-alpine
COPY nginx/default.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
