// Loads Razorpay Checkout JS on demand and opens the payment modal.
// The script is Razorpay's official embed — the only third-party script in the app.

interface RazorpaySuccessResponse {
  razorpay_order_id: string;
  razorpay_payment_id: string;
  razorpay_signature: string;
}

interface RazorpayCheckout {
  open(): void;
  on(event: "payment.failed", handler: (res: unknown) => void): void;
}

declare global {
  interface Window {
    Razorpay?: new (options: Record<string, unknown>) => RazorpayCheckout;
  }
}

const SCRIPT_URL = "https://checkout.razorpay.com/v1/checkout.js";

let scriptPromise: Promise<void> | null = null;

function loadScript(): Promise<void> {
  if (window.Razorpay) return Promise.resolve();
  scriptPromise ??= new Promise((resolve, reject) => {
    const el = document.createElement("script");
    el.src = SCRIPT_URL;
    el.onload = () => resolve();
    el.onerror = () => {
      scriptPromise = null;
      reject(new Error("Failed to load Razorpay checkout"));
    };
    document.head.appendChild(el);
  });
  return scriptPromise;
}

export interface OpenCheckoutArgs {
  keyId: string;
  razorpayOrderId: string;
  amountPaise: number;
  currency: string;
  courseTitle: string;
  userName: string;
  userEmail: string;
}

/** Opens the Razorpay modal; resolves with the callback values to send to
 * /verify, or null if the user dismissed the modal. */
export async function openRazorpayCheckout(args: OpenCheckoutArgs): Promise<RazorpaySuccessResponse | null> {
  await loadScript();
  return new Promise((resolve, reject) => {
    const rzp = new window.Razorpay!({
      key: args.keyId,
      order_id: args.razorpayOrderId,
      amount: args.amountPaise,
      currency: args.currency,
      name: "Nexora",
      description: args.courseTitle,
      prefill: { name: args.userName, email: args.userEmail },
      theme: { color: "#7c3aed" },
      handler: (res: RazorpaySuccessResponse) => resolve(res),
      modal: { ondismiss: () => resolve(null) },
    });
    rzp.on("payment.failed", () => reject(new Error("Payment failed. You have not been charged twice — retry when ready.")));
    rzp.open();
  });
}
