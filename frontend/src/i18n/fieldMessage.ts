import { en, type MessageKey } from "./en";

// The server names a bad field with a message key, so the reason shows in the chosen
// language. Anything that is not a key gets a plain general reason.
export function fieldMessage(
  t: (key: MessageKey, values?: Record<string, string | number>) => string,
  value: string | undefined,
  values?: Record<string, string | number>,
): string | undefined {
  if (!value) return undefined;
  return value in en ? t(value as MessageKey, values) : t("error.fieldInvalid");
}
