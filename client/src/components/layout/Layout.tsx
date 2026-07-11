import { Outlet } from "react-router-dom";

import { Header } from "./Header";

export function Layout() {
  return (
    <div className="flex min-h-dvh flex-col">
      <Header />
      <main className="flex-1">
        <Outlet />
      </main>
      <footer className="border-t py-6">
        <div className="mx-auto flex max-w-6xl flex-col items-center justify-between gap-2 px-4 text-sm text-muted-foreground sm:flex-row">
          <span>© {new Date().getFullYear()} Nexora. Learn anything, anywhere.</span>
          <span>Built on .NET 10 + React 19</span>
        </div>
      </footer>
    </div>
  );
}
