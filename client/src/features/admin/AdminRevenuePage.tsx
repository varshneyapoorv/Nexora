import { useQuery } from "@tanstack/react-query";
import { AlertTriangle } from "lucide-react";

import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { formatPrice } from "@/lib/utils";

import { adminApi } from "./api";
import { AdminNav } from "./AdminNav";

export function AdminRevenuePage() {
  const rev = useQuery({ queryKey: ["admin", "revenue"], queryFn: adminApi.revenue });

  return (
    <div className="mx-auto w-full max-w-5xl px-4 py-8">
      <AdminNav />
      <h1 className="mb-6 text-2xl font-bold tracking-tight">Platform revenue</h1>

      {rev.isPending ? (
        <div className="grid gap-4 sm:grid-cols-3">{Array.from({ length: 6 }, (_, i) => <Skeleton key={i} className="h-24" />)}</div>
      ) : rev.isError ? (
        <p className="text-sm text-muted-foreground">Couldn't load revenue.</p>
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <Stat label="Paid orders" value={rev.data.verifiedOrders.toString()} />
            <Stat label="GMV" value={formatPrice(rev.data.gmv, rev.data.currency)} />
            <Stat label="Platform commission" value={formatPrice(rev.data.platformCommission, rev.data.currency)} highlight />
            <Stat label="Educator payouts" value={formatPrice(rev.data.educatorPayouts, rev.data.currency)} />
            <Stat label="Refunds" value={rev.data.refunds.toString()} />
            <Stat label="Failed transfers" value={rev.data.failedTransfers.toString()} />
          </div>
          {rev.data.failedTransfers > 0 && (
            <div className="mt-4 flex items-center gap-2 rounded-lg border border-destructive/40 bg-destructive/10 p-3 text-sm">
              <AlertTriangle className="size-4 text-destructive" aria-hidden />
              {rev.data.failedTransfers} educator payout(s) are stuck in <strong>Failed</strong> — money owed. Investigate before it ages (P5).
            </div>
          )}
          <p className="mt-4 text-xs text-muted-foreground">
            GMV = total captured across paid orders; platform commission is our 50% cut; the rest is owed/paid to educators.
          </p>
        </>
      )}
    </div>
  );
}

function Stat({ label, value, highlight }: { label: string; value: string; highlight?: boolean }) {
  return (
    <Card className={highlight ? "border-primary" : undefined}>
      <CardContent className="p-4">
        <p className="text-xs uppercase tracking-wide text-muted-foreground">{label}</p>
        <p className="mt-1 text-2xl font-bold">{value}</p>
      </CardContent>
    </Card>
  );
}
