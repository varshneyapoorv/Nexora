import { render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";

import { RequireRole } from "./RequireRole";
import * as authContext from "./auth-context";
import type { User } from "./api";

type Status = "restoring" | "authenticated" | "anonymous";
function mockAuth(user: User | null, status: Status = user ? "authenticated" : "anonymous") {
  vi.spyOn(authContext, "useAuth").mockReturnValue({
    user,
    status,
    login: vi.fn(),
    logout: vi.fn(),
  });
}

function renderAt(path: string, roles: User["role"][]) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/" element={<div>home</div>} />
        <Route path="/login" element={<div>login</div>} />
        <Route path="/teach" element={<RequireRole roles={roles}><div>educator area</div></RequireRole>} />
      </Routes>
    </MemoryRouter>,
  );
}

const student: User = { id: "s", email: "s@x.com", displayName: "Stu", role: "Student", educatorStatus: null };
const educator: User = { id: "e", email: "e@x.com", displayName: "Edu", role: "Educator", educatorStatus: "Approved" };

describe("RequireRole", () => {
  it("renders the guarded content for a matching role", () => {
    mockAuth(educator);
    renderAt("/teach", ["Educator", "Admin"]);
    expect(screen.getByText("educator area")).toBeInTheDocument();
  });

  it("redirects an anonymous visitor to login", () => {
    mockAuth(null);
    renderAt("/teach", ["Educator", "Admin"]);
    expect(screen.getByText("login")).toBeInTheDocument();
    expect(screen.queryByText("educator area")).not.toBeInTheDocument();
  });

  it("redirects a wrong-role user home (student cannot reach educator area)", () => {
    mockAuth(student);
    renderAt("/teach", ["Educator", "Admin"]);
    expect(screen.getByText("home")).toBeInTheDocument();
    expect(screen.queryByText("educator area")).not.toBeInTheDocument();
  });
});
