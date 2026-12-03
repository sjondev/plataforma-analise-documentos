import { lazy, Suspense } from 'react';
import { Route, Routes } from 'react-router-dom';
import { FullPageLoader } from './components/FullPageLoader';
import { AuthenticatedShell } from './features/documents/AuthenticatedShell';
import { LibraryPage } from './pages/LibraryPage';
import { AppLayout } from './layouts/AppLayout';
import { RedirectIfAuthenticated, RequireAuth } from './features/auth/RequireAuth';
import { LoginPage } from './pages/LoginPage';
import { RegisterPage } from './pages/RegisterPage';
import { ConfirmEmailPage } from './pages/ConfirmEmailPage';
import { ForgotPasswordPage } from './pages/ForgotPasswordPage';
import { ResetPasswordPage } from './pages/ResetPasswordPage';
import { HomePage } from './pages/HomePage';
import { AccountPage } from './pages/AccountPage';
import { StudyPage } from './pages/StudyPage';
import { ComparePage } from './pages/ComparePage';
import { NotFoundPage } from './pages/NotFoundPage';
import { PrivacyPage, TermsPage } from './pages/LegalPage';
import { OfflineBanner } from './components/OfflineBanner';

// O leitor (com o pdf.js) é carregado só quando um documento é aberto.
const ReaderPage = lazy(() => import('./pages/ReaderPage').then((m) => ({ default: m.ReaderPage })));
const ConfidentialPage = lazy(() => import('./pages/ConfidentialPage').then((m) => ({ default: m.ConfidentialPage })));

// Os endereços estão em português porque são os que aparecem nos links enviados por e-mail.
export function App() {
  return (
    <>
      <OfflineBanner />
      <Routes>
        <Route
          path="/entrar"
          element={
            <RedirectIfAuthenticated>
              <LoginPage />
            </RedirectIfAuthenticated>
          }
        />
        <Route
          path="/criar-conta"
          element={
            <RedirectIfAuthenticated>
              <RegisterPage />
            </RedirectIfAuthenticated>
          }
        />
        <Route path="/esqueci-a-senha" element={<ForgotPasswordPage />} />
        <Route path="/confirmar-email" element={<ConfirmEmailPage />} />
        <Route path="/redefinir-senha" element={<ResetPasswordPage />} />
        <Route path="/termos" element={<TermsPage />} />
        <Route path="/privacidade" element={<PrivacyPage />} />
        <Route
          element={
            <RequireAuth>
              <AuthenticatedShell />
            </RequireAuth>
          }
        >
          <Route element={<AppLayout />}>
            <Route index element={<HomePage />} />
            <Route path="biblioteca" element={<LibraryPage />} />
            <Route path="estudar" element={<StudyPage />} />
            <Route path="comparar" element={<ComparePage />} />
            <Route path="conta" element={<AccountPage />} />
          </Route>
          {/* O leitor ocupa a tela toda, sem a navegação do app. */}
          <Route
            path="sigiloso"
            element={
              <Suspense fallback={<FullPageLoader />}>
                <ConfidentialPage />
              </Suspense>
            }
          />
          <Route
            path="documentos/:id"
            element={
              <Suspense fallback={<FullPageLoader />}>
                <ReaderPage />
              </Suspense>
            }
          />
        </Route>
        <Route path="*" element={<NotFoundPage />} />
      </Routes>
    </>
  );
}
