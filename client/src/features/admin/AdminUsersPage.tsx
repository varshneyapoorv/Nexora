import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { useState } from "react";

import { Badge } from "@/components/ui/badge";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";

import { adminApi } from "./api";
import { AdminNav } from "./AdminNav";

export function AdminUsersPage() {
  const [search, setSearch] = useState("");
  const users = useQuery({
    queryKey: ["admin", "users", search],
    queryFn: () => adminApi.users(search || undefined),
    placeholderData: keepPreviousData,
  });

  return (
    <div className="mx-auto w-full max-w-5xl px-4 py-8">
      <AdminNav />
      <div className="mb-6 flex items-center justify-between gap-4">
        <h1 className="text-2xl font-bold tracking-tight">Users</h1>
        <Input
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          placeholder="Search name or email"
          aria-label="Search users"
          className="max-w-xs"
        />
      </div>

      {users.isPending ? (
        <Skeleton className="h-64" />
      ) : users.isError ? (
        <p className="text-sm text-muted-foreground">Couldn't load users.</p>
      ) : (
        <div className="overflow-hidden rounded-lg border">
          <table className="w-full text-sm">
            <thead className="bg-muted/60 text-left">
              <tr>
                <th className="px-4 py-2 font-medium">Name</th>
                <th className="px-4 py-2 font-medium">Email</th>
                <th className="px-4 py-2 font-medium">Role</th>
              </tr>
            </thead>
            <tbody>
              {users.data.map((u) => (
                <tr key={u.id} className="border-t">
                  <td className="px-4 py-2">{u.displayName}</td>
                  <td className="px-4 py-2 text-muted-foreground">{u.email}</td>
                  <td className="px-4 py-2">
                    <Badge variant={u.role === "Admin" ? "default" : "secondary"}>{u.role}</Badge>
                    {u.educatorStatus && <span className="ml-2 text-xs text-muted-foreground">{u.educatorStatus}</span>}
                  </td>
                </tr>
              ))}
              {users.data.length === 0 && (
                <tr><td colSpan={3} className="px-4 py-3 text-muted-foreground">No users match.</td></tr>
              )}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
