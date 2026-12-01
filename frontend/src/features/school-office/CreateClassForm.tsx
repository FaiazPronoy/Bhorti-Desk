import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useRef, useState, type FormEvent } from "react";
import { admissionApi } from "../../api/admissionApiClient";
import { errorMessageKey, isApiError } from "../../api/apiErrors";
import { Button } from "../../components/Button";
import { InlineAlert } from "../../components/InlineAlert";
import { TextField } from "../../components/TextField";
import { useLanguage } from "../../i18n/LanguageProvider";
import type { MessageKey } from "../../i18n/en";
import { classListKey } from "../classes/useClassList";
import { toLatinDigits } from "../student-identity/birthRegistrationNumber";

const MAX_NAME_LENGTH = 100;
const MAX_SEATS = 100_000;

interface FieldErrors {
  name?: string;
  totalSeats?: string;
}

export function CreateClassForm() {
  const { t } = useLanguage();
  const queryClient = useQueryClient();
  const nameInput = useRef<HTMLInputElement>(null);
  const seatsInput = useRef<HTMLInputElement>(null);
  const [name, setName] = useState("");
  const [seats, setSeats] = useState("");
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({});
  const [formError, setFormError] = useState<MessageKey | null>(null);
  const [createdName, setCreatedName] = useState<string | null>(null);

  const create = useMutation({
    mutationFn: ({ name, totalSeats }: { name: string; totalSeats: number }) => admissionApi.createClass(name, totalSeats),
    // The button stays busy until the lists below show the new class too.
    onSettled: () => Promise.all([
      queryClient.invalidateQueries({ queryKey: classListKey }),
      queryClient.invalidateQueries({ queryKey: ["office"] }),
    ]),
  });

  // The server checks everything again; this is only so people see mistakes early.
  function checkLocally(trimmedName: string, seatsText: string, totalSeats: number): FieldErrors {
    const errors: FieldErrors = {};
    if (trimmedName.length === 0) errors.name = t("office.nameRequired");
    else if (trimmedName.length > MAX_NAME_LENGTH) errors.name = t("office.nameTooLong");
    if (!/^[0-9]+$/.test(seatsText)) errors.totalSeats = t("office.seatsWhole");
    else if (!Number.isInteger(totalSeats) || totalSeats < 1 || totalSeats > MAX_SEATS) errors.totalSeats = t("office.seatsRange");
    return errors;
  }

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    setFormError(null);
    setCreatedName(null);

    const trimmedName = name.trim();
    const seatsText = toLatinDigits(seats.trim());
    const totalSeats = Number(seatsText);
    const errors = checkLocally(trimmedName, seatsText, totalSeats);
    setFieldErrors(errors);
    if (errors.name || errors.totalSeats) {
      // Take the person straight to the first field that needs fixing.
      (errors.name ? nameInput : seatsInput).current?.focus();
      return;
    }

    create.mutate(
      { name: trimmedName, totalSeats },
      {
        onSuccess: (created) => {
          // Ready for the next class straight away.
          setName("");
          setSeats("");
          setFieldErrors({});
          setCreatedName(created.name);
          nameInput.current?.focus();
        },
        onError: (error) => {
          if (isApiError(error) && Object.keys(error.fieldErrors).length > 0) {
            setFieldErrors({
              name: error.fieldErrors.name && t("office.edit.name"),
              totalSeats: error.fieldErrors.totalSeats && t("office.edit.seats"),
            });
          }
          setFormError(errorMessageKey(error));
        },
      },
    );
  }

  return (
    <form className="sheet office-form" onSubmit={onSubmit} noValidate>
      <h2 className="section-title">{t("office.formTitle")}</h2>
      <TextField
        ref={nameInput}
        label={t("office.className")}
        hint={t("office.classNameHint")}
        value={name}
        maxLength={MAX_NAME_LENGTH}
        required
        autoComplete="off"
        onChange={(event) => setName(event.target.value)}
        error={fieldErrors.name}
      />
      <TextField
        ref={seatsInput}
        label={t("office.seats")}
        hint={t("office.seatsHint")}
        type="text"
        inputMode="numeric"
        autoComplete="off"
        maxLength={6}
        value={seats}
        // Only digits can be typed (English or Bangla), so "1.5", "-3" or "1e3" never get in.
        onChange={(event) => setSeats(event.target.value.replace(/[^0-9০-৯]/g, ""))}
        error={fieldErrors.totalSeats}
        className="field--short"
      />
      <Button type="submit" pending={create.isPending}>
        {t("office.create")}
      </Button>
      {formError && <InlineAlert>{t(formError)}</InlineAlert>}
      {createdName && <InlineAlert tone="success">{t("office.created", { name: createdName })}</InlineAlert>}
    </form>
  );
}
