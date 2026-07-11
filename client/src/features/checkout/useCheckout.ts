import { useQueryClient } from "@tanstack/react-query";
import { useState } from "react";

import type { User } from "@/features/auth/api";
import { ApiError } from "@/lib/api";

import { checkoutApi } from "./api";
import { openRazorpayCheckout } from "./razorpay";

export type CheckoutState =
  | { phase: "idle" }
  | { phase: "creating-order" }
  | { phase: "paying" }
  | { phase: "verifying" }
  | { phase: "enrolled" }
  | { phase: "error"; message: string };

/** Drives the full purchase flow: order (server snapshots the price) →
 * Razorpay modal → server-side verify → enrollment queries refetch. */
export function useCheckout(courseId: string, user: User | null) {
  const queryClient = useQueryClient();
  const [state, setState] = useState<CheckoutState>({ phase: "idle" });

  async function startCheckout() {
    if (!user) return;
    try {
      setState({ phase: "creating-order" });
      const order = await checkoutApi.createCheckout(courseId);

      setState({ phase: "paying" });
      const payment = await openRazorpayCheckout({
        keyId: order.keyId,
        razorpayOrderId: order.razorpayOrderId,
        amountPaise: order.amountPaise,
        currency: order.currency,
        courseTitle: order.courseTitle,
        userName: user.displayName,
        userEmail: user.email,
      });
      if (!payment) {
        setState({ phase: "idle" }); // user closed the modal — no charge
        return;
      }

      setState({ phase: "verifying" });
      await checkoutApi.verify(
        payment.razorpay_order_id,
        payment.razorpay_payment_id,
        payment.razorpay_signature,
      );

      // Enrollment is created by the PaymentVerified event — refetch the gate.
      await queryClient.invalidateQueries({ queryKey: ["enrollments"] });
      setState({ phase: "enrolled" });
    } catch (err) {
      const message =
        err instanceof ApiError
          ? (err.problem?.title ?? "Checkout failed.")
          : err instanceof Error
            ? err.message
            : "Checkout failed.";
      setState({ phase: "error", message });
    }
  }

  return { state, startCheckout };
}
