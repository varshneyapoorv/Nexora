import { NavLink } from "react-router-dom";

import { cn } from "@/lib/utils";

const tabs = [
  { to: "/teach", label: "Courses", end: true },
  { to: "/teach/earnings", label: "Earnings", end: false },
];

/** Sub-nav shared by the educator dashboard pages. */
export function EducatorNav() {
  return (
    <nav className="mb-6 flex gap-1 border-b" aria-label="Educator dashboard">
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
