import { useEffect } from "react";
import { Outlet, ScrollRestoration, useLocation } from "react-router";
import { ErrorBoundary } from "./components/ErrorBoundary";
import { ServerStatusBanner } from "./components/ServerStatusBanner";
import { SiteHeader } from "./components/SiteHeader";
import { ThemeToggle } from "./components/ThemeToggle";
import { StudentIdProvider } from "./features/student-identity/useStudentId";
import { RunningHoldBar } from "./features/applications/RunningHoldBar";
import { useLanguage } from "./i18n/LanguageProvider";
import type { MessageKey } from "./i18n/en";
import { demoMode } from "./lib/runtimeConfig";

function pageTitleKey(path: string): MessageKey {
  if (path === "/") return "classes.title";
  if (path.endsWith("/slip")) return "slip.title";
  if (path.startsWith("/applications/")) return "application.title";
  if (path.startsWith("/applications")) return "myApplications.title";
  if (path.startsWith("/school-office")) return "office.title";
  if (path.startsWith("/students")) return "students.title";
  if (path.startsWith("/staff/login")) return "account.staffTitle";
  if (path.startsWith("/login")) return "account.signInTitle";
  if (path.startsWith("/pay/")) return "payment.sandboxTitle";
  if (path.startsWith("/verify/")) return "verify.title";
  return "notFound.title";
}

// The frame around every page: header with the account bar, the server banner, the
// running hold bar, the page itself and a one line footer.
export function App() {
  const { t } = useLanguage();
  const location = useLocation();

  useEffect(() => {
    document.title = `${t(pageTitleKey(location.pathname))} - ${t("site.name")}`;
  }, [t, location.pathname]);

  return (
    <StudentIdProvider>
      <ScrollRestoration />
      <div className="app">
        {demoMode() && <p className="demo-banner">{t("demo.banner")}</p>}
        <SiteHeader />
        <ServerStatusBanner />
        <RunningHoldBar />
        <main id="main" className="page-width main" tabIndex={-1}>
          {/* A new address gets a fresh boundary, so one broken page does not stick. */}
          <ErrorBoundary key={location.pathname} message={t("error.pageCrashed")} reloadLabel={t("error.reload")}>
            <div className="page-fade">
              <Outlet />
            </div>
          </ErrorBoundary>
        </main>
        <footer className="site-footer">
          <div className="page-width site-footer__inner">
            <p>
              {t("site.footerBuiltBy")} {t("application.payNote")}
            </p>
            <ThemeToggle />
          </div>
        </footer>
      </div>
    </StudentIdProvider>
  );
}
