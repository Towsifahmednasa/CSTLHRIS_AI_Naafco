import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

export default defineConfig({
  plugins: [react()],
  server: { port: 5173, proxy: { '/api': 'http://localhost:5080' } },
  // The API serves the finished pages, so a customer installs one package.
  build: { outDir: '../src/Host/Hrms.WebApi/wwwroot', emptyOutDir: true },
});
