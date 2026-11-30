import { HowItWorks } from "../../components/HowItWorks";
import { useState } from "react";
import { Link, useNavigate } from "react-router";
import { errorMessageKey, isApiError } from "../../api/apiErrors";
import type { ClassSeatSummary } from "../../api/apiTypes";
import { Button } from "../../components/Button";
import { InlineAlert } from "../../components/InlineAlert";
import { EmptyRegister, LooseCord } from "../../components/Illustrations";
import { useLanguage } from "../../i18n/LanguageProvider";
import type { MessageKey } from "../../i18n/en";
import { effectiveStatus } from "../applications/holdStatus";
import { useMyHolds } from "../applications/useMyHolds";
import { useApplyForSeat } from "../applications/useSeatHold";
import { useStudentId } from "../student-identity/useStudentId";
import { serverNow, useServerNow } from "../../lib/serverClock";
import { SessionStatus } from "../season/SessionStatus";
import { useSeason, windowAt } from "../season/useSeason";
import { ClassRegisterRow } from "./ClassRegisterRow";
import { useClassList } from "./useClassList";
import { useClassRules } from "./useClassRules";
import { useJoinWaitlist, useWaitlist } from "../waitlist/useWaitlist";

interface RowError {
  classId: string;
  key: MessageKey;
  holdId?: string;
}

export function ClassListPage() {
  const { t } = useLanguage();

  return (
    <section className="page">
      <SessionStatus />
      <h1 className="page-title">{t("classes.title")}</h1>
      <HowItWorks text={t("classes.intro")} />
      {/* Keeps the heading order h1, h2, h3 for screen readers; the table speaks for itself on screen. */}
      <h2 className="sr-only">{t("office.liveTable")}</h2>
      <ClassRegister showActions />
    </section>
  );
}

// The register of classes. Used on the class list (with Apply) and in the school
// office (numbers only).
export function ClassRegister({ showActions }: { showActions: boolean }) {
  const { t } = useLanguage();
  const navigate = useNavigate();
  const classes = useClassList();
  const myHolds = useMyHolds();
  const { studentId, askForNumber } = useStudentId();
  const apply = useApplyForSeat();
  const [rowError, setRowError] = useState<RowError | null>(null);
  const rules = useClassRules();
  const waitlist = useWaitlist();
  const join = useJoinWaitlist();
  const session = useSeason().data?.session;
  const now = useServerNow();
  const ruleFor = (classId: string) => rules.data?.find((rule) => rule.classId === classId);
  // A class in the published session flips at the exact second, on the server clock. For
  // the rest, the server's own word. The API checks this again when someone applies.
  const windowFor = (classId: string) => {
    const rule = ruleFor(classId);
    if (rule?.window === "CLOSED") return "CLOSED";
    if (session?.classIds.includes(classId)) return windowAt(session, now);
    return rule?.window ?? "OPEN";
  };

  function activeHoldFor(classId: string) {
    const now = serverNow();
    return myHolds.data?.find((hold) => {
      if (hold.classId !== classId) return false;
      const status = effectiveStatus(hold.status, hold.expiresAt, now);
      return status === "HELD" || status === "CONFIRMED";
    });
  }

  function onApply(seats: ClassSeatSummary) {
    setRowError(null);
    if (!studentId) {
      askForNumber();
      return;
    }
    apply.mutate(
      { classId: seats.id, studentId },
      {
        onSuccess: (hold) => navigate(`/applications/${hold.holdId}`),
        onError: (error) => {
          setRowError({
            classId: seats.id,
            key: errorMessageKey(error),
            holdId: isApiError(error) ? error.holdId : undefined,
          });
          if (isApiError(error) && (error.code === "STUDENT_ID_INVALID" || error.code === "STUDENT_ID_REQUIRED")) {
            askForNumber();
          }
        },
      },
    );
  }

  if (classes.isPending) {
    return (
      <div className="register register--loading" aria-busy="true" aria-label={t("classes.loading")}>
        {[0, 1, 2].map((row) => (
          <div key={row} className="skeleton-row" />
        ))}
      </div>
    );
  }

  if (classes.isError && !classes.data) {
    return (
      <div className="sheet empty-state">
        {isApiError(classes.error) && classes.error.kind === "network" && <LooseCord />}
        {/* A network failure is already explained by the banner at the top, so this
            box only says what is missing here instead of repeating it. */}
        <InlineAlert>
          {t(isApiError(classes.error) && classes.error.kind === "network" ? "classes.loadFailed" : errorMessageKey(classes.error))}
        </InlineAlert>
        <Button variant="secondary" pending={classes.isFetching} onClick={() => void classes.refetch()}>
          {t("server.retry")}
        </Button>
      </div>
    );
  }

  const list = classes.data ?? [];

  if (list.length === 0) {
    return (
      <div className="sheet empty-state">
        <EmptyRegister />
        <h2 className="section-title">{t("classes.emptyTitle")}</h2>
        <p>{t("classes.emptyBody")}</p>
        {showActions && (
          <Link to="/school-office" className="button button--primary">
            <span>{t("classes.emptyAction")}</span>
          </Link>
        )}
      </div>
    );
  }

  return (
    <div className={`register ${classes.isError ? "register--stale" : ""}`}>
      <div className={`register__head ${showActions ? "" : "register__head--office"}`} aria-hidden="true">
        <span>{t("classes.name")}</span>
        <span>{t("classes.seats")}</span>
        <span>{t("classes.total")}</span>
        <span>{t("classes.onHold")}</span>
        <span>{t("classes.confirmed")}</span>
        <span>{t("classes.free")}</span>
        {showActions && <span>{t("classes.action")}</span>}
      </div>
      <ul className="register__rows">
        {list.map((seats) => (
          <ClassRegisterRow
            key={seats.id}
            seats={seats}
            showActions={showActions}
            myActiveHold={activeHoldFor(seats.id)}
            applying={apply.isPending && apply.variables?.classId === seats.id}
            applyDisabled={apply.isPending}
            windowState={windowFor(seats.id)}
            rule={ruleFor(seats.id)}
            waitingPosition={waitlist.data?.find((place) => place.classId === seats.id && place.status === "WAITING")?.position}
            joining={join.isPending && join.variables === seats.id}
            onJoinWaitlist={() => {
              setRowError(null);
              if (!studentId) {
                askForNumber();
                return;
              }
              join.mutate(seats.id, { onError: (error) => setRowError({ classId: seats.id, key: errorMessageKey(error) }) });
            }}
            errorKey={rowError?.classId === seats.id ? rowError.key : undefined}
            errorHoldId={rowError?.classId === seats.id ? rowError.holdId : undefined}
            onApply={() => onApply(seats)}
          />
        ))}
      </ul>
    </div>
  );
}
