import { Link } from "react-router";
import type { ClassSeatSummary, PublicClass, StudentHold } from "../../api/apiTypes";
import { Button } from "../../components/Button";
import { useLanguage } from "../../i18n/LanguageProvider";
import type { MessageKey } from "../../i18n/en";
import { formatDate } from "../../i18n/formatNumber";
import { SeatBar } from "./SeatBar";

interface ClassRegisterRowProps {
  seats: ClassSeatSummary;
  // Office view shows the numbers only, with no Apply button.
  showActions: boolean;
  myActiveHold?: StudentHold;
  applying: boolean;
  applyDisabled: boolean;
  // Whether the class takes applications right now, and why not.
  windowState?: PublicClass["window"];
  rule?: PublicClass;
  waitingPosition?: number;
  joining?: boolean;
  onJoinWaitlist?: () => void;
  errorKey?: MessageKey;
  errorHoldId?: string;
  onApply: () => void;
}

// One line of the register. From 768 px up the cells line up under the column heads;
// below that the same cells stack into a small sheet with their own labels.
export function ClassRegisterRow({ seats, showActions, myActiveHold, applying, applyDisabled, windowState = "OPEN", rule, waitingPosition, joining = false, onJoinWaitlist, errorKey, errorHoldId, onApply }: ClassRegisterRowProps) {
  const { t, number, language } = useLanguage();
  const notOpen = windowState !== "OPEN";
  const ageRule = rule ? ageRuleText(rule) : null;
  const isFull = seats.availableSeats <= 0;

  function ageRuleText({ minAge, maxAge, ageCutoffDate }: PublicClass): string | null {
    if (!ageCutoffDate) return null;
    const values = { min: number(minAge ?? 0), max: number(maxAge ?? 0), date: formatDate(ageCutoffDate, language) };
    if (minAge !== null && maxAge !== null) return minAge === maxAge ? t("classes.ageExact", values) : t("classes.ageBetween", values);
    if (minAge !== null) return t("classes.ageFrom", values);
    return maxAge !== null ? t("classes.ageTo", values) : null;
  }

  const figures: { label: MessageKey; value: number; className: string }[] = [
    { label: "classes.total", value: seats.totalSeats, className: "" },
    { label: "classes.onHold", value: seats.heldSeats, className: "figure--held" },
    { label: "classes.confirmed", value: seats.confirmedSeats, className: "figure--confirmed" },
    { label: "classes.free", value: seats.availableSeats, className: "figure--free" },
  ];

  return (
    <li className={`register-row ${showActions ? "" : "register-row--office"}`}>
      <div className="register-row__name">
        <h3 className="register-row__title">{seats.name}</h3>
        {rule && rule.feeTaka > 0 && <p className="register-row__fee">{t("classes.fee", { amount: number(rule.feeTaka) })}</p>}
        {ageRule && <p className="register-row__fee">{ageRule}</p>}
      </div>

      <div className="register-row__picture">
        <SeatBar seats={seats} />
      </div>

      <dl className="register-row__figures">
        {figures.map((figure) => (
          <div key={figure.label} className={`figure ${figure.className}`}>
            <dt className="figure__label">{t(figure.label)}</dt>
            <dd className="figure__value">{number(figure.value)}</dd>
          </div>
        ))}
      </dl>

      {showActions && (
        <div className="register-row__action">
          {myActiveHold ? (
            <div className="register-row__applied">
              <span className="register-row__applied-label">{t("classes.applied")}</span>
              <Link to={`/applications/${myActiveHold.holdId}`} aria-label={t("classes.openApplication")}>
                {t("classes.viewApplication")}
              </Link>
            </div>
          ) : (
            <Button wide pending={applying} disabled={isFull || applyDisabled || notOpen} onClick={onApply}>
              {notOpen ? t(`classes.window.${windowState as "UPCOMING" | "ENDED" | "CLOSED"}`) : isFull ? t("classes.full") : t("classes.apply")}
            </Button>
          )}
          {!myActiveHold && isFull && !notOpen && onJoinWaitlist && (
            waitingPosition ? (
              <p className="register-row__waiting">{t("waitlist.position", { position: number(waitingPosition) })}</p>
            ) : (
              <Button variant="secondary" wide pending={joining} onClick={onJoinWaitlist}>
                {t("waitlist.join")}
              </Button>
            )
          )}
          {errorKey && (
            <p className="action-error" role="alert">
              {t(errorKey)}{" "}
              {errorHoldId && <Link to={`/applications/${errorHoldId}`}>{t("classes.openApplication")}</Link>}
            </p>
          )}
        </div>
      )}
    </li>
  );
}
