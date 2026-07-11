import { NavLink } from "react-router-dom";

import { cn } from "@/lib/utils";

const tabs = [
  { to: "/admin", label: "Educators", end: true },
  { to: "/admin/revenue", label: "Revenue", end: false },
  { to: "/admin/users", label: "Users", end: false },
];

export function AdminNav() {
  return (
    <nav className="mb-6 flex gap-1 border-b" aria-label="Admin dashboard">
      {tabs.map((t) => (
        <NavLink
          key={t.to}
          to={t.to}
          end={t.end}
          className={({ isActive }) =>
            cn(
              "border-b-2 px-3 py-2 text-sm font-medium -mb-px",
              isActive ? "border-primary text-foreground" : "border-transparent text-muted-foreground hover:text-foreground",
            )
          }
        >
          {t.label}
        </NavLink>
      ))}
    </nav>
  );
}
