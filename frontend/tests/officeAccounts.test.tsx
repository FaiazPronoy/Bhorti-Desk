import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { digitsOnly } from "../src/features/student-identity/birthRegistrationNumber";
import { withQuietHours } from "../src/features/school-office/charts";
import { asGuardian, mockApi, renderApp } from "./renderApp";

const admin = { kind: "STAFF", id: "s1", role: "ADMIN" };
const officer = { kind: "STAFF", id: "s2", role: "OFFICER" };
const members = [
  { id: "s1", email: "admin@school.test", fullName: "School admin", role: "ADMIN", disabled: false },
  { id: "s2", email: "officer@school.test", fullName: "Office Helper", role: "OFFICER", disabled: false },
];

describe("school office accounts", () => {
  it("shows an officer only the tabs an officer may use", async () => {
    mockApi((url) => (url === "/auth/me" ? { status: 200, body: officer } : url === "/classes" ? { status: 200, body: [] } : undefined));
    renderApp("/school-office");

    const tabs = within(await screen.findByRole("navigation", { name: "School office sections" }));
    await waitFor(() => expect(tabs.queryByRole("link", { name: "Audit log" })).not.toBeInTheDocument());
    expect(tabs.getAllByRole("link").map((link) => link.textContent)).toEqual(["Classes", "Review", "Dashboard", "Accounts"]);
    expect(screen.queryByLabelText("Class name")).not.toBeInTheDocument();
  });

  it("lets an admin disable someone else but not themselves", async () => {
    let disabled = false;
    const { calls } = mockApi((url, init) => {
      if (url === "/auth/me") return { status: 200, body: admin };
      if (url === "/office/staff") return { status: 200, body: members.map((member) => (member.id === "s2" ? { ...member, disabled } : member)) };
      if (url === "/office/staff/s2/disable" && init.method === "POST") {
        disabled = true;
        return { status: 200, body: { ...members[1], disabled } };
      }
      if (url === "/classes") return { status: 200, body: [] };
    });
    const user = userEvent.setup();
    renderApp("/school-office?tab=staff");

    expect(await screen.findByText("You")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Disable" }));

    expect(await screen.findByRole("button", { name: "Enable" })).toBeInTheDocument();
    expect(calls.some((call) => call.url.includes("/office/staff/s1/"))).toBe(false);
  });

  it("gives staff a way to sign out when guardians do not sign in", async () => {
    let signedIn = true;
    mockApi((url) => {
      if (url === "/auth/me" && signedIn) return { status: 200, body: admin };
      if (url === "/auth/logout") {
        signedIn = false;
        return { status: 204 };
      }
      if (url === "/classes" || url === "/office/classes") return { status: 200, body: [] };
    });
    const user = userEvent.setup();
    renderApp("/school-office");

    await user.click(await screen.findByRole("button", { name: "Sign out" }));

    expect(await screen.findByRole("heading", { name: "School office sign in" })).toBeInTheDocument();
  });

  it("explains a bad session field in the chosen language", async () => {
    mockApi((url, init) => {
      if (url === "/auth/me") return { status: 200, body: admin };
      if (url === "/office/sessions" && init.method === "POST") {
        return { status: 400, body: { code: "INVALID_REQUEST", message: "x", fieldErrors: { closesAt: "office.session.order" } } };
      }
      if (url === "/office/sessions" || url === "/classes") return { status: 200, body: [] };
    });
    const user = userEvent.setup();
    renderApp("/school-office?tab=session");

    await user.click(await screen.findByRole("button", { name: "Save session" }));

    expect(await screen.findByText("The closing time must be after the opening time.")).toBeInTheDocument();
  });
});

describe("guardian pages", () => {
  it.each(["/students", "/login"])("sends %s to the class list when sign-in is off, not to a blank page", async (path) => {
    mockApi((url) => (url === "/classes" ? { status: 200, body: [] } : undefined));
    renderApp(path);
    expect(await screen.findByRole("heading", { name: "Classes" })).toBeInTheDocument();
  });

  it("removes a student only after asking", async () => {
    const { calls } = mockApi(asGuardian((url, init) => {
      if (url === "/me/students/s1" && init.method === "DELETE") return { status: 409, body: { code: "STUDENT_IN_USE", message: "x" } };
      if (url === "/classes" || url === "/me/holds") return { status: 200, body: [] };
    }));
    const user = userEvent.setup();
    renderApp("/students");

    await user.click(await screen.findByRole("button", { name: "Remove" }));
    expect(calls.some((call) => call.init.method === "DELETE")).toBe(false);
    await user.click(await screen.findByRole("button", { name: "Yes, remove" }));

    expect(await screen.findByText("A student who has applied cannot be removed.")).toBeInTheDocument();
  });
});

describe("small pieces", () => {
  it("accepts Bangla digits in number boxes", () => {
    expect(digitsOnly("১৫০০ টাকা")).toBe("1500");
  });

  it("puts the quiet hours back into the chart", () => {
    const hours = withQuietHours([
      { hour: "2026-11-24T08:00:00Z", applications: 4 },
      { hour: "2026-11-24T11:00:00Z", applications: 2 },
    ]);
    expect(hours.map((item) => item.applications)).toEqual([4, 0, 0, 2]);
    expect(withQuietHours([])).toEqual([]);
  });
});
