import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter, Route, Routes } from 'react-router-dom';
import { ApiError } from './api';
import { App } from './App';
import { Careers } from './pages/Careers';
import { Verify } from './pages/Certificate';
import { VerifyLetter } from './pages/Letters';
import { I18nProvider } from './i18n';
import './styles.css';
import { MessageProvider } from './ui';

const queries = new QueryClient({
  defaultOptions: {
    // A refusal will not change by asking again. Only a lost connection or a server fault may.
    queries: { retry: (count, error) => count < 2 && !(error instanceof ApiError && error.status > 0 && error.status < 500) },
  },
});

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <I18nProvider>
      <QueryClientProvider client={queries}>
        <BrowserRouter>
          <MessageProvider>
            <Routes>
              <Route path="/careers/*" element={<Careers />} />
              <Route path="/verify/*" element={<Verify />} />
              <Route path="/verify-letter/*" element={<VerifyLetter />} />
              <Route path="*" element={<App />} />
            </Routes>
          </MessageProvider>
        </BrowserRouter>
      </QueryClientProvider>
    </I18nProvider>
  </StrictMode>,
);
