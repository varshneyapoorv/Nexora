import { api } from "@/lib/api";

// Mirrors Nexora.Payments.Api PaymentDtos (camelCase over the wire).

export interface CheckoutResponse {
  orderId: string;
  razorpayOrderId: string;
  keyId: string;
  amountPaise: number;
  currency: string;
  courseTitle: string;
}

export interface OrderResponse {
  id: string;
  courseId: string;
  courseTitle: string;
  amount: number;
  currency: string;
  status: "Created" | "Verified" | "Refunded";
  createdAt: string;
}

export const checkoutApi = {
  createCheckout: (courseId: string) =>
    api<CheckoutResponse>("/api/payments/checkout", {
      method: "POST",
      body: JSON.stringify({ courseId }),
    }),

  // The server re-verifies everything (HMAC, captured amount vs snapshot) —
  // these values just relay Razorpay's callback; they are never trusted as-is.
  verify: (razorpayOrderId: string, razorpayPaymentId: string, razorpaySignature: string) =>
    api<OrderResponse>("/api/payments/verify", {
      method: "POST",
      body: JSON.stringify({ razorpayOrderId, razorpayPaymentId, razorpaySignature }),
    }),

  myOrders: () => api<OrderResponse[]>("/api/payments/orders/me"),
};
