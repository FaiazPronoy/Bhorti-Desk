import { Navigate, type RouteObject } from "react-router";
import type { ReactElement } from "react";
import { App } from "./App";
import { NotFoundPage } from "./components/NotFoundPage";
import { ApplicationPage } from "./features/applications/ApplicationPage";
import { MyApplicationsPage } from "./features/applications/MyApplicationsPage";
import { ClassListPage } from "./features/classes/ClassListPage";
import { CreateClassPage } from "./features/school-office/CreateClassPage";
import { LoginPage } from "./features/account/LoginPage";
import { StaffLoginPage } from "./features/account/StaffLoginPage";
import { StudentsPage } from "./features/account/StudentsPage";
import { SandboxPayPage } from "./features/payments/SandboxPayPage";
import { SlipPage } from "./features/slip/SlipPage";
import { signInRequired } from "./lib/runtimeConfig";
import { VerifyPage } from "./features/slip/VerifyPage";

// Guardian accounts exist only with sign-in on. Without it these pages have nothing to do.
function GuardianAccount({ page }: { page: ReactElement }) {
  return signInRequired() ? page : <Navigate to="/" replace />;
}

export const routes: RouteObject[] = [
  {
    path: "/",
    element: <App />,
    children: [
      { index: true, element: <ClassListPage /> },
      { path: "applications", element: <MyApplicationsPage /> },
      { path: "applications/:holdId", element: <ApplicationPage /> },
      { path: "school-office", element: <CreateClassPage /> },
      { path: "login", element: <GuardianAccount page={<LoginPage />} /> },
      { path: "staff/login", element: <StaffLoginPage /> },
      { path: "students", element: <GuardianAccount page={<StudentsPage />} /> },
      { path: "pay/:paymentId", element: <SandboxPayPage /> },
      { path: "applications/:holdId/slip", element: <SlipPage /> },
      { path: "verify/:code", element: <VerifyPage /> },
      { path: "*", element: <NotFoundPage /> },
    ],
  },
];
