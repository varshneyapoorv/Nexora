import { GraduationCap } from "lucide-react";
import { Link, useNavigate } from "react-router-dom";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { useAuth } from "@/features/auth/auth-context";

export function Header() {
  const { user, status, logout } = useAuth();
  const navigate = useNavigate();

  async function onLogout() {
    await logout();
    navigate("/");
  }

  return (
    <header className="sticky top-0 z-40 border-b bg-background/95 backdrop-blur">
      <div className="mx-auto flex h-14 max-w-6xl items-center justify-between gap-4 px-4">
        <div className="flex items-center gap-6">
          <Link to="/" className="flex items-center gap-2 font-bold">
            <GraduationCap className="size-6 text-primary" aria-hidden />
            Nexora
          </Link>
          <nav className="hidden gap-1 sm:flex" aria-label="Main">
            <Button variant="ghost" size="sm" asChild>
              <Link to="/courses">Courses</Link>
            </Button>
            {user && (
              <Button variant="ghost" size="sm" asChild>
                <Link to="/my-courses">My courses</Link>
              </Button>
            )}
            {user && (
              <Button variant="ghost" size="sm" asChild>
                <Link to="/messages">Messages</Link>
              </Button>
            )}
            {user && (user.role === "Educator" || user.role === "Admin") && (
              <Button variant="ghost" size="sm" asChild>
                <Link to="/teach">Teach</Link>
              </Button>
            )}
            {user?.role === "Admin" && (
              <Button variant="ghost" size="sm" asChild>
                <Link to="/admin">Admin</Link>
              </Button>
            )}
          </nav>
        </div>

        <div className="flex items-center gap-2">
          {status === "restoring" ? null : user ? (
            <>
              <span className="hidden items-center gap-2 text-sm sm:flex">
                {user.displayName}
                {user.role !== "Student" && <Badge variant="accent">{user.role}</Badge>}
              </span>
              <Button variant="outline" size="sm" onClick={onLogout}>
                Log out
              </Button>
            </>
          ) : (
            <>
              <Button variant="ghost" size="sm" asChild>
                <Link to="/login">Log in</Link>
              </Button>
              <Button size="sm" asChild>
                <Link to="/register">Sign up</Link>
              </Button>
            </>
          )}
        </div>
      </div>
    </header>
  );
}
