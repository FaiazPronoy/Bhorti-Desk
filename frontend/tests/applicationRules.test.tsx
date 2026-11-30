import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { newKey } from "../src/lib/newKey";
import { mockApi, renderApp, VALID_STUDENT_ID } from "./renderApp";

const expiresAt = new Date(Date.now() + 5 * 60_000).toISOString().replace(/\.\d+Z$/, "Z");
const rules = { classId: "c1", minAge: 6, maxAge: 8, ageCutoffDate: "2027-01-01", feeTaka: 1500 };
const applicant = { studentNameBn: "আয়েশা রহমান", studentNameEn: "Ayesha Rahman", dateOfBirth: "2015-03-14", guardianName: "Karim Rahman", guardianPhone: "01712345678", previousSchool: null };
const details = {
  holdId: "h1", serial: "BD-2026-0000042", classId: "c1", className: "Class 1", status: "HELD", expiresAt,
  serverTime: new Date().toISOString(), rules, applicant: null as typeof applicant | null, documents: [] as object[], payment: null, review: null as object | null,
};
const oneClass = { id: "c1", name: "Class 1", totalSeats: 10, heldSeats: 0, confirmedSeats: 0, availableSeats: 10 };

function applicationApi(answer: () => { status: number; body?: unknown }, holdStatus = "HELD") {
  localStorage.setItem("bhorti-desk.student-id", VALID_STUDENT_ID);
  return mockApi((url) => {
    if (url === "/holds/h1") return { status: 200, body: { holdId: "h1", classId: "c1", className: "Class 1", status: holdStatus, expiresAt } };
    if (url === "/applications/h1") return answer();
    if (url === "/holds/h1/confirm") return { status: 200, body: { holdId: "h1", status: "CONFIRMED" } };
    if (url === "/classes") return { status: 200, body: [oneClass] };
    if (url === "/me/holds") return { status: 200, body: [] };
  });
}

describe("paying", () => {
  it("asks for the details first and puts the focus on them", async () => {
    const { calls } = applicationApi(() => ({ status: 200, body: details }));
    const user = userEvent.setup();
    renderApp("/applications/h1");
    expect(await screen.findByText("Fee 1500 taka")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Pay admission fee" }));

    expect(await screen.findByText("Save the student's details first, then pay.")).toBeInTheDocument();
    expect(screen.getByLabelText("Student's name in Bangla")).toHaveFocus();
    expect(calls.some((call) => call.url.endsWith("/payments") || call.url.endsWith("/confirm"))).toBe(false);
  });

  it("never confirms for nothing when the fee could not be read", async () => {
    const { calls } = applicationApi(() => ({ status: 503, body: { code: "SERVER_BUSY", message: "busy" } }));
    const user = userEvent.setup();
    renderApp("/applications/h1");

    await user.click(await screen.findByRole("button", { name: "Pay admission fee" }));

    expect(await screen.findByText("Many people are applying right now. Please try again in a moment.")).toBeInTheDocument();
    expect(calls.some((call) => call.url.endsWith("/confirm"))).toBe(false);
  });

  it("confirms a class with no fee through the original endpoint", async () => {
    const { calls } = applicationApi(() => ({ status: 200, body: { ...details, rules: null, applicant } }));
    const user = userEvent.setup();
    renderApp("/applications/h1");
    await screen.findByText("BD-2026-0000042");

    await user.click(screen.getByRole("button", { name: "Pay admission fee" }));

    await waitFor(() => expect(calls.some((call) => call.url.endsWith("/holds/h1/confirm"))).toBe(true));
  });
});

describe("after paying", () => {
  it("keeps the forms open until the office decides, and says what is missing", async () => {
    applicationApi(() => ({ status: 200, body: { ...details, status: "CONFIRMED", applicant } }), "CONFIRMED");
    renderApp("/applications/h1");

    expect(await screen.findByText(/Add the details, the photo and the birth certificate below/)).toBeInTheDocument();
    expect(screen.getByLabelText("Student's name in Bangla")).toHaveValue("আয়েশা রহমান");
    expect(screen.getByLabelText("Add the birth certificate")).toBeInTheDocument();
  });

  it("closes the forms once the office has decided", async () => {
    applicationApi(() => ({ status: 200, body: { ...details, status: "CONFIRMED", applicant, review: { decision: "VERIFIED", reason: null, refundDue: false } } }), "CONFIRMED");
    renderApp("/applications/h1");

    expect(await screen.findByText(/The school office has verified this admission/)).toBeInTheDocument();
    expect(screen.queryByLabelText("Student's name in Bangla")).not.toBeInTheDocument();
  });
});

describe("class list", () => {
  it.each([
    ["UPCOMING", "Not open yet"],
    ["ENDED", "Admission ended"],
    ["CLOSED", "Closed"],
  ])("shows a class that is %s as \"%s\" and does not let anyone apply", async (window, label) => {
    mockApi((url) => {
      if (url === "/classes") return { status: 200, body: [oneClass] };
      if (url === "/season/class-rules") return { status: 200, body: [{ ...rules, window }] };
    });
    renderApp("/");

    expect(await screen.findByRole("button", { name: label })).toBeDisabled();
  });

  it("shows the fee and the age rule before anyone applies", async () => {
    mockApi((url) => {
      if (url === "/classes") return { status: 200, body: [oneClass] };
      if (url === "/season/class-rules") return { status: 200, body: [{ ...rules, window: "OPEN" }] };
    });
    renderApp("/");

    expect(await screen.findByText("Fee 1500 taka")).toBeInTheDocument();
    expect(screen.getByText("Age 6 to 8 on 1 Jan 2027")).toBeInTheDocument();
  });
});

describe("waiting list", () => {
  it("lets a guardian leave the line", async () => {
    localStorage.setItem("bhorti-desk.student-id", VALID_STUDENT_ID);
    let left = false;
    const { calls } = mockApi((url, init) => {
      if (url === "/classes/c1/waitlist" && init.method === "DELETE") {
        left = true;
        return { status: 204 };
      }
      if (url === "/me/waitlist") return { status: 200, body: left ? [] : [{ entryId: 1, classId: "c1", className: "Class 1", status: "WAITING", position: 2, offeredHoldId: null }] };
      if (url === "/me/holds" || url === "/me/notices") return { status: 200, body: [] };
    });
    const user = userEvent.setup();
    renderApp("/applications");

    await user.click(await screen.findByRole("button", { name: "Leave the line" }));

    await waitFor(() => expect(screen.queryByText("Number 2 in line")).not.toBeInTheDocument());
    const leave = calls.find((call) => call.url.endsWith("/classes/c1/waitlist"))!;
    expect((leave.init.headers as Record<string, string>)["X-Student-Id"]).toBe(VALID_STUDENT_ID);
  });
});

describe("payment key", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("also works where randomUUID does not exist, such as plain http on a local network", () => {
    const real = crypto;
    vi.stubGlobal("crypto", { getRandomValues: (bytes: Uint8Array) => real.getRandomValues(bytes as Uint8Array<ArrayBuffer>) });
    expect(newKey()).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/);
    expect(newKey()).not.toBe(newKey());
  });
});
