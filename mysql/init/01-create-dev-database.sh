#!/bin/bash
# MySQL 官方 image 第一次初始化時會執行 /docker-entrypoint-initdb.d/ 內的檔案。
# MYSQL_DATABASE 只能建一個資料庫（podcast），這裡補建開發用的 podcast_dev，
# 並讓同一個 MYSQL_USER 也能存取。
# 用 .sh 而不是 .sql，是因為 .sql 檔讀不到環境變數（$MYSQL_USER）。
set -eo pipefail

mysql --protocol=socket -uroot -p"$MYSQL_ROOT_PASSWORD" <<EOSQL
CREATE DATABASE IF NOT EXISTS podcast_dev
  CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;
GRANT ALL PRIVILEGES ON podcast_dev.* TO '$MYSQL_USER'@'%';
FLUSH PRIVILEGES;
EOSQL
