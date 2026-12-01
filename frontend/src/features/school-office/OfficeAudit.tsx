import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { admissionApi, type AuditFilter } from "../../api/admissionApiClient";
import type { AuditEntry } from "../../api/apiTypes";
import { TextField } from "../../components/TextField";
import { useLanguage } from "../../i18n/LanguageProvider";
import { en, type MessageKey } from "../../i18n/en";
import { formatDateTime } from "../../i18n/formatNumber";
import { OfficeGate } from "./OfficeGate";

const actions = [
  "SESSION_CREATED", "SESSION_UPDATED", "SESSION_PUBLISHED", "SESSION_CLOSED", "SESSION_CLASS_ADDED", "SESSION_CLASS_REMOVED",
  "CLASS_RULES_SAVED", "CLASS_EDITED", "CLASS_CLOSED", "CLASS_REOPENED",
  "APPLICATION_VERIFIED", "APPLICATION_REJECTED", "DOCUMENT_VIEWED",
  "STAFF_CREATED", "STAFF_DISABLED", "STAFF_ENABLED", "PASSWORD_CHANGED",
] as const;

// Midnight at the start of a local day, as an exact moment. dayOffset 1 is the next day.
function startOfDay(date: string, dayOffset = 0): string {
  if (!date) return "";
  const [year, month, day] = date.split("-").map(Number);
  return new Date(year, month - 1, day + dayOffset).toISOString();
}

export function OfficeAudit() {
  const { t, language, number } = useLanguage();
  const [action, setAction] = useState("");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  // The last day counts in full.
  const filter: AuditFilter = { action, from: startOfDay(from), to: startOfDay(to, 1) };
  const audit = useQuery({ queryKey: ["office", "audit", filter], queryFn: () => admissionApi.officeAudit(filter), retry: false, placeholderData: keepPreviousData });
  const actionName = (name: string) => {
    const key = `audit.action.${name}`;
    return key in en ? t(key as MessageKey) : name;
  };
  const targetName = (name: string) => {
    const key = `audit.target.${name}`;
    return key in en ? t(key as MessageKey) : name;
  };

  const detailText = (entry: AuditEntry) => {
    if (entry.action === "DOCUMENT_VIEWED") return t(entry.detail === "PHOTO" ? "document.photo" : "document.certificate");
    const fee = entry.action === "CLASS_RULES_SAVED" ? /^fee (\d+)$/.exec(entry.detail ?? "") : null;
    return fee ? t("classes.fee", { amount: number(Number(fee[1])) }) : entry.detail;
  };

  return (
    <OfficeGate query={audit}>
      {(entries) => (
        <div className="audit">
          <div className="audit__filters">
            <div className="field">
              <label htmlFor="audit-action" className="field__label">
                {t("audit.filter")}
              </label>
              <select id="audit-action" className="field__input field__select" value={action} onChange={(event) => setAction(event.target.value)}>
                <option value="">{t("audit.all")}</option>
                {actions.map((name) => (
                  <option key={name} value={name}>
                    {actionName(name)}
                  </option>
                ))}
              </select>
            </div>
            <TextField label={t("audit.from")} type="date" value={from} onChange={(event) => setFrom(event.target.value)} />
            <TextField label={t("audit.to")} type="date" value={to} onChange={(event) => setTo(event.target.value)} />
            <a className="button button--secondary" href={admissionApi.auditCsvUrl(filter)} download>
              {t("dashboard.csv")}
            </a>
          </div>
          {entries.length === 0 ? (
            <p className="sheet empty-state">{t("audit.empty")}</p>
          ) : (
            <table className="fill-table">
              <thead>
                <tr>
                  <th scope="col">{t("payment.when")}</th>
                  <th scope="col">{t("audit.action")}</th>
                  <th scope="col">{t("audit.target")}</th>
                  <th scope="col">{t("audit.detail")}</th>
                </tr>
              </thead>
              <tbody>
                {entries.map((entry) => (
                  <tr key={entry.id}>
                    <td className="nowrap">{formatDateTime(entry.createdAt, language)}</td>
                    <td>{actionName(entry.action)}</td>
                    <td>
                      {targetName(entry.targetType)} <span className="mono">{entry.targetId.slice(-6)}</span>
                    </td>
                    <td className="audit__detail">{detailText(entry)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      )}
    </OfficeGate>
  );
}
