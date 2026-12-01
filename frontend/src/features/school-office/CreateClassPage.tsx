import { useEffect, useRef } from "react";
import { Link, useNavigate, useSearchParams } from "react-router";
import { admissionApi } from "../../api/admissionApiClient";
import { useMe, useResetAccount } from "../account/useAccount";
import { useLanguage } from "../../i18n/LanguageProvider";
import type { MessageKey } from "../../i18n/en";
import { signInRequired } from "../../lib/runtimeConfig";
import { ClassRegister } from "../classes/ClassListPage";
import { CreateClassForm } from "./CreateClassForm";
import { OfficeAudit } from "./OfficeAudit";
import { OfficeClassAdmin } from "./OfficeClassAdmin";
import { OfficeDashboard } from "./OfficeDashboard";
import { OfficeReview } from "./OfficeReview";
import { OfficeSessions } from "./OfficeSessions";
import { OfficeStaff } from "./OfficeStaff";

const tabs: { id: string; label: MessageKey; adminOnly?: boolean }[] = [
  { id: "classes", label: "officeTabs.classes" },
  { id: "review", label: "officeTabs.review" },
  { id: "dashboard", label: "officeTabs.dashboard" },
  { id: "session", label: "officeTabs.session", adminOnly: true },
  { id: "staff", label: "officeTabs.staff" },
  { id: "audit", label: "officeTabs.audit", adminOnly: true },
];

// A quiet application frame: one tab rail, one white work area. The first tab keeps the
// original "create a class" screen, which works without signing in by default.
export function CreateClassPage() {
  const { t } = useLanguage();
  const me = useMe(true);
  const [params] = useSearchParams();
  const staffOnly = signInRequired();
  // On a phone the rail scrolls sideways, so the open tab is brought into view.
  const rail = useRef<HTMLElement>(null);
  const chosen = params.get("tab");
  useEffect(() => {
    rail.current?.querySelector("[aria-current]")?.scrollIntoView({ block: "nearest", inline: "center" });
  }, [chosen, me.data]);
  if (staffOnly && me.isPending) return null;
  // With sign-in on, only school office staff see the page. The API checks this too.
  if (staffOnly && me.data?.kind !== "STAFF") {
    return (
      <section className="page page--narrow">
        <h1 className="page-title">{t("office.title")}</h1>
        <div className="sheet empty-state">
          <p>{t("office.signInNeeded")}</p>
          <Link to="/staff/login" className="button button--primary">
            <span>{t("account.signIn")}</span>
          </Link>
        </div>
      </section>
    );
  }

  // Officers review and read reports. The setup of the school is for admins.
  const isOfficer = me.data?.role === "OFFICER";
  const shownTabs = tabs.filter((item) => !(item.adminOnly && isOfficer));
  const tab = shownTabs.find((item) => item.id === chosen)?.id ?? "classes";
  return (
    <section className="page">
      <div className="office-head">
        <h1 className="page-title">{t("office.title")}</h1>
        {/* With sign-in on, the strip under the header already has this button. */}
        {!staffOnly && me.data?.kind === "STAFF" && <StaffSignOut />}
      </div>
      <nav ref={rail} className="office-tabs" aria-label={t("officeTabs.label")}>
        {shownTabs.map((item) => (
          <Link key={item.id} to={`/school-office?tab=${item.id}`} className={`office-tabs__tab ${tab === item.id ? "office-tabs__tab--active" : ""}`} aria-current={tab === item.id ? "page" : undefined}>
            {t(item.label)}
          </Link>
        ))}
      </nav>
      {tab === "classes" && (
        <>
          <div className={isOfficer ? "" : "office-layout"}>
            {!isOfficer && <CreateClassForm />}
            <div>
              <h2 className="section-title">{t("office.liveTable")}</h2>
              <ClassRegister showActions={false} />
            </div>
          </div>
          {!isOfficer && (
            <section className="office-section">
              <h2 className="section-title">{t("officeClasses.title")}</h2>
              <OfficeClassAdmin />
            </section>
          )}
        </>
      )}
      {tab === "review" && (
        <section>
          <h2 className="section-title">{t("review.title")}</h2>
          <OfficeReview />
        </section>
      )}
      {tab === "dashboard" && (
        <section>
          <h2 className="section-title">{t("officeTabs.dashboard")}</h2>
          <OfficeDashboard />
        </section>
      )}
      {tab === "session" && (
        <section>
          <h2 className="section-title">{t("office.sessionsTitle")}</h2>
          <OfficeSessions />
        </section>
      )}
      {tab === "staff" && (
        <section>
          <h2 className="section-title">{t("officeTabs.staff")}</h2>
          <OfficeStaff me={me.data} />
        </section>
      )}
      {tab === "audit" && (
        <section>
          <h2 className="section-title">{t("officeTabs.audit")}</h2>
          <OfficeAudit />
        </section>
      )}
    </section>
  );
}

function StaffSignOut() {
  const { t } = useLanguage();
  const navigate = useNavigate();
  const resetAccount = useResetAccount();

  async function signOut() {
    try {
      await admissionApi.logout();
    } finally {
      await resetAccount();
      navigate("/staff/login");
    }
  }

  return (
    <button type="button" className="button button--quiet" onClick={() => void signOut()}>
      {t("account.signOut")}
    </button>
  );
}
