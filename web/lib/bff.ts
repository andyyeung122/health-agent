import "server-only";
import type { Bill } from "./types";

// Runs only on the Next.js server; the browser never talks to HealthPortal directly.
export async function getBills(): Promise<Bill[]> {
  const baseUrl = process.env.BFF_URL;
  if (!baseUrl) throw new Error("BFF_URL is not set");

  const res = await fetch(`${baseUrl}/api/bills`);
  if (!res.ok) throw new Error(`HealthPortal responded ${res.status}`);
  return res.json();
}
