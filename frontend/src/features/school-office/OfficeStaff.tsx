import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useId, useState, type FormEvent } from "react";
import { admissionApi } from "../../api/admissionApiClient";
import { errorMessageKey, isApiError } from "../../api/apiErrors";
import type { Me, NewStaff, StaffMember, StaffRole } from "../../api/apiTypes";
import { Button } from "../../components/Button";
import { InlineAlert } from "../../components/InlineAlert";
import { TextField } from "../../components/TextField";
import { useLanguage } from "../../i18n/LanguageProvider";
import type { MessageKey } from "../../i18n/en";
import { fieldMessage } from "../../i18n/fieldMessage";
import { OfficeGate } from "./OfficeGate";

const staffKey = ["office", "staff"] as const;

// Who can sign in to the school office (admins only), and everyone's own password.
export function OfficeStaff({ me }: { me: Me | null | undefined }) {
  const isAdmin = me?.role === "ADMIN";
  const staff = useQuery({ queryKey: staffKey, queryFn: admissionApi.staff, retry: false, enabled: me?.role !== "OFFICER" });

  if (me?.role === "OFFICER") return <PasswordForm />;
  return (
    <OfficeGate query={staff}>
      {(members) => (
        <div className="office-sessions">
          <ul className="applications">
            {members.map((member) => (
              <StaffRow key={member.id} member={member} isMe={member.id === me?.id} />
            ))}
          </ul>
          <div className="office-pair">
            {isAdmin && <NewStaffForm />}
            <PasswordForm />
          </div>
        </div>
      )}
    </OfficeGate>
  );
}

function StaffRow({ member, isMe }: { member: StaffMember; isMe: boolean }) {
  const { t } = useLanguage();
  const queryClient = useQueryClient();
  const [error, setError] = useState<MessageKey | null>(null);
  const toggle = useMutation({
    mutationFn: () => admissionApi.setStaffDisabled(member.id, !member.disabled),
    onSuccess: () => {
      setError(null);
      void queryClient.invalidateQueries({ queryKey: staffKey });
    },
    onError: (caught) => setError(errorMessageKey(caught)),
  });

  return (
    <li className="application-row">
      <div className="application-row__main">
        <h3 className="application-row__class">{member.fullName}</h3>
        <p className="application-row__date">
          <span translate="no">{member.email}</span>, {t(`staff.role.${member.role}`)}
          {member.disabled && `, ${t("staff.disabled")}`}
        </p>
      </div>
      {isMe ? (
        <span className="application-row__date">{t("staff.you")}</span>
      ) : (
        <Button variant="quiet" pending={toggle.isPending} onClick={() => toggle.mutate()}>
          {t(member.disabled ? "staff.enable" : "staff.disable")}
        </Button>
      )}
      {error && <InlineAlert>{t(error)}</InlineAlert>}
    </li>
  );
}

const emptyStaff: NewStaff = { email: "", fullName: "", role: "OFFICER", password: "" };

function NewStaffForm() {
  const { t } = useLanguage();
  const queryClient = useQueryClient();
  const roleId = useId();
  const [form, setForm] = useState(emptyStaff);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [formError, setFormError] = useState<MessageKey | null>(null);
  const [added, setAdded] = useState<string | null>(null);

  const add = useMutation({
    mutationFn: admissionApi.addStaff,
    onSuccess: (member) => {
      setForm(emptyStaff);
      setFieldErrors({});
      setAdded(member.fullName);
      void queryClient.invalidateQueries({ queryKey: staffKey });
    },
    onError: (error) => {
      setFieldErrors(isApiError(error) ? error.fieldErrors : {});
      setFormError(errorMessageKey(error));
    },
  });

  const set = (field: keyof NewStaff) => (value: string) => setForm((current) => ({ ...current, [field]: value }));

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    setFormError(null);
    setAdded(null);
    add.mutate({ ...form, email: form.email.trim(), fullName: form.fullName.trim() });
  }

  return (
    <form className="sheet office-form" onSubmit={onSubmit} noValidate>
      <h3 className="section-title">{t("staff.addTitle")}</h3>
      <TextField label={t("staff.name")} autoComplete="off" maxLength={100} value={form.fullName} onChange={(event) => set("fullName")(event.target.value)} error={fieldMessage(t, fieldErrors.fullName)} />
      <TextField label={t("account.email")} type="email" autoComplete="off" spellCheck={false} maxLength={254} value={form.email} onChange={(event) => set("email")(event.target.value)} error={fieldMessage(t, fieldErrors.email)} />
      <div className="field">
        <label htmlFor={roleId} className="field__label">
          {t("staff.role")}
        </label>
        <select id={roleId} className="field__input field__select" value={form.role} onChange={(event) => set("role")(event.target.value as StaffRole)}>
          <option value="OFFICER">{t("staff.role.OFFICER")}</option>
          <option value="ADMIN">{t("staff.role.ADMIN")}</option>
        </select>
        <p className="field__hint">{t("staff.roleHint")}</p>
      </div>
      <TextField label={t("staff.firstPassword")} hint={t("staff.passwordHint")} type="password" autoComplete="new-password" maxLength={200} value={form.password} onChange={(event) => set("password")(event.target.value)} error={fieldMessage(t, fieldErrors.password)} />
      <Button type="submit" pending={add.isPending}>
        {t("staff.add")}
      </Button>
      {formError && <InlineAlert>{t(formError)}</InlineAlert>}
      {added && <InlineAlert tone="success">{t("staff.added", { name: added })}</InlineAlert>}
    </form>
  );
}

function PasswordForm() {
  const { t } = useLanguage();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [fieldError, setFieldError] = useState<string | undefined>();
  const [formError, setFormError] = useState<MessageKey | null>(null);
  const [saved, setSaved] = useState(false);

  const change = useMutation({
    mutationFn: () => admissionApi.changePassword(current, next),
    onSuccess: () => {
      setCurrent("");
      setNext("");
      setFieldError(undefined);
      setSaved(true);
    },
    onError: (error) => {
      setFieldError(isApiError(error) ? error.fieldErrors.newPassword : undefined);
      setFormError(errorMessageKey(error));
    },
  });

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    setFormError(null);
    setSaved(false);
    change.mutate();
  }

  return (
    <form className="sheet office-form" onSubmit={onSubmit} noValidate>
      <h3 className="section-title">{t("staff.passwordTitle")}</h3>
      <TextField label={t("staff.currentPassword")} type="password" autoComplete="current-password" maxLength={200} value={current} onChange={(event) => setCurrent(event.target.value)} />
      <TextField label={t("staff.newPassword")} hint={t("staff.passwordHint")} type="password" autoComplete="new-password" maxLength={200} value={next} onChange={(event) => setNext(event.target.value)} error={fieldMessage(t, fieldError)} />
      <Button type="submit" variant="secondary" pending={change.isPending}>
        {t("staff.passwordSave")}
      </Button>
      {formError && <InlineAlert>{t(formError)}</InlineAlert>}
      {saved && <InlineAlert tone="success">{t("staff.passwordSaved")}</InlineAlert>}
    </form>
  );
}
