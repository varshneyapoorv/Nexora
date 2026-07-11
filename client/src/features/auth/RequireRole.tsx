import { Navigate, useLocation } from "react-router-dom";

import { useAuth } from "./auth-context";
import type { User } from "./api";

/** Route guard: gates a subtree on role. The server enforces authz regardless —
 * this only avoids showing a screen the API would reject (no security decision
 * is made here). Unauthenticated → login (with return path); wrong role → home. */
export function RequireRole({
  roles,
  children,
}: {
  roles: User["role"][];
  children: React.ReactNode;
}) {
  const { user, status } = useAuth();
  const location = useLocation();

  if (status === "restoring") {
    return <div className="mx-auto max-w-6xl px-4 py-16 text-muted-foreground">Loading…</div>;
  }
  if (!user) {
    return <Navigate to="/login" state={{ from: location.pathname }} replace />;
  }
  if (!roles.includes(user.role)) {
    return <Navigate to="/" replace />;
  }
  return <>{children}</>;
}
