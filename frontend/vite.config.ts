import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// 開發時把 /api 轉給本機 `dotnet run` 起來的 API，模擬正式環境 nginx 的同源代理（所以不用設 CORS）。
// API 的 port 依 launchSettings.json 而定，用環境變數 API_PROXY_TARGET 覆寫。
const apiTarget = process.env.API_PROXY_TARGET ?? 'http://localhost:5000'

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      '/api': { target: apiTarget, changeOrigin: true },
    },
  },
})
