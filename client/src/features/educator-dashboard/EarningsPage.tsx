import { useQuery } from "@tanstack/react-query";
import { AlertTriangle } from "lucide-react";

import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { formatPrice } from "@/lib/utils";

import { educatorApi } from "./api";
import { EducatorNav } from "./EducatorNav";

export function EarningsPage() {
  const dash = useQuery({ queryKey: ["educator", "dashboard"], queryFn: educatorApi.dashboard });

  return (
    <div className="mx-auto w-full max-w-5xl px-4 py-8">
      <EducatorNav />
      <h1 className="mb-6 text-2xl font-bold tracking-tight">Earnings</h1>

      {dash.isPending ? (
        <div className="grid gap-4 sm:grid-cols-4">{Array.from({ length: 4 }, (_, i) => <Skeleton key={i} className="h-24" />)}</div>
      ) : dash.isError ? (
        <p className="text-sm text-muted-foreground">Couldn't load earnings.</p>
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Stat label="Students" value={dash.data.totalStudents.toString()} />
            <Stat label="Enrolments" value={dash.data.totalEnrolments.toString()} />
            <Stat label="Gross earned" value={formatPrice(dash.data.grossEarned, dash.data.currency)} />
            <Stat label="Paid out" value={formatPrice(dash.data.settledPayout, dash.data.currency)} />
            <Stat label="Pending payout" value={formatPrice(dash.data.pendingPayout, dash.data.currency)} />
          </div>

          {dash.data.failedTransfers > 0 && (
            <div className="mt-4 flex items-center gap-2 rounded-lg border border-destructive/40 bg-destructive/10 p-3 text-sm">
              <AlertTriangle className="size-4 text-destructive" aria-hidden />
              {dash.data.failedTransfers} payout transfer(s) failed — the platform is retrying; contact support if this persists.
            </div>
          )}

          <h2 className="mt-8 mb-3 text-lg font-semibold">By course</h2>
          {dash.data.courses.length === 0 ? (
            <p className="text-sm text-muted-foreground">No sales yet.</p>
          ) : (
            <div className="overflow-hidden rounded-lg border">
              <table className="w-full text-sm">
                <thead className="bg-muted/60 text-left">
                  <tr>
                    <th className="px-4 py-2 font-medium">Course</th>
                    <th className="px-4 py-2 font-medium text-right">Students</th>
                    <th className="px-4 py-2 font-medium text-right">Gross</th>
                  </tr>
                </thead>
                <tbody>
                  {dash.data.courses.map((c) => (
                    <tr key={c.courseId} className="border-t">
                      <td className="px-4 py-2">{c.courseTitle}</td>
                      <td className="px-4 py-2 text-right">{c.students}</td>
                      <td className="px-4 py-2 text-right">{formatPrice(c.gross, dash.data.currency)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <p className="mt-4 text-xs text-muted-foreground">
            Educators earn 50% of each sale, paid to your Razorpay Route account. "Pending" includes sales
            not yet transferred (and any that failed and are being retried).
          </p>
        </>
      )}
    </div>
  );
}

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <Card>
      <CardContent className="p-4">
        <p className="text-xs uppercase tracking-wide text-muted-foreground">{label}</p>
        <p className="mt-1 text-2xl font-bold">{value}</p>
      </CardContent>
    </Card>
  );
}
